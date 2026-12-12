using System.Net;
using System.Net.Http.Json;
using AwesomeAssertions;

namespace Identity.Tests.E2E.Accounts;

public sealed partial class PasswordChangeTests
{
    [Fact]
    public async Task WrongCurrentPasswords_ShouldCountTowardTheLockout_AndALockedAccountChangesNothing()
    {
        await using var host = new AccountHost();
        await host.CreateUserAsync(Email);
        using var client = host.CreateClient();
        await AccountHost.SignInAsync(client, Email, AccountHost.StrongPassword);

        var bodies = new List<string>();
        for (var attempt = 0; attempt < 8; attempt++)
        {
            using var wrong = await client.PostAsJsonAsync("/api/account/manage/password", new { currentPassword = "not the password", newPassword = Replacement });
            bodies.Add(await wrong.Content.ReadAsStringAsync());
        }

        bodies.Should().Contain(body => body.Contains("LockedOut"), "the wrong proofs reached the lockout's maximum");
        using var right = await client.PostAsJsonAsync("/api/account/manage/password", new { currentPassword = AccountHost.StrongPassword, newPassword = Replacement });
        right.StatusCode.Should().NotBe(HttpStatusCode.NoContent, "a locked account changes nothing, even with the right password");
        (await right.Content.ReadAsStringAsync()).Should().Contain("LockedOut");
    }
}
