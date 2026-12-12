using Microsoft.EntityFrameworkCore;

namespace WoD.Sdk.Beta.Be.Identity.Core;

/// <summary>Another live account already holds the user name (the database's unique index refused the write).</summary>
internal sealed class DuplicateUserNameException : Exception
{
    /// <summary>The name of the unique index that enforces it.</summary>
    public const string IndexName = "ix_identity_users_normalized_user_name";

    /// <summary>Initializes the exception.</summary>
    public DuplicateUserNameException()
        : base("The user name is already taken by another account.")
    {
    }

    /// <summary>Whether <paramref name="exception"/> is the unique index refusing a second holder of the user name.</summary>
    /// <param name="exception">The failed save.</param>
    public static bool IsViolation(DbUpdateException exception)
        => exception.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: IndexName };
}
