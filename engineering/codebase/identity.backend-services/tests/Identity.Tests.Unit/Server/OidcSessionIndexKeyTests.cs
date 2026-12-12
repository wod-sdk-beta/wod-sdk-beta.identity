using System.Text.RegularExpressions;
using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.OidcServer;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Server;

/// <summary>The session key the revocation lookup reads is spelled in SQL twice, and each spelling must stay the constant it stands for.</summary>
public sealed partial class OidcSessionIndexKeyTests
{
    [Fact]
    public void LookupExpression_ShouldReadTheKeyOfSessionProperty()
        => KeyOf(OidcSessionRevocationHandler.SessionExpression).Should().Be(OidcSessionRevocationHandler.SessionProperty);

    [Fact]
    public void Migration015Index_ShouldCoverTheKeyOfSessionProperty_InTheLookupsOwnSpelling()
    {
        using var stream = typeof(IdentityDbContext).Assembly.GetManifestResourceStream("Migrations/Postgres/015-oidc-authorization-session/Apply.sql");
        stream.Should().NotBeNull("the migration ships embedded in the Module");
        using var reader = new StreamReader(stream!);
        var index = IndexStatement().Match(reader.ReadToEnd());

        index.Success.Should().BeTrue("the file builds the session index");
        KeyOf(index.Value).Should().Be(OidcSessionRevocationHandler.SessionProperty);
        index.Value.Should().Contain(OidcSessionRevocationHandler.SessionExpression, "the planner uses the index only for the expression spelled the same");
    }

    private static string KeyOf(string sql) => JsonKey().Match(sql) is { Success: true } key ? key.Groups[1].Value : string.Empty;

    [GeneratedRegex(@"^CREATE INDEX CONCURRENTLY[^;]*;", RegexOptions.Multiline)]
    private static partial Regex IndexStatement();

    [GeneratedRegex(@"->>\s*'([^']+)'")]
    private static partial Regex JsonKey();
}
