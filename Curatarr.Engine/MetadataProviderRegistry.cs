using System.Text.Json;

namespace Curatarr.Engine;

/// <summary>
/// One configured metadata provider implementation, keyed by the stable id
/// used in saved priority settings. Register a provider here and in the
/// registry's known-id list to make it available to scan and Match tooling.
/// </summary>
public sealed record MetadataProviderRegistration(string Id, IMetadataProvider Provider);

/// <summary>Provider row returned by the settings API.</summary>
public sealed record MetadataProviderDescriptor(string Id, string DisplayName, bool Configured);

/// <summary>Saved priority order plus the full provider list for Settings.</summary>
public sealed record MetadataProviderOrderSnapshot(
    IReadOnlyList<MetadataProviderDescriptor> Providers,
    IReadOnlyList<string> Order);

/// <summary>
/// Single source of truth for metadata provider ids, display names, the
/// default priority order, order validation and ordered resolution. Scan,
/// search, Match and the settings API all read through this type; adding a
/// provider does not require a separate settings-screen rewrite.
/// </summary>
public sealed class MetadataProviderRegistry
{
    public static IReadOnlyList<string> KnownProviderIds { get; } = ["tmdb", "tvdb"];
    public static IReadOnlyList<string> DefaultOrder { get; } = ["tmdb", "tvdb"];

    private static readonly IReadOnlyDictionary<string, string> DisplayNames =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tmdb"] = "TMDB",
            ["tvdb"] = "TVDB"
        };

    private readonly IReadOnlyDictionary<string, IMetadataProvider> _providers;

    /// <summary>
    /// Builds the default registry from the configured implementations.
    /// Providers left null stay known-but-unconfigured (listed in Settings,
    /// skipped during lookup). The single-argument overload keeps the
    /// original TMDB-only behavior.
    /// </summary>
    public static MetadataProviderRegistry CreateDefault(IMetadataProvider? tmdbProvider, IMetadataProvider? tvdbProvider = null)
    {
        var registrations = new List<MetadataProviderRegistration>();
        if (tmdbProvider is not null)
            registrations.Add(new MetadataProviderRegistration(KnownProviderIds[0], tmdbProvider));
        if (tvdbProvider is not null)
            registrations.Add(new MetadataProviderRegistration(KnownProviderIds[1], tvdbProvider));
        return registrations.Count == 0
            ? new MetadataProviderRegistry()
            : new MetadataProviderRegistry(registrations);
    }

    public MetadataProviderRegistry(IEnumerable<MetadataProviderRegistration>? registrations = null)
    {
        var map = new Dictionary<string, IMetadataProvider>(StringComparer.Ordinal);
        if (registrations is not null)
        {
            foreach (var registration in registrations)
            {
                if (!KnownProviderIds.Contains(registration.Id, StringComparer.Ordinal))
                    throw new ArgumentException($"Unknown metadata provider '{registration.Id}'.", nameof(registrations));
                if (!map.TryAdd(registration.Id, registration.Provider))
                    throw new ArgumentException($"Duplicate metadata provider registration '{registration.Id}'.", nameof(registrations));
            }
        }

        _providers = map;
        ConfiguredIds = KnownProviderIds.Where(map.ContainsKey).ToList();
    }

    /// <summary>Ids with a concrete provider implementation registered.</summary>
    public IReadOnlyList<string> ConfiguredIds { get; }

    public bool IsConfigured(string id) => _providers.ContainsKey(id);

    /// <summary>
    /// Validates a saved order. Every known id must appear exactly once;
    /// unknown, empty, whitespace and control-character ids are rejected.
    /// </summary>
    public void ValidateOrder(IEnumerable<string>? order)
    {
        if (!TryValidateOrder(order, out _, out var error))
            throw new ArgumentException(error, nameof(order));
    }

    public bool TryValidateOrder(
        IEnumerable<string>? order,
        out IReadOnlyList<string> normalized,
        out string error)
    {
        normalized = DefaultOrder;
        error = string.Empty;

        if (order is null)
        {
            error = "providerOrder is required";
            return false;
        }

        var ids = order.ToList();
        if (ids.Count != KnownProviderIds.Count)
        {
            error = $"providerOrder must contain exactly {KnownProviderIds.Count} providers";
            return false;
        }

        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            if (string.IsNullOrWhiteSpace(id) || id.Any(char.IsControl))
            {
                error = $"providerOrder contains an invalid id at index {i}";
                return false;
            }
            if (!KnownProviderIds.Contains(id, StringComparer.Ordinal))
            {
                error = $"Unknown metadata provider '{id}'";
                return false;
            }
        }

        if (ids.Distinct(StringComparer.Ordinal).Count() != ids.Count ||
            KnownProviderIds.Any(id => !ids.Contains(id, StringComparer.Ordinal)))
        {
            error = $"providerOrder must contain each known provider exactly once: {string.Join(", ", KnownProviderIds)}";
            return false;
        }

        normalized = ids;
        return true;
    }

    /// <summary>Deserializes a stored order; corrupt rows fall back to defaults.</summary>
    public IReadOnlyList<string> ParseStoredOrder(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return DefaultOrder;

        try
        {
            var ids = JsonSerializer.Deserialize<List<string>>(json);
            return TryValidateOrder(ids, out var normalized, out _) ? normalized : DefaultOrder;
        }
        catch (JsonException)
        {
            return DefaultOrder;
        }
    }

    public static string SerializeOrder(IEnumerable<string> order) =>
        JsonSerializer.Serialize(order.ToList());

    /// <summary>Providers in saved order, in the requested order.</summary>
    public IReadOnlyList<MetadataProviderDescriptor> Describe(IEnumerable<string>? order)
    {
        var ids = TryValidateOrder(order, out var normalized, out _) ? normalized : DefaultOrder;
        return ids.Select(id => new MetadataProviderDescriptor(
            id,
            DisplayNames.TryGetValue(id, out var displayName) ? displayName : id,
            IsConfigured(id))).ToList();
    }

    /// <summary>
    /// Concrete providers in saved order. Unconfigured providers are skipped:
    /// with only TMDB configured, this resolves to TMDB alone.
    /// </summary>
    public IReadOnlyList<IMetadataProvider> Resolve(IEnumerable<string>? order)
    {
        var ids = TryValidateOrder(order, out var normalized, out _) ? normalized : DefaultOrder;
        return ids.Where(_providers.ContainsKey).Select(id => _providers[id]).ToList();
    }
}
