# Summary

**TownSuite.MultiTenant** is a bare-bones NuGet package designed to help a single instance of an application support multiple tenant databases. Multi-tenancy is an architecture where a single instance of a software application serves multiple customers (tenants), each with their own isolated data.

### Key Features:

- **Dependency Injection Setup**: Easily integrate with ASP.NET Core applications.
- **Configuration Options**: Supports reading tenant information from `appsettings.json` or via HTTP calls.
- **Tenant Resolution**: Resolves tenant-specific connection strings dynamically.


# How tenant resolution works (in plain English)

Think of a school office.

Every customer (a **tenant**) has **one real ID** that never changes — e.g. `tenant1`.
That's the **unique id**.

But the same tenant can be called by different nicknames — like a website hostname
(`developer.townsuite.com`). Those are **aliases**.

The library keeps a little notebook that points every nickname at the real ID:

```
developer.townsuite.com  → tenant1
tenant1                  → tenant1   (the real ID points to itself too)
```

So whichever name you ask for, you get the **same** tenant back — its connection
strings and its app settings.

**Where the names come from:**

- **Aliases** come from the connection string names. A connection named
  `developer.townsuite.com_app1` makes `developer.townsuite.com` an alias (the part
  before the `_`).
- **The real ID** comes from the config source: an HTTP response says
  `"tenantId": "tenant1"` directly; for `appsettings.json` it's worked out by the
  unique-id lookup you provide.

In a web app, the "name you ask with" is usually the **hostname from the incoming
request**, which you hand to `resolver.Resolve(host)` (or `ResolveAsync`) to get the
right tenant.


# nuget package

Build the project in Release mode.  It will produce a nuget package in the bin folder.  Upload it to your nuget repository or point the nuget source at the folder.  Have fun.

```powershell
dotnet add package "TownSuite.MultiTenant" --source "C:\the\folder\with\the\nuget\package\TownSuite.MultiTenant.nupkg"
```

# Tests

```powershell
# Fast unit tests (no infrastructure):
dotnet test TownSuite.MultiTenant.Tests

# Integration tests against a real SQL Server (requires Docker — spins up a
# container via Testcontainers to validate the decrypt → open → query path):
dotnet test TownSuite.MultiTenant.IntegrationTests

# Run everything except the Docker-backed integration tests:
dotnet test --filter Category!=Integration
```


# Data Formats

Connection string tenant naming convention:

{tenant/alias}_{name/dbType}

Remove the {} and replace the tenant and connectionstring with the real values.


## Database-agnostic

The library never references a database provider. It resolves and caches
connection strings; **you** supply how a tenant's canonical unique id is looked
up, via a `UniqueIdLookup` delegate (or an `IUniqueIdRetriever`). A reference
implementation (`UniqueIdRetriever`, using `Microsoft.Data.SqlClient`) lives in
the Console project — copy it into your host, or write your own.

`Tenant.GetConnectionString(appName)` returns the connection string for an app;
constructing a `DbConnection` from it is the host's job (see the Console's
`CreateConnection` extension for a SQL Server example).

## DI setup

In `Program.cs`, register everything with the provided extension method. It binds
`Settings` from the `TenantSettings` configuration section, wires up an
`IHttpClientFactory`-backed `TsWebClient`, the chosen `IConfigReader`, and the
`TenantResolver` — all as singletons so the tenant cache is shared process-wide.
You pass the unique-id lookup.

```cs
using TownSuite.MultiTenant;

// Provide the lookup as a delegate (open the tenant connection, run a query, etc.):
builder.Services.AddTownSuiteMultiTenant(builder.Configuration,
    (con, configPairs, ct) => new UniqueIdRetriever().GetUniqueId(con, configPairs, ct));

// ...or pass an IUniqueIdRetriever instance, and/or read from appsettings.json:
builder.Services.AddTownSuiteMultiTenant(builder.Configuration,
    new UniqueIdRetriever(), TenantConfigSource.AppSettings);
```

