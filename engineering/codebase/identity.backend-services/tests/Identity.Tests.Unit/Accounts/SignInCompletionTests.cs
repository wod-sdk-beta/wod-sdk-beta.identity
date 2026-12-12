using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Identity.Core;
using WoD.Sdk.Beta.Be.Identity.Core.Endpoints;
using WoD.Sdk.Beta.Be.Identity.Core.InviteSignUp;
using WoD.Sdk.Beta.Be.Identity.Core.Passwords;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn;
using WoD.Sdk.Beta.Be.Identity.Core.SignIn.Completion;
using WoD.Sdk.Beta.Be.Identity.Core.SignInLog;
using WoD.Sdk.Beta.Be.Web.Contracts;
using WoD.Sdk.Beta.Be.Web.ExceptionHandling.Factories;
using Xunit;

namespace WoD.Sdk.Beta.Be.Identity.Tests.Accounts;

/// <summary>What a finished sign-in answers: the coded refusal of each status, the challenge's fields and the JSON API's mapping of an outcome.</summary>
public sealed class SignInCompletionTests
{
    [Theory]
    [InlineData(SignInStatus.LockedOut, null, false, AppErrorType.TooManyRequests, IdentityErrorCodeConstants.LockedOut)]
    [InlineData(SignInStatus.NotAllowed, SignInReasonConstants.UnconfirmedEmail, false, AppErrorType.Forbidden, IdentityErrorCodeConstants.EmailConfirmationRequired)]
    [InlineData(SignInStatus.NotAllowed, SignInReasonConstants.UnconfirmedPhone, false, AppErrorType.Forbidden, IdentityErrorCodeConstants.PhoneConfirmationRequired)]
    [InlineData(SignInStatus.NotAllowed, null, false, AppErrorType.Forbidden, IdentityErrorCodeConstants.SignInNotAllowed)]
    [InlineData(SignInStatus.RequiresTwoFactor, null, false, AppErrorType.Unauthorized, IdentityErrorCodeConstants.TwoFactorRequired)]
    [InlineData(SignInStatus.PasswordChangeRequired, null, false, AppErrorType.Forbidden, PasswordChangeErrorCodeConstants.ChangeRequired)]
    [InlineData(SignInStatus.Failed, null, false, AppErrorType.Unauthorized, IdentityErrorCodeConstants.SignInFailed)]
    [InlineData(SignInStatus.Failed, null, true, AppErrorType.Unauthorized, IdentityErrorCodeConstants.InvalidPasskey)]
    public void RefusalOf_ShouldMapEachStatusToItsCodedError(SignInStatus status, string? unmetPrecondition, bool withEntryError, AppErrorType type, string code)
    {
        var result = new SignInResult { Status = status, UnmetPrecondition = unmetPrecondition };
        var entryError = withEntryError
            ? IdentityErrors.Of(AppErrorType.Unauthorized, "The passkey could not be verified; try again.", IdentityErrorCodeConstants.InvalidPasskey)
            : null;

        var error = SignInCompletion.RefusalOf(result, entryError);

        error.Type.Should().Be(type);
        error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(code);
    }

    [Fact]
    public void RefusalOf_ShouldAnswerTheDefaultText_WhenAFailedResultNamesNoEntryError()
    {
        var error = SignInCompletion.RefusalOf(new SignInResult { Status = SignInStatus.Failed }, failedError: null);

        error.Message.Should().Be("The sign-in could not be completed; start again.");
    }

    [Fact]
    public void RefusalOf_ShouldAnswerTheAccountCreatedError_ForAFailedInviteVerify()
    {
        var error = SignInCompletion.RefusalOf(new SignInResult { Status = SignInStatus.Failed }, InviteSignUpEndpointRouteBuilderExtensions.AccountCreatedError());

        error.Type.Should().Be(AppErrorType.Unauthorized);
        error.Message.Should().Be("The account was created; sign in to continue.");
        error.Metadata![IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.SignInFailed);
    }

    [Fact]
    public void ToError_ShouldCarryTheTicketTheMethodsAndTheCode()
    {
        var expires = new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero);
        var challenge = new TwoFactorChallenge
        {
            UserId = "7e1d2c52-0ab7-4a5b-9d63-2d0f4f6a8b11",
            Ticket = "ticket-1",
            Method = "email",
            Methods = ["authenticator", "email"],
            IsCodeSent = true,
            CodeExpiresAt = expires,
        };

