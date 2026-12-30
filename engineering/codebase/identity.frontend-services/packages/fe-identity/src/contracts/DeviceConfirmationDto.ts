/** Mirrors the be `deviceConfirmation`: a new browser waits for a trusted contact's press before a session. */
export interface DeviceConfirmationDto {
  /** The token that `phone-sign-in/confirmation` polls with. */
  readonly token: string;
  /** When the request ends, as an ISO 8601 instant, by the service's clock; the poll's `401` ends a wait, not this. */
  readonly expiresAt: string;
  /** The masked labels of the contacts who were asked. */
  readonly contacts: ReadonlyArray<string>;
}
