using Curatarr.Engine;

namespace Curatarr.Api;

/// <summary>
/// Admin-only settings API for metadata provider priority. All known
/// providers, configured status and the saved order come from the single
/// engine registry; this file never repeats provider ids.
/// </summary>
public static class MetadataProviderEndpoints
{
    public static void MapMetadataProviderEndpoints(this WebApplication app)
    {
        app.MapGet("/api/settings/metadata-providers", async (
            IMetadataProviderResolver resolver,
            MetadataProviderRegistry registry,
            CancellationToken ct) =>
        {
            var order = await resolver.GetOrderAsync(ct);
            return Results.Ok(new MetadataProviderOrderSnapshot(registry.Describe(order), order));
        }).RequireAuthorization(p => p.RequireRole("Admin"));

        app.MapPut("/api/settings/metadata-providers/order", async (
            UpdateMetadataProviderOrderRequest req,
            IMetadataProviderResolver resolver,
            MetadataProviderRegistry registry,
            CancellationToken ct) =>
        {
            if (!registry.TryValidateOrder(req.Order, out var normalized, out var error))
                return Results.BadRequest(new { error });

            await resolver.SaveOrderAsync(normalized, ct);
            return Results.Ok(new MetadataProviderOrderSnapshot(registry.Describe(normalized), normalized));
        }).RequireAuthorization(p => p.RequireRole("Admin"));
    }
}

public record UpdateMetadataProviderOrderRequest(IReadOnlyList<string>? Order);
