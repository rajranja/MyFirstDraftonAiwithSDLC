using System.Text;

namespace SampleApp.Core.Uploads;

/// <summary>
/// Content-signature check for a file claimed to be CSV: rejects well-known binary formats, NUL bytes and UTF-16,
/// then decodes strictly as UTF-8. The extension alone is never trusted.
/// </summary>
public static class CsvContentCheck
{
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private static readonly (byte[] Prefix, string Description)[] Signatures =
    {
        (new byte[] { 0x50, 0x4B, 0x03, 0x04 }, "a zip archive (this includes .xlsx workbooks)"),
        (new byte[] { 0xD0, 0xCF, 0x11, 0xE0 }, "an old Office document"),
        (new byte[] { 0x25, 0x50, 0x44, 0x46 }, "a PDF document"),
        (new byte[] { 0x4D, 0x5A }, "a program file"),
        (new byte[] { 0x7F, 0x45, 0x4C, 0x46 }, "a program file"),
        (new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "an image"),
        (new byte[] { 0xFF, 0xD8, 0xFF }, "an image"),
        (new byte[] { 0x47, 0x49, 0x46, 0x38 }, "an image"),
    };

    public static bool TryDecode(ReadOnlySpan<byte> data, out string text, out string? error)
    {
        text = string.Empty;
        error = null;

        foreach (var (prefix, description) in Signatures)
        {
            if (data.StartsWith(prefix))
            {
                error = $"The file content is {description}, not CSV text.";
                return false;
            }
        }

        if (data.StartsWith(new byte[] { 0xFF, 0xFE }) || data.StartsWith(new byte[] { 0xFE, 0xFF }))
        {
            error = "The file is UTF-16 encoded. Save it as UTF-8 CSV and upload it again.";
            return false;
        }

        if (data.Contains((byte)0))
        {
            error = "The file is not a text file (it contains binary data).";
            return false;
        }

        try
        {
            text = StrictUtf8.GetString(data);
            return true;
        }
        catch (DecoderFallbackException)
        {
            error = "The file is not valid UTF-8 text. Save it as UTF-8 CSV and upload it again.";
            return false;
        }
    }
}