If you prefer to wire the services up by hand instead of using the extension:

```cs
const string httpClientName = "TownSuite.MultiTenant.TsWebClient";
services.AddSingleton(s =>
    s.GetRequiredService<IConfiguration>().GetSection("TenantSettings").Get<Settings>());
services.AddSingleton<IUniqueIdRetriever>(new UniqueIdRetriever()); // your implementation
services.AddHttpClient(httpClientName);
services.AddSingleton<TsWebClient>(s =>
{
    var config = s.GetRequiredService<Settings>();
    var factory = s.GetRequiredService<IHttpClientFactory>();
    return new TsWebClient(factory, httpClientName, userAgent: config.UserAgent);
});
services.AddSingleton<IConfigReader, HttpConfigReader>();
services.AddSingleton<TenantResolver>();
```


## AppSettingsConfigReader - Example

Read tenant information from a appsettings.json file.

```json
{
  "ConnectionStrings": {
    "tenant1_app1": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=mydatabase1;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    "alias1_app1": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=mydatabase1;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    "alias2_app1": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=mydatabase1;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;",
    "tenant1_app2": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=second1;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    "a.site.example.townsuite.com_app1": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=mydatabase1;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;",
    "tenant2_app1": "Server=tcp:myserver.example.townsuite.com,1433;Initial Catalog=mydatabase2;Persist Security Info=False;User ID=myuser;Password=mypassword;MultipleActiveResultSets=False;Encrypt=True;TrustServerCertificate=False;Connection Timeout=30;"
  },
  "TenantSettings": {
    // AppSettingsConfigReader supports only 1 record in the ConfigPairs
    "ConfigPairs": [
        {
            "Id": 1,
            "DecryptionKey": "PLACEHOLDER",
            "UniqueIdPattern": ".*_Web",
            "UniqueIdLookup": "SELECT Top 1 Id FROM ExampleTable"
        }
    ],
    "UserAgent": "TownSuite-MultiTenant-Console Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:109.0) Gecko/20100101 Firefox/115.0"
  }
}
```

The `UniqueIdPattern` (legacy key `UniqueIdDbPattern` still works) is matched against `{tenant/alias}` to decide which connections carry a tenant's unique id. The reference implementation reads that id from one of the tenant's databases.


### asp.net core example reading settings from appsetting.json

```cs
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using TownSuite.MultiTenant;

namespace ExampleApplication.Controllers;

[ApiController]
[Route("[controller]")]
public class ExampleController : ControllerBase
{
    private readonly TenantResolver _resolver;

    public ExampleController(TenantResolver resolver)
    {
        _resolver = resolver;
    }

    [HttpGet()]
    public async Task<IActionResult> Get(string tenantId)
    {
        var tenant = _resolver.Resolve(tenantId);
        if (tenant is null) return NotFound();

        await using var conn = new SqlConnection(tenant.GetConnectionString("app1"));
        await conn.OpenAsync();
        var data = await conn.QueryAsync("SELECT * FROM exampleTable2");

        return Ok(data);
    }
}
```

## HttpConfigReader - Example 

Settings that are required to make an http call and read the output
```json
"TenantSettings": {
    "ConfigPairs": [
        {
            "Id": 1,
            "ConfigReaderUrls": [
                "http://localhost:5000/api/ConfigReader"
            ],
            "ConfigReaderUrlBearerToken": "PLACEHOLDER",
            "DecryptionKey": "PLACEHOLDER",
            "UniqueIdPattern": ".*_Web",
            "UniqueIdLookup": "SELECT Top 1 Id FROM ExampleTable"
        }
    ],
    "UserAgent": "TownSuite-MultiTenant-Console Mozilla/5.0 (Macintosh; Intel Mac OS X 10.15; rv:109.0) Gecko/20100101 Firefox/115.0"
}
```

The expected data format from an http service is json that matches the below example.

