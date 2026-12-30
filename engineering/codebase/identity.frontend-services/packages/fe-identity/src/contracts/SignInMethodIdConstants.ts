/** Mirrors the be `SignInMethodIdConstants`: the method ids the declaration lists. */
export const SignInMethodIdConstants = {
  /** An identifier and password (`PasswordSignIn`). */
  password: 'password',
  /** A code sent to a phone's linked channel, the instance's Telegram bot (`PhoneCodeSignIn`). */
  phoneCode: 'phone-code',
} as const;
