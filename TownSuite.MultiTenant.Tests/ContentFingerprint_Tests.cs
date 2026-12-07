using Microsoft.Extensions.Logging;
using Moq;

namespace TownSuite.MultiTenant.Tests;

public class ContentFingerprint_Tests
{
    // One URL, so each Refresh is exactly one call to the client and a test
    // controls precisely what that load sees.
    private static readonly Settings OneUrl = new()
    {
        UserAgent = "test-agent",
        ConfigPairs = new[]
        {
            new AppSettingsConfigPairs
            {
                Id = "1",
                ConfigReaderUrls = new[] { "http://localhost:5000/api/ConfigReader" },
                UniqueIdPattern = ".*_app1"
            }
        }
    };

    /// <summary>A config endpoint whose answer the test can change between polls.</summary>
    private sealed class ScriptedWebClient : TsWebClient
    {
        public ScriptedWebClient() : base(new HttpClient(), "test-agent")
        {
        }

        public List<WebSearchResponse> Tenants { get; set; } = new();

        public bool Fail { get; set; }

        public override Task<ICollection<WebSearchResponse>> GetAsync(string url, string bearerToken,
            CancellationToken cancellationToken)
        {
            if (Fail)
            {
                throw new ApiException("config endpoint unavailable", 503, null);
            }

            return Task.FromResult<ICollection<WebSearchResponse>>(Tenants);
        }
    }

    private static WebSearchResponse Tenant(string id, (string Key, string Value)[] connections,
        params (string Key, string Value)[] appSettings) =>
        new()
        {
            TenantId = id,
            Connections = connections
                .Select(c => new KeyValuePairOfStringAndString { Key = c.Key, Value = c.Value }).ToList(),
            AppSettings = appSettings
                .Select(c => new KeyValuePairOfStringAndString { Key = c.Key, Value = c.Value }).ToList()
        };

    private static List<WebSearchResponse> TwoTenants() => new()
    {
        Tenant("tenant1",
            new[] { ("tenant1_app1", "PLACEHOLDER1"), ("tenant1_app2", "PLACEHOLDER2") },
            ("Region", "us-east"), ("FeatureX", "enabled")),
        Tenant("tenant2",
            new[] { ("tenant2_app1", "PLACEHOLDER3") })
    };

    private static (HttpConfigReader Reader, ScriptedWebClient Client) Create()
    {
        var client = new ScriptedWebClient { Tenants = TwoTenants() };
        var reader = new HttpConfigReader(Mock.Of<ILogger<HttpConfigReader>>(), new IdFaker(), client, OneUrl);
        return (reader, client);
    }

