using Curatarr.Engine.Data;
using Microsoft.EntityFrameworkCore;

namespace Curatarr.Engine;

/// <summary>
/// Resolves configured metadata providers in the admin-saved priority order.
/// One scoped instance per request keeps EF reads consistent within a scan.
/// </summary>
public interface IMetadataProviderResolver
{
    Task<IReadOnlyList<string>> GetOrderAsync(CancellationToken ct = default);
    Task<IReadOnlyList<IMetadataProvider>> ResolveAsync(CancellationToken ct = default);
    Task SaveOrderAsync(IEnumerable<string> order, CancellationToken ct = default);
}

/// <summary>
/// Single-provider resolver for tests and non-HTTP callers. Preserves the
/// original TMDB-only behavior without a database row.
/// </summary>
public sealed class SingleMetadataProviderResolver(IMetadataProvider provider) : IMetadataProviderResolver
{
    public Task<IReadOnlyList<string>> GetOrderAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<string>>(MetadataProviderRegistry.DefaultOrder);

    public Task<IReadOnlyList<IMetadataProvider>> ResolveAsync(CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<IMetadataProvider>>([provider]);

    public Task SaveOrderAsync(IEnumerable<string> order, CancellationToken ct = default) =>
        Task.CompletedTask;
}

/// <summary>Database-backed resolver used by the API and scan jobs.</summary>
public sealed class MetadataProviderResolver(
    CuratarrDbContext db,
    MetadataProviderRegistry registry) : IMetadataProviderResolver
{
    public async Task<IReadOnlyList<string>> GetOrderAsync(CancellationToken ct = default)
    {
        var row = await db.MetadataProviderSettings.AsNoTracking().FirstOrDefaultAsync(ct);
        return registry.ParseStoredOrder(row?.ProviderOrderJson);
    }

    public async Task<IReadOnlyList<IMetadataProvider>> ResolveAsync(CancellationToken ct = default)
    {
        var order = await GetOrderAsync(ct);
        return registry.Resolve(order);
    }

    public async Task SaveOrderAsync(IEnumerable<string> order, CancellationToken ct = default)
    {
        registry.ValidateOrder(order);
        var serialized = MetadataProviderRegistry.SerializeOrder(order);

        var row = await db.MetadataProviderSettings.FirstOrDefaultAsync(ct);
        if (row is null)
        {
            row = new MetadataProviderSettings();
            db.MetadataProviderSettings.Add(row);
        }

        row.ProviderOrderJson = serialized;
        row.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }
}
