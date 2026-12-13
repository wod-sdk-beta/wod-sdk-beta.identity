using System.Data.Common;
using Dapper;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using WoD.Sdk.Beta.Be.Identity.Core;

namespace Identity.Tests.Migrations;

/// <summary>One table as PostgreSQL stores it: its columns, primary key and indexes, in name order.</summary>
public sealed record TableShape(string Name, IReadOnlyList<ColumnShape> Columns, KeyShape PrimaryKey, IReadOnlyList<IndexShape> Indexes);

/// <summary>One column: its store type (lower case), nullability and whether the database generates it.</summary>
public sealed record ColumnShape(string Name, string Type, bool IsNullable, bool IsGenerated);

/// <summary>A primary key: its constraint name and columns in key order.</summary>
public sealed record KeyShape(string Name, string Columns);

/// <summary>An index: its name, columns in index order, uniqueness and partial-index predicate (null when it covers every row).</summary>
public sealed record IndexShape(string Name, string Columns, bool IsUnique, string? Filter);

/// <summary>Reads the identity tables' shape from the EF model and from an applied database, so a test compares them.</summary>
public static class SchemaShape
{
    /// <summary>The 11 tables 001-accounts creates.</summary>
    public static readonly IReadOnlyList<string> AccountTables =
    [
        "identity_memberships", "identity_organizations", "identity_passkeys", "identity_refresh_tokens", "identity_role_claims",
        "identity_roles", "identity_user_claims", "identity_user_logins", "identity_user_roles", "identity_user_tokens", "identity_users",
    ];

    /// <summary>OpenIddict's 4 tables 002-oidc creates.</summary>
    public static readonly IReadOnlyList<string> OidcTables =
    [
        "identity_oidc_applications", "identity_oidc_authorizations", "identity_oidc_scopes", "identity_oidc_tokens",
    ];

    /// <summary>The 3 tables 003-spine creates: sessions, the sign-in log and the Data Protection ring.</summary>
    public static readonly IReadOnlyList<string> SpineTables =
    [
        "identity_data_protection_keys", "identity_sessions", "identity_sign_in_log",
    ];

    /// <summary>The 3 tables 004-phone-sign-in creates: one-time codes, Telegram links and the bot's start links.</summary>
    public static readonly IReadOnlyList<string> PhoneSignInTables =
    [
        "identity_otp_codes", "identity_telegram_link_requests", "identity_telegram_links",
    ];

    /// <summary>The table 006-invitations creates.</summary>
    public static readonly IReadOnlyList<string> InvitationTables = ["identity_invitations"];

    /// <summary>The tables 007-invite-sign-up creates.</summary>
    public static readonly IReadOnlyList<string> InviteSignUpTables = ["identity_sign_up_requests", "identity_profile_pictures"];

    /// <summary>The table 008-telegram-link-changes creates.</summary>
    public static readonly IReadOnlyList<string> TelegramLinkChangeTables = ["identity_telegram_link_changes"];

    /// <summary>The tables 009-telegram-messages creates: the bot's message ledger and its buttons.</summary>
    public static readonly IReadOnlyList<string> TelegramMessageTables = ["identity_telegram_callbacks", "identity_telegram_messages"];

    /// <summary>The table 010-trusted-contacts creates.</summary>
    public static readonly IReadOnlyList<string> TrustedContactTables = ["identity_trusted_contacts"];

    /// <summary>The tables 011-device-confirmations creates.</summary>
    public static readonly IReadOnlyList<string> DeviceConfirmationTables = ["identity_device_confirmations", "identity_known_devices"];

    /// <summary>The table 017-telegram-updates creates: the ledger of handled Telegram updates.</summary>
    public static readonly IReadOnlyList<string> TelegramUpdateTables = ["identity_telegram_updates"];

    /// <summary>The tables 013-app-notices creates.</summary>
    public static readonly IReadOnlyList<string> AppNoticeTables = ["identity_app_notices", "identity_notice_mutes"];

    /// <summary>Every table the set creates, in name order.</summary>
    public static readonly IReadOnlyList<string> AllTables =
        [.. AccountTables.Concat(OidcTables).Concat(SpineTables).Concat(PhoneSignInTables).Concat(InvitationTables).Concat(InviteSignUpTables).Concat(TelegramLinkChangeTables).Concat(TelegramMessageTables).Concat(TelegramUpdateTables).Concat(TrustedContactTables).Concat(DeviceConfirmationTables).Concat(AppNoticeTables).Order(StringComparer.Ordinal)];

    /// <summary>The set's migrations in apply order.</summary>
    public static readonly IReadOnlyList<string> Migrations = ["001-accounts", "002-oidc", "003-spine", "004-phone-sign-in", "005-display-name", "006-invitations", "007-invite-sign-up", "008-telegram-link-changes", "009-telegram-messages", "010-trusted-contacts", "011-device-confirmations", "012-device-confirmation-request", "013-app-notices", "014-confirmed-phone-unique", "015-oidc-authorization-session", "016-retention-indexes", "017-telegram-updates"];

    /// <summary>The identity set's own history table, which the model does not map.</summary>
    private const string MigrationHistoryTable = $"{IdentityDatabaseOptions.MigrationSetName}_migration_history";

