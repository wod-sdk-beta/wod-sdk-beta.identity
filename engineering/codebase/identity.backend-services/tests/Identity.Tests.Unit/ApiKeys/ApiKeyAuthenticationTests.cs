using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Identity.ApiKeys;

namespace WoD.Sdk.Beta.Be.Identity.Tests.ApiKeys;

/// <summary>Drives the API key scheme and gate over an in-memory host with a dictionary store.</summary>
public sealed class ApiKeyAuthenticationTests
{
    private const string Marker = "tf_";
    private const string RemoteHeader = "X-Test-Remote";

    [Fact]
    public void Create_ShouldMintAMarkedSecret_WhoseHashAndPrefixAreStored()
    {
        var factory = new ApiKeySecretFactory(Options.Create(new ApiKeyOptions { Marker = Marker }));

        var key = factory.Create();

        key.Secret.Should().StartWith(Marker).And.HaveLength(Marker.Length + 32 + ApiKeyOptions.ChecksumLength);
        key.Prefix.Should().Be(key.Secret[..11]);
        key.Hash.Should().MatchRegex("^[0-9a-f]{64}$").And.Be(ApiKeySecretFactory.ToHash(key.Secret));
        factory.IsSecretShaped(key.Secret).Should().BeTrue();
        factory.IsSecretShaped(Marker + "short").Should().BeFalse();
        factory.IsSecretShaped(Marker + new string('!', 32)).Should().BeFalse();
        factory.IsSecretShaped(Retyped(key.Secret, Marker.Length + 5)).Should().BeFalse("one changed character breaks the check characters");
        factory.IsSecretShaped(Retyped(key.Secret, key.Secret.Length - 1)).Should().BeFalse();
    }

    [Fact]
    public void IsSecretShaped_ShouldTakeAKeyMintedBeforeChecksums_UntilTurnedOff()
    {
        var before = Marker + new string('a', 32);
        var accepting = new ApiKeySecretFactory(Options.Create(new ApiKeyOptions { Marker = Marker }));
        var strict = new ApiKeySecretFactory(Options.Create(new ApiKeyOptions { Marker = Marker, AcceptsKeysWithoutChecksum = false }));

        accepting.IsSecretShaped(before).Should().BeTrue("keys minted before checksums still work by default");
        strict.IsSecretShaped(before).Should().BeFalse();
        strict.IsSecretShaped(strict.Create().Secret).Should().BeTrue();
    }

    [Fact]
    public async Task Key_WithBrokenCheckCharacters_ShouldAnswer401_WithNoLookup()
    {
        await using var host = await Host.StartAsync();
        var key = host.AddKey("Research notebook");

        using var response = await host.Client.SendAsync(Remote("/api/who", bearer: Retyped(key.Secret, key.Secret.Length - 1)));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        host.Store.Lookups.Should().Be(0, "the check characters refuse it before the store is asked");
    }

    [Fact]
    public async Task Key_MintedBeforeChecksums_ShouldStillAuthenticate()
    {
        await using var host = await Host.StartAsync();
        var before = Marker + new string('b', 32);
        host.Store.Keys[ApiKeySecretFactory.ToHash(before)] = new ApiKeyRecord { Id = "old-key", Name = "Old key" };

        using var response = await host.Client.SendAsync(Remote("/api/who", bearer: before));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("Old key");
    }

