using AwesomeAssertions;
using Dapper;
using WoD.Sdk.Beta.Be.Foundation.Results;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Testing.Data.Migrations;

namespace Identity.Tests.Migrations;

/// <summary><c>016-retention-indexes</c> on its own: its rollback drops every index its apply builds.</summary>
/// <param name="fixture">The shared container.</param>
[Collection(PostgresMigratorCollection.Name)]
public sealed class RetentionIndexSchemaTests(MigratorPostgresFixture fixture) : IAsyncLifetime
{
    private static readonly string[] Indexes =
    [
        "ix_identity_refresh_tokens_expires_at",
        "ix_identity_sessions_expires_at",
        "ix_identity_sessions_revoked_at",
    ];

    /// <inheritdoc />
    public async Task InitializeAsync() => await fixture.ResetAsync();

    /// <inheritdoc />
    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task Rollback_ShouldDropEveryIndexApplyBuilds_AndApplyBuildThemAgain()
    {
        await using var migrator = IdentitySchemaTests.CreateMigrator(fixture);
        (await migrator.ApplyAllAsync()).ValueOrThrow();
        (await ExistingAsync(migrator)).Should().BeEquivalentTo(Indexes, "the migration builds the three retention indexes");
        var runner = migrator.RunnerFor(IdentityDatabaseOptions.MigrationSetName);

        (await runner.RollbackAsync(targetOrdinal: 15)).ValueOrThrow().Should().Equal("017-telegram-updates", "016-retention-indexes");
        (await ExistingAsync(migrator)).Should().BeEmpty("the rollback drops every index the apply created");

        (await migrator.ApplyAllAsync()).ValueOrThrow().Single().Applied.Should().Equal("016-retention-indexes", "017-telegram-updates");
        (await ExistingAsync(migrator)).Should().BeEquivalentTo(Indexes);
    }

    private static async Task<string[]> ExistingAsync(MigratorHarness migrator)
    {
        await using var connection = await migrator.OpenConnectionAsync();
        return (await connection.QueryAsync<string>(
            "select indexname from pg_indexes where schemaname = @schema and indexname = any(@names)",
            new { schema = IdentitySchemaTests.Schema, names = Indexes })).ToArray();
    }
}
