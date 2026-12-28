using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SampleApp.Core.Uploads;
using SampleApp.Infrastructure.Security;
using SampleApp.Web.Models;
using SampleApp.Web.Security;

namespace SampleApp.Web.Controllers;

/// <summary>
/// CSV upload. The file is read from the request into memory and never written to disk, so the client-supplied name
/// is only ever stored as display text, and only after it passes <see cref="PathSecurity.IsSafeToken"/>.
/// </summary>
[Route("Transactions/Upload")]
[Authorize(Policy = PolicyNames.AddTransactions)]
public sealed class TransactionUploadController : Controller
{
    /// <summary>Hard ceiling for the request, whatever the <c>Upload.MaxFileSizeMb</c> setting says.</summary>
    private const long MaxRequestBytes = 64L * 1024 * 1024;

    private readonly ITransactionImportService _import;
    private readonly ILogger<TransactionUploadController> _logger;

    public TransactionUploadController(ITransactionImportService import, ILogger<TransactionUploadController> logger)
    {
        _import = import;
        _logger = logger;
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(CancellationToken cancellationToken) =>
        View(new UploadViewModel(await _import.GetLimitsAsync(cancellationToken), null, null));

    [HttpGet("Template")]
    public IActionResult Template() =>
        File(Encoding.UTF8.GetBytes(CsvTemplate.Content), "text/csv", "transaction-template.csv");

    [HttpPost("")]
    [RequestSizeLimit(MaxRequestBytes)]
    public async Task<IActionResult> Upload(IFormFile? file, CancellationToken cancellationToken)
    {
        var limits = await _import.GetLimitsAsync(cancellationToken);

        if (file is null || string.IsNullOrEmpty(file.FileName))
        {
            return Reject(limits, "Choose a CSV file to upload.");
        }

        var fileName = file.FileName;
        if (!PathSecurity.IsSafeToken(fileName, allowSpace: true) || fileName.Length > 255)
        {
            // Never echo the rejected name, and never log it raw (it is attacker-controlled text).
            _logger.LogWarning("Upload rejected: unsafe file name of length {Length}", fileName.Length);
            return Reject(limits, "The file name is not allowed. Use only letters, digits, spaces, dots, dashes and underscores, with no folder paths.");
        }

        var extension = Path.GetExtension(fileName);
        if (string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            return Reject(limits, "Excel (.xlsx) files are not supported yet. Save the sheet as CSV and upload that file.");
        }

        if (!string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return Reject(limits, "Only .csv files are accepted.");
        }

        if (file.Length == 0)
        {
            return Reject(limits, "The file is empty.");
        }

        if (file.Length > limits.MaxFileBytes)
        {
            return Reject(limits, $"The file is larger than the {limits.MaxFileBytes / (1024 * 1024)} MB limit.");
        }

        var buffer = new byte[file.Length];
        await using (var stream = file.OpenReadStream())
        {
            await stream.ReadExactlyAsync(buffer, cancellationToken);
        }

        if (!CsvContentCheck.TryDecode(buffer, out var text, out var contentError))
        {
            return Reject(limits, contentError!);
        }

        var outcome = await _import.ImportCsvAsync(fileName, text, User.GetUserId(), cancellationToken);
        if (outcome.IsRejected)
        {
            return Reject(limits, outcome.StructuralError!);
        }

        return View("Index", new UploadViewModel(limits, null, outcome));
    }

    private IActionResult Reject(ImportLimits limits, string message)
    {
        Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Index", new UploadViewModel(limits, message, null));
    }
}
