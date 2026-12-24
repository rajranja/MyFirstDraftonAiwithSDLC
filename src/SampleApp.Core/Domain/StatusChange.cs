namespace SampleApp.Core.Domain;

public sealed class StatusChange
{
    public int Id { get; set; }

    public int InvestigationId { get; set; }

    public Investigation? Investigation { get; set; }

    public InvestigationStatus FromStatus { get; set; }

    public InvestigationStatus ToStatus { get; set; }

    public int ChangedByUserId { get; set; }

    public User? ChangedBy { get; set; }

    public DateTime ChangedUtc { get; set; }
}
