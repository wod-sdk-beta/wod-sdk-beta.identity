import type { SignInMethodIdConstants, SignInRuleDto } from '@wod-sdk-beta/fe-identity/contracts';

/** Represents one enabled sign-in method and the settings its form needs. */
export type SignInMethod =
  | { readonly id: typeof SignInMethodIdConstants.password }
  | {
      readonly id: typeof SignInMethodIdConstants.phoneCode;
      /** The ISO codes of the countries a phone may come from, in display order. */
      readonly countries: ReadonlyArray<string>;
      /** The rules the sent code meets, such as its length, in the request's locale. */
      readonly codeRules: ReadonlyArray<SignInRuleDto>;
    };
