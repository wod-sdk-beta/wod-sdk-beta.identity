using AwesomeAssertions;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Web.ExceptionHandling.Factories;
using Xunit;

namespace WoD.Sdk.Beta.Be.Identity.Tests.ErrorTranslation;

/// <summary>The one helper that builds the coded errors of every identity route.</summary>
public sealed class IdentityErrorsTests
{
    [Fact]
    public void Of_ShouldPutTheCodeInTheProblemExtensionsAndTheMessageKey()
    {
        var error = IdentityErrors.Of(AppErrorType.Unauthorized, "The sign-in has expired; start again.", IdentityErrorCodeConstants.SignInFailed);

        error.Type.Should().Be(AppErrorType.Unauthorized);
        error.Message.Should().Be("The sign-in has expired; start again.");
        error.Metadata!["messageKey"].Should().Be(IdentityErrorCodeConstants.SignInFailed);
        error.Metadata[IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.SignInFailed);
        ExtensionsOf(error).Should().Equal(new Dictionary<string, object?> { [IdentityErrorCodeConstants.ProblemCodeKey] = IdentityErrorCodeConstants.SignInFailed });
    }

    [Fact]
    public void Of_ShouldKeepItsCode_WhenAnExtensionNamesIdentityCode()
    {
        var extensions = new Dictionary<string, object?>
        {
            ["twoFactorMethod"] = "authenticator",
            [IdentityErrorCodeConstants.ProblemCodeKey] = "SomethingElse",
        };

        var error = IdentityErrors.Of(AppErrorType.Unauthorized, "Enter your two-factor code.", IdentityErrorCodeConstants.TwoFactorRequired, extensions);

        var written = ExtensionsOf(error);
        written[IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.TwoFactorRequired);
        written["twoFactorMethod"].Should().Be("authenticator");
        extensions[IdentityErrorCodeConstants.ProblemCodeKey].Should().Be("SomethingElse", "the caller's dictionary is copied, not written");
    }

    [Fact]
    public void Of_ShouldCarryExtraMetadata_SuchAsRetryAfter()
    {
        var metadata = new Dictionary<string, object?> { ["retryAfter"] = "7" };

        var error = IdentityErrors.Of(AppErrorType.TooManyRequests, "Too many notices; retry later.", "RateLimited", metadata: metadata);

        error.Metadata!["retryAfter"].Should().Be("7");
        error.Metadata["messageKey"].Should().Be("RateLimited");
        error.Metadata[IdentityErrorCodeConstants.ProblemCodeKey].Should().Be("RateLimited");
        metadata.Should().NotContainKey("messageKey", "the caller's dictionary is copied, not written");
    }

    [Fact]
    public void Validation_ShouldCarryTheFirstCode_AndEveryFieldError()
    {
        var refusal = IdentityResult.Failed(
            new IdentityError { Code = IdentityErrorCodeConstants.PasswordTooShort, Description = "Passwords must be at least 12 characters." },
            new IdentityError { Code = IdentityErrorCodeConstants.DuplicateEmail, Description = "Email 'a@b.uz' is already taken." });

        var error = IdentityErrors.Validation(refusal);

        error.Failures.Select(failure => failure.Code).Should().Equal(IdentityErrorCodeConstants.PasswordTooShort, IdentityErrorCodeConstants.DuplicateEmail);
        ExtensionsOf(error).Should().Equal(new Dictionary<string, object?> { [IdentityErrorCodeConstants.ProblemCodeKey] = IdentityErrorCodeConstants.PasswordTooShort });
    }

    private static IReadOnlyDictionary<string, object?> ExtensionsOf(AppError error)
        => error.Metadata![AppErrorProblemDetailsFactory.ExtensionsMetadataKey].Should().BeAssignableTo<IReadOnlyDictionary<string, object?>>().Subject;
}
