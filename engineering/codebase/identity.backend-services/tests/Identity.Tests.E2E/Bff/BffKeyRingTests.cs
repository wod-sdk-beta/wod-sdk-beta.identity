using System.Net;
using AwesomeAssertions;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WoD.Sdk.Beta.Be.Data.Migrations.Bespoke;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Bff;

namespace Identity.Tests.E2E.Bff;

/// <summary>
/// Two BFF hosts on <c>AddIdentityBffStore</c> over one PostgreSQL database: the sessions and the Data Protection key ring
/// that encrypts the cookie are shared, so a person's cookie works on either replica and no volume holds a key.
/// </summary>
[Collection(BffIdentityCollection.Name)]
public sealed class BffKeyRingTests(BffIdentityFixture fixture)
{
    private const string Password = "e2e-correct-horse-battery";
    private const string ApplicationName = "e2e-bff";

    [Fact]
    public async Task TwoBffHosts_ShouldReadEachOthersSessionCookie()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            // The second replica starts after the first, which has created the ring: the table is its only source of keys.
            await using var first = await StartAsync(connectionString);
            await using var second = await StartAsync(connectionString);
            using var browser = new BffBrowser(fixture.Identity, first);
            var userId = await browser.SignUpAtTheInstanceAsync($"ring-{Guid.NewGuid():N}@example.test", Password);
            (await browser.SignInToTheAppAsync("/desk")).Should().Be("/desk");
            var cookie = browser.Cookies.GetCookies(new Uri(BffHost.Origin))[".app.session"]!;

            // A default key ring in a directory of this machine would let both hosts agree too, so the ring itself is pinned:
            // the key that encrypted the cookie is a row of the table the key store owns.
            var keyId = KeyIdOf(cookie.Value);
            (await KeysAsync(connectionString)).Should().ContainSingle().Which.Should().Contain($"id=\"{keyId}\"", "the cookie's key sits in the PostgreSQL table, not in a directory");

            // The same cookie, presented to the other replica by a browser that never signed in there.
            using var other = new BffBrowser(fixture.Identity, second);
            other.Cookies.Add(new Cookie(cookie.Name, cookie.Value, "/", BffHost.HostName));
            var session = await other.SessionAsync();

            session.GetProperty("isAuthenticated").GetBoolean().Should().BeTrue("the second replica decrypts the cookie with the key it read from the table and finds the session in the shared cache");
            session.GetProperty("person").GetProperty("sub").GetString().Should().Be(userId.ToString());
            (await KeysAsync(connectionString)).Should().ContainSingle("both replicas read one ring from the database, and the second made no key of its own");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    [Fact]
    public async Task TwoBffHosts_ShouldNotReadEachOthersSessionCookie_WhenTheApplicationNamesDiffer()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            // Two products on one database: they share the key table and the cache table; only the application name separates them.
            await using var first = await StartAsync(connectionString, "e2e-bff-first");
            await using var second = await StartAsync(connectionString, "e2e-bff-second");
            using var browser = new BffBrowser(fixture.Identity, first);
            await browser.SignUpAtTheInstanceAsync($"ring-{Guid.NewGuid():N}@example.test", Password);
            (await browser.SignInToTheAppAsync("/desk")).Should().Be("/desk");
            var cookie = browser.Cookies.GetCookies(new Uri(BffHost.Origin))[".app.session"]!;

            using var other = new BffBrowser(fixture.Identity, second);
            other.Cookies.Add(new Cookie(cookie.Name, cookie.Value, "/", BffHost.HostName));
            var session = await other.SessionAsync();

            // SessionAsync throws on a 500: the other product answers "signed out", it does not fail.
            session.GetProperty("isAuthenticated").GetBoolean().Should().BeFalse("the second host's application name differs, so it cannot decrypt the first host's cookie");
            using var api = await other.GetAsync("/api/me");
            api.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            (await KeysAsync(connectionString)).Should().ContainSingle("the ring is shared, so only the application name keeps the cookie unreadable");

            // The first host still reads its own cookie: the cookie is intact.
            (await browser.SessionAsync()).GetProperty("isAuthenticated").GetBoolean().Should().BeTrue();
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }

    private Task<BffHost> StartAsync(string connectionString, string applicationName = ApplicationName)
        => BffHost.StartAsync(
            fixture.Identity,
            store: services => services.AddIdentityBffStore(connectionString, applicationName),
            prepare: async services => (await services.ApplyMigrationSetsAsync("test")).ValueOrThrow());

    /// <summary>The id of the key that protected a Data Protection payload: its 4-byte magic header, then the key's GUID.</summary>
    /// <param name="protectedCookie">The cookie's value, the payload in base64url.</param>
    private static Guid KeyIdOf(string protectedCookie)
    {
        var payload = WebEncoders.Base64UrlDecode(protectedCookie);
        return new Guid(payload.AsSpan(4, 16));
    }

    /// <summary>The XML of every key the ring table holds.</summary>
    private static async Task<List<string>> KeysAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("SELECT xml FROM data_protection.data_protection_keys ORDER BY id", connection);
        await using var reader = await command.ExecuteReaderAsync();
        var keys = new List<string>();
        while (await reader.ReadAsync())
            keys.Add(reader.GetString(0));
        return keys;
    }
}
