using SampleApp.Core.Domain;

namespace SampleApp.Core.Investigations;

/// <summary>The allowed status workflow. Anything not listed is an invalid transition (AC-I3).</summary>
public static class InvestigationTransitions
{
    private static readonly IReadOnlyDictionary<InvestigationStatus, InvestigationStatus[]> Map =
        new Dictionary<InvestigationStatus, InvestigationStatus[]>
        {
            [InvestigationStatus.New] = new[] { InvestigationStatus.InReview },
            [InvestigationStatus.InReview] = new[] { InvestigationStatus.Escalated, InvestigationStatus.ConfirmedFraud, InvestigationStatus.FalsePositive },
            [InvestigationStatus.Escalated] = new[] { InvestigationStatus.InReview, InvestigationStatus.ConfirmedFraud, InvestigationStatus.FalsePositive },
            [InvestigationStatus.ConfirmedFraud] = new[] { InvestigationStatus.Closed, InvestigationStatus.InReview },
            [InvestigationStatus.FalsePositive] = new[] { InvestigationStatus.Closed, InvestigationStatus.InReview },
            [InvestigationStatus.Closed] = new[] { InvestigationStatus.InReview },
        };

    public static IReadOnlyList<InvestigationStatus> AllowedFrom(InvestigationStatus from) =>
        Map.TryGetValue(from, out var targets) ? targets : Array.Empty<InvestigationStatus>();

    public static bool CanTransition(InvestigationStatus from, InvestigationStatus to) =>
        AllowedFrom(from).Contains(to);
}
