using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class RuleAdminServiceTests : IClassFixture<AuthAppFactory>
{
    private const string LargeJson = """{"thresholdMinor":500000}""";

    private readonly AuthAppFactory _factory;

    public RuleAdminServiceTests(AuthAppFactory factory) => _factory = factory;

    private static string NewCode() => $"T_{Guid.NewGuid():N}"[..14].ToUpperInvariant();

    private async Task<T> WithServiceAsync<T>(Func<IRuleAdminService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IRuleAdminService>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private static RuleCreateInput Input(string? code = null, string json = LargeJson, int weight = 20, bool enabled = true) =>
        new(code ?? NewCode(), "Test rule", "Test description", FraudRuleType.LargeAmount, json, weight, enabled);

    private async Task<int> CreateAsync(string? code = null)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(Input(code), CancellationToken.None));
        outcome.Result.Should().Be(AdminResult.Success);
        return outcome.Id!.Value;
    }

    private async Task AddFlagAsync(int ruleId)
    {
        await WithDbAsync(async db =>
        {
            var userId = await db.Users.Select(u => u.Id).FirstAsync();
            var categoryId = await db.Categories.Select(c => c.Id).FirstAsync();
            var transaction = new Transaction
            {
                AccountId = "ACC-RULE",
                CategoryId = categoryId,
                AmountMinor = 100,
                Currency = "USD",
                TransactionUtc = DateTime.UtcNow.AddDays(-1),
                Location = "US",
                Channel = "Online",
                Source = TransactionSource.Manual,
                CreatedByUserId = userId,
                CreatedUtc = DateTime.UtcNow,
            };
            db.Transactions.Add(transaction);
            db.Flags.Add(new TransactionFlag { Transaction = transaction, FraudRuleId = ruleId, Reason = "test", Points = 5 });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    [Fact]
    public async Task List_IncludesSeededRulesWithFlagCounts()
    {
        var rules = await WithServiceAsync(s => s.ListAsync(CancellationToken.None));

        rules.Select(r => r.Code).Should().Contain(["LARGE_AMOUNT", "REPEATED_TXN", "STRUCTURING", "UNUSUAL_LOCATION"]);
        rules.Should().BeInAscendingOrder(r => r.Code, StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Create_Valid_StoresNormalisedRule()
    {
        var code = NewCode();

        var outcome = await WithServiceAsync(s => s.CreateAsync(
            new RuleCreateInput(code, "  Big  ", "  Desc ", FraudRuleType.LargeAmount, """ { "thresholdMinor" : 700 } """, 33, false), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.Success);
        var saved = (await WithServiceAsync(s => s.GetAsync(outcome.Id!.Value, CancellationToken.None)))!;
        (saved.Code, saved.Name, saved.Description, saved.Type, saved.ParametersJson, saved.Weight, saved.IsEnabled, saved.FlagCount)
            .Should().Be((code, "Big", "Desc", FraudRuleType.LargeAmount, """{"thresholdMinor":700}""", 33, false, 0));
    }

    [Fact]
    public async Task Create_DuplicateCodeIgnoringCase_IsRefused()
    {
        var code = NewCode();
        await CreateAsync(code);

        var outcome = await WithServiceAsync(s => s.CreateAsync(Input(code.ToLowerInvariant()), CancellationToken.None));

        // Lower-case codes are invalid on their own, so check the real duplicate path with an exact repeat too.
        outcome.Result.Should().Be(AdminResult.InvalidInput);
        var repeat = await WithServiceAsync(s => s.CreateAsync(Input(code), CancellationToken.None));
        repeat.Result.Should().Be(AdminResult.Duplicate);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("lower_case")]
    [InlineData("HAS SPACE")]
    [InlineData("")]
    public async Task Create_InvalidCode_IsRefused(string code)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(Input(code), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(-1)]
    public async Task Create_WeightOutOfRange_IsRefused(int weight)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(Input(weight: weight), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task Create_BadParameters_IsRefusedAndNothingIsStored()
    {
        var code = NewCode();

        var outcome = await WithServiceAsync(s => s.CreateAsync(Input(code, """{"thresholdMinor":-1}"""), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
        (await WithDbAsync(db => db.FraudRules.AnyAsync(r => r.Code == code))).Should().BeFalse();
    }

    [Fact]
    public async Task Create_BlankNameOrDescriptionOrTooLong_IsRefused()
    {
        var blankName = await WithServiceAsync(s => s.CreateAsync(Input() with { Name = " " }, CancellationToken.None));
        var blankDescription = await WithServiceAsync(s => s.CreateAsync(Input() with { Description = "" }, CancellationToken.None));
        var longName = await WithServiceAsync(s => s.CreateAsync(Input() with { Name = new string('n', 201) }, CancellationToken.None));
        var longDescription = await WithServiceAsync(s => s.CreateAsync(Input() with { Description = new string('d', 1001) }, CancellationToken.None));

        new[] { blankName.Result, blankDescription.Result, longName.Result, longDescription.Result }
            .Should().AllBeEquivalentTo(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task Create_UndefinedType_IsRefused()
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(Input() with { Type = (FraudRuleType)99 }, CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task Update_Valid_ChangesEditableFieldsButNotCodeOrType()
    {
        var id = await CreateAsync();
        var before = (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!;

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new RuleUpdateInput("New name", "New desc", """{"thresholdMinor":900}""", 55, false), CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var after = (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!;
        (after.Name, after.Description, after.ParametersJson, after.Weight, after.IsEnabled).Should().Be(("New name", "New desc", """{"thresholdMinor":900}""", 55, false));
        (after.Code, after.Type).Should().Be((before.Code, before.Type));
    }

    [Fact]
    public async Task Update_BadParametersForItsType_IsRefusedAndUnchanged()
    {
        var id = await CreateAsync();

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new RuleUpdateInput("n", "d", """{"minCount":3,"windowMinutes":10}""", 10, true), CancellationToken.None));

        result.Should().Be(AdminResult.InvalidInput);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.ParametersJson.Should().Be(LargeJson);
    }

    [Fact]
    public async Task Update_Unknown_IsNotFound()
    {
        var result = await WithServiceAsync(s => s.UpdateAsync(int.MaxValue, new RuleUpdateInput("n", "d", LargeJson, 10, true), CancellationToken.None));

        result.Should().Be(AdminResult.NotFound);
    }

    [Fact]
    public async Task SetEnabled_TogglesBothWays_AndUnknownIsNotFound()
    {
        var id = await CreateAsync();

        (await WithServiceAsync(s => s.SetEnabledAsync(id, false, CancellationToken.None))).Should().Be(AdminResult.Success);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.IsEnabled.Should().BeFalse();
        (await WithServiceAsync(s => s.SetEnabledAsync(id, true, CancellationToken.None))).Should().Be(AdminResult.Success);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.IsEnabled.Should().BeTrue();
        (await WithServiceAsync(s => s.SetEnabledAsync(int.MaxValue, true, CancellationToken.None))).Should().Be(AdminResult.NotFound);
    }

    [Fact]
    public async Task Delete_UnusedRule_RemovesIt()
    {
        var id = await CreateAsync();

        var result = await WithServiceAsync(s => s.DeleteAsync(id, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None))).Should().BeNull();
    }

    [Fact]
    public async Task Delete_RuleWithFlags_IsRefusedAndKept()
    {
        var id = await CreateAsync();
        await AddFlagAsync(id);

        var result = await WithServiceAsync(s => s.DeleteAsync(id, CancellationToken.None));

        result.Should().Be(AdminResult.InUse);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.FlagCount.Should().Be(1);
    }

    [Fact]
    public async Task Delete_Unknown_IsNotFound()
    {
        (await WithServiceAsync(s => s.DeleteAsync(int.MaxValue, CancellationToken.None))).Should().Be(AdminResult.NotFound);
    }
}
