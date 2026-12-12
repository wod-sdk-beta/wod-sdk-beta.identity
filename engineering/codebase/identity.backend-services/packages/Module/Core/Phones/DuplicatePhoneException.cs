namespace WoD.Sdk.Beta.Be.Identity.Core.Phones;

/// <summary>Another live account already holds the phone number confirmed (the database's unique index refused the write).</summary>
public sealed class DuplicatePhoneException : InvalidOperationException
{
    /// <summary>The name of the unique index that enforces it.</summary>
    public const string IndexName = "ux_identity_users_confirmed_phone_number";

    /// <summary>Initializes the exception.</summary>
    public DuplicatePhoneException()
        : base("The phone number is already confirmed on another account.")
    {
    }

    /// <summary>Whether <paramref name="exception"/> is the unique index refusing a second confirmed holder.</summary>
    /// <param name="exception">The failed save.</param>
    public static bool IsViolation(Microsoft.EntityFrameworkCore.DbUpdateException exception)
        => exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: IndexName };
}
