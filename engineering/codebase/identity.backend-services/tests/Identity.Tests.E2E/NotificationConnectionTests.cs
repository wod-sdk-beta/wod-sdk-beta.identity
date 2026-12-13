using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using WoD.Sdk.Beta.Be.Data.Notifications;
using WoD.Sdk.Beta.Be.Testing;

namespace Identity.Tests.E2E;

/// <summary>The notification connection is the identity database as the module resolves it, including a name under <c>ConnectionStrings</c>.</summary>
public sealed class NotificationConnectionTests
{
    [Fact]
    public async Task NotificationConnection_ShouldFollowTheNamedIdentityConnectionString()
    {
        var connectionString = await PostgresTestServer.CreateDatabaseAsync();
        try
        {
            await using var host = new WebApiTestHost<Program>
            {
                ConfigureConfigurationHook = configuration => configuration.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Identity:Database:ConnectionStringName"] = "identity-db",
                    ["ConnectionStrings:identity-db"] = connectionString,
                    ["AllowedHosts"] = IdentityApiFixture.PublicHost + ";localhost",
                    ["Logging:LogLevel:Default"] = "Warning",
                }),
            };
            using var client = host.CreateClient();

            host.Services.GetRequiredService<IOptions<PostgresNotificationOptions>>().Value.ConnectionString
                .Should().Be(connectionString, "the listener rides the database the module is on, not an empty or another one");
        }
        finally
        {
            await PostgresTestServer.DropDatabaseAsync(connectionString);
        }
    }
}
