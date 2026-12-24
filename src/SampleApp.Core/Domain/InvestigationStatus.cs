namespace SampleApp.Core.Domain;

public enum InvestigationStatus
{
    New = 1,
    InReview = 2,
    Escalated = 3,
    ConfirmedFraud = 4,
    FalsePositive = 5,
    Closed = 6,
}
