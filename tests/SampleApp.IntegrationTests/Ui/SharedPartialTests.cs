using FluentAssertions;
using SampleApp.Core.Domain;
using SampleApp.Web.Models;

namespace SampleApp.IntegrationTests.Ui;

public sealed class SharedPartialTests : IClassFixture<AppFactory>
{
    private readonly AppFactory _factory;

    public SharedPartialTests(AppFactory factory)
    {
        _factory = factory;
    }

    private Task<PartialRenderer.Result> Render<T>(string partial, T model, Action<Microsoft.AspNetCore.Mvc.ViewFeatures.ITempDataDictionary>? tempData = null) =>
        PartialRenderer.RenderAsync(_factory.Services, $"~/Views/Shared/{partial}.cshtml", model, tempData);

    // ---- AC-X3: shared alert partial ----
    [Theory]
    [InlineData("Success", "alert-success")]
    [InlineData("Error", "alert-danger")]
    [InlineData("Info", "alert-info")]
    [InlineData("Warning", "alert-warning")]
    public async Task Alerts_TempDataMessage_RendersMatchingDismissibleAlert(string key, string cssClass)
    {
        var result = await Render<object?>("_Alerts", null, td => td[key] = "Saved ok");

        result.Html.Should().Contain($"alert {cssClass}").And.Contain("role=\"alert\"").And.Contain("Saved ok");
        result.Html.Should().Contain("alert-dismissible").And.Contain("btn-close").And.Contain("aria-label=\"Close\"");
    }

    [Fact]
    public async Task Alerts_NoMessages_RendersNothing()
    {
        var result = await Render<object?>("_Alerts", null);

        result.Html.Trim().Should().BeEmpty();
    }

    [Fact]
    public async Task Alerts_MessageWithMarkup_IsHtmlEncoded()
    {
        var result = await Render<object?>("_Alerts", null, td => td["Error"] = "<script>alert(1)</script>");

        result.Html.Should().NotContain("<script>").And.Contain("&lt;script&gt;");
    }

    // ---- Risk badge: label always present, colour by level ----
    [Theory]
    [InlineData(RiskLevel.Low, "risk-low", "Low")]
    [InlineData(RiskLevel.Medium, "risk-medium", "Medium")]
    [InlineData(RiskLevel.High, "risk-high", "High")]
    public async Task RiskBadge_Level_ShowsTextLabelAndLevelClass(RiskLevel level, string cssClass, string label)
    {
        var result = await Render<RiskLevel?>("_RiskBadge", level);

        result.Html.Should().Contain("badge").And.Contain(cssClass).And.Contain($">{label}<");
    }

    [Fact]
    public async Task RiskBadge_NoLevel_ShowsClean()
    {
        var result = await Render<RiskLevel?>("_RiskBadge", null);

        result.Html.Should().Contain("risk-clean").And.Contain(">Clean<");
    }

    // ---- Status badge ----
    [Theory]
    [InlineData(InvestigationStatus.New, "status-new", "New")]
    [InlineData(InvestigationStatus.InReview, "status-inreview", "In review")]
    [InlineData(InvestigationStatus.Escalated, "status-escalated", "Escalated")]
    [InlineData(InvestigationStatus.ConfirmedFraud, "status-confirmedfraud", "Confirmed fraud")]
    [InlineData(InvestigationStatus.FalsePositive, "status-falsepositive", "False positive")]
    [InlineData(InvestigationStatus.Closed, "status-closed", "Closed")]
    public async Task StatusBadge_Status_ShowsLabelAndClass(InvestigationStatus status, string cssClass, string label)
    {
        var result = await Render<InvestigationStatus>("_StatusBadge", status);

        result.Html.Should().Contain("badge").And.Contain(cssClass).And.Contain($">{label}<");
    }

    // ---- Pagination ----
    private static PaginationViewModel Pager(int page, int total) => new(page, total, p => $"/items?page={p}");

    [Fact]
    public async Task Pagination_SinglePage_RendersNothing()
    {
        var result = await Render("_Pagination", Pager(1, 1));

        result.Html.Trim().Should().BeEmpty();
    }

    [Fact]
    public async Task Pagination_MiddlePage_MarksCurrentAndLinksNeighbours()
    {
        var result = await Render("_Pagination", Pager(5, 9));

        result.Html.Should().Contain("<nav").And.Contain("aria-label=\"Pagination\"");
        result.Html.Should().MatchRegex("page-item active[^>]*>\\s*<a[^>]*aria-current=\"page\"[^>]*>5<");
        result.Html.Should().Contain("href=\"/items?page=3\"").And.Contain("href=\"/items?page=7\"");
        result.Html.Should().Contain("href=\"/items?page=4\"").And.Contain("Previous").And.Contain("Next");
        result.Html.Should().NotContain("href=\"/items?page=2\"", "only a window of two pages either side of the current page is shown");
        result.Html.Should().Contain("href=\"/items?page=1\"").And.Contain("href=\"/items?page=9\"");
    }

    [Fact]
    public async Task Pagination_FirstPage_DisablesPrevious()
    {
        var result = await Render("_Pagination", Pager(1, 4));

        result.Html.Should().MatchRegex("page-item disabled[^>]*>\\s*<span[^>]*>Previous<");
        result.Html.Should().Contain("href=\"/items?page=2\"");
    }

    [Fact]
    public async Task Pagination_LastPage_DisablesNext()
    {
        var result = await Render("_Pagination", Pager(4, 4));

        result.Html.Should().MatchRegex("page-item disabled[^>]*>\\s*<span[^>]*>Next<");
    }

    [Fact]
    public async Task Pagination_UrlIsHtmlEncoded()
    {
        var result = await Render("_Pagination", new PaginationViewModel(1, 3, p => $"/items?q=a&page={p}"));

        result.Html.Should().Contain("/items?q=a&amp;page=2");
    }

    // ---- AC-M5: confirmation before deletion ----
    [Fact]
    public async Task DeleteModal_HasCancelAndSubmitConfirmationWithAntiforgery()
    {
        var result = await Render<object?>("_DeleteModal", null);

        result.Html.Should().Contain("id=\"deleteConfirmModal\"").And.Contain("modal-dialog");
        result.Html.Should().Contain("Confirm deletion").And.Contain("This cannot be undone");
        result.Html.Should().Contain("data-bs-dismiss=\"modal\"").And.Contain(">Cancel<");
        result.Html.Should().MatchRegex("<form[^>]*method=\"post\"[^>]*data-delete-form");
        result.Html.Should().Contain("name=\"__RequestVerificationToken\"");
        result.Html.Should().MatchRegex("<button[^>]*data-delete-confirm[^>]*disabled", "confirm stays disabled until a delete target is chosen");
        result.Html.Should().Contain("data-delete-name");
    }

    [Fact]
    public async Task DeleteModal_HasNoInlineHandlersOrScripts()
    {
        var result = await Render<object?>("_DeleteModal", null);

        result.Html.Should().NotMatchRegex("\\son[a-z]+\\s*=").And.NotContain("<script");
    }

    [Fact]
    public async Task DeleteModal_AntiforgeryCookieIsSecure()
    {
        var result = await Render<object?>("_DeleteModal", null);

        var cookie = result.SetCookies.Single(c => c.StartsWith(".SampleApp.Antiforgery", StringComparison.Ordinal));
        cookie.Should().ContainEquivalentOf("secure").And.ContainEquivalentOf("httponly");
    }
}
