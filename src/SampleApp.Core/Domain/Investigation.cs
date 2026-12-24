namespace SampleApp.Core.Domain;

public sealed class Investigation
{
    public int Id { get; set; }

    public int TransactionId { get; set; }

    public Transaction? Transaction { get; set; }

    public int RiskScore { get; set; }

    public RiskLevel RiskLevel { get; set; }

    public InvestigationStatus Status { get; set; } = InvestigationStatus.New;

    public int? AssignedToUserId { get; set; }

    public User? AssignedTo { get; set; }

    public DateTime UpdatedUtc { get; set; }

    public List<InvestigationNote> Notes { get; set; } = new();

    public List<StatusChange> StatusChanges { get; set; } = new();
}
