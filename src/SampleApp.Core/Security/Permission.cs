namespace SampleApp.Core.Security;

/// <summary>What a signed-in user may do. The role to permission table is in <see cref="RolePermissions"/>.</summary>
public enum Permission
{
    ViewDashboard = 1,
    ViewTransactions = 2,
    AddTransactions = 3,
    ViewInvestigations = 4,
    Investigate = 5,
    ManageSystem = 6,
    ExportReports = 7,
}
