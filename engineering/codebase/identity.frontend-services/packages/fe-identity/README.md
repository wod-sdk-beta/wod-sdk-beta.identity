# @wod-sdk-beta/fe-identity

The Identity domain's UI: one component per sign-in method and password step, the same ones the service's hosted
pages render. Each calls the consumer's own backend (Form 1, the default same-origin client) or the running Identity
service (Forms 2 and 3, `baseUrl`), and signs in by cookie session.

```bash
pnpm add @wod-sdk-beta/fe-identity @wod-sdk-beta/fe vue
```

The package lives on GitHub Packages, which reads need a `read:packages` token for. In the consumer's `.npmrc`:

```ini
@wod-sdk-beta:registry=https://npm.pkg.github.com
//npm.pkg.github.com/:_authToken=${WOD_PACKAGES_TOKEN}
```

```vue
<script setup lang="ts">
import { PasswordSignIn, PhoneCodeSignIn } from '@wod-sdk-beta/fe-identity/kit';
</script>

<template>
  <PasswordSignIn base-url="https://id.example.com" @signed-in="onSignedIn" />
  <PhoneCodeSignIn base-url="https://id.example.com" :countries="['UZ']" @signed-in="onSignedIn" />
</template>
```

The components are styled with Tailwind utilities on the fe sdk theme; add the package to the consumer's Tailwind
sources. Messages resolve through the fe sdk `LocaleProvider` under `IdentityKit.*`, with English fallbacks.

```css
@source '../../node_modules/@wod-sdk-beta/fe-identity/dist';
```

| Export | Holds |
|---|---|
| `./contracts` | the account API's request and answer shapes, the sign-in declaration (`SignInOptionsDto`, `SignInMethodIdConstants`, `SignUpProfileDto`, `ProfileFieldMode`), `AccountRouteConstants`, `HostedPageRouteConstants`, `IdentityErrorCodeConstants`, `InvitationStatus`, `InviteSignUpStatus`, `PasswordChangeConfirmationType` |
| `./kit` | `createAccountClient` (with `getSignInOptions`, `startInviteSignUp`, `getInviteSignUpStatus`, `verifyInviteSignUp`, `getPhoneSignInTargets`, `choosePhoneSignInAccount`, `confirmPhoneSignIn`, `getPhone`, `createPhoneTelegramLink`, `getTrustedContacts`, `revokeTrustedContact`, `getTrustedBy`, `leaveTrustedContact`, `getSessions`, `getTwoFactor`, `resetAuthenticator`, `enableTwoFactor`, `disableTwoFactor`, `regenerateRecoveryCodes`, `deleteAccount`), `readIdentityCode`, `isIdentityCode`, `isReauthenticationRequired`, `readTwoFactorChallenge`, `passwordRule`, `codeRule`, `inspectPicture`; `PasswordSignIn`, `PhoneCodeSignIn`, `SignUpForm`, `InviteSignUpForm`, `ForgotPasswordForm`, `ResetPasswordForm`, `ChangePasswordForm`, `TwoFactorSettings`, `PhoneSettings`, `TrustedContactsList`, `TrustedByList`, `SessionList` |
| `./admin` | `createOrganizationClient`; `MembersPanel` and `InvitationsPanel` |

Each exported component comes with its props type, `{Component}Props`. What a route or a client method refuses is in
the repository's `src/contracts/contracts.md` and `src/kit/account/account.md`.
Upgrading: [MIGRATION.md](MIGRATION.md) lists the renamed names and the behaviour that differs.

- `getSignInOptions({ clientId, locale })` reads `GET /api/account/sign-in-options`: the hosted pages' look, whether
  sign-up is open, and each enabled method in layout order with its fields and fe sdk rules, the messages in the
  request's locale. The look is the instance's, one for every client; `clientId` goes to the sign-in log.
- a cross-origin `baseUrl` sends the session cookie (`credentials: 'include'`); the service's CORS policy must allow
  the consumer's origin.
- `PhoneCodeSignIn` shows an "Open Telegram" step when the phone has no linked chat; the bot sends the code once the
  person shares the contact. Its `codeRules`, the declared `code` field's rules, block a code of the wrong length
  before it spends an attempt. On a new device it waits for a trusted contact's press by polling every 3 s; a denial or
  the end of the request shows why and offers to start again.
- Both waits run on the fe sdk poller: they rest while the tab is hidden or the browser offline, and a busy or
  unreachable service (408, 429, 500, 502, 503, 504, no connection) stretches the gap to at most 30 s instead of ending
  the wait. A 501 ends it.
- `InviteSignUpForm` signs a person up through an invitation link with no code typed: the name and picture the
  declaration's `signUpProfile` asks for, then "Verify phone in Telegram". Sharing the contact with the bot proves the
  phone; the form polls every 2 s and emits `signedUp` once the session is set, or `signInRequired` when the person must
  sign in, such as with a second factor. The service's answer alone ends the wait; a 30 min cap guards a runaway one.
  A picture is checked before it is sent: type, size and, where the browser decodes it, its sides. A failure the client
  or the service finds in a field shows under it, and the file input accepts exactly the declared types, so a phone
  converts what it must, such as HEIC to JPEG.
