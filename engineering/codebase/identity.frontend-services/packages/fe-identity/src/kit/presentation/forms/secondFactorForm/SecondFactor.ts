/**
 * Holds the second factor a person entered: a code from the authenticator or the delivered method, with the method it
 * is for where the challenge lists several, or a recovery code. A method alone asks the service to send that method's
 * code; its answer is the challenge again.
 */
export type SecondFactor =
  | { readonly twoFactorCode: string; readonly twoFactorMethod?: string }
  | { readonly recoveryCode: string }
  | { readonly twoFactorMethod: string };
