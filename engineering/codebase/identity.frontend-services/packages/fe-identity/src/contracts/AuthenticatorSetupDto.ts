/**
 * Mirrors `AuthenticatorSetupDto` of the be contract: a new authenticator key. It stays pending: the account's live key,
 * if it has one, keeps working until a code from this key is verified at `enableTwoFactor`.
 */
export interface AuthenticatorSetupDto {
  /** The base32 key for manual entry. */
  readonly sharedKey: string;
  /** The `otpauth://` URI to encode as a QR code or open in an authenticator app. */
  readonly authenticatorUri: string;
}
