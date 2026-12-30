import type { InviteSignUpVerification } from './InviteSignUpVerification';

/** Mirrors the multipart body of `POST invitations/{token}/sign-up`; each part is sent only when given. */
export interface InviteSignUpApiRequest {
  /** The name the person goes by, the `displayName` text part. */
  readonly displayName?: string | null;
  /** The profile picture, the `picture` file part: JPEG, PNG or WebP within the declared `pictureRules`. */
  readonly picture?: Blob | null;
  /** The `verification` text part: `telegram`, the default, or `trusted-contact`, a code sent to the contact. */
  readonly verification?: InviteSignUpVerification | null;
}
