using System.Reflection;
using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Identity.Core;
using Xunit;

namespace WoD.Sdk.Beta.Be.Identity.Tests.ErrorTranslation;

/// <summary>The code catalogue's texts: a code a client acts on carries a ru and a uz text.</summary>
public sealed class ErrorCatalogueTests
{
    /// <summary>
    /// The codes that predate the ru and uz catalogue and still have no text in it. The list is frozen: it may only shrink, so a
    /// new code ships with both texts, and a code that gains them is taken off this list (the test below fails until it is).
    /// </summary>
    private static readonly string[] CodesWithoutTexts =
    [
        "ReauthenticationRequired", "DuplicatePhone", "OrganizationNotFound", "OrganizationManagerRequired", "InvitationNotFound",
        "InvitationExpired", "InvitationAccepted", "InvitationRevoked", "InvitationIdentifierMismatch", "InvalidInvitationIdentifier",
        "UnknownInstanceRole", "DisplayNameRequired", "DisplayNameTooLong", "PictureRequired", "PictureTooLarge",
        "PictureUnsupportedType", "PictureTooSmall", "PictureTooBig", "PictureUnreadable", "SignUpVerificationNotFound",
        "PhoneCountryNotAllowed", "PersonNotFound", "PersonHoldsAccess",
    ];

    [Theory]
    [InlineData("ru")]
    [InlineData("uz")]
    public void AccountNotFound_ShouldHaveATextInEveryCulture(string culture)
    {
        IdentityErrorTextConstants.Messages[culture].Should().ContainKey(IdentityErrorCodeConstants.AccountNotFound).WhoseValue.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public void EveryCodeOutsideTheKnownGaps_ShouldHaveRussianAndUzbekTexts()
    {
        var codes = AllCodes();
        var ru = IdentityErrorTextConstants.Messages["ru"];
        var uz = IdentityErrorTextConstants.Messages["uz"];
        bool HasBothTexts(string code) => ru.TryGetValue(code, out var ruText) && !string.IsNullOrWhiteSpace(ruText)
            && uz.TryGetValue(code, out var uzText) && !string.IsNullOrWhiteSpace(uzText);

        var newCodesWithoutTexts = codes.Where(code => !CodesWithoutTexts.Contains(code) && !HasBothTexts(code)).Order().ToArray();
        newCodesWithoutTexts.Should().BeEmpty("a code outside the frozen list of known gaps must carry a ru and a uz text");

        var gapsNowTexted = CodesWithoutTexts.Where(code => codes.Contains(code) && HasBothTexts(code)).ToArray();
        gapsNowTexted.Should().BeEmpty("a code that gained both texts is taken off the frozen list, which may only shrink");

        var gapsNoLongerCodes = CodesWithoutTexts.Where(code => !codes.Contains(code)).ToArray();
        gapsNoLongerCodes.Should().BeEmpty("a name on the frozen list that is no longer a code is taken off it");
    }

    /// <summary>The wire value of every error code constant (everything but the problem key that carries the code).</summary>
    private static HashSet<string> AllCodes()
        => typeof(IdentityErrorCodeConstants)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field is { IsLiteral: true, IsInitOnly: false } && field.FieldType == typeof(string) && field.Name != nameof(IdentityErrorCodeConstants.ProblemCodeKey))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToHashSet(StringComparer.Ordinal);
}
