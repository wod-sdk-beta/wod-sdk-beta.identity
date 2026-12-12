# Identity.Core.Emails

Email slice: confirm the current address and move to a new one with a token sent to that address.
Needs `.AddUserTokens(...)`.

## Quick start

```csharp
identity.AddUserTokens(o => o.SigningKey = key).AddEmailConfirmation();

var confirm = emails.IssueConfirmationToken(user);                  // scoped to the current address
await emails.ConfirmEmailAsync(user, confirm);

var change = emails.IssueChangeEmailToken(user, "new@x.io");        // send to the new address
await emails.ChangeEmailAsync(user, "new@x.io", change);            // confirms it, rotates the stamp
```

## Notes

- `AddSmtpEmail` also registers the `identity-email` health check: Degraded (never Unhealthy) while no `Identity:Email:Smtp:Host`
  is set, since every email is then skipped; it makes no call to the relay.
- `Smtp:SecureSocket` unset follows the port (`SslOnConnect` on 465, else `StartTls`). `None`, `Auto` and `StartTlsWhenAvailable` can send in clear text, so they
  need `Smtp:AllowInsecureTransport` `true` (a local Mailpit); without it a send answers `smtp_insecure_transport_not_allowed` before it connects.
- A confirmation token dies when the address changes; a change token only moves to the address it names.
- `SetEmailAsync` sets an unconfirmed address directly for administration or sign-up corrections.
- Uniqueness follows `IdentityCoreOptions.User.IsUniqueEmailRequired`; the account's own address never counts as taken.
