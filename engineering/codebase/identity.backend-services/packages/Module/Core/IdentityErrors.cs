using WoD.Sdk.Beta.Be.Foundation.Errors;
using WoD.Sdk.Beta.Be.Foundation.Validation;
using WoD.Sdk.Beta.Be.Web.ExceptionHandling.Factories;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>Builds the coded errors of every identity route: the code in the problem's <c>identityCode</c> and in the message key translation reads.</summary>
public static class IdentityErrors
{
    private const string MessageKey = "messageKey";

    /// <summary>An error whose problem carries <paramref name="code"/> as <c>identityCode</c>, beside <paramref name="extensions"/> a client acts on.</summary>
    /// <param name="type">The error type, which sets the status.</param>
    /// <param name="message">The English detail; translation replaces it by the code.</param>
    /// <param name="code">The identity code.</param>
    /// <param name="extensions">Further problem extensions; an <c>identityCode</c> among them is overwritten.</param>
    /// <param name="metadata">Further metadata, such as the reserved <c>retryAfter</c>.</param>
    public static AppError Of(
        AppErrorType type,
        string message,
        string code,
        IReadOnlyDictionary<string, object?>? extensions = null,
        IReadOnlyDictionary<string, object?>? metadata = null)
    {
        var problemExtensions = new Dictionary<string, object?>(extensions ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
        {
            [IdentityErrorCodeConstants.ProblemCodeKey] = code,
        };
        var allMetadata = new Dictionary<string, object?>(metadata ?? new Dictionary<string, object?>(), StringComparer.Ordinal)
        {
            [MessageKey] = code,
            [IdentityErrorCodeConstants.ProblemCodeKey] = code,
            [AppErrorProblemDetailsFactory.ExtensionsMetadataKey] = problemExtensions,
        };
        return AppError.Of(type, message, allMetadata);
    }

    /// <summary>The 401 for a person whose cookie or token still verifies but whose account is gone; a client should sign out on its <c>AccountNotFound</c> code.</summary>
    internal static AppError AccountNotFound()
        => Of(AppErrorType.Unauthorized, "The account no longer exists.", IdentityErrorCodeConstants.AccountNotFound);

    /// <summary>The field errors of <paramref name="refusal"/>, its first error's code also in <c>identityCode</c>.</summary>
    /// <param name="refusal">A failed identity result.</param>
    public static ValidationError Validation(IdentityResult refusal)
    {
        var error = refusal.ToValidationError();
        if (refusal.Errors.Count == 0)
            return error;

        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal) { [IdentityErrorCodeConstants.ProblemCodeKey] = refusal.Errors[0].Code };
        return error with
        {
            Metadata = new Dictionary<string, object?>(StringComparer.Ordinal) { [AppErrorProblemDetailsFactory.ExtensionsMetadataKey] = extensions },
        };
    }
}
