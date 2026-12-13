using AwesomeAssertions;
using Dapper;
using Npgsql;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Testing.Data.Migrations;

namespace Identity.Tests.Migrations;

/// <summary>
/// <c>014-confirmed-phone-unique</c> on its own: the data step that unconfirms the newer holders of a number, and the
/// recovery of an index build that an interrupted run left invalid.
/// </summary>
/// <param name="fixture">The shared container.</param>
[Collection(PostgresMigratorCollection.Name)]
public sealed class ConfirmedPhoneUniqueSchemaTests(MigratorPostgresFixture fixture) : IAsyncLifetime
{
    private const string IndexName = "ux_identity_users_confirmed_phone_number";
    private const string Number = "+998901234567";
    private static readonly DateTimeOffset At = new(2026, 11, 1, 9, 0, 0, TimeSpan.Zero);

    /// <inheritdoc />
    public async Task InitializeAsync() => await fixture.ResetAsync();

    /// <inheritdoc />
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Apply_ShouldUnconfirmTheNewerHolders_AndKeepTheOldestLiveHolder()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        await ApplyUpToTheMigrationBeforeAsync(migrator);

        // The deleted and the unconfirmed row are older than every live holder and must change nothing.
        var deleted = await InsertUserAsync(migrator, 0, Number, confirmed: true, deleted: true);
        var unconfirmed = await InsertUserAsync(migrator, 1, Number, confirmed: false);
        var oldest = await InsertUserAsync(migrator, 2, Number, confirmed: true);
        var second = await InsertUserAsync(migrator, 3, Number, confirmed: true);
        var third = await InsertUserAsync(migrator, 4, Number, confirmed: true);
        var other = await InsertUserAsync(migrator, 5, "+998907654321", confirmed: true);
        var noNumber = await InsertUserAsync(migrator, 6, null, confirmed: false);

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("014-confirmed-phone-unique", "015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");

        var confirmed = await ReadConfirmedAsync(migrator);
        confirmed[oldest].Should().BeTrue("the oldest live holder stays confirmed");
        confirmed[second].Should().BeFalse("a newer holder of the same number is unconfirmed");
        confirmed[third].Should().BeFalse("a newer holder of the same number is unconfirmed");
        confirmed[deleted].Should().BeTrue("a deleted account holds nothing and is left as it was");
        confirmed[unconfirmed].Should().BeFalse("an unconfirmed row stays as it was");
        confirmed[other].Should().BeTrue("a number with one holder is not touched");
        confirmed[noNumber].Should().BeFalse();
        (await IndexIsValidAsync(migrator)).Should().BeTrue("the index is built once the duplicates are gone");
    }

    [Fact]
    public async Task Apply_ShouldDropAnInvalidSameNameIndex_AndBuildItAgain()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        await ApplyUpToTheMigrationBeforeAsync(migrator);
        var oldest = await InsertUserAsync(migrator, 0, Number, confirmed: true);
        var newer = await InsertUserAsync(migrator, 1, Number, confirmed: true);
        await LeaveAnInvalidIndexAsync(migrator);
        (await IndexIsValidAsync(migrator)).Should().BeFalse("an interrupted build leaves the index invalid");

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("014-confirmed-phone-unique", "015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");

        (await IndexIsValidAsync(migrator)).Should().BeTrue("a rerun builds the index again instead of keeping the invalid one");
        var confirmed = await ReadConfirmedAsync(migrator);
        confirmed[oldest].Should().BeTrue();
        confirmed[newer].Should().BeFalse();
        var second = () => InsertUserAsync(migrator, 2, Number, confirmed: true);
        (await second.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation, "the rebuilt index refuses a second confirmed holder");
    }

    [Fact]
    public async Task Apply_ShouldKeepAValidSameNameIndex()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        await ApplyUpToTheMigrationBeforeAsync(migrator);
        await InsertUserAsync(migrator, 0, Number, confirmed: true);
        await using (var connection = await migrator.OpenConnectionAsync())
        {
            await connection.ExecuteAsync($"create unique index concurrently {IndexName} on {IdentitySchemaTests.Schema}.identity_users (phone_number) where is_phone_number_confirmed and (deleted_at is null)");
        }

        var before = await IndexOidAsync(migrator);

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("014-confirmed-phone-unique", "015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");

        (await IndexOidAsync(migrator)).Should().Be(before, "a finished index is not rebuilt");
        (await IndexIsValidAsync(migrator)).Should().BeTrue();
    }

    /// <summary>Applies the set, then rolls <c>014</c> back, so the data goes in under the schema that allows duplicates.</summary>
    private static async Task ApplyUpToTheMigrationBeforeAsync(MigratorHarness migrator)
    {
        (await migrator.ApplyAllAsync()).ValueOrThrow();
        var runner = migrator.RunnerFor(IdentityDatabaseOptions.MigrationSetName);
        (await runner.RollbackAsync(targetOrdinal: 13)).ValueOrThrow().Should().Equal("017-telegram-updates", "016-retention-indexes", "015-oidc-authorization-session", "014-confirmed-phone-unique");
        (await IndexExistsAsync(migrator)).Should().BeFalse("the rollback drops the index");
    }

    /// <summary>Builds the index while two live accounts hold one confirmed number: the build fails and leaves an invalid index, as an interrupted build does.</summary>
    private static async Task LeaveAnInvalidIndexAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        var build = () => connection.ExecuteAsync($"create unique index concurrently {IndexName} on {IdentitySchemaTests.Schema}.identity_users (phone_number) where is_phone_number_confirmed and (deleted_at is null)");
        (await build.Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be(PostgresErrorCodes.UniqueViolation);
    }

    private static async Task<Guid> InsertUserAsync(MigratorHarness migrator, int minute, string? number, bool confirmed, bool deleted = false)
    {
        var id = Guid.CreateVersion7(At.AddMinutes(minute));
        await using var connection = await migrator.OpenConnectionAsync();
        await connection.ExecuteAsync(
            $"""
            insert into {IdentitySchemaTests.Schema}.identity_users
                (id, user_name, normalized_user_name, is_email_confirmed, phone_number, is_phone_number_confirmed, is_two_factor_enabled, is_lockout_enabled, access_failed_count, created_at, updated_at, deleted_at)
            values (@id, @name, @name, false, @number, @confirmed, false, true, 0, @at, @at, @deletedAt)
            """,
            new { id, name = $"user-{minute}", number, confirmed, at = At, deletedAt = deleted ? At : (DateTimeOffset?)null });
        return id;
    }

    private static async Task<Dictionary<Guid, bool>> ReadConfirmedAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        var rows = await connection.QueryAsync<(Guid Id, bool Confirmed)>($"select id as Id, is_phone_number_confirmed as Confirmed from {IdentitySchemaTests.Schema}.identity_users");
        return rows.ToDictionary(row => row.Id, row => row.Confirmed);
    }

    private static async Task<bool> IndexExistsAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<bool>("select exists (select 1 from pg_indexes where schemaname = @schema and indexname = @name)", new { schema = IdentitySchemaTests.Schema, name = IndexName });
    }

    private static async Task<bool> IndexIsValidAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<bool>("select coalesce(bool_and(i.indisvalid), false) from pg_index i where i.indexrelid = to_regclass(@qualified)", new { qualified = $"{IdentitySchemaTests.Schema}.{IndexName}" });
    }

    private static async Task<long> IndexOidAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<long>("select c.oid::bigint from pg_class c where c.oid = to_regclass(@qualified)", new { qualified = $"{IdentitySchemaTests.Schema}.{IndexName}" });
    }
}
