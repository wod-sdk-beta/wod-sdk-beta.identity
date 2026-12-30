import type { PhoneSignInAccountDto } from './PhoneSignInAccountDto';

/** Mirrors the be `accountChoice`: a trusted contact picks the account to sign in as before a session. */
export interface PhoneSignInAccountChoiceDto {
  /** The token that `phone-sign-in/choose` spends. */
  readonly token: string;
  /** The accounts to pick from: the contact's own and each account trusting them. */
  readonly accounts: ReadonlyArray<PhoneSignInAccountDto>;
}
