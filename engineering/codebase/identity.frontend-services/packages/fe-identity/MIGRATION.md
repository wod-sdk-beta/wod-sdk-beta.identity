# Migrating `@wod-sdk-beta/fe-identity`

## From the package on fe 0.0.114 to fe 0.0.121

| Was | Now |
|-|-|
| peer `@wod-sdk-beta/fe` `>=0.0.114 <0.1.0` | `>=0.0.121 <0.1.0` |
| `OrganizationRoleConstants.owner`, `.admin`, `.editor`, `.viewer`, `.billing` | `OrganizationRole.Owner`, `.Admin`, `.Editor`, `.Viewer`, `.Billing`, with the same wire values |
| `SignInRuleCodeConstants.required`, `.min`, `.max`, `.length`, `.pattern`, `.notEqual`, `.custom` | `SignInRuleCode.Required`, `.Min`, `.Max`, `.Length`, `.Pattern`, `.NotEqual`, `.Custom`, with the same wire values |
| `SignInRuleCodeConstants.charactersUnit`, `.distinctCharactersRule` | `SignInRuleOperandConstants.charactersUnit`, `.distinctCharactersRule` |
| `InvitationStatus`, a type only | `InvitationStatus`, the type and its values `.Pending`, `.Expired`, `.Accepted`, `.Revoked` |
| `readRetryAfterSeconds(failure)`: seconds, or `null` | `ApiFailureExtensions.retryAfterMs(failure)` from `@wod-sdk-beta/fe/foundation/http`: milliseconds, or `undefined`; it also reads an HTTP date |
| `TrustedContactsList` prop `isEmptyShown` | `showEmpty`, `true` by default as before |
| no exported props types | every exported component has its props type, `{Component}Props` |
| `TwoFactorSettings` event `changed`: fires after each change with the last state read, even an old one | fires with a state read after the change; when that read fails, the next read that succeeds fires it |

Behaviour a consumer can see:

- `TwoFactorSettings` offers the actions of an accepted change at once, also while the state read runs or after it
  fails: "Set up an authenticator" after "Turn off", and the actions of two-factor on after turning it on.
- `TwoFactorSettings` shows no state sentence beside a failed read; the notice that a change turned it off stays.
- `SignUpForm` refuses `a@b..c`, `a@.b.c`, `a@b.c.` and an email over 254 characters. An email of non-ASCII spaces
  only reads "is required".
- A block or panel whose `client` read rejects shows the error's message in its alert; before, there was no alert.
- `PhoneSettings` and `InviteSignUpForm` announce their waiting line from one live region, with no `<p role="status">`
  around it.
- The picture picker of `InviteSignUpForm` takes a dropped file. Its button carries the field's error, not the hidden
  file input.
- After a copy on `InvitationsPanel`, screen readers hear "Copied".
- `InvitationsPanel` and `MembersPanel` send their list request during setup, before they mount.
