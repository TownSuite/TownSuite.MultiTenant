namespace TownSuite.MultiTenant;

public interface IConfigReader
{
    /// <summary>
    /// Return all connection strings for a tenant. Returns an empty list when the
    /// tenant is unknown.
    /// </summary>
    IList<ConnectionStrings> GetConnections(string tenant);

    /// <summary>
    /// Return a specific connection string for a tenant and appType combination,
    /// or an empty string when no match is found.
    /// </summary>
    string GetConnection(string tenant, string appType);

    /// <summary>
    /// Returns the app settings for a tenant (by unique id or alias). Returns an
    /// empty dictionary when the tenant is unknown or has no app settings.
    /// </summary>
    IReadOnlyDictionary<string, string> GetAppSettings(string tenant);

    IList<string> GetTenantIds();

    /// <summary>
    /// Resolve a tenant alias (e.g. a DNS hostname) or unique id to its canonical
    /// unique id. Returns the unique id unchanged when passed one, or null when
    /// the alias/id is unknown. Matching is case-insensitive.
    /// </summary>
    string? ResolveUniqueId(string aliasOrUniqueId);

    /// <summary>
    /// Force a full reload of tenant data. Safe to call concurrently; callers are
    /// serialized so only one reload runs at a time.
    /// </summary>
    Task Refresh(CancellationToken cancellationToken = default);

    /// <summary>
    /// Load tenant data only if nothing is cached yet. Concurrent first-time
    /// callers coalesce into a single load.
    /// </summary>
    Task EnsureLoadedAsync(CancellationToken cancellationToken = default);

    bool IsSetup();

    /// <summary>
    /// Number of tenant load/initialization errors from the most recent load.
    /// A non-zero value alongside an otherwise empty/partial cache indicates the
    /// last load failed rather than there being no tenants configured.
    /// </summary>
    int LastLoadErrorCount { get; }

    /// <summary>
    /// Opaque value that identifies the tenant data currently loaded: tenant ids,
    /// connection names, connection strings and app settings. It is the same for
    /// the same data whatever order the source returned it in, and different when
    /// any of it differs. Compare for equality only; the format is not a contract.
    ///
    /// This is how a host finds out that <see cref="Refresh"/> brought something
    /// new. A reader has no other way to say so: <c>ToString()</c> is the type
    /// name unless an implementation overrides it, and a host that compared that
    /// between polls never saw a change.
    ///
    /// Before the first load, and after <see cref="Clear"/>, it is the fingerprint
    /// of no data. A <see cref="Refresh"/> that throws leaves it unchanged, along
    /// with the data.
    /// </summary>
    string ContentFingerprint { get; }

    void Clear();
}