        var error = challenge.ToError();

        error.Type.Should().Be(AppErrorType.Unauthorized);
        var extensions = ExtensionsOf(error);
        extensions[IdentityErrorCodeConstants.ProblemCodeKey].Should().Be(IdentityErrorCodeConstants.TwoFactorRequired);
        extensions["twoFactorMethod"].Should().Be("email");
        extensions["twoFactorMethods"].Should().BeEquivalentTo(new[] { "authenticator", "email" });
        extensions["userId"].Should().Be("7e1d2c52-0ab7-4a5b-9d63-2d0f4f6a8b11");
        extensions["twoFactorTicket"].Should().Be("ticket-1");
        extensions["isCodeSent"].Should().Be(true);
        extensions["codeExpiresAt"].Should().Be(expires);
    }

    [Fact]
    public void ToError_ShouldLeaveOutTheSendFields_WhenNoCodeWasAsked()
    {
        var challenge = new TwoFactorChallenge { UserId = "7e1d2c52-0ab7-4a5b-9d63-2d0f4f6a8b11", Ticket = "ticket-1", Method = "authenticator" };

        var extensions = ExtensionsOf(challenge.ToError());

        extensions.Keys.Should().BeEquivalentTo([IdentityErrorCodeConstants.ProblemCodeKey, "twoFactorMethod", "userId", "twoFactorTicket"]);
    }

    [Fact]
    public void ToResult_ShouldAnswerNoStore_ForAPasswordChange()
    {
        var http = new DefaultHttpContext();
        var outcome = new SignInCompletionOutcome
        {
            Status = SignInCompletionStatus.PasswordChangeRequired,
            PasswordChange = new PasswordChangeRequiredDto { Confirmation = "Code", Ticket = "change-ticket" },
        };

        var result = outcome.ToResult(http);

        var ok = result.Should().BeOfType<Ok<ApiResponse<PasswordChangeRequiredDto>.Success>>().Subject;
        ok.Value!.Data.Ticket.Should().Be("change-ticket");
        ok.Value.Data.IsPasswordChangeRequired.Should().BeTrue();
        http.Response.Headers.CacheControl.ToString().Should().Be("no-store");
    }

    [Fact]
    public void ToResult_ShouldAnswerTheBearerPair_Or204()
    {
        var tokens = new AccessTokenDto { AccessToken = "jwt", ExpiresIn = 3600, RefreshToken = "refresh" };

        var bearer = new SignInCompletionOutcome { Status = SignInCompletionStatus.SessionStarted, BearerTokens = tokens }.ToResult(new DefaultHttpContext());
        var cookie = new SignInCompletionOutcome { Status = SignInCompletionStatus.SessionStarted, SessionId = Guid.NewGuid() }.ToResult(new DefaultHttpContext());

        bearer.Should().BeOfType<Ok<ApiResponse<AccessTokenDto>.Success>>().Subject.Value!.Data.Should().Be(tokens);
        cookie.Should().BeOfType<NoContent>();
    }

    [Fact]
    public void ToResult_ShouldThrowTheChallengeAndTheRefusal()
    {
        var refusal = IdentityErrors.Of(AppErrorType.Unauthorized, "No.", IdentityErrorCodeConstants.SignInFailed);
        var challenge = new TwoFactorChallenge { UserId = "1", Ticket = "t", Method = "authenticator" };

        var refused = () => new SignInCompletionOutcome { Status = SignInCompletionStatus.Refused, Error = refusal }.ToResult(new DefaultHttpContext());
        var challenged = () => new SignInCompletionOutcome { Status = SignInCompletionStatus.TwoFactorRequired, Challenge = challenge }.ToResult(new DefaultHttpContext());

        refused.Should().Throw<Exception>().Which.Message.Should().Contain("No.");
        challenged.Should().Throw<Exception>().Which.Message.Should().Contain("two-factor");
    }

    private static IReadOnlyDictionary<string, object?> ExtensionsOf(AppError error)
        => error.Metadata![AppErrorProblemDetailsFactory.ExtensionsMetadataKey].Should().BeAssignableTo<IReadOnlyDictionary<string, object?>>().Subject;
}
