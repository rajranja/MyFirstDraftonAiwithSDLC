namespace SampleApp.Core.Domain;

public sealed class TransactionFlag
{
    public int Id { get; set; }

    public int TransactionId { get; set; }

    public Transaction? Transaction { get; set; }

    public int FraudRuleId { get; set; }

    public FraudRule? Rule { get; set; }

    public string Reason { get; set; } = string.Empty;

    public int Points { get; set; }
}
