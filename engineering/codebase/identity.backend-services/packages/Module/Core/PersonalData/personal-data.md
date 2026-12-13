# Identity.Core.PersonalData

The data-subject rights every account needs (GDPR access, portability, erasure): export what the SDK and the product
hold for a user, and erase the account for good. Products plug in their own sections and erasure steps.

## Quick start

```csharp
identity.AddRoles().AddPersonalData();
builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IPersonalDataExporter, OrdersExporter>());
builder.Services.TryAddEnumerable(ServiceDescriptor.Scoped<IAccountDeletionHandler, OrdersEraser>());
```

| Route | Does |
|---|---|
| `GET manage/personal-data` | downloads `personal-data.json` |
| `POST manage/delete-account` | `{ password }` when the account has one; `204`, then the cookie is cleared |

## Notes

- Built-in sections: `account` (with the display name), `claims`, `external_accounts`, `passkeys`, `sessions` (bearer refresh tokens),
  `sign_in_sessions` and `sign_in_log` (masked, as stored), and `roles` with the roles slice.
- Password hashes, token hashes, security stamps and passkey keys are never exported.
- **One deletion path.** `UserPersonalDataService.DeleteAsync` is the only way an account is deleted: the self-service
  `POST manage/delete-account`, the service route `DELETE /api/service/people/{personId}` (`AddServiceAccountDeletion`) and any
  host code call it, and nothing else does. `UserAccountService` has no delete (it was a soft delete that kept the name,
  email, passkeys and memberships, ran no handler and told no access change), and neither has the user store `IUserRepository`.
  Architecture tests refuse any other method that takes a user or a user id and is named `Delete*`, `Erase*`, `Remove*` or
  `Purge*` (a slice's store deleting its own rows excepted), and any source that writes `deleted_at` or removes an
  `identity_users` row. A row soft-deleted by an older release is scrubbed by the next run, which keeps its `deleted_at`.
- Deletion runs the product's handlers first, then removes roles, claims, external accounts, stored tokens, refresh tokens,
  sign-in sessions, passkeys and memberships, and scrubs the user row in place (names, email, phone and password hash
  cleared, `deleted_at` set) in one transaction. The row stays, so a product's key into it never blocks. Handlers must
  tolerate running again after a failure.
- Sign-in log rows stay until their retention ends (`Identity:SignInLog:RetentionDays`); they hold the masked identifier
  and address only.
- Each session's end and each membership's removal raise their signals, so a service hearing them refuses the person's tokens at
  once. One that doesn't hear still accepts them until they expire; keep their lifetime short.
