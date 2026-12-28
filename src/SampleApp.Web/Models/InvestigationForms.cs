using System.ComponentModel.DataAnnotations;
using SampleApp.Core.Investigations;

namespace SampleApp.Web.Models;

public sealed class NoteForm
{
    [Required(ErrorMessage = "Enter a note.")]
    [StringLength(IInvestigationService.MaxNoteLength, ErrorMessage = "Note is too long (maximum 2,000 characters).")]
    public string? Text { get; set; }
}

public sealed class StatusForm
{
    public string? NewStatus { get; set; }

    public string? CurrentStatus { get; set; }
}
