import type { SignInMethodDto } from './SignInMethodDto';
import type { SignInRequirementsDto } from './SignInRequirementsDto';
import type { SignUpMode } from './SignUpMode';
import type { SignUpProfileDto } from './SignUpProfileDto';

/** Mirrors the be `SignInOptionsDto`, the sign-in declaration `GET sign-in-options` answers. */
export interface SignInOptionsDto {
  /** The name the pages show, the instance owner's brand. */
  readonly brandName: string;
  /** The fe sdk theme by its registry id: the instance's, the same for every client. */
  readonly theme: string;
  /** The image behind the card, a same-origin path or an HTTPS URL; `null` for the theme's own backdrop. */
  readonly backgroundUrl: string | null;
  /** Who may create an account: `invite`, only by an invitation link, or `open`, anyone. */
  readonly signUpMode: SignUpMode;
  /** Whether the sign-in forms offer "Keep me signed in": only while sessions have a fixed lifetime. */
  readonly isPersistenceOffered: boolean;
  /** Whether the instance takes emails (`Identity:Methods:Email`); false on a phone-only instance. */
  readonly isEmailEnabled: boolean;
  /** The locale the rule messages are in: `uz`, `ru` or `en`. */
  readonly locale: string;
  /** The locales the pages offer, in display order. */
  readonly locales: ReadonlyArray<string>;
  /** Whether trusted contacts are on (`Identity:TrustedContacts:IsEnabled`). */
  readonly isTrustedContactSignInEnabled: boolean;
  /** The enabled methods, in the order the pages lay them out. */
  readonly methods: ReadonlyArray<SignInMethodDto>;
  /** The verifications a sign-in needs. */
  readonly requirements: SignInRequirementsDto;
  /** The profile fields an invitation sign-up asks for beside the phone, and what a picture upload accepts. */
  readonly signUpProfile: SignUpProfileDto;
}
