using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.Core.Investigations;

namespace SampleApp.UnitTests.Investigations;

public class InvestigationTransitionsTests
{
    private static readonly InvestigationStatus[] All = Enum.GetValues<InvestigationStatus>();

    // The workflow, written out literally so a change to the table has to change this test as well.
    public static TheoryData<InvestigationStatus, InvestigationStatus> Allowed => new()
    {
        { InvestigationStatus.New, InvestigationStatus.InReview },
        { InvestigationStatus.InReview, InvestigationStatus.Escalated },
        { InvestigationStatus.InReview, InvestigationStatus.ConfirmedFraud },
        { InvestigationStatus.InReview, InvestigationStatus.FalsePositive },
        { InvestigationStatus.Escalated, InvestigationStatus.InReview },
        { InvestigationStatus.Escalated, InvestigationStatus.ConfirmedFraud },
        { InvestigationStatus.Escalated, InvestigationStatus.FalsePositive },
        { InvestigationStatus.ConfirmedFraud, InvestigationStatus.Closed },
        { InvestigationStatus.ConfirmedFraud, InvestigationStatus.InReview },
        { InvestigationStatus.FalsePositive, InvestigationStatus.Closed },
        { InvestigationStatus.FalsePositive, InvestigationStatus.InReview },
        { InvestigationStatus.Closed, InvestigationStatus.InReview },
    };

    [Theory]
    [MemberData(nameof(Allowed))]
    public void CanTransition_ListedTransition_IsAllowed(InvestigationStatus from, InvestigationStatus to)
    {
        InvestigationTransitions.CanTransition(from, to).Should().BeTrue();
    }

    [Fact]
    public void CanTransition_EverythingNotListed_IsRejected()
    {
        var allowed = Allowed.Select(row => ((InvestigationStatus)row[0], (InvestigationStatus)row[1])).ToHashSet();

        foreach (var from in All)
        {
            foreach (var to in All)
            {
                InvestigationTransitions.CanTransition(from, to).Should().Be(allowed.Contains((from, to)), $"{from} -> {to}");
            }
        }
    }

    [Fact]
    public void CanTransition_ToTheSameStatus_IsRejected()
    {
        foreach (var status in All)
        {
            InvestigationTransitions.CanTransition(status, status).Should().BeFalse();
        }
    }

    [Fact]
    public void CanTransition_NewCannotSkipReview()
    {
        InvestigationTransitions.CanTransition(InvestigationStatus.New, InvestigationStatus.Closed).Should().BeFalse();
        InvestigationTransitions.CanTransition(InvestigationStatus.New, InvestigationStatus.ConfirmedFraud).Should().BeFalse();
    }

    [Fact]
    public void AllowedFrom_EveryStatusHasAWayOut_SoNothingIsStuck()
    {
        foreach (var status in All)
        {
            InvestigationTransitions.AllowedFrom(status).Should().NotBeEmpty($"{status} must not be a dead end");
        }
    }

    [Fact]
    public void AllowedFrom_UndefinedStatus_IsEmpty()
    {
        InvestigationTransitions.AllowedFrom((InvestigationStatus)99).Should().BeEmpty();
        InvestigationTransitions.CanTransition((InvestigationStatus)99, InvestigationStatus.InReview).Should().BeFalse();
    }
}
