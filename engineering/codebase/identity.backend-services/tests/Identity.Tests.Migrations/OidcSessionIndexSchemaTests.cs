using AwesomeAssertions;
using Dapper;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Testing.Data.Migrations;

namespace Identity.Tests.Migrations;

/// <summary>
/// <c>015-oidc-authorization-session</c> on its own: the expression index the session lookup of
/// <c>OidcSessionRevocationHandler</c> reads, which the EF model does not map, so <c>SchemaShape</c> leaves it out.
/// </summary>
/// <param name="fixture">The shared container.</param>
[Collection(PostgresMigratorCollection.Name)]
public sealed class OidcSessionIndexSchemaTests(MigratorPostgresFixture fixture) : IAsyncLifetime
{
    private const string IndexName = "ix_identity_oidc_authorizations_session";

    /// <inheritdoc />
    public async Task InitializeAsync() => await fixture.ResetAsync();

    /// <inheritdoc />
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Apply_ShouldIndexTheSessionIdOfTheAuthorizationsProperties_AndTheLookupShouldUseIt()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        (await migrator.ApplyAllAsync()).ValueOrThrow();
        await using var connection = await migrator.OpenConnectionAsync();

        (await connection.ExecuteScalarAsync<bool>("select i.indisvalid from pg_index i where i.indexrelid = to_regclass(@name)", new { name = $"{IdentitySchemaTests.Schema}.{IndexName}" }))
            .Should().BeTrue("the migration builds the index");

        // Few rows, so the planner would scan: ask it to prefer an index, and see which one the lookup's expression picks.
        await connection.ExecuteAsync("set enable_seqscan = off");
        var plan = await connection.QueryAsync<string>(
            $"explain select id from {IdentitySchemaTests.Schema}.identity_oidc_authorizations where subject = 'x' and ((properties::jsonb) ->> 'sid') = any(array['y'])");
        string.Join('\n', plan).Should().Contain(IndexName, "the handler's lookup spells the indexed expression");
    }

    [Fact]
    public async Task Rollback_ShouldDropTheIndex_AndApplyBuildItAgain()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        (await migrator.ApplyAllAsync()).ValueOrThrow();
        var runner = migrator.RunnerFor(IdentityDatabaseOptions.MigrationSetName);

        (await runner.RollbackAsync(targetOrdinal: 14)).ValueOrThrow().Should().Equal("017-telegram-updates", "016-retention-indexes", "015-oidc-authorization-session");
        (await IndexExistsAsync(migrator)).Should().BeFalse();

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");
        (await IndexExistsAsync(migrator)).Should().BeTrue();
    }

    [Fact]
    public async Task Apply_ShouldIndexAPopulatedTable_AndLeaveEveryRowAsItWas()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        await ApplyUpToTheMigrationBeforeAsync(migrator);
        var wanted = await InsertAsync(migrator, "person-1", """{"sid":"S1","other":1}""");
        await InsertAsync(migrator, "person-1", """{"sid":"S2"}""");
        await InsertAsync(migrator, "person-1", null);
        await InsertAsync(migrator, "person-1", "{}");
        await InsertAsync(migrator, "person-2", """{"sid":"S1"}""");

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");

        (await IndexIsValidAsync(migrator)).Should().BeTrue();
        await using var connection = await migrator.OpenConnectionAsync();
        (await connection.ExecuteScalarAsync<int>($"select count(*) from {IdentitySchemaTests.Schema}.identity_oidc_authorizations")).Should().Be(5);
        (await connection.QueryAsync<Guid>(
            $"select id from {IdentitySchemaTests.Schema}.identity_oidc_authorizations where subject = 'person-1' and ((properties::jsonb) ->> 'sid') = any(array['S1'])"))
            .Should().ContainSingle().Which.Should().Be(wanted, "NULL and sid-less properties index as NULL and match nothing");
    }

    [Fact]
    public async Task Apply_ShouldStopBeforeAnyIndexWork_WhenARowsPropertiesAreNotJson_AndRunAfterTheyAreRepaired()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        await ApplyUpToTheMigrationBeforeAsync(migrator);
        await InsertAsync(migrator, "person-1", """{"sid":"S1"}""");
        await InsertAsync(migrator, "person-1", "not json");
        await InsertAsync(migrator, "person-1", "");

        var refused = await migrator.ApplyAllAsync();

        refused.IsFailure(out var failure, out _).Should().BeTrue("an unreadable row stops the migration instead of failing the index build part-way");
        failure!.Message.Should().Contain("2 authorization row(s)").And.Contain("not valid JSON");
        var repair = System.Text.RegularExpressions.Regex.Match(failure.Message, @"with: (DELETE FROM .+?); then run");
        repair.Success.Should().BeTrue("the error carries the repair statement itself");
        (await IndexExistsAsync(migrator)).Should().BeFalse("no index, valid or invalid, is left behind");
        await using (var connection = await migrator.OpenConnectionAsync())
        {
            (await connection.ExecuteScalarAsync<int>($"select count(*) from {IdentitySchemaTests.Schema}.identity_oidc_authorizations")).Should().Be(3, "nothing is deleted or changed");
            await connection.ExecuteAsync(repair.Groups[1].Value);
        }

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates");
        (await IndexIsValidAsync(migrator)).Should().BeTrue();
        await using var after = await migrator.OpenConnectionAsync();
        (await after.ExecuteScalarAsync<int>($"select count(*) from {IdentitySchemaTests.Schema}.identity_oidc_authorizations")).Should().Be(1, "the printed statement removed only the unreadable rows");
    }

    private static async Task ApplyUpToTheMigrationBeforeAsync(MigratorHarness migrator)
    {
        (await migrator.ApplyAllAsync()).ValueOrThrow();
        var runner = migrator.RunnerFor(IdentityDatabaseOptions.MigrationSetName);
        (await runner.RollbackAsync(targetOrdinal: 14)).ValueOrThrow().Should().Equal("017-telegram-updates", "016-retention-indexes", "015-oidc-authorization-session");
    }

    private static async Task<Guid> InsertAsync(MigratorHarness migrator, string subject, string? properties)
    {
        var id = Guid.NewGuid();
        await using var connection = await migrator.OpenConnectionAsync();
        await connection.ExecuteAsync(
            $"insert into {IdentitySchemaTests.Schema}.identity_oidc_authorizations (id, subject, properties, status, type) values (@id, @subject, @properties, 'valid', 'permanent')",
            new { id, subject, properties });
        return id;
    }

    private static async Task<bool> IndexIsValidAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<bool>("select coalesce((select i.indisvalid from pg_index i where i.indexrelid = to_regclass(@name)), false)", new { name = $"{IdentitySchemaTests.Schema}.{IndexName}" });
    }

    private static async Task<bool> IndexExistsAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return await connection.ExecuteScalarAsync<bool>("select to_regclass(@name) is not null", new { name = $"{IdentitySchemaTests.Schema}.{IndexName}" });
    }
}
