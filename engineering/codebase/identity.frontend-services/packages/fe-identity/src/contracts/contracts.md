# Contracts

What the account and organization APIs answer, where one line beside the type cannot say it.

## Sessions and links

- `isPersistent` ("Keep me signed in") gives the session the instance's extended lifetime and a cookie that outlives the
  browser. It is ignored while `isPersistenceOffered` is false, which holds while sessions slide: a used session stays
  signed in anyway.
- A confirm-email or reset link carries its token in the fragment (`#token=`); an older link carries it in the query too.
- The `GET` form of confirm-email is deprecated; the pages `POST`, so no log records the token.
- `freshSignInParameter` stands in for `prompt=login` and `max_age` when the server sends a signed-in person to sign in
  again: its presence says a standing session must not continue.

## Phone sign-in

- A phone whose person is another's trusted contact answers `200` with an `accountChoice` and no session;
  `phoneSignInChoose` then picks the account.
- A browser new to the account answers `200` with a `deviceConfirmation` and no session, from `phone-sign-in` and from
  `phone-sign-in/choose` alike.
- `phone-sign-in/confirmation` answers `200` with `status` `pending` while it waits, then as `phoneSignIn` once a contact
  approved, or `403` / `401` once denied / ended. No session is set until it answers `204`.
- An `invitationToken` creates the person on a first sign-in even while sign-up is by invitation only. An invitation
  naming a phone number takes only that number, and one naming an email takes only that email.
- Without a `targetId` the code goes to the phone's own Telegram.

## Invitations

- An invitation sign-up sends `displayName` and `picture` with `?clientId=`, and binds the attempt to the browser by an
  HttpOnly cookie.
- A `failed` attempt's `failureCode` is `InvitationExpired`, `InvitationAccepted`, `InvitationRevoked`,
  `InvitationIdentifierMismatch` or `PhoneCountryNotAllowed`.
- `isSignedIn` is true on the first `completed` poll, and false when the person exists and signs in the usual way, such
  as with a second factor.
- `trustedContactUserId` names the inviter or another member with a confirmed phone; it is omitted for none.
- The `signUpProfile` fields sit beside the phone the Telegram bot verifies (`Identity:SignUp:Profile`); each is `off`
  unless the instance asks for it.

## Second factor

- The `401` `TwoFactorRequired` challenge names the method it asks for and the ticket `sign-in/two-factor` takes, so the
  first factor is never sent again.
- A new authenticator key stays pending: the live key keeps working until a code from the new one verifies.
- With two-factor on, the authenticator, disable and recovery-code routes take `code` or `recoveryCode`, `code` read
  first: `403` `ReauthenticationRequired` without one, `403` `InvalidAuthenticatorCode` or `InvalidRecoveryCode` for a
  wrong one, `429` `LockedOut` after too many.
- Turning two-factor on takes a code of the key shown, or of a delivered method. While it is off the account's password
  is asked, so a session alone cannot turn it on; a key swap leaves it out, and an account with no password needs a
  session signed in moments ago.
- Deleting an account takes its `password`; one without a password takes `code` or `recoveryCode` when its second factor
  is on and its session is older than the fresh-session window, else `403` `ReauthenticationRequired`. A session signed
  in moments ago needs none. The route is mapped only with the personal-data slice.

## Organizations

- Routes are relative to the service or consumer origin, and the caller signs in by cookie.
- `POST /invitations` takes `{ role, phoneNumber?, email?, trustedContactUserId? }`; its answer alone carries the link.
- `hasPendingTelegramChange` holds while another Telegram account shared the person's confirmed phone number within the
  last day; approving moves the number's link to it. It is false while the instance has no bot.

## Declaration

- `methods` come in layout order, and a trusted-contact instance asks `phone-sign-in/targets` after the number.
- A phone-only instance offers no sign-up by email, no email confirmation and no forgot-password link.
- `passwordRules` apply to sign-up, reset and change; the sign-in form only requires a value.
- Rule codes are the fe sdk `ValidationCodes` names, and the server's answer for a rule says what the declaration says.

## Error codes

- `IdentityErrorCodeConstants` mirrors the catalogue and the codes declared beside their endpoints (password change,
  phone sign-in, trusted contacts, bearer sign-in); `tests/ErrorCodeMirror.test.ts` fails when the service gains one.
- A session cookie whose session row is gone answers a plain `401` without a code.
- The service account deletion finds no person who never authorized one of the caller's clients.