`tenantId` is the authoritative canonical id: a response's connections are grouped
under it directly (no per-connection lookup needed). The optional `appSettings` are
surfaced on `Tenant.AppSettings`. If a response omits `tenantId`, the id is resolved
via the unique-id lookup you supplied instead.

```json
[
    {
        "tenantId": "tenant1",
        "connections": [
            {
                "key": "app1",
                "value": "CONNECTIONSTRING PLACEHOLDER"
            },
            {
                "key": "app2",
                "value": "CONNECTIONSTRING PLACEHOLDER"
            }
        ],
        "appSettings": [
            {
                "key": "FeatureX",
                "value": "enabled"
            }
        ]
    },
    {
        "tenantId": "tenant2",
        "connections": [
            {
                "key": "app1",
                "value": "CONNECTIONSTRING PLACEHOLDER"
            },
            {
                "key": "app2",
                "value": "CONNECTIONSTRING PLACEHOLDER"
            }
        ],
        "appSettings": []
    }
]
```


### asp.net core example 

```cs
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using TownSuite.MultiTenant;

namespace ExampleApplication.Controllers;

[ApiController]
[Route("[controller]")]
public class ExampleController : ControllerBase
{
    private readonly TenantResolver _resolver;

    public ExampleController(TenantResolver resolver)
    {
        _resolver = resolver;
    }

    [HttpGet()]
    public async Task<IActionResult> Get(string tenantId)
    {
        var tenant = _resolver.Resolve(tenantId);
        if (tenant is null) return NotFound();

        await using var conn = new SqlConnection(tenant.GetConnectionString("app1"));
        await conn.OpenAsync();
        var data = await conn.QueryAsync("SELECT * FROM exampleTable2");

        return Ok(data);
    }
}
```



### Worker service connecting to all tenants


use an extension method to create connections


```cs
public static class TenantExtensions
{
    public static DbConnection CreateConnection(this Tenant tenant, string appName)
    {
        return new SqlConnection(tenant.GetConnectionString(appName));
    }
}
```


Worker background service looping through all tenants and reading data.

```cs
public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly TenantResolver _resolver;

    public Worker(ILogger<Worker> logger, TenantResolver resolver)
    {
        _logger = logger;
        _resolver= resolver;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        const int oneHour = 1000 * 60 * 60;
        
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Worker running at: {time}", DateTimeOffset.Now);

            await _resolver.ResolveAll();

            foreach (var tenant in _resolver.Tenants.Values)
            {
                // example: do stuff with tenants app1 databases
                await using var conn =  tenant.CreateConnection("app1");
                await conn.OpenAsync();
                var data = await conn.QueryAsync("SELECT * FROM exampleTable2");
            }

            await Task.Delay(oneHour, stoppingToken);
        }
    }
}
```

### Reloading only when the tenant data changed

`Refresh` reloads from the source every time it is called; it does not say
whether anything came back different. `IConfigReader.ContentFingerprint` does.
It is an opaque value covering every tenant id, connection name, connection
string and app setting currently loaded. The same data gives the same value
whatever order the source returned it in, and any difference gives a different
one.

A host that does expensive work per tenant (opening connections, building
per-tenant caches) should poll, compare, and only then rebuild:

```cs
string? lastSeen = null;

while (!stoppingToken.IsCancellationRequested)
{
    await _reader.Refresh(stoppingToken);

    if (_reader.ContentFingerprint != lastSeen)
    {
        lastSeen = _reader.ContentFingerprint;
        await RebuildTenants();   // tenants were added, removed or changed
    }

    await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
}
```

Do not compare `reader.ToString()` between polls. It is the type name, so it
never changes, and a host that relies on it loads its tenants once at start and
then ignores every change until it is restarted.

A `Refresh` that throws leaves both the data and the fingerprint as they were.

# Alternatives

A few alternatives
- https://github.com/Finbuckle/Finbuckle.MultiTenant
- https://github.com/saaskit/saaskit
- https://github.com/OrchardCMS/OrchardCore


