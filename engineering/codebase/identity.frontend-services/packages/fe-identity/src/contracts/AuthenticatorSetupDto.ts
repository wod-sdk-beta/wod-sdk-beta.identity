/** Mirrors the be `AuthenticatorSetupDto`: a new authenticator key, pending until a code from it verifies. */
export interface AuthenticatorSetupDto {
  /** The base32 key for manual entry. */
  readonly sharedKey: string;
  /** The `otpauth://` URI to encode as a QR code or open in an authenticator app. */
  readonly authenticatorUri: string;
}
