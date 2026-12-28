using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Core.Admin;
using SampleApp.Core.Domain;
using SampleApp.Infrastructure.Data;
using SampleApp.IntegrationTests.Auth;

namespace SampleApp.IntegrationTests.Admin;

public sealed class CategoryAdminServiceTests : IClassFixture<AuthAppFactory>
{
    private readonly AuthAppFactory _factory;

    public CategoryAdminServiceTests(AuthAppFactory factory) => _factory = factory;

    private static string NewName() => $"Cat-{Guid.NewGuid():N}"[..20];

    private async Task<T> WithServiceAsync<T>(Func<ICategoryAdminService, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ICategoryAdminService>());
    }

    private async Task<T> WithDbAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private async Task<int> CreateAsync(string? name = null, string? description = "d", bool active = true)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(new CategoryInput(name ?? NewName(), description, active), CancellationToken.None));
        outcome.Result.Should().Be(AdminResult.Success);
        return outcome.Id!.Value;
    }

    private async Task AddTransactionAsync(int categoryId)
    {
        await WithDbAsync(async db =>
        {
            var userId = await db.Users.Select(u => u.Id).FirstAsync();
            db.Transactions.Add(new Transaction
            {
                AccountId = "ACC-CAT",
                CategoryId = categoryId,
                AmountMinor = 100,
                Currency = "USD",
                TransactionUtc = DateTime.UtcNow.AddDays(-1),
                Location = "US",
                Channel = "Online",
                Source = TransactionSource.Manual,
                CreatedByUserId = userId,
                CreatedUtc = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
            return 0;
        });
    }

    [Fact]
    public async Task ListAsync_ShowsSeededCategoriesOrderedByNameWithUsageCounts()
    {
        var id = await CreateAsync(NewName());
        await AddTransactionAsync(id);
        await AddTransactionAsync(id);

        var list = await WithServiceAsync(s => s.ListAsync(CancellationToken.None));

        list.Select(c => c.Name).Should().BeInAscendingOrder(StringComparer.OrdinalIgnoreCase).And.Contain("Groceries");
        list.Single(c => c.Id == id).TransactionCount.Should().Be(2);
    }

    [Fact]
    public async Task CreateAsync_SavesTrimmedValues()
    {
        var name = NewName();

        var id = await CreateAsync("  " + name + "  ", "  Some text  ");

        var saved = await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None));
        saved!.Name.Should().Be(name);
        saved.Description.Should().Be("Some text");
        saved.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAsync_BlankDescription_IsStoredAsNull()
    {
        var id = await CreateAsync(description: "   ");

        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.Description.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task CreateAsync_BlankName_IsInvalid(string name)
    {
        var outcome = await WithServiceAsync(s => s.CreateAsync(new CategoryInput(name, null, true), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task CreateAsync_TooLongNameOrDescription_IsInvalid()
    {
        var longName = await WithServiceAsync(s => s.CreateAsync(new CategoryInput(new string('n', ICategoryAdminService.MaxNameLength + 1), null, true), CancellationToken.None));
        var longDescription = await WithServiceAsync(s => s.CreateAsync(new CategoryInput(NewName(), new string('d', ICategoryAdminService.MaxDescriptionLength + 1), true), CancellationToken.None));

        longName.Result.Should().Be(AdminResult.InvalidInput);
        longDescription.Result.Should().Be(AdminResult.InvalidInput);
    }

    [Fact]
    public async Task CreateAsync_DuplicateNameIgnoringCase_IsRejected()
    {
        var name = NewName();
        await CreateAsync(name);

        var outcome = await WithServiceAsync(s => s.CreateAsync(new CategoryInput(name.ToUpperInvariant(), null, true), CancellationToken.None));

        outcome.Result.Should().Be(AdminResult.Duplicate);
    }

    [Fact]
    public async Task UpdateAsync_ChangesNameDescriptionAndActiveFlag()
    {
        var id = await CreateAsync();
        var newName = NewName();

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new CategoryInput(newName, "new", false), CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        var saved = await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None));
        (saved!.Name, saved.Description, saved.IsActive).Should().Be((newName, "new", false));
    }

    [Fact]
    public async Task UpdateAsync_KeepingItsOwnNameWithDifferentCase_IsAllowed()
    {
        var name = NewName();
        var id = await CreateAsync(name);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new CategoryInput(name.ToUpperInvariant(), "x", true), CancellationToken.None));

        result.Should().Be(AdminResult.Success);
    }

    [Fact]
    public async Task UpdateAsync_NameOfAnotherCategory_IsRejectedAndNothingChanges()
    {
        var other = NewName();
        await CreateAsync(other);
        var id = await CreateAsync();
        var before = (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.Name;

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new CategoryInput(other.ToLowerInvariant(), null, true), CancellationToken.None));

        result.Should().Be(AdminResult.Duplicate);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None)))!.Name.Should().Be(before);
    }

    [Fact]
    public async Task UpdateAsync_DeactivatingACategoryInUse_IsAllowedAndKeepsItsTransactions()
    {
        var id = await CreateAsync();
        await AddTransactionAsync(id);

        var result = await WithServiceAsync(s => s.UpdateAsync(id, new CategoryInput(NewName(), null, false), CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        (await WithDbAsync(db => db.Transactions.CountAsync(t => t.CategoryId == id))).Should().Be(1);
    }

    [Fact]
    public async Task UpdateAsync_Unknown_IsNotFound()
    {
        (await WithServiceAsync(s => s.UpdateAsync(999_999, new CategoryInput("x", null, true), CancellationToken.None))).Should().Be(AdminResult.NotFound);
    }

    // ---- AC-M3 ----
    [Fact]
    public async Task DeleteAsync_UnusedCategory_IsRemoved()
    {
        var id = await CreateAsync();

        var result = await WithServiceAsync(s => s.DeleteAsync(id, CancellationToken.None));

        result.Should().Be(AdminResult.Success);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None))).Should().BeNull();
    }

    [Fact]
    public async Task DeleteAsync_CategoryInUse_IsRefusedAndKept()
    {
        var id = await CreateAsync();
        await AddTransactionAsync(id);

        var result = await WithServiceAsync(s => s.DeleteAsync(id, CancellationToken.None));

        result.Should().Be(AdminResult.InUse);
        (await WithServiceAsync(s => s.GetAsync(id, CancellationToken.None))).Should().NotBeNull();
    }

    [Fact]
    public async Task DeleteAsync_Unknown_IsNotFound()
    {
        (await WithServiceAsync(s => s.DeleteAsync(999_999, CancellationToken.None))).Should().Be(AdminResult.NotFound);
    }

    [Fact]
    public async Task ListAsync_ReadsDoNotTrackEntities()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await scope.ServiceProvider.GetRequiredService<ICategoryAdminService>().ListAsync(CancellationToken.None);

        db.ChangeTracker.Entries().Should().BeEmpty();
    }
}
