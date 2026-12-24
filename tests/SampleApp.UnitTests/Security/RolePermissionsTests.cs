using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.Core.Security;

namespace SampleApp.UnitTests.Security;

/// <summary>AC-A3: the role rules of spec section 4, written out literally so a change to the matrix fails a test.</summary>
public sealed class RolePermissionsTests
{
    // Columns: Admin, FraudAnalyst, Auditor
    public static TheoryData<Permission, bool, bool, bool> Matrix => new()
    {
        { Permission.ViewDashboard, true, true, true },
        { Permission.ViewTransactions, true, true, true },
        { Permission.AddTransactions, true, true, false },
        { Permission.ViewInvestigations, true, true, true },
        { Permission.Investigate, false, true, false },
        { Permission.ManageSystem, true, false, false },
        { Permission.ExportReports, true, true, true },
    };

    [Theory]
    [MemberData(nameof(Matrix))]
    public void Can_EachRole_MatchesTheSpecTable(Permission permission, bool admin, bool analyst, bool auditor)
    {
        RolePermissions.Can(UserRole.Admin, permission).Should().Be(admin);
        RolePermissions.Can(UserRole.FraudAnalyst, permission).Should().Be(analyst);
        RolePermissions.Can(UserRole.Auditor, permission).Should().Be(auditor);
    }

    [Fact]
    public void Matrix_CoversEveryPermission()
    {
        var covered = Matrix.Select(row => (Permission)row[0]).ToList();

        covered.Should().BeEquivalentTo(Enum.GetValues<Permission>(), "a new permission needs a row in the spec table and in this test");
    }

    [Theory]
    [InlineData(Permission.ViewDashboard)]
    [InlineData(Permission.ManageSystem)]
    [InlineData(Permission.Investigate)]
    public void Can_UndefinedRole_IsAlwaysDenied(Permission permission)
    {
        RolePermissions.Can((UserRole)99, permission).Should().BeFalse();
    }

    [Fact]
    public void Can_UndefinedPermission_IsAlwaysDenied()
    {
        RolePermissions.Can(UserRole.Admin, (Permission)99).Should().BeFalse();
    }

    [Fact]
    public void Investigate_IsHeldOnlyByFraudAnalysts_SoAuditorsAndAdminsCannotChangeEvidence()
    {
        Enum.GetValues<UserRole>().Where(r => RolePermissions.Can(r, Permission.Investigate))
            .Should().Equal(UserRole.FraudAnalyst);
    }
}