    [Test]
    public async Task UnchangedData_GivesTheSameFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Tenants = TwoTenants();
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.EqualTo(first));
    }

    // The regression this property exists for. A source that returns the same
    // rows in another order has not changed, and a host that rebuilds every
    // tenant on a change must not be told it has.
    [Test]
    public async Task SameDataInAnotherOrder_GivesTheSameFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Tenants = new List<WebSearchResponse>
        {
            Tenant("tenant2",
                new[] { ("tenant2_app1", "PLACEHOLDER3") }),
            Tenant("tenant1",
                new[] { ("tenant1_app2", "PLACEHOLDER2"), ("tenant1_app1", "PLACEHOLDER1") },
                ("FeatureX", "enabled"), ("Region", "us-east"))
        };
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.EqualTo(first));
    }

    [Test]
    public async Task TenantAdded_ChangesTheFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        var withThird = TwoTenants();
        withThird.Add(Tenant("tenant3", new[] { ("tenant3_app1", "PLACEHOLDER4") }));
        client.Tenants = withThird;
        await reader.Refresh();

        Assert.That(reader.GetTenantIds(), Does.Contain("tenant3"));
        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    [Test]
    public async Task TenantRemoved_ChangesTheFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Tenants = TwoTenants().Where(t => t.TenantId != "tenant2").ToList();
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    [Test]
    public async Task ConnectionStringChanged_ChangesTheFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        var changed = TwoTenants();
        changed[1] = Tenant("tenant2", new[] { ("tenant2_app1", "PLACEHOLDER3-moved") });
        client.Tenants = changed;
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    // An alias is a connection name, so adding a hostname to a tenant shows up
    // here even though no connection string and no tenant id changed.
    [Test]
    public async Task AliasAdded_ChangesTheFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        var changed = TwoTenants();
        changed[1] = Tenant("tenant2",
            new[] { ("tenant2_app1", "PLACEHOLDER3"), ("second.dns.record.townsuite.com_app1", "PLACEHOLDER3") });
        client.Tenants = changed;
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    [Test]
    public async Task AppSettingChanged_ChangesTheFingerprint()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        var changed = TwoTenants();
        changed[0] = Tenant("tenant1",
            new[] { ("tenant1_app1", "PLACEHOLDER1"), ("tenant1_app2", "PLACEHOLDER2") },
            ("Region", "ca-central"), ("FeatureX", "enabled"));
        client.Tenants = changed;
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    // A setting's key and value are adjacent fields. Without a length on each,
    // ("ab", "c") and ("a", "bc") would feed the hash the same bytes.
    [Test]
    public async Task ValuesThatConcatenateTheSame_GiveDifferentFingerprints()
    {
        var (reader, client) = Create();

        client.Tenants = new List<WebSearchResponse>
        {
            Tenant("tenant1", new[] { ("tenant1_app1", "PLACEHOLDER1") }, ("ab", "c"))
        };
        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Tenants = new List<WebSearchResponse>
        {
            Tenant("tenant1", new[] { ("tenant1_app1", "PLACEHOLDER1") }, ("a", "bc"))
        };
        await reader.Refresh();

        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(first));
    }

    [Test]
    public async Task FailedRefresh_KeepsTheFingerprintOfTheDataStillLoaded()
    {
        var (reader, client) = Create();

        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Fail = true;
        Assert.ThrowsAsync<ApiException>(async () => await reader.Refresh());

        Assert.That(reader.GetTenantIds(), Does.Contain("tenant1"));
        Assert.That(reader.ContentFingerprint, Is.EqualTo(first));
    }

    [Test]
    public async Task Clear_ReturnsToTheFingerprintOfNoData()
    {
        var (reader, _) = Create();
        var beforeAnyLoad = reader.ContentFingerprint;

        await reader.Refresh();
        Assert.That(reader.ContentFingerprint, Is.Not.EqualTo(beforeAnyLoad));

        reader.Clear();

        Assert.That(reader.ContentFingerprint, Is.EqualTo(beforeAnyLoad));
    }

    // The legacy path: no tenantId in the response, so ids come from the
    // retriever and connections are grouped by alias afterwards.
    [Test]
    public async Task ResponsesWithoutTenantId_AreFingerprintedOrderIndependently()
    {
        var (reader, client) = Create();

        client.Tenants = new List<WebSearchResponse>
        {
            Tenant("", new[] { ("tenant1_app1", "PLACEHOLDER1"), ("tenant1_app2", "PLACEHOLDER2") }),
            Tenant("", new[] { ("tenant2_app1", "PLACEHOLDER3") })
        };
        await reader.Refresh();
        var first = reader.ContentFingerprint;

        client.Tenants = new List<WebSearchResponse>
        {
            Tenant("", new[] { ("tenant2_app1", "PLACEHOLDER3") }),
            Tenant("", new[] { ("tenant1_app2", "PLACEHOLDER2"), ("tenant1_app1", "PLACEHOLDER1") })
        };
        await reader.Refresh();

        Assert.That(reader.GetTenantIds(), Is.EquivalentTo(new[] { "tenant1", "tenant2" }));
        Assert.That(reader.ContentFingerprint, Is.EqualTo(first));
    }
}