    /// <summary>Builds an <see cref="IdentityDbContext"/> over <paramref name="connectionString"/>, mapping <paramref name="schema"/>.</summary>
    public static IdentityDbContext CreateContext(string connectionString, string schema)
    {
        var builder = new DbContextOptionsBuilder<IdentityDbContext>().UseNpgsql(connectionString);
        return new IdentityDbContext(builder.Options, new IdentityDatabaseOptions { Schema = schema });
    }

    /// <summary>The tables the context's model maps, as its provider would create them.</summary>
    public static IReadOnlyList<TableShape> FromModel(IdentityDbContext context)
    {
        var model = context.GetService<IDesignTimeModel>().Model.GetRelationalModel();
        return model.Tables
            .Select(table => new TableShape(
                table.Name,
                table.Columns
                    .Select(column => new ColumnShape(
                        column.Name,
                        column.StoreType.ToLowerInvariant(),
                        column.IsNullable,
                        column.PropertyMappings.Any(mapping => mapping.Property.ValueGenerated == ValueGenerated.OnAdd)))
                    .OrderBy(column => column.Name, StringComparer.Ordinal)
                    .ToList(),
                new KeyShape(table.PrimaryKey!.Name, string.Join(',', table.PrimaryKey.Columns.Select(column => column.Name))),
                table.Indexes
                    .Select(index => new IndexShape(index.Name, string.Join(',', index.Columns.Select(column => column.Name)), index.IsUnique, NormalizeFilter(index.Filter)))
                    .OrderBy(index => index.Name, StringComparer.Ordinal)
                    .ToList()))
            .OrderBy(table => table.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// The identity tables an applied database holds, read from its catalog; the migrator's own tables are left out, and so are
    /// expression indexes, which the model cannot map (the session lookup of 015 has its own test).
    /// </summary>
    public static async Task<IReadOnlyList<TableShape>> FromDatabaseAsync(DbConnection connection, string schema)
    {
        var columns = await connection.QueryAsync<(string Table, string Column, string Type, bool IsNullable, bool IsGenerated)>(
            """
            select c.relname, a.attname, format_type(a.atttypid, a.atttypmod), not a.attnotnull, a.attidentity <> ''
            from pg_attribute a
            join pg_class c on c.oid = a.attrelid
            join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = @schema and c.relkind = 'r' and a.attnum > 0 and not a.attisdropped
            """,
            new { schema });
        var keys = await connection.QueryAsync<(string Table, string Name, string Columns)>(
            """
            select c.relname, con.conname,
                   array_to_string(array(
                       select a.attname from unnest(con.conkey) with ordinality k(attnum, ord)
                       join pg_attribute a on a.attrelid = con.conrelid and a.attnum = k.attnum
                       order by k.ord), ',')
            from pg_constraint con
            join pg_class c on c.oid = con.conrelid
            join pg_namespace n on n.oid = c.relnamespace
            where n.nspname = @schema and con.contype = 'p'
            """,
            new { schema });
        var indexes = await connection.QueryAsync<(string Table, string Name, string Columns, bool IsUnique, string? Filter)>(
            """
            select t.relname, x.relname,
                   array_to_string(array(
                       select a.attname from unnest(i.indkey::int2[]) with ordinality k(attnum, ord)
                       join pg_attribute a on a.attrelid = i.indrelid and a.attnum = k.attnum
                       order by k.ord), ','),
                   i.indisunique,
                   pg_get_expr(i.indpred, i.indrelid)
            from pg_index i
            join pg_class t on t.oid = i.indrelid
            join pg_class x on x.oid = i.indexrelid
            join pg_namespace n on n.oid = t.relnamespace
            where n.nspname = @schema and not i.indisprimary and i.indexprs is null
            """,
            new { schema });

        return Assemble(
            columns.Select(c => (c.Table, new ColumnShape(c.Column, c.Type, c.IsNullable, c.IsGenerated))),
            keys.ToDictionary(k => k.Table, k => new KeyShape(k.Name, k.Columns)),
            indexes.Select(i => (i.Table, new IndexShape(i.Name, i.Columns, i.IsUnique, NormalizeFilter(i.Filter)))));
    }

    /// <summary>Reads a predicate as PostgreSQL prints it: one pair of outer parentheses dropped, keywords upper case.</summary>
    private static string? NormalizeFilter(string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter))
            return null;

        var trimmed = filter.Trim();
        if (trimmed.StartsWith('(') && trimmed.EndsWith(')'))
            trimmed = trimmed[1..^1].Trim();
        return trimmed.Replace(" is null", " IS NULL", StringComparison.OrdinalIgnoreCase);
    }

    private static List<TableShape> Assemble(
        IEnumerable<(string Table, ColumnShape Column)> columns,
        IReadOnlyDictionary<string, KeyShape> keys,
        IEnumerable<(string Table, IndexShape Index)> indexes)
    {
        var indexesByTable = indexes.ToLookup(i => i.Table, i => i.Index);
        return columns
            .Where(c => c.Table.StartsWith("identity_", StringComparison.Ordinal) && c.Table != MigrationHistoryTable)
            .GroupBy(c => c.Table)
            .Select(group => new TableShape(
                group.Key,
                group.Select(c => c.Column).OrderBy(c => c.Name, StringComparer.Ordinal).ToList(),
                keys.TryGetValue(group.Key, out var key) ? key : new KeyShape("(none)", string.Empty),
                indexesByTable[group.Key].OrderBy(i => i.Name, StringComparer.Ordinal).ToList()))
            .OrderBy(table => table.Name, StringComparer.Ordinal)
            .ToList();
    }
}
