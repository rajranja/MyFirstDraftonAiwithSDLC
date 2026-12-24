using SampleApp.Core.Security;

namespace SampleApp.Web.Security;

/// <summary>Constants for <c>[Authorize(Policy = ...)]</c>. One policy per <see cref="Permission"/>.</summary>
public static class PolicyNames
{
    public const string ViewDashboard = "Permission:ViewDashboard";
    public const string ViewTransactions = "Permission:ViewTransactions";
    public const string AddTransactions = "Permission:AddTransactions";
    public const string ViewInvestigations = "Permission:ViewInvestigations";
    public const string Investigate = "Permission:Investigate";
    public const string ManageSystem = "Permission:ManageSystem";
    public const string ExportReports = "Permission:ExportReports";

    public static string For(Permission permission) => $"Permission:{permission}";
}
