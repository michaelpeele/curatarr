using Curatarr.Engine;
using Curatarr.Engine.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Curatarr.Tests;

public sealed class MetadataProviderRegistryTests
{
    private static readonly IMetadataProvider Fake =
        new FakeMetadataProvider(new Dictionary<string, MovieMetadata>());

    [Fact]
    public void ValidateOrder_AcceptsKnownPermutation()
    {
        var registry = MetadataProviderRegistry.CreateDefault(Fake);
        var order = new[] { "tvdb", "tmdb" };

        var valid = registry.TryValidateOrder(order, out var normalized, out var error);

        Assert.True(valid, error);
        Assert.Equal(order, normalized);
    }

    public static TheoryData<string[]> InvalidOrders => new()
    {
        new[] { "tmdb", "tmdb" },          // duplicate
        new[] { "tmdb", "unknown" },        // unknown id
        new[] { "tmdb", "" },               // empty id
        new[] { "tmdb", "  " },             // whitespace id
        new[] { "tmdb", "tv\ndb" },         // control character
        new[] { "tmdb" },                   // missing id / wrong arity
        new[] { "tmdb", "tvdb", "tmdb" }    // wrong arity + duplicate
    };

    [Theory]
    [MemberData(nameof(InvalidOrders))]
    public void ValidateOrder_RejectsInvalidOrders(string[] order)
    {
        var registry = MetadataProviderRegistry.CreateDefault(Fake);

        Assert.False(registry.TryValidateOrder(order, out _, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Throws<ArgumentException>(() => registry.ValidateOrder(order));
    }

    [Fact]
    public void Resolve_UsesConfiguredProvidersInSavedOrder()
    {
        var registry = MetadataProviderRegistry.CreateDefault(Fake);

        var resolved = registry.Resolve(new[] { "tvdb", "tmdb" });

        // TVDB has no implementation yet, so it is listed in Settings but
        // skipped during lookup. TMDB keeps today's behavior as configured.
        Assert.Single(resolved);
        Assert.Same(Fake, resolved[0]);
    }

    [Fact]
    public async Task Resolver_AppliesDefaultOrderWhenNoSettingsRowExists()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<CuratarrDbContext>()
            .UseSqlite(connection)
            .Options;
        await using var db = new CuratarrDbContext(options);
        await db.Database.EnsureCreatedAsync();
        var registry = MetadataProviderRegistry.CreateDefault(Fake);
        var resolver = new MetadataProviderResolver(db, registry);

        var order = await resolver.GetOrderAsync();

        Assert.Equal(MetadataProviderRegistry.DefaultOrder, order);
    }

    [Fact]
    public async Task Resolver_PersistsSavedOrder()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<CuratarrDbContext>()
            .UseSqlite(connection)
            .Options;
        var registry = MetadataProviderRegistry.CreateDefault(Fake);
        var desired = new[] { "tvdb", "tmdb" };

        await using (var db = new CuratarrDbContext(options))
        {
            await db.Database.EnsureCreatedAsync();
            await new MetadataProviderResolver(db, registry).SaveOrderAsync(desired);
        }

        await using (var db = new CuratarrDbContext(options))
        {
            var persisted = await new MetadataProviderResolver(db, registry).GetOrderAsync();
            Assert.Equal(desired, persisted);
        }
    }
}