    [Fact]
    public async Task Key_ShouldNameTheConfiguredIssuer_AsIss_AndNoneByDefault()
    {
        await using var named = await Host.StartAsync(keys => keys.Issuer = "https://files.example.test/");
        await using var unnamed = await Host.StartAsync();
        var namedKey = named.AddKey("Tenant key");
        var unnamedKey = unnamed.AddKey("Tenant key");

        using var withIssuer = await named.Client.SendAsync(Remote("/api/claims", bearer: namedKey.Secret));
        using var withoutIssuer = await unnamed.Client.SendAsync(Remote("/api/claims", bearer: unnamedKey.Secret));

        (await withIssuer.Content.ReadAsStringAsync()).Split('\n').Should().Contain("iss=https://files.example.test/");
        (await withoutIssuer.Content.ReadAsStringAsync()).Split('\n').Should().NotContain(claim => claim.StartsWith("iss=", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Gate_ShouldRefuseThisMachine_ByDefault()
    {
        await using var host = await Host.StartAsync();

        using var response = await host.Client.SendAsync(Local("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a same-host reverse proxy makes every request loopback");
    }

    [Fact]
    public async Task Gate_ShouldLetThisMachineThrough_WhenNoKeyIsPresentedAndTheHostOptedIn()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.SendAsync(Local("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("anonymous");
    }

    [Fact]
    public async Task Gate_ShouldNotCountAnUnknownAddress_AsThisMachine()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.GetAsync(new Uri("/api/who", UriKind.Relative));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a Unix socket or a proxy that hides the address is not loopback");
    }

    [Theory]
    [InlineData("X-Forwarded-For", "198.51.100.7")]
    [InlineData("X-Original-For", "1")]
    [InlineData("Forwarded", "for=198.51.100.7")]
    [InlineData("X-Real-IP", "198.51.100.7")]
    [InlineData("X-Forwarded-Host", "app.example.test")]
    [InlineData("X-Forwarded-Proto", "https")]
    [InlineData("X-Forwarded-Port", "443")]
    [InlineData("x-forwarded-by", "10.0.0.5")]
    [InlineData("X-Client-IP", "198.51.100.7")]
    [InlineData("CF-Connecting-IP", "198.51.100.7")]
    [InlineData("True-Client-IP", "198.51.100.7")]
    [InlineData("Fastly-Client-IP", "198.51.100.7")]
    [InlineData("X-Cluster-Client-IP", "198.51.100.7")]
    public async Task Gate_ShouldNotCountALoopbackCaller_WhoCarriesAProxyHeader(string header, string value)
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);
        using var request = Local("/api/who");
        request.Headers.Add(header, value);

        using var response = await host.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "a client behind a same-host proxy can send any of these");
    }

    [Fact]
    public async Task Gate_ShouldRefuseTheSpoof_OfXOriginalForPlusTheProxysForwardedFor()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);
        using var request = Local("/api/who");
        request.Headers.Add("X-Original-For", "1");
        request.Headers.Add("X-Forwarded-For", "198.51.100.7");

