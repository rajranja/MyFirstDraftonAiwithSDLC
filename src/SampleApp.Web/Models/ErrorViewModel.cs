namespace SampleApp.Web.Models;

public sealed class ErrorViewModel
{
    public string? RequestId { get; set; }

    public int StatusCode { get; set; } = 500;

    public string Heading { get; set; } = "Something went wrong";

    public string Message { get; set; } = "An unexpected error occurred while processing your request.";

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);
}
