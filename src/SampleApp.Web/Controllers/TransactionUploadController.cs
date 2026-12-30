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
/// CSV and Excel (.xlsx) upload. The file is read from the request into memory and never written to disk, so the client-supplied name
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
            return Reject(limits, "Choose a CSV or Excel (.xlsx) file to upload.");
        }

        var fileName = file.FileName;
        if (!PathSecurity.IsSafeToken(fileName, allowSpace: true) || fileName.Length > 255)
        {
            // Never echo the rejected name, and never log it raw (it is attacker-controlled text).
            _logger.LogWarning("Upload rejected: unsafe file name of length {Length}", fileName.Length);
            return Reject(limits, "The file name is not allowed. Use only letters, digits, spaces, dots, dashes and underscores, with no folder paths.");
        }

        var extension = Path.GetExtension(fileName);
        var isXlsx = string.Equals(extension, ".xlsx", StringComparison.OrdinalIgnoreCase);
        if (!isXlsx && !string.Equals(extension, ".csv", StringComparison.OrdinalIgnoreCase))
        {
            return Reject(limits, "Only .csv and .xlsx files are accepted.");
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

        ImportOutcome outcome;
        if (isXlsx)
        {
            // An .xlsx is a zip archive; anything else under that name is refused before it reaches the reader.
            if (buffer.Length < 4 || buffer[0] != 0x50 || buffer[1] != 0x4B || buffer[2] != 0x03 || buffer[3] != 0x04)
            {
                return Reject(limits, "The file is not a valid Excel (.xlsx) workbook.");
            }

            outcome = await _import.ImportXlsxAsync(fileName, buffer, User.GetUserId(), cancellationToken);
        }
        else
        {
            if (!CsvContentCheck.TryDecode(buffer, out var text, out var contentError))
            {
                return Reject(limits, contentError!);
            }

            outcome = await _import.ImportCsvAsync(fileName, text, User.GetUserId(), cancellationToken);
        }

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