        using var response = await host.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the old rule read X-Original-For as proof the forwarded-headers middleware ran");
    }

    [Fact]
    public async Task Gate_ShouldRefuseTheSpoof_AfterTheForwardedHeadersMiddlewareRan()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn, useForwardedHeaders: true);
        using var request = Local("/api/who");
        request.Headers.Add("X-Original-For", "1");
        request.Headers.Add("X-Forwarded-For", "198.51.100.7");
        using var headerFree = Local("/api/who");

        using var proxied = await host.Client.SendAsync(request);
        using var direct = await host.Client.SendAsync(headerFree);

        proxied.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the proxy's caller is not loopback once the middleware applied its header");
        direct.StatusCode.Should().Be(HttpStatusCode.OK, "a header-free loopback call is still this machine");
    }

    [Theory]
    [InlineData("::1")]
    [InlineData("::ffff:127.0.0.1")]
    [InlineData("127.0.0.2")]
    public async Task Gate_ShouldCountEveryLoopbackForm_AsThisMachine_WhenNoProxyHeaderComes(string address)
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.SendAsync(Local("/api/who", address));

        response.StatusCode.Should().Be(HttpStatusCode.OK, "the framework counts 127.0.0.0/8, ::1 and ::ffff:127.0.0.1 as loopback");
    }

    [Fact]
    public async Task Gate_ShouldFollowTheFramework_OnAnIPv4MappedAddressOtherThanLoopback()
    {
        IPAddress.IsLoopback(IPAddress.Parse("::ffff:127.0.0.2")).Should().BeFalse("the framework's own answer, which the gate follows");
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.SendAsync(Local("/api/who", "::ffff:127.0.0.2"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("::ffff:203.0.113.9")]
    [InlineData("2001:db8::1")]
    public async Task Gate_ShouldNotCountAnotherMachinesAddress_AsThisMachine_InAnyForm(string address)
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.SendAsync(Local("/api/who", address));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Gate_ShouldNotCountALoopbackCaller_WhoCarriesTheRenamedOriginalForHeader()
    {
        await using var host = await Host.StartAsync(
            configureGate: OptedIn,
            configureServices: services => services.Configure<ForwardedHeadersOptions>(options => options.OriginalForHeaderName = "X-Edge-Origin"));
        using var renamed = Local("/api/who");
        renamed.Headers.Add("X-Edge-Origin", "10.0.0.5");
        using var headerFree = Local("/api/who");

        using var refused = await host.Client.SendAsync(renamed);
        using var passed = await host.Client.SendAsync(headerFree);

        refused.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the forwarded-headers middleware leaves the replaced address under the configured name");
        passed.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Gate_ShouldRefuseALoopbackAddress_ThatATrustedProxyForwarded()
    {
        await using var host = await Host.StartAsync(
            configureGate: OptedIn,
            useForwardedHeaders: true,
            configureServices: services => services.Configure<ForwardedHeadersOptions>(options => options.KnownProxies.Add(IPAddress.Parse("10.0.0.5"))));
        using var spoofed = Remote("/api/who", address: "10.0.0.5");
        spoofed.Headers.Add("X-Forwarded-For", "127.0.0.1");
        using var seen = Remote("/addr", address: "10.0.0.5");
        seen.Headers.Add("X-Forwarded-For", "127.0.0.1");

        using var address = await host.Client.SendAsync(seen);
        using var response = await host.Client.SendAsync(spoofed);

        (await address.Content.ReadAsStringAsync()).Should().Be("127.0.0.1", "the real middleware took the proxy's word, so the request looks loopback");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized, "the header the middleware leaves behind still marks a proxied caller");
    }

    [Fact]
    public async Task Boot_ShouldRefuseTheLocalPass_OutsideALocalRun_WhenTheHostDeclaresNoReverseProxy()
    {
        var start = () => Host.StartAsync(configureGate: gate => gate.IsLocalAllowedWithoutKey = true);

        var failure = await start.Should().ThrowAsync<OptionsValidationException>();

        failure.Which.Message.Should().Contain("NoReverseProxy").And.Contain("must send a key");
    }

    [Fact]
    public async Task Boot_ShouldAcceptTheLocalPass_WhenTheHostSaysNoReverseProxyStandsInFront()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var response = await host.Client.SendAsync(Local("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("10.0.0.5", null)]
    [InlineData(null, "10.0.0.0/8")]
    public async Task Boot_ShouldRefuseTheLocalPass_WhenTheHostOnlyTrustsAProxyOrANetwork(string? proxy, string? network)
    {
        var start = () => Host.StartAsync(
            configureGate: gate => gate.IsLocalAllowedWithoutKey = true,
            configureServices: services => TrustProxy(services, proxy, network));

        var failure = await start.Should().ThrowAsync<OptionsValidationException>("a trusted proxy does not make loopback trustworthy");

        failure.Which.Message.Should().Contain("NoReverseProxy").And.Contain("must send a key");
    }

    [Fact]
    public async Task Boot_ShouldAcceptTheLocalPass_WhenNoReverseProxyIsDeclared_EvenWithATrustedProxy()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn, configureServices: services => TrustProxy(services, "10.0.0.5", null));

        using var response = await host.Client.SendAsync(Local("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Boot_ShouldRefuseTheLocalPass_InDevelopmentOnADeployedHost()
    {
        var start = () => Host.StartAsync(configureGate: gate => gate.IsLocalAllowedWithoutKey = true, environment: "Development", deployEnvironment: "dev");

        await start.Should().ThrowAsync<OptionsValidationException>("DEPLOY_ENVIRONMENT makes it a deployed host, not a local run");
    }

    [Fact]
    public async Task Boot_ShouldAcceptTheLocalPass_InDevelopment_WithNoDeclaration()
    {
        await using var host = await Host.StartAsync(configureGate: gate => gate.IsLocalAllowedWithoutKey = true, environment: "Development");

        using var response = await host.Client.SendAsync(Local("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Gate_ShouldAnswer401_WhenARemoteCallerPresentsNoKey()
    {
        await using var host = await Host.StartAsync();

        using var response = await host.Client.SendAsync(Remote("/api/who"));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        response.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Gate_ShouldAuthenticateARemoteCaller_WhenALiveKeyIsPresentedEitherWay()
    {
        await using var host = await Host.StartAsync();
        var key = host.AddKey("Research notebook");

        using var bearer = await host.Client.SendAsync(Remote("/api/who", bearer: key.Secret));
        using var header = await host.Client.SendAsync(Remote("/api/who", header: key.Secret));

        bearer.StatusCode.Should().Be(HttpStatusCode.OK);
        (await bearer.Content.ReadAsStringAsync()).Should().Be("Research notebook");
        header.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Store.Touches.Should().ContainSingle("the second use falls inside the touch interval");
    }

    [Fact]
    public async Task Key_ShouldCarryItsAppOrganizationAndPartition_UnderTheSharedClaimNames()
    {
        await using var host = await Host.StartAsync();
        var secrets = host.AddKey("Tenant key");
        var id = host.Store.Keys[secrets.Hash].Id;
        host.Store.Keys[secrets.Hash] = host.Store.Keys[secrets.Hash] with { ClientId = "desk", OrganizationId = "org-1", Partition = "tenant-a" };

        using var response = await host.Client.SendAsync(Remote("/api/claims", bearer: secrets.Secret));

        var claims = await response.Content.ReadAsStringAsync();
        claims.Split('\n').Should().Contain([$"sub={id}", "client_id=desk", "org_id=org-1", "partition=tenant-a"]);
    }

    [Fact]
    public async Task Key_ShouldStopWorking_OnceItExpired()
    {
        await using var host = await Host.StartAsync();
        var key = host.AddKey("Short lived");
        host.Store.Keys[key.Hash] = host.Store.Keys[key.Hash] with { ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) };

        using var response = await host.Client.SendAsync(Remote("/api/who", bearer: key.Secret));

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Gate_ShouldAnswer401_WhenAnUnknownKeyIsPresentedEvenLocally()
    {
        await using var host = await Host.StartAsync();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/who");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Marker + new string('a', 32));
        using var response = await host.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Gate_ShouldAnswer403_WhenAKeyReachesALocalOnlyPath()
    {
        await using var host = await Host.StartAsync();
        var key = host.AddKey("Script");

        using var response = await host.Client.SendAsync(Remote("/api/keys", bearer: key.Secret));

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Gate_ShouldLeaveOpenAndUnguardedPathsAlone_WhenARemoteCallerPresentsNoKey()
    {
        await using var host = await Host.StartAsync();

        using var open = await host.Client.SendAsync(Remote("/api/status"));
        using var unguarded = await host.Client.SendAsync(Remote("/page"));

        open.StatusCode.Should().Be(HttpStatusCode.OK);
        unguarded.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Scheme_ShouldIgnoreABearerWithoutTheMarker_SoOtherSchemesCanReadIt()
    {
        await using var host = await Host.StartAsync(configureGate: OptedIn);

        using var local = Local("/api/who");
        local.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "eyJhbGciOiJIUzI1NiJ9.e30.sig");
        using var localResponse = await host.Client.SendAsync(local);
        using var remoteResponse = await host.Client.SendAsync(Remote("/api/who", bearer: "eyJhbGciOiJIUzI1NiJ9.e30.sig"));

        localResponse.StatusCode.Should().Be(HttpStatusCode.OK);
        remoteResponse.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        host.Store.Lookups.Should().Be(0);
    }

    [Fact]
    public async Task Scheme_ShouldCarryEachScopeTheKeyGrants_AsScopeClaims()
    {
        await using var host = await Host.StartAsync();
        var key = host.AddKey("Catalog reader", "catalog:read", "catalog:read", "logs:read");

        using var response = await host.Client.SendAsync(Remote("/api/scopes", bearer: key.Secret));

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await response.Content.ReadAsStringAsync()).Should().Be("catalog:read logs:read");
    }

    [Fact]
    public async Task RequireApiKeyScope_ShouldAdmitAKeyWithTheScope_AndForbidOneWithout()
    {
        await using var host = await Host.StartAsync();
        var reader = host.AddKey("Catalog reader", "catalog:read");
        var other = host.AddKey("Log reader", "logs:read");

        using var admitted = await host.Client.SendAsync(Remote("/api/catalog", bearer: reader.Secret));
        using var forbidden = await host.Client.SendAsync(Remote("/api/catalog", bearer: other.Secret));

        admitted.StatusCode.Should().Be(HttpStatusCode.OK);
        forbidden.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public void HasApiKeyScope_ShouldIgnoreAScopeClaim_WhenAnotherSchemeIssuedIt()
    {
        var cookie = new ClaimsIdentity([new Claim(ApiKeyAuthenticationDefaults.ScopeClaim, "catalog:read")], "Cookies");
        var key = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "Script"), new Claim(ApiKeyAuthenticationDefaults.ScopeClaim, "logs:read")],
            ApiKeyAuthenticationDefaults.Scheme);
        var principal = new ClaimsPrincipal([cookie, key]);

        principal.HasApiKeyScope("catalog:read").Should().BeFalse();
        principal.HasApiKeyScope("logs:read").Should().BeTrue();
        principal.GetApiKeyName().Should().Be("Script");
    }

    /// <summary>Changes one character of a secret to another of the alphabet.</summary>
    private static string Retyped(string secret, int index)
        => string.Concat(secret.AsSpan(0, index), secret[index] == 'A' ? "B" : "A", secret.AsSpan(index + 1));

    /// <summary>Opts the gate into the local pass on a host that declares no reverse proxy stands in front of it.</summary>
    private static void OptedIn(ApiKeyAccessGateOptions gate)
    {
        gate.IsLocalAllowedWithoutKey = true;
        gate.NoReverseProxy = true;
    }

    /// <summary>Trusts a proxy address or a network in the forwarded-headers setup.</summary>
    private static void TrustProxy(IServiceCollection services, string? proxy, string? network)
        => services.Configure<ForwardedHeadersOptions>(options =>
        {
            if (proxy is not null)
                options.KnownProxies.Add(IPAddress.Parse(proxy));
            if (network is not null)
                options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        });

    /// <summary>Builds a request the host sees as coming from its own loopback address, or another form of it.</summary>
    private static HttpRequestMessage Local(string path, string address = "127.0.0.1")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(RemoteHeader, address);
        return request;
    }

    /// <summary>Builds a request the host sees as coming from another machine.</summary>
    private static HttpRequestMessage Remote(string path, string? bearer = null, string? header = null, string address = "203.0.113.9")
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add(RemoteHeader, address);
        if (bearer is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        if (header is not null)
            request.Headers.Add(ApiKeyAuthenticationDefaults.HeaderName, header);
        return request;
    }

    /// <summary>Holds an in-memory host with the scheme, the gate and a dictionary store.</summary>
    private sealed class Host(WebApplication app, DictionaryApiKeyRepository store, ApiKeySecretFactory secrets) : IAsyncDisposable
    {
        public HttpClient Client { get; } = app.GetTestClient();

        public DictionaryApiKeyRepository Store => store;

        public static async Task<Host> StartAsync(
            Action<ApiKeyOptions>? configureKeys = null,
            Action<ApiKeyAccessGateOptions>? configureGate = null,
            Action<IServiceCollection>? configureServices = null,
            string environment = "Production",
            bool useForwardedHeaders = false,
            string? deployEnvironment = null)
        {
            var store = new DictionaryApiKeyRepository();
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.WebHost.UseTestServer();
            if (deployEnvironment is not null)
                builder.Configuration["DEPLOY_ENVIRONMENT"] = deployEnvironment;
            builder.Logging.ClearProviders();
            builder.Services.AddSingleton<IApiKeyRepository>(store);
            builder.Services.AddAuthorization(options =>
                options.AddPolicy("catalog", policy => policy.RequireApiKeyScope("catalog:read")));
            builder.Services.AddApiKeyAuthentication(
                keys =>
                {
                    keys.Marker = Marker;
                    configureKeys?.Invoke(keys);
                },
                gate =>
                {
                    gate.OpenPaths.Add("/api/status");
                    gate.LocalOnlyPaths.Add("/api/keys");
                    configureGate?.Invoke(gate);
                });

            if (useForwardedHeaders)
                builder.Services.Configure<ForwardedHeadersOptions>(options => options.ForwardedHeaders = ForwardedHeaders.XForwardedFor);
            configureServices?.Invoke(builder.Services);

            var app = builder.Build();
            app.Use((context, next) =>
            {
                if (context.Request.Headers.TryGetValue(RemoteHeader, out var address))
                    context.Connection.RemoteIpAddress = IPAddress.Parse(address.ToString());
                return next(context);
            });
            if (useForwardedHeaders)
                app.UseForwardedHeaders();
            app.UseAuthentication();
            app.UseApiKeyAccessGate();
            app.UseAuthorization();
            app.MapGet("/api/who", (ClaimsPrincipal user) => user.Identity?.Name ?? "anonymous");
            app.MapGet("/api/scopes", (ClaimsPrincipal user) =>
                string.Join(' ', user.FindAll(ApiKeyAuthenticationDefaults.ScopeClaim).Select(claim => claim.Value)));
            app.MapGet("/api/claims", (ClaimsPrincipal user) => string.Join('\n', user.Claims.Select(claim => $"{claim.Type}={claim.Value}")));
            app.MapGet("/api/catalog", () => "catalog").RequireAuthorization("catalog");
            app.MapGet("/api/keys", () => "keys");
            app.MapGet("/api/status", () => "ok");
            app.MapGet("/page", () => "page");
            app.MapGet("/addr", (HttpContext context) => context.Connection.RemoteIpAddress?.ToString());
            try
            {
                await app.StartAsync();
            }
            catch
            {
                await app.DisposeAsync();
                throw;
            }

            return new Host(app, store, app.Services.GetRequiredService<ApiKeySecretFactory>());
        }

        public ApiKeySecret AddKey(string name, params string[] scopes)
        {
            var key = secrets.Create();
            store.Keys[key.Hash] = new ApiKeyRecord { Id = Guid.NewGuid().ToString(), Name = name, Scopes = scopes };
            return key;
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await app.DisposeAsync();
        }
    }

    /// <summary>Stands in for a product's key table.</summary>
    private sealed class DictionaryApiKeyRepository : IApiKeyRepository
    {
        public Dictionary<string, ApiKeyRecord> Keys { get; } = [];

        public List<string> Touches { get; } = [];

        public int Lookups { get; private set; }

        public Task<ApiKeyRecord?> FindLiveByHashAsync(string hash, CancellationToken cancellationToken)
        {
            Lookups++;
            return Task.FromResult(Keys.GetValueOrDefault(hash));
        }

        public Task TouchAsync(string id, DateTimeOffset usedAt, CancellationToken cancellationToken)
        {
            Touches.Add(id);
            foreach (var (hash, record) in Keys.Where(pair => pair.Value.Id == id).ToList())
                Keys[hash] = record with { LastUsedAt = usedAt };
            return Task.CompletedTask;
        }
    }
}
