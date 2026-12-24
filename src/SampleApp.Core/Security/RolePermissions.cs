using SampleApp.Core.Domain;

namespace SampleApp.Core.Security;

/// <summary>
/// The role rules of spec section 4. Unknown roles or permissions are always denied.
/// Only Fraud Analysts may investigate (add notes, change status) so Admins and Auditors cannot alter evidence.
/// </summary>
public static class RolePermissions
{
    public static bool Can(UserRole role, Permission permission) => permission switch
    {
        Permission.ViewDashboard or Permission.ViewTransactions or Permission.ViewInvestigations or Permission.ExportReports
            => role is UserRole.Admin or UserRole.FraudAnalyst or UserRole.Auditor,
        Permission.AddTransactions => role is UserRole.Admin or UserRole.FraudAnalyst,
        Permission.Investigate => role is UserRole.FraudAnalyst,
        Permission.ManageSystem => role is UserRole.Admin,
        _ => false,
    };
}
