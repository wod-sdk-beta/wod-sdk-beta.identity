using System.Net;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace Identity.Tests.E2E.Oidc;

/// <summary>The periodic prune of OpenIddict's store, on a real host: an ended session's grants stay a while, then the job removes them.</summary>
public sealed class OidcStorePruneTests : IAsyncLifetime
{
    private const string Password = "e2e-correct-horse-battery";
    private readonly OidcHost _server = new();

    /// <inheritdoc />
    public Task InitializeAsync()
    {
        // Building a client starts the host: migrations, the client seeding and the jobs.
        using var client = _server.Host.CreateClient();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public async Task DisposeAsync() => await _server.DisposeAsync();

    [Fact]
    public async Task EndedGrants_ShouldStayWithinTheRetention_AndGoOncePastIt()
    {
        using var client = _server.CreateClient();
        var userId = await client.SignUpAndSignInAsync($"prune-{Guid.NewGuid():N}@example.test", Password);
        var tokens = await client.SignInToAppAsync();
        var sid = (await client.ValidateAsync(tokens.AccessToken, OidcHost.Audience)).GetClaim("sid").Value;
        (await client.Http.DeleteAsync($"/api/account/manage/sessions/{sid}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await RowsAsync(userId)).Should().BePositive("the ended session's authorization and tokens are kept at first");

        // Inside the retention (14 days) a pass removes nothing.
        _server.Host.Clock.Advance(TimeSpan.FromDays(2));
        await Task.Delay(500);
        (await RowsAsync(userId)).Should().BePositive();

        // Past it, the job's next pass removes them; the clock runs in steps so a job that was still waiting for its first tick gets one.
        _server.Host.Clock.Advance(TimeSpan.FromDays(13));
        for (var step = 0; step < 100 && await RowsAsync(userId) > 0; step++)
        {
            _server.Host.Clock.Advance(TimeSpan.FromHours(2));
            await Task.Delay(100);
        }

        (await RowsAsync(userId)).Should().Be(0, "the periodic prune removed the revoked grants");
    }

    private async Task<int> RowsAsync(Guid userId)
    {
        await using var scope = _server.Host.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<IdentityDbContext>();
        var subject = userId.ToString();
        return await context.OidcAuthorizations.CountAsync(a => a.Subject == subject) + await context.OidcTokens.CountAsync(t => t.Subject == subject);
    }
}
