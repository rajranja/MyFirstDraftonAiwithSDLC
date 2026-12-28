using SampleApp.Core.Domain;

namespace SampleApp.Web.Models;

/// <summary>Display text for investigation statuses, shared by views and messages.</summary>
public static class InvestigationStatusText
{
    public static string Label(InvestigationStatus status) => status switch
    {
        InvestigationStatus.New => "New",
        InvestigationStatus.InReview => "In review",
        InvestigationStatus.Escalated => "Escalated",
        InvestigationStatus.ConfirmedFraud => "Confirmed fraud",
        InvestigationStatus.FalsePositive => "False positive",
        InvestigationStatus.Closed => "Closed",
        _ => status.ToString(),
    };
}