- `PasswordSignIn` and `PhoneCodeSignIn` continue to a second-factor step, a code or a recovery code, when the account
  has one (`TwoFactorRequired`), and emit `signedIn` after it. A challenge is `identityCode` `TwoFactorRequired` with its
  `userId` and `twoFactorTicket` (`readTwoFactorChallenge`); the step posts them to `sign-in/two-factor` and holds no
  password. An answer that names a method or a ticket without the code, or the code without a ticket, is a failed sign-in.
  A challenge that lists several `twoFactorMethods` is offered as a choice on the second-factor step: the authenticator and the method whose code is out need no send, any other delivered method is asked to send its code first (a `SecondFactor` with a `twoFactorMethod` and no code), and the code goes with the method picked. `InviteSignUpForm` opens the same step when the contact's code meets a second factor, then emits `signedUp`; a coded `429` such as `LockedOut` ends a sign-in wait for good (an uncoded one backs off), and `PhoneSettings` waits on the same fe sdk poller.
- `SignUpForm`, `ForgotPasswordForm` and `PasswordSignIn` (its confirmation resend) take a `returnUrl`, a local path the
  emailed link carries back to the pages.
- `SignUpForm` says what comes next once it created the account. An email that is not one, or a password that breaks
  `passwordRules`, shows under its field and sends nothing. An `invitationToken` joins the organization with its role,
  also while sign-up is by invitation only.
- `ChangePasswordForm` follows the instance's confirmation: the form at once (`None`), the form with a sent code
  (`Code`), or a sent link (`Link`) whose page passes the link's `token`. A sign-in whose password breaks the current
  rules emits `passwordChangeRequired` with a `ticket` and sets no session: pass `ticket` and `confirmation` to the
  form, then sign in again with the new password. A `ticket` skips the current password, and a new password that breaks
  `passwordRules` shows under its field.

Trusted contacts (another person of the instance who receives a person's sign-in codes; `Identity:TrustedContacts`):

- `PhoneCodeSignIn` with `isTrustedContactSignInEnabled` (the declaration's flag) checks the phone's contacts after the
  number: a phone that has some offers "My Telegram", the default, or each contact's masked label as the place the code
  goes (`targetId` of the send). A phone whose person is another's trusted contact continues, after the code, to the
  accounts it can sign in as (`accountChoice`), and `signedIn` fires once one is picked.
- `InviteSignUpForm` with the preview's `trustedContactHint` offers to verify the sign-up by the person's own Telegram,
  the default, or by that contact: the form sends `verification=trusted-contact`, the contact receives a code in
  Telegram, and the code typed on the form (`verifyInviteSignUp`) finishes the sign-up with no phone on the new account.
  It takes `codeRules` and `isPersistenceOffered` for that code step.
- `TwoFactorSettings` sets up the authenticator and manages it: with two-factor on, `resetAuthenticator`, `disableTwoFactor`,
  `regenerateRecoveryCodes` and `deleteAccount` (no password, second factor on, session older than the service's fresh-session
  window) carry `code` or `recoveryCode`, only one of them, and the component asks for it before it sends anything. A
  replaced key stays pending: the live authenticator works until `enableTwoFactor` verifies a code from the new key. A refused
  proof reads by `identityCode` (`ReauthenticationRequired`, `InvalidAuthenticatorCode`, `InvalidRecoveryCode`, `LockedOut`) and
  keeps what was typed. It renders nothing while `manage/2fa` answers `404`. Turning two-factor on asks the current
  password with the first code; an account with no password is offered a fresh sign-in instead (`signInRequired`).
  Recovery codes show once.
- `PhoneSettings` adds or changes the signed-in account's own phone through the bot's `add-phone` link and polls until
  the number shows, or fires `signedOut` once a changed number ended the session; `TrustedContactsList` lists the account's contacts and revokes one (`canRevoke`, from a session
  signed in with the own phone); `TrustedByList` lists the accounts that trust the person and leaves one (`canLeave`);
  `SessionList` lists the live sessions and the contact one went through. Each renders nothing while its route answers
  `404`.
- `PhoneSettings` polls every 2 s until the new number shows or 5 minutes pass. An account with no phone adds one from
  any session; changing one needs `canChange`, else the block says so. A changed number ends every session.
- Revoking in `TrustedContactsList` ends every session started through that contact. With `showEmpty`, the default, an
  account with no contact still shows the block, with a line saying so.
- `TrustedByList` keeps the last contact of an account with no phone of its own, saying why, and renders nothing while
  nobody trusts the person. `SessionList` is read-only, newest first, and renders nothing while there is no session.
- `InvitationsPanel` takes `currentUserId` and offers an optional trusted contact on the invitation form: "Me", or a
  member whose `isPhoneConfirmed` is true, with a full-access warning. `MembersPanel` shows each member's phone state and
  contacts.
- `InvitationsPanel` shows a new link once with a copy button and revokes a pending invitation; a refusal shows in the
  panel. `MembersPanel` re-roles through the role catalog, `owner` included, removes after a confirm step, and approves
  or denies a pending Telegram account change; a refusal shows under the member's row.
- `isIdentityCode(failure, IdentityErrorCodeConstants.mainPhoneRequired)` reads the `main_phone_required` and
  `last_trusted_contact` refusals in either `snake_case` or `PascalCase`.
- `IdentityErrorCodeConstants` mirrors every code of the service's catalogue (`camelCase` key, `PascalCase` value), and a
  test fails when the service gains one. The fe sdk's `ApiFailureExtensions.retryAfterMs(failure)` reads the wait (ms)
  a `PasswordChecksBusy` `429` asks for in its `Retry-After` header. A `401` on a call that needs a session, with `AccountNotFound` or no code, means
  the person is signed out.
