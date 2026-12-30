# Account client

What `createAccountClient` and the kit's rules do, where one line beside the member cannot say it.

## Refusals by method

| Method                                        | Refusals                                                                                                                                                                       |
| --------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| `signUp`                                      | `403` while sign-up is by invitation only and no `invitationToken` came                                                                                                        |
| `startInviteSignUp`                           | `400` a missing or unfit name or picture; `404` `InvitationNotFound` or `PhoneSignInUnavailable`; `409` an expired, used or withdrawn invitation; `429` `PhoneCodeRateLimited` |
| `getInviteSignUpStatus`, `verifyInviteSignUp` | `404` `SignUpVerificationNotFound` when no attempt is bound to the browser                                                                                                     |
| `signIn`                                      | `401` `TwoFactorRequired` with a ticket for an account with a second factor                                                                                                    |
| `signInWithPhone`                             | `401` `TwoFactorRequired`; `409` `DeviceConfirmationUnavailable` when no contact's chat took the notice                                                                        |
| `confirmPhoneSignIn`                          | `401` `TwoFactorRequired`; `403` `DeviceConfirmationDenied`; `401` `DeviceConfirmationExpired` for an unknown, spent or ended token, or one another browser asked with         |
| `createPhoneTelegramLink`                     | `403` `main_phone_required` when changing outside a session signed in with the own phone                                                                                       |
| `revokeTrustedContact`                        | `403` `main_phone_required` outside a session signed in with the own phone                                                                                                     |
| `leaveTrustedContact`                         | `409` `last_trusted_contact` for the last contact of an account with no phone                                                                                                  |
| `resetAuthenticator`                          | with two-factor on: `403` `ReauthenticationRequired`, `InvalidAuthenticatorCode` or `InvalidRecoveryCode`; `429` `LockedOut`                                                   |
| `enableTwoFactor`                             | `403` `InvalidAuthenticatorCode`; `409` `AuthenticatorNotConfigured` with no key staged, or one staged over 15 minutes ago                                                     |
| `enableTwoFactor`, two-factor off             | `403` `PasswordMismatch`; `403` `ReauthenticationRequired` with no password and a session older than 10 minutes; `429` `LockedOut`                                             |
| `regenerateRecoveryCodes`                     | `409` `AuthenticatorNotConfigured` while two-factor is off                                                                                                                     |
| `deleteAccount`                               | `403` `ReauthenticationRequired` with neither a second factor nor a fresh session; `403` `PasswordMismatch`; `429` `LockedOut`                                                 |

## Answers

- `204` or an empty body sets the session; an answer that does not decode is a `protocol` failure, never a sign-in.
- A body is read enveloped or bare.
- A required password change sets no session: the answer is its ticket, after the second factor too.
- `signInWithSecondFactor` completes by the ticket, so the password is sent once.
- `signInWithPhone` and `choosePhoneSignInAccount` set no session on an account choice or a device confirmation;
  `confirmPhoneSignIn` is polled until it answers `true`.
- `startInviteSignUp` sends `multipart/form-data` with each part only when given. With
  `verification: 'trusted-contact'` the answer says `isCodeSentToTrustedContact` and carries no link.
- `verifyInviteSignUp` creates the person with no phone, redeems the invitation and records the contact in one step.
- `getPhoneSignInTargets` answers an empty list whether or not the number is known.
- A second-factor change sends one proof, trimmed: `code` when filled, else `recoveryCode`; no proof sends an empty body.

## Hooks

- Call `useAccountText` in `setup()`.

## Rules

- A form checks presence first, so a format or size rule never complains about an empty value.
- Only an empty password or code is missing: one of spaces goes to the service, which judges it. So those fields keep
  `requiredText` over the fe sdk's `required()`, which refuses a blank value. An email of spaces is missing.
- `passwordRule` knows `min`, `max`, `length`, `pattern`, `custom` (`distinctCharacters`), `notEqual` and `required`. It
  skips an unknown code or operand, as the server checks everything again.
- An empty value fails as `required` alone; any other value reports every rule it breaks, each with the declaration's
  message, or the fe sdk's when that is empty. Pass `passwordRuleMessages` to the form so no catalogue replaces it.
- A `notEqual` rule compares with the account values given; a rule that names none of them is skipped. The sign-up form
  sends no user name, so its account is the email typed.
- `codeRule` checks the code as it is sent, trimmed; a blocked code spends no attempt. With no rules it only requires one.
- The profile schema answers each failure with the identity code the service answers, so both render one message.
- A picture with no type is left to the decoding and the service. A picture that does not decode is `PictureUnreadable`;
  its shortest side is held to `minDimension` and its longest to `maxDimension`.
