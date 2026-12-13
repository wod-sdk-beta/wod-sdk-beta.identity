using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Organizations;
using WoD.Sdk.Beta.Be.Identity.Otp;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>
/// The two multi-statement writes that run as library data units (ID1-12) stay atomic: a code replaces the pending one under the
/// subject's lock and only whole, and an organization goes with its memberships or not at all.
/// </summary>
public sealed class DataUnitAtomicityTests
{
    private const string Subject = "subject-hash";
    private const string CodeScope = "unit-test";

    [Fact]
    public async Task SaveReplacingPendingAsync_ShouldLeaveOneLiveCode_WhenTwoSendsRace()
    {
        await using var host = AccountsHost.Create(_ => { });
        var start = host.Time.GetUtcNow();
        await SaveAsync(host, CodeOf(start));

        // Every insert of a code takes 1.5 s, so the second send arrives while the first is between its lock and its commit.
        await using (var connection = new NpgsqlConnection(host.ConnectionString))
        {
            await connection.OpenAsync();
            await using var trigger = new NpgsqlCommand(
                """
                CREATE FUNCTION identity.slow_otp_insert() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN PERFORM pg_sleep(1.5); RETURN NEW; END $$;
                CREATE TRIGGER slow_otp_insert BEFORE INSERT ON identity.identity_otp_codes
                    FOR EACH ROW EXECUTE FUNCTION identity.slow_otp_insert();
                """,
                connection);
            await trigger.ExecuteNonQueryAsync();
        }

        var first = CodeOf(start.AddSeconds(1));
        var second = CodeOf(start.AddSeconds(2));
        var firstSend = SaveAsync(host, first);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        var secondSend = SaveAsync(host, second);
        await Task.WhenAll(firstSend, secondSend).WaitAsync(TimeSpan.FromSeconds(30));

        // Serialised under the subject's lock, the second send retires what the first one saved.
        var live = await LiveCodesAsync(host, second.CreatedAt);
        live.Should().ContainSingle().Which.Id.Should().Be(second.Id, "the later send retired the earlier code and holds the only live one");
    }

    [Fact]
    public async Task SaveReplacingPendingAsync_ShouldKeepTheOldCode_WhenTheSaveFails()
    {
        await using var host = AccountsHost.Create(_ => { });
        var start = host.Time.GetUtcNow();
        var old = CodeOf(start);
        await SaveAsync(host, old);

        // The new code reuses the old one's key, so its insert is refused after the old code was retired.
        var refused = CodeOf(start.AddSeconds(1), old.Id);
        var failing = () => SaveAsync(host, refused);

        await failing.Should().ThrowAsync<Exception>();
        var live = await LiveCodesAsync(host, refused.CreatedAt);
        live.Should().ContainSingle().Which.Id.Should().Be(old.Id, "the retirement is undone with the failed save: the person keeps the code they were sent");
    }

    [Fact]
    public async Task DeleteAsync_ShouldKeepMembershipsAndOrganization_WhenTheOrganizationDeleteFails()
    {
        await using var host = AccountsHost.Create(identity => identity.AddOrganizations(o => o.Roles["editor"] = ["content:edit"]));
        var owner = await host.CreateUserAsync("owner");
        var organization = new IdentityOrganizationEntity { Name = "Ocharo", Slug = "ocharo" };
        await using (var scope = host.Scope())
            (await scope.ServiceProvider.GetRequiredService<OrganizationService>().CreateAsync(organization, owner)).IsSuccess.Should().BeTrue();

        // The database refuses the organization's own delete, which runs after its memberships' delete.
        await using (var connection = new NpgsqlConnection(host.ConnectionString))
        {
            await connection.OpenAsync();
            await using var trigger = new NpgsqlCommand(
                """
                CREATE FUNCTION identity.refuse_organization_delete() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN RAISE EXCEPTION 'organization delete refused'; END $$;
                CREATE TRIGGER refuse_organization_delete BEFORE DELETE ON identity.identity_organizations
                    FOR EACH ROW EXECUTE FUNCTION identity.refuse_organization_delete();
                """,
                connection);
            await trigger.ExecuteNonQueryAsync();
        }

        var failing = async () =>
        {
            await using var scope = host.Scope();
            await scope.ServiceProvider.GetRequiredService<IOrganizationRepository>().DeleteAsync(organization.Id);
        };

        await failing.Should().ThrowAsync<Exception>();
        await using var check = host.Scope();
        var db = check.ServiceProvider.GetRequiredService<IdentityDbContext>();
        (await db.Set<IdentityMembershipEntity>().CountAsync(row => row.OrganizationId == organization.Id)).Should().Be(1, "the memberships' delete is undone with the failed one");
        (await db.Set<IdentityOrganizationEntity>().AnyAsync(row => row.Id == organization.Id)).Should().BeTrue();
    }

    private static OtpRecord CodeOf(DateTimeOffset at, Guid? id = null) => new()
    {
        Id = id ?? Guid.CreateVersion7(),
        SubjectHash = Subject,
        CodeHash = "code-hash-" + Guid.NewGuid().ToString("N"),
        Scope = CodeScope,
        CreatedAt = at,
        ExpiresAt = at.AddMinutes(5),
        Attempts = 0,
        IsConsumed = false,
    };

    private static async Task SaveAsync(AccountsHost host, OtpRecord record)
    {
        await using var scope = host.Scope();
        await scope.ServiceProvider.GetRequiredService<IOtpRepository>().SaveReplacingPendingAsync(record);
    }

    private static async Task<List<IdentityOtpCodeEntity>> LiveCodesAsync(AccountsHost host, DateTimeOffset at)
    {
        await using var scope = host.Scope();
        return await scope.ServiceProvider.GetRequiredService<IdentityDbContext>().Set<IdentityOtpCodeEntity>().AsNoTracking()
            .Where(code => code.SubjectHash == Subject && code.Scope == CodeScope && code.ConsumedAt == null && code.ExpiresAt > at)
            .ToListAsync();
    }
}
