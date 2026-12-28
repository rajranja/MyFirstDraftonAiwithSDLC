using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Core.Transactions;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class SettingsAdminServiceTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;

    public SettingsAdminServiceTests(AuthAppFactory factory) => _factory = factory;

    private async Task<T> WithServiceAsync<T>(Func<ISettingsAdminService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ISettingsAdminService>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<Dictionary<string, string>> CurrentAsync() =>
        (await WithServiceAsync(s => s.GetAllAsync(CancellationToken.None))).ToDictionary(i => i.Key, i => i.Value);

    private async Task RestoreDefaultsAsync() =>
        await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string>
        {
            [SettingKeys.RiskMediumThreshold] = "30",
            [SettingKeys.RiskHighThreshold] = "60",
            [SettingKeys.UploadMaxFileSizeMb] = "5",
            [SettingKeys.UploadMaxRows] = "5000",
            [SettingKeys.DashboardDefaultRangeDays] = "30",
        }, CancellationToken.None));

    [Fact]
    public async Task GetAllAsync_ReturnsEveryEditableSettingWithLabelAndDescription()
    {
        var items = await WithServiceAsync(s => s.GetAllAsync(CancellationToken.None));

        items.Select(i => i.Key).Should().BeEquivalentTo(SettingsValidator.Keys);
        items.Should().OnlyContain(i => i.Label.Length > 0 && i.Description.Length > 0 && i.Value.Length > 0);
    }

    [Fact]
    public async Task UpdateAsync_ValidValues_ArePersistedNormalised()
    {
        try
        {
            var result = await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string>
            {
                [SettingKeys.RiskMediumThreshold] = " 025 ",
                [SettingKeys.RiskHighThreshold] = "55",
                [SettingKeys.UploadMaxFileSizeMb] = "8",
                [SettingKeys.UploadMaxRows] = "1000",
                [SettingKeys.DashboardDefaultRangeDays] = "90",
            }, CancellationToken.None));

            result.Succeeded.Should().BeTrue();
            var now = await CurrentAsync();
            now[SettingKeys.RiskMediumThreshold].Should().Be("25");
            now[SettingKeys.RiskHighThreshold].Should().Be("55");
            now[SettingKeys.UploadMaxFileSizeMb].Should().Be("8");
            now[SettingKeys.DashboardDefaultRangeDays].Should().Be("90");
        }
        finally
        {
            await RestoreDefaultsAsync();
        }
    }

    [Fact]
    public async Task UpdateAsync_AnyInvalidValue_SavesNothingAtAll()
    {
        var before = await CurrentAsync();

        var result = await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string>
        {
            [SettingKeys.RiskMediumThreshold] = "10",   // valid on its own
            [SettingKeys.RiskHighThreshold] = "60",
            [SettingKeys.UploadMaxFileSizeMb] = "999",  // invalid
            [SettingKeys.UploadMaxRows] = "5000",
            [SettingKeys.DashboardDefaultRangeDays] = "30",
        }, CancellationToken.None));

        result.Succeeded.Should().BeFalse();
        result.Errors.Should().ContainKey(SettingKeys.UploadMaxFileSizeMb);
        (await CurrentAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task UpdateAsync_MediumNotBelowHigh_IsRejected()
    {
        var before = await CurrentAsync();

        var result = await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string>(before)
        {
            [SettingKeys.RiskMediumThreshold] = "60",
            [SettingKeys.RiskHighThreshold] = "60",
        }, CancellationToken.None));

        result.Errors.Should().ContainKey(SettingKeys.RiskHighThreshold);
        (await CurrentAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task UpdateAsync_OnlyOneThresholdSubmitted_IsCheckedAgainstTheStoredOther()
    {
        var before = await CurrentAsync(); // medium 30, high 60

        var result = await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string> { [SettingKeys.RiskMediumThreshold] = "61" }, CancellationToken.None));

        result.Errors.Should().ContainKey(SettingKeys.RiskHighThreshold);
        (await CurrentAsync()).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task UpdateAsync_UnknownKey_IsRejectedAndNeverCreated()
    {
        var before = (await WithDbAsync(db => db.Settings.CountAsync()));

        var result = await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string> { ["Evil.Key"] = "1" }, CancellationToken.None));

        result.Errors.Should().ContainKey("Evil.Key");
        (await WithDbAsync(db => db.Settings.CountAsync())).Should().Be(before);
    }

    [Fact]
    public async Task UpdateAsync_NewThresholds_TakeEffectOnTheNextTransactionAnalysis()
    {
        try
        {
            await WithServiceAsync(s => s.UpdateAsync(new Dictionary<string, string>
            {
                [SettingKeys.RiskMediumThreshold] = "10",
                [SettingKeys.RiskHighThreshold] = "35",
            }, CancellationToken.None));
            await using var scope = _factory.Services.CreateAsyncScope();
            var groceries = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Categories.Where(c => c.Name == "Groceries").Select(c => c.Id).SingleAsync();

            var outcome = await scope.ServiceProvider.GetRequiredService<ITransactionService>().CreateAsync(
                new NewTransaction($"ACC-{Guid.NewGuid():N}"[..16], "Shop", groceries, 2_000_000, "USD", DateTime.UtcNow.AddHours(-1), "US-NYC", "Online"),
                1, CancellationToken.None);

            outcome!.Score.Should().Be(40);
            outcome.Level.Should().Be(RiskLevel.High); // 40 is now at or above the new High threshold of 35
        }
        finally
        {
            await RestoreDefaultsAsync();
        }
    }
}
