namespace SampleApp.Core.Domain;

public sealed class InvestigationNote
{
    public int Id { get; set; }

    public int InvestigationId { get; set; }

    public Investigation? Investigation { get; set; }

    public int AuthorUserId { get; set; }

    public User? Author { get; set; }

    public string Text { get; set; } = string.Empty;

    public DateTime CreatedUtc { get; set; }
}
