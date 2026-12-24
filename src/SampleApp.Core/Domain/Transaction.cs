namespace SampleApp.Core.Domain;

public sealed class Transaction
{
    public int Id { get; set; }

    public string? ExternalRef { get; set; }

    public string AccountId { get; set; } = string.Empty;

    public string? CounterpartyName { get; set; }

    public int CategoryId { get; set; }

    public TransactionCategory? Category { get; set; }

    /// <summary>Amount in minor units (cents). SQLite cannot compare decimals in SQL.</summary>
    public long AmountMinor { get; set; }

    public string Currency { get; set; } = "USD";

    public DateTime TransactionUtc { get; set; }

    public string Location { get; set; } = string.Empty;

    public string Channel { get; set; } = string.Empty;

    public TransactionSource Source { get; set; }

    public int? UploadBatchId { get; set; }

    public UploadBatch? UploadBatch { get; set; }

    public int CreatedByUserId { get; set; }

    public User? CreatedBy { get; set; }

    public DateTime CreatedUtc { get; set; }

    public List<TransactionFlag> Flags { get; set; } = new();

    public Investigation? Investigation { get; set; }
}
