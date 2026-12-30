/** Holds the second factor entered: a code, a recovery code, or a method alone to have its code sent. */
export type SecondFactor =
  | { readonly twoFactorCode: string; readonly twoFactorMethod?: string }
  | { readonly recoveryCode: string }
  | { readonly twoFactorMethod: string };
