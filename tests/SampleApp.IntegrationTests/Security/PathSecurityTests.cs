using FluentAssertions;
using SampleApp.Infrastructure.Security;

namespace SampleApp.IntegrationTests.Security;

public class PathSecurityTests
{
    [Theory]
    [InlineData("abc123")]
    [InlineData("report-2026_final.csv")]
    [InlineData("3f2b8c1e-aaaa-bbbb-cccc-0123456789ab")]
    public void IsSafeToken_PlainIdentifiers_AreAccepted(string value)
    {
        PathSecurity.IsSafeToken(value).Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("..")]
    [InlineData("a..b")]
    [InlineData("../x")]
    [InlineData("..\\x")]
    [InlineData("a/b")]
    [InlineData("a\\b")]
    [InlineData("C:x")]
    [InlineData("%2e%2e%2fx")]
    [InlineData("a b")]
    [InlineData("x\0y")]
    public void IsSafeToken_TraversalEncodedOrOddValues_AreRejected(string? value)
    {
        PathSecurity.IsSafeToken(value).Should().BeFalse();
    }

    [Fact]
    public void IsSafeToken_Spaces_AreOnlyAllowedWhenAsked()
    {
        PathSecurity.IsSafeToken("March 2026.csv").Should().BeFalse();
        PathSecurity.IsSafeToken("March 2026.csv", allowSpace: true).Should().BeTrue();
    }

    [Theory]
    [InlineData("..")]
    [InlineData("../x")]
    [InlineData("a/../../x")]
    [InlineData("\\\\server\\share")]
    [InlineData("//server/share")]
    [InlineData("")]
    public void IsSafeRelativePath_Traversal_IsRejected(string value)
    {
        PathSecurity.IsSafeRelativePath(value).Should().BeFalse();
    }

    [Fact]
    public void IsSafeRelativePath_PlainSubfolder_IsAccepted()
    {
        PathSecurity.IsSafeRelativePath("reports/2026/march.csv").Should().BeTrue();
    }

    [Fact]
    public void IsSafePath_AbsolutePathOutsideTheRoot_IsRejected()
    {
        var root = Path.Combine(Path.GetTempPath(), "root-a");

        PathSecurity.IsSafePath(Path.Combine(root, "file.csv"), root).Should().BeTrue();
        PathSecurity.IsSafePath(Path.Combine(Path.GetTempPath(), "root-b", "file.csv"), root).Should().BeFalse();
        PathSecurity.IsSafePath(Path.Combine(root, "..", "root-b", "file.csv"), root).Should().BeFalse();
    }

    [Fact]
    public void CombineSafe_InsideTheRoot_ReturnsTheFullPath()
    {
        var root = Path.Combine(Path.GetTempPath(), "root-c");

        PathSecurity.CombineSafe(root, "sub/file.csv").Should().StartWith(Path.GetFullPath(root));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("..\\x")]
    [InlineData("a/../../x")]
    [InlineData("")]
    public void CombineSafe_Escape_Throws(string segment)
    {
        var act = () => PathSecurity.CombineSafe(Path.Combine(Path.GetTempPath(), "root-d"), segment);

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void CombineSafe_AbsoluteSegment_Throws()
    {
        var absolute = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "elsewhere", "x.csv"));

        var act = () => PathSecurity.CombineSafe(Path.Combine(Path.GetTempPath(), "root-e"), absolute);

        act.Should().Throw<InvalidOperationException>();
    }
}
