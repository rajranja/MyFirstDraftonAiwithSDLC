namespace SampleApp.Core.Domain;

public sealed class UploadBatch
{
    public int Id { get; set; }

    /// <summary>Display text only. It is never used to build a file path.</summary>
    public string FileName { get; set; } = string.Empty;

    public int UploadedByUserId { get; set; }

    public User? UploadedBy { get; set; }

    public DateTime UploadedUtc { get; set; }

    public int RowsTotal { get; set; }

    public int RowsAccepted { get; set; }

    public int RowsRejected { get; set; }
}
