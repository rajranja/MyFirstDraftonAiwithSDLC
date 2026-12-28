using System.Text;
using FluentAssertions;
using SampleApp.Core.Uploads;

namespace SampleApp.UnitTests.Uploads;

public class CsvContentCheckTests
{
    [Fact]
    public void TryDecode_PlainUtf8_ReturnsTheText()
    {
        var ok = CsvContentCheck.TryDecode(Encoding.UTF8.GetBytes("a,b\n1,é\n"), out var text, out var error);

        ok.Should().BeTrue();
        error.Should().BeNull();
        text.Should().Be("a,b\n1,é\n");
    }

    [Fact]
    public void TryDecode_Utf8WithByteOrderMark_IsAccepted()
    {
        var bytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(Encoding.UTF8.GetBytes("a,b")).ToArray();

        CsvContentCheck.TryDecode(bytes, out var text, out _).Should().BeTrue();

        text.TrimStart('\uFEFF').Should().Be("a,b");
    }

    [Fact]
    public void TryDecode_EmptyFile_DecodesToEmptyText()
    {
        CsvContentCheck.TryDecode(Array.Empty<byte>(), out var text, out _).Should().BeTrue();

        text.Should().BeEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 0x50, 0x4B, 0x03, 0x04, 0x14, 0x00 }, "zip")]            // .xlsx / .zip / .docx
    [InlineData(new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1 }, "Office")]         // legacy .xls
    [InlineData(new byte[] { 0x25, 0x50, 0x44, 0x46, 0x2D }, "PDF")]                  // %PDF-
    [InlineData(new byte[] { 0x4D, 0x5A, 0x90, 0x00 }, "program")]                    // MZ executable
    [InlineData(new byte[] { 0x7F, 0x45, 0x4C, 0x46 }, "program")]                    // ELF executable
    [InlineData(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, "image")]                      // PNG
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0 }, "image")]                      // JPEG
    [InlineData(new byte[] { 0x47, 0x49, 0x46, 0x38, 0x39 }, "image")]                // GIF
    public void TryDecode_KnownBinarySignatures_AreRejected(byte[] bytes, string expectedWord)
    {
        CsvContentCheck.TryDecode(bytes, out var text, out var error).Should().BeFalse();

        error.Should().Contain(expectedWord);
        text.Should().BeEmpty();
    }

    [Fact]
    public void TryDecode_NulBytes_AreRejectedAsBinary()
    {
        var bytes = Encoding.UTF8.GetBytes("a,b\n1,2\n").Concat(new byte[] { 0x00 }).ToArray();

        CsvContentCheck.TryDecode(bytes, out _, out var error).Should().BeFalse();

        error.Should().Contain("not a text file");
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x61, 0x00 })]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, 0x61 })]
    public void TryDecode_Utf16_IsRejectedWithAHintToSaveAsUtf8(byte[] bytes)
    {
        CsvContentCheck.TryDecode(bytes, out _, out var error).Should().BeFalse();

        error.Should().Contain("UTF-8");
    }

    [Fact]
    public void TryDecode_InvalidUtf8_IsRejected()
    {
        var bytes = new byte[] { 0x61, 0x2C, 0xC3, 0x28, 0x0A }; // 0xC3 0x28 is not a valid sequence

        CsvContentCheck.TryDecode(bytes, out _, out var error).Should().BeFalse();

        error.Should().Contain("UTF-8");
    }
}
