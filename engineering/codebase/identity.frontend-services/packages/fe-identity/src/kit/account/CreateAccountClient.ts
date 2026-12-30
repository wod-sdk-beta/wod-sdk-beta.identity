import { ApiFailureCode, ApiFailureFactory, createApiClient, type ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { ResultExtensions, type Result } from '@wod-sdk-beta/fe/foundation/results';
import {
  AccountRouteConstants,
  InvitationStatus,
  PasswordChangeConfirmationType,
  type AccountInfoDto,
  type AccountPhoneDto,
  type AuthenticatorSetupDto,
  type ConfirmEmailApiRequest,
  type DeleteAccountApiRequest,
  type DeviceConfirmationDto,
  type EmailAddressApiRequest,
  type InvitationPreviewDto,
  type InviteSignUpApiRequest,
  type InviteSignUpStartedDto,
  InviteSignUpStatus,
  type InviteSignUpStatusDto,
  type InviteSignUpVerifyApiRequest,
  type PasswordChangeApiRequest,
  type PasswordChangeConfirmationApiRequest,
  type PasswordChangeConfirmationDto,
  type PasswordChangeLinkApiRequest,
  type PasswordChangeRequiredDto,
  type PhoneSignInAccountChoiceDto,
  type PhoneSignInAccountDto,
  type PhoneSignInApiRequest,
  type PhoneSignInChooseApiRequest,
  type PhoneSignInConfirmationApiRequest,
  type PhoneSignInSendApiRequest,
  type PhoneSignInSentDto,
  type PhoneSignInTargetDto,
  type PhoneSignInTargetsApiRequest,
  type PhoneSignInTargetsDto,
  type PhoneTelegramLinkDto,
  ProfileFieldMode,
  type ProfilePictureRulesDto,
  type RecoveryCodesDto,
  type ResetPasswordApiRequest,
  type SessionDto,
  type SignInApiRequest,
  type SignInFieldDto,
  type SignInMethodDto,
  type SignInOptionsDto,
  type SignInRuleDto,
  type SignUpApiRequest,
  type SignedUpAccountDto,
  SignUpMode,
  type SignUpProfileDto,
  type TrustedByDto,
  type TrustedContactDto,
  type TrustedContactsDto,
  type EnableTwoFactorApiRequest,
  type TwoFactorProofApiRequest,
  type TwoFactorSignInApiRequest,
  type TwoFactorStatusDto,
} from '../../contracts';

/** What a phone sign-in answers instead of a session: the account to pick, or a device confirmation. */
export type PhoneSignInContinuation = PhoneSignInAccountChoiceDto | DeviceConfirmationDto;

/** Configures where the account API is reached. */
export interface AccountClientOptions {
  /** The origin serving the API: empty for the consumer's own backend (Form 1), the service's URL otherwise. */
  readonly baseUrl?: string;
  /** Whether the browser sends the session cookie: `same-origin` by default, `include` with a `baseUrl`. */
  readonly credentials?: RequestCredentials;
  /** Replaces the global fetch, for tests. */
  readonly fetch?: typeof globalThis.fetch;
}

/** Describes a sign-in call beyond its body. */
export interface AccountSignInOptions {
  /** The OIDC client the sign-in serves, recorded by the sign-in log. */
  readonly clientId?: string | null;
  /** Cancels the request. */
  readonly signal?: AbortSignal;
}

/** Describes a sign-in declaration request. */
export interface SignInOptionsQuery {
  /** The OIDC client the sign-in serves, recorded by the sign-in log; the look stays the instance's. */
  readonly clientId?: string | null;
  /** The locale of the rule messages (`uz`, `ru`, `en`); the browser's `Accept-Language` when omitted. */
  readonly locale?: string | null;
  /** Cancels the request. */
  readonly signal?: AbortSignal;
}

/** Calls the account API over HTTP, signing in with cookie sessions. */
export interface AccountClient {
  /** Reads the sign-in declaration: the pages' look, sign-up and each enabled method with its rules. */
  getSignInOptions(query?: SignInOptionsQuery): Promise<Result<SignInOptionsDto, ApiFailure>>;
  /** Signs an account up while sign-up is open, or by an invitation's `invitationToken`. */
  signUp(request: SignUpApiRequest, signal?: AbortSignal): Promise<Result<SignedUpAccountDto, ApiFailure>>;
  /** Reads what an invitation link offers: its organization, role and where it stands; `404` for a link naming none. */
  getInvitation(token: string, signal?: AbortSignal): Promise<Result<InvitationPreviewDto, ApiFailure>>;
  /** Adds the signed-in person to the invitation's organization with its role. */
  acceptInvitation(token: string, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Starts an invitation sign-up with the declared profile and binds the attempt to this browser. */
  startInviteSignUp(
    token: string,
    request: InviteSignUpApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<InviteSignUpStartedDto, ApiFailure>>;
  /** Reads where this browser's invitation sign-up stands; a signed-in `completed` has set the cookie. */
  getInviteSignUpStatus(options?: AccountSignInOptions): Promise<Result<InviteSignUpStatusDto, ApiFailure>>;
  /** Finishes a trusted-contact invitation sign-up by the contact's code and sets the session cookie. */
  verifyInviteSignUp(
    request: InviteSignUpVerifyApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<void, ApiFailure>>;
  /** Signs in by identifier and password: `null` once signed in, or a required password change. */
  signIn(
    request: SignInApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<PasswordChangeRequiredDto | null, ApiFailure>>;
  /** Completes a `TwoFactorRequired` sign-in: `null` once signed in, or a required password change. */
  signInWithSecondFactor(
    request: TwoFactorSignInApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<PasswordChangeRequiredDto | null, ApiFailure>>;
  /** Confirms an email with the emailed token. */
  confirmEmail(request: ConfirmEmailApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Sends the confirmation email again; succeeds whether or not the account exists. */
  resendConfirmationEmail(request: EmailAddressApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Sends a password reset email; succeeds whether or not the account exists. */
  forgotPassword(request: EmailAddressApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Sets a new password with the emailed reset token. */
  resetPassword(request: ResetPasswordApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Reads the signed-in account; `401` when nobody is signed in. */
  getAccountInfo(signal?: AbortSignal): Promise<Result<AccountInfoDto, ApiFailure>>;
  /** Starts a password change, signed in or by a required change's ticket; answers how to confirm it. */
  startPasswordChange(
    request?: PasswordChangeConfirmationApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<PasswordChangeConfirmationDto, ApiFailure>>;
  /** Changes the password of the signed-in person, or of the one a required change's ticket names. */
  changePassword(request: PasswordChangeApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Changes a password with the one-time token a change link carries. */
  changePasswordWithLink(
    request: PasswordChangeLinkApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<void, ApiFailure>>;
  /** Sends a phone sign-in code, or answers the Telegram link that sends one once the contact is shared. */
  sendPhoneSignInCode(
    request: PhoneSignInSendApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<PhoneSignInSentDto, ApiFailure>>;
  /** Lists the trusted contacts a phone's code can go to, as masked labels with opaque ids. */
  getPhoneSignInTargets(
    request: PhoneSignInTargetsApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<PhoneSignInTargetsDto, ApiFailure>>;
  /** Signs in by a phone and its code: `null` once signed in, else an account choice or a device check. */
  signInWithPhone(
    request: PhoneSignInApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<PhoneSignInContinuation | null, ApiFailure>>;
  /** Signs in as the account picked from a choice: `null` once signed in, else a device confirmation. */
  choosePhoneSignInAccount(
    request: PhoneSignInChooseApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<DeviceConfirmationDto | null, ApiFailure>>;
  /** Asks where a new device's confirmation stands: `true` once approved and signed in, `false` while waiting. */
  confirmPhoneSignIn(
    request: PhoneSignInConfirmationApiRequest,
    options?: AccountSignInOptions,
  ): Promise<Result<boolean, ApiFailure>>;
  /** Reads the signed-in account's own phone and whether this session may change it. */
  getPhone(signal?: AbortSignal): Promise<Result<AccountPhoneDto, ApiFailure>>;
  /** Makes the bot's `add-phone` link that adds or changes the account's own phone. */
  createPhoneTelegramLink(signal?: AbortSignal): Promise<Result<PhoneTelegramLinkDto, ApiFailure>>;
  /** Reads the signed-in account's trusted contacts and whether this session may revoke them. */
  getTrustedContacts(signal?: AbortSignal): Promise<Result<TrustedContactsDto, ApiFailure>>;
  /** Revokes a trusted contact, which ends every session started through them. */
  revokeTrustedContact(userId: string, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Reads the accounts that trust the signed-in person. */
  getTrustedBy(signal?: AbortSignal): Promise<Result<ReadonlyArray<TrustedByDto>, ApiFailure>>;
  /** Stops being an account's trusted contact. */
  leaveTrustedContact(userId: string, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Reads the signed-in account's live sessions; `404` while the instance keeps no session list. */
  getSessions(signal?: AbortSignal): Promise<Result<ReadonlyArray<SessionDto>, ApiFailure>>;
  /** Reads the account's two-factor state; `404` while the instance has no two-factor slice. */
  getTwoFactor(signal?: AbortSignal): Promise<Result<TwoFactorStatusDto, ApiFailure>>;
  /** Stages a new authenticator key, pending until `enableTwoFactor` verifies a code from it. */
  resetAuthenticator(
    proof?: TwoFactorProofApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<AuthenticatorSetupDto, ApiFailure>>;
  /** Turns two-factor on, or makes the pending key live, by its code; answers fresh recovery codes. */
  enableTwoFactor(
    request: EnableTwoFactorApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<RecoveryCodesDto, ApiFailure>>;
  /** Turns two-factor off and forgets its keys and recovery codes; needs `proof` as `resetAuthenticator` does. */
  disableTwoFactor(proof: TwoFactorProofApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Replaces the recovery codes with fresh ones, shown once; needs `proof`. */
  regenerateRecoveryCodes(
    proof: TwoFactorProofApiRequest,
    signal?: AbortSignal,
  ): Promise<Result<RecoveryCodesDto, ApiFailure>>;
  /** Deletes the signed-in account and ends its session. */
  deleteAccount(request: DeleteAccountApiRequest, signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
  /** Ends the cookie's session. */
  signOut(signal?: AbortSignal): Promise<Result<void, ApiFailure>>;
}

type Decoded<T> = Result<T, ApiFailure>;

/** The `status` a new device's confirmation answers while no contact approved it yet. */
const WaitingConfirmationStatus = 'pending';

const protocolFailure = () => ResultExtensions.fail(ApiFailureFactory.create(ApiFailureCode.Protocol));

function record(value: unknown): Readonly<Record<string, unknown>> | null {
  return value !== null && typeof value === 'object' && !Array.isArray(value)
    ? (value as Record<string, unknown>)
    : null;
}

function decodeSignedUp(value: unknown): Decoded<SignedUpAccountDto> {
  const body = record(value);
  if (body && typeof body.userId === 'string') {
    return ResultExtensions.ok({ userId: body.userId, isConfirmationSent: body.isConfirmationSent === true });
  }
  return protocolFailure();
}

const invitationStatuses: ReadonlyArray<InvitationStatus> = Object.values(InvitationStatus);

function decodeInvitation(value: unknown): Decoded<InvitationPreviewDto> {
  const body = record(value);
  const status = invitationStatuses.find((known) => known === body?.status);
  if (!body || typeof body.organizationName !== 'string' || typeof body.role !== 'string' || !status) {
    return protocolFailure();
  }
  return ResultExtensions.ok({
    organizationName: body.organizationName,
    role: body.role,
    status,
    phoneNumberHint: typeof body.phoneNumberHint === 'string' ? body.phoneNumberHint : null,
    emailHint: typeof body.emailHint === 'string' ? body.emailHint : null,
    trustedContactHint:
      typeof body.trustedContactHint === 'string' && body.trustedContactHint !== '' ? body.trustedContactHint : null,
    expiresAt: typeof body.expiresAt === 'string' ? body.expiresAt : '',
  });
}

/** Whether `value` is a link the page may open: the bot's `https:` start link, or a `tg:` deep link. */
function isTelegramLink(value: unknown): value is string {
  if (typeof value !== 'string' || value === '') return false;
  try {
    return ['https:', 'tg:'].includes(new URL(value).protocol);
  } catch {
    return false;
  }
}

/** Reads a start answer: the bot's link, or, for the trusted contact's verification, a sent code and no link. */
function decodeInviteSignUpStarted(value: unknown): Decoded<InviteSignUpStartedDto> {
  const body = record(value);
  if (!body) return protocolFailure();
  const expiresAt = typeof body.expiresAt === 'string' ? body.expiresAt : '';
  if (body.isCodeSentToTrustedContact === true) {
    return ResultExtensions.ok({ telegramLinkUrl: null, isCodeSentToTrustedContact: true, expiresAt });
  }
  if (!isTelegramLink(body.telegramLinkUrl)) return protocolFailure();
  return ResultExtensions.ok({ telegramLinkUrl: body.telegramLinkUrl, isCodeSentToTrustedContact: false, expiresAt });
}

const inviteSignUpStatuses = Object.values(InviteSignUpStatus);

function decodeInviteSignUpStatus(value: unknown): Decoded<InviteSignUpStatusDto> {
  const body = record(value);
  const status = inviteSignUpStatuses.find((known) => known === body?.status);
  if (!body || !status) return protocolFailure();
  return ResultExtensions.ok({
    status,
    failureCode: typeof body.failureCode === 'string' && body.failureCode !== '' ? body.failureCode : null,
    isSignedIn: body.isSignedIn === true,
  });
}

function decodeAccountInfo(value: unknown): Decoded<AccountInfoDto> {
  const body = record(value);
  if (body && typeof body.userId === 'string') {
    return ResultExtensions.ok({
      userId: body.userId,
      userName: typeof body.userName === 'string' ? body.userName : null,
      email: typeof body.email === 'string' ? body.email : null,
      isEmailConfirmed: body.isEmailConfirmed === true,
      isTwoFactorEnabled: body.isTwoFactorEnabled === true,
    });
  }
  return protocolFailure();
}

const confirmationTypes = Object.values(PasswordChangeConfirmationType);

/** Reads a confirmation type whatever its case; `undefined` for anything else. */
function confirmationOf(value: unknown): PasswordChangeConfirmationType | undefined {
  return typeof value === 'string'
    ? confirmationTypes.find((type) => type.toLowerCase() === value.toLowerCase())
    : undefined;
}

function decodeConfirmation(value: unknown): Decoded<PasswordChangeConfirmationDto> {
  const body = record(value);
  const confirmation = confirmationOf(body?.confirmation);
  if (body && confirmation) return ResultExtensions.ok({ confirmation, isSent: body.isSent === true });
  return protocolFailure();
}

function decodeCodeSent(value: unknown): Decoded<PhoneSignInSentDto> {
  const body = record(value);
  if (!body) return protocolFailure();
  const link =
    typeof body.telegramLinkUrl === 'string' && body.telegramLinkUrl.length > 0 ? body.telegramLinkUrl : null;
  return ResultExtensions.ok({ isCodeSent: body.isCodeSent === true, telegramLinkUrl: link });
}

function text(value: unknown): string | null {
  return typeof value === 'string' ? value : null;
}

/** Reads a non-blank text; `null` for anything else. */
function filled(value: unknown): string | null {
  return typeof value === 'string' && value !== '' ? value : null;
}

function strings(value: unknown): ReadonlyArray<string> | null {
  return Array.isArray(value) && value.every((item): item is string => typeof item === 'string') ? value : null;
}

/** Decodes each item of a list, or `null` when it is no list or any item fails. */
function list<T>(value: unknown, decode: (item: unknown) => T | null): ReadonlyArray<T> | null {
  if (!Array.isArray(value)) return null;
  const items = value.map(decode);
  return items.every((item): item is T => item !== null) ? items : null;
}

function decodeTarget(value: unknown): PhoneSignInTargetDto | null {
  const body = record(value);
  const id = filled(body?.id);
  const label = text(body?.label);
  return body && id && label !== null ? { id, label } : null;
}

function decodeTargets(value: unknown): Decoded<PhoneSignInTargetsDto> {
  const body = record(value);
  if (!body) return protocolFailure();
  const contacts = body.trustedContacts == null ? [] : list(body.trustedContacts, decodeTarget);
  return contacts ? ResultExtensions.ok({ trustedContacts: contacts }) : protocolFailure();
}

/** Whether `value` is a picture address the page may show: a same-origin path or an HTTPS URL. */
function isPictureUrl(value: string): boolean {
  if (value.startsWith('/')) return !value.startsWith('//') && !value.includes('\\');
  try {
    return new URL(value).protocol === 'https:';
  } catch {
    return false;
  }
}

function decodeChoiceAccount(value: unknown): PhoneSignInAccountDto | null {
  const body = record(value);
  const userId = filled(body?.userId);
  if (!body || !userId) return null;
  const picture = filled(body.pictureUrl);
  return {
    userId,
    displayName: text(body.displayName),
    pictureUrl: picture && isPictureUrl(picture) ? picture : null,
    isSelf: body.isSelf === true,
  };
}

function decodeAccountChoice(value: unknown): PhoneSignInAccountChoiceDto | null {
  const body = record(value);
  const token = filled(body?.token);
  const accounts = list(body?.accounts, decodeChoiceAccount);
  return token && accounts && accounts.length > 0 ? { token, accounts } : null;
}

function decodeDeviceConfirmation(value: unknown): DeviceConfirmationDto | null {
  const body = record(value);
  const token = filled(body?.token);
  const expiresAt = filled(body?.expiresAt);
  const contacts = strings(body?.contacts);
  return token && expiresAt && contacts && Number.isFinite(Date.parse(expiresAt))
    ? { token, expiresAt, contacts }
    : null;
}

/** Parses an answer's JSON and unwraps its `data` envelope when it has one; `null` for text that is no object. */
function readAnswer(answer: string): Readonly<Record<string, unknown>> | null {
  let parsed: unknown;
  try {
    parsed = JSON.parse(answer);
  } catch {
    return null;
  }
  const outer = record(parsed);
  return record(outer?.data) ?? outer;
}

/** Reads a phone sign-in's answer: `204` signed in; else an `accountChoice` or a `deviceConfirmation`. */
function decodePhoneSignedIn(answer: string): Decoded<PhoneSignInContinuation | null> {
  if (answer.trim() === '') return ResultExtensions.ok(null);
  const body = readAnswer(answer);
  if (!body) return protocolFailure();
  if (body.accountChoice != null) {
    const choice = decodeAccountChoice(body.accountChoice);
    return choice ? ResultExtensions.ok(choice) : protocolFailure();
  }
  if (body.deviceConfirmation != null) {
    const confirmation = decodeDeviceConfirmation(body.deviceConfirmation);
    return confirmation ? ResultExtensions.ok(confirmation) : protocolFailure();
  }
  return ResultExtensions.ok(null);
}

/** Reads the answer of an account choice's pick: `204` set the session, or a new device's confirmation comes first. */
function decodeChosen(answer: string): Decoded<DeviceConfirmationDto | null> {
  const decoded = decodePhoneSignedIn(answer);
  if (!decoded.ok) return decoded;
  // A choice answering a choice is no sign-in either.
  return decoded.value === null || 'contacts' in decoded.value ? ResultExtensions.ok(decoded.value) : protocolFailure();
}

/** Reads a confirmation poll: `204` signed in (`true`), `status` `pending` waits (`false`). */
function decodeConfirmationPoll(answer: string): Decoded<boolean> {
  if (answer.trim() === '') return ResultExtensions.ok(true);
  const body = readAnswer(answer);
  return body?.status === WaitingConfirmationStatus ? ResultExtensions.ok(false) : protocolFailure();
}

function decodePhone(value: unknown): Decoded<AccountPhoneDto> {
  const body = record(value);
  if (!body) return protocolFailure();
  return ResultExtensions.ok({
    phoneHint: filled(body.phoneHint),
    isConfirmed: body.isConfirmed === true,
    canChange: body.canChange === true,
  });
}

function decodePhoneLink(value: unknown): Decoded<PhoneTelegramLinkDto> {
  const body = record(value);
  return body && isTelegramLink(body.telegramLinkUrl)
    ? ResultExtensions.ok({ telegramLinkUrl: body.telegramLinkUrl })
    : protocolFailure();
}

function decodeTrustedContact(value: unknown): TrustedContactDto | null {
  const body = record(value);
  const userId = filled(body?.userId);
  if (!body || !userId) return null;
  return {
    userId,
    displayName: text(body.displayName),
    phoneHint: filled(body.phoneHint),
    isDeliverable: body.isDeliverable === true,
    createdAt: text(body.createdAt) ?? '',
  };
}

function decodeTrustedContacts(value: unknown): Decoded<TrustedContactsDto> {
  const body = record(value);
  const items = list(body?.items, decodeTrustedContact);
  return body && items ? ResultExtensions.ok({ canRevoke: body.canRevoke === true, items }) : protocolFailure();
}

function decodeTrustedByItem(value: unknown): TrustedByDto | null {
  const body = record(value);
  const userId = filled(body?.userId);
  if (!body || !userId) return null;
  return {
    userId,
    displayName: text(body.displayName),
    createdAt: text(body.createdAt) ?? '',
    canLeave: body.canLeave === true,
  };
}

function decodeTrustedBy(value: unknown): Decoded<ReadonlyArray<TrustedByDto>> {
  const items = list(value, decodeTrustedByItem);
  return items ? ResultExtensions.ok(items) : protocolFailure();
}

function decodeSession(value: unknown): SessionDto | null {
  const body = record(value);
  const id = filled(body?.id);
  if (!body || !id) return null;
  return {
    id,
    createdAt: text(body.createdAt) ?? '',
    lastSeenAt: text(body.lastSeenAt) ?? '',
    expiresAt: text(body.expiresAt) ?? '',
    authenticationMethods: strings(body.authenticationMethods) ?? [],
    ipMasked: filled(body.ipMasked),
    userAgent: filled(body.userAgent),
    isCurrent: body.isCurrent === true,
    trustedContactDisplayName: filled(body.trustedContactDisplayName),
  };
}

function decodeSessions(value: unknown): Decoded<ReadonlyArray<SessionDto>> {
  const sessions = list(value, decodeSession);
  return sessions ? ResultExtensions.ok(sessions) : protocolFailure();
}

function decodeTwoFactorStatus(value: unknown): Decoded<TwoFactorStatusDto> {
  const body = record(value);
  if (!body || typeof body.isEnabled !== 'boolean') return protocolFailure();
  return ResultExtensions.ok({
    isEnabled: body.isEnabled,
    hasAuthenticator: body.hasAuthenticator === true,
    recoveryCodesLeft: typeof body.recoveryCodesLeft === 'number' ? body.recoveryCodesLeft : 0,
    methods: strings(body.methods) ?? [],
    preferredMethod: filled(body.preferredMethod),
  });
}

/** Whether `value` is an authenticator link the page may show: an `otpauth:` URI. */
function isOtpAuthUri(value: unknown): value is string {
  if (typeof value !== 'string' || value === '') return false;
  try {
    return new URL(value).protocol === 'otpauth:';
  } catch {
    return false;
  }
}

function decodeAuthenticatorSetup(value: unknown): Decoded<AuthenticatorSetupDto> {
  const body = record(value);
  const sharedKey = filled(body?.sharedKey);
  return body && sharedKey && isOtpAuthUri(body.authenticatorUri)
    ? ResultExtensions.ok({ sharedKey, authenticatorUri: body.authenticatorUri })
    : protocolFailure();
}

function decodeRecoveryCodes(value: unknown): Decoded<RecoveryCodesDto> {
  const codes = strings(record(value)?.recoveryCodes);
  return codes ? ResultExtensions.ok({ recoveryCodes: codes }) : protocolFailure();
}

/** Keeps the one proof a second-factor change sends: `code` when filled, else `recoveryCode`. */
function proofBody(
  proof: Pick<TwoFactorProofApiRequest, 'code' | 'recoveryCode'> | undefined,
): TwoFactorProofApiRequest {
  const code = proof?.code?.trim();
  if (code) return { code };
  const recoveryCode = proof?.recoveryCode?.trim();
  return recoveryCode ? { recoveryCode } : {};
}

/** Builds a delete-account body: the password, or else the one proof `proofBody` keeps. */
function deleteAccountBody(request: DeleteAccountApiRequest): DeleteAccountApiRequest {
  return request.password ? { password: request.password } : proofBody(request);
}

function decodeRule(value: unknown): SignInRuleDto | null {
  const body = record(value);
  const code = text(body?.code);
  const message = text(body?.message);
  return body && code && message !== null ? { code, params: record(body.params), message } : null;
}

function decodeField(value: unknown): SignInFieldDto | null {
  const body = record(value);
  const name = text(body?.name);
  const kind = text(body?.kind);
  const rules = list(body?.rules, decodeRule);
  return body && name && kind && rules ? { name, kind, countries: strings(body.countries), rules } : null;
}

function decodeMethod(value: unknown): SignInMethodDto | null {
  const body = record(value);
  const id = text(body?.id);
  const fields = list(body?.fields, decodeField);
  if (!body || !id || !fields) return null;
  const passwordRules = body.passwordRules == null ? null : list(body.passwordRules, decodeRule);
  if (body.passwordRules != null && passwordRules === null) return null;
  return { id, channels: strings(body.channels) ?? [], fields, passwordRules };
}

/** What a picture upload accepts when the declaration names nothing: the service's defaults. */
const defaultPictureRules: ProfilePictureRulesDto = {
  acceptedTypes: ['image/jpeg', 'image/png', 'image/webp'],
  maxBytes: 5_242_880,
  minDimension: 256,
  maxDimension: 4096,
};

const profileFieldModes = Object.values(ProfileFieldMode);

/** Reads a profile field mode whatever its case; `off` for anything else. */
function fieldMode(value: unknown): ProfileFieldMode {
  const mode = typeof value === 'string' ? value.toLowerCase() : null;
  return profileFieldModes.find((known) => known === mode) ?? ProfileFieldMode.Off;
}

function positive(value: unknown, fallback: number): number {
  return typeof value === 'number' && Number.isFinite(value) && value > 0 ? value : fallback;
}

function decodePictureRules(value: unknown): ProfilePictureRulesDto {
  const body = record(value);
  const types = strings(body?.acceptedTypes)?.filter((type) => type !== '') ?? [];
  return {
    acceptedTypes: types.length > 0 ? types : [...defaultPictureRules.acceptedTypes],
    maxBytes: positive(body?.maxBytes, defaultPictureRules.maxBytes),
    minDimension: positive(body?.minDimension, defaultPictureRules.minDimension),
    maxDimension: positive(body?.maxDimension, defaultPictureRules.maxDimension),
  };
}

/** Reads what an invitation sign-up asks for; an absent or unknown part asks for nothing, with the default rules. */
function decodeSignUpProfile(value: unknown): SignUpProfileDto {
  const body = record(value);
  return {
    displayName: fieldMode(body?.displayName),
    picture: fieldMode(body?.picture),
    pictureRules: decodePictureRules(body?.pictureRules),
  };
}

function decodeSignInOptions(value: unknown): Decoded<SignInOptionsDto> {
  const body = record(value);
  const brandName = text(body?.brandName);
  const theme = text(body?.theme);
  const methods = list(body?.methods, decodeMethod);
  if (!body || !brandName || !theme || !methods) return protocolFailure();
  const requirements = record(body.requirements);
  return ResultExtensions.ok({
    brandName,
    theme,
    backgroundUrl: text(body.backgroundUrl) || null,
    signUpMode: body.signUpMode === SignUpMode.Open ? SignUpMode.Open : SignUpMode.Invite,
    isPersistenceOffered: body.isPersistenceOffered === true,
    isEmailEnabled: body.isEmailEnabled !== false,
    isTrustedContactSignInEnabled: body.isTrustedContactSignInEnabled === true,
    locale: text(body.locale) ?? 'en',
    locales: strings(body.locales) ?? [],
    methods,
    requirements: {
      isConfirmedEmailRequired: requirements?.isConfirmedEmailRequired === true,
      isConfirmedPhoneNumberRequired: requirements?.isConfirmedPhoneNumberRequired === true,
      isSecondFactorRequired: requirements?.isSecondFactorRequired === true,
    },
    signUpProfile: decodeSignUpProfile(body.signUpProfile),
  });
}

/** Builds an invitation sign-up's multipart body: each profile part only when given. */
function inviteSignUpBody(request: InviteSignUpApiRequest): FormData {
  const body = new FormData();
  if (request.displayName != null) body.append('displayName', request.displayName);
  if (request.verification != null) body.append('verification', request.verification);
  if (request.picture != null) {
    const name = request.picture instanceof File && request.picture.name ? request.picture.name : 'picture';
    body.append('picture', request.picture, name);
  }
  return body;
}

/** Reads a cookie sign-in's answer: `204` signed in; a flagged body holds a password change's ticket. */
function decodeSignedIn(text: string): Decoded<PasswordChangeRequiredDto | null> {
  if (text.trim() === '') return ResultExtensions.ok(null);
  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return protocolFailure();
  }
  const outer = record(parsed);
  const body = record(outer?.data) ?? outer;
  if (body?.isPasswordChangeRequired !== true) return body ? ResultExtensions.ok(null) : protocolFailure();
  if (typeof body.ticket !== 'string' || body.ticket === '') return protocolFailure();
  return ResultExtensions.ok({
    isPasswordChangeRequired: true,
    confirmation: confirmationOf(body.confirmation) ?? PasswordChangeConfirmationType.None,
    ticket: body.ticket,
  });
}

/** Creates a client for the account API at `baseUrl` (same origin by default). */
export function createAccountClient(options: AccountClientOptions = {}): AccountClient {
  const baseUrl = options.baseUrl?.replace(/\/+$/, '') ?? '';
  const credentials = options.credentials ?? (baseUrl ? 'include' : undefined);
  const client = createApiClient({
    baseUrl: `${baseUrl}${AccountRouteConstants.base}`,
    ...(credentials !== undefined ? { credentials } : {}),
    ...(options.fetch !== undefined ? { fetch: options.fetch } : {}),
  });
  const signInQuery = (clientId?: string | null) => ({
    [AccountRouteConstants.useCookiesParameter]: true,
    ...(clientId ? { [AccountRouteConstants.clientIdParameter]: clientId } : {}),
  });
  const send = (path: string, body: unknown, signal?: AbortSignal) =>
    client.post(path, { body, response: 'empty', signal });
  const clientQuery = (clientId?: string | null) =>
    clientId ? { [AccountRouteConstants.clientIdParameter]: clientId } : {};

  return {
    getSignInOptions: ({ clientId, locale, signal } = {}) =>
      client.get(AccountRouteConstants.signInOptions, {
        query: {
          ...(clientId ? { [AccountRouteConstants.clientIdParameter]: clientId } : {}),
          ...(locale ? { [AccountRouteConstants.localeParameter]: locale } : {}),
        },
        signal,
        decode: decodeSignInOptions,
      }),
    signUp: (request, signal) =>
      client.post(AccountRouteConstants.signUp, { body: request, signal, decode: decodeSignedUp }),
    getInvitation: (token, signal) =>
      client.get(`${AccountRouteConstants.invitations}/${encodeURIComponent(token)}`, {
        signal,
        decode: decodeInvitation,
      }),
    acceptInvitation: (token, signal) =>
      client.post(`${AccountRouteConstants.invitations}/${encodeURIComponent(token)}/accept`, {
        response: 'empty',
        signal,
      }),
    startInviteSignUp: (token, request, { clientId, signal } = {}) =>
      client.post(
        `${AccountRouteConstants.invitations}/${encodeURIComponent(token)}${AccountRouteConstants.invitationSignUp}`,
        { query: clientQuery(clientId), body: inviteSignUpBody(request), signal, decode: decodeInviteSignUpStarted },
      ),
    getInviteSignUpStatus: ({ clientId, signal } = {}) =>
      client.get(AccountRouteConstants.invitationSignUpStatus, {
        query: clientQuery(clientId),
        signal,
        decode: decodeInviteSignUpStatus,
      }),
    verifyInviteSignUp: (request, { clientId, signal } = {}) =>
      client.post(AccountRouteConstants.invitationSignUpVerify, {
        query: clientQuery(clientId),
        body: request,
        response: 'empty',
        signal,
      }),
    async signIn(request, { clientId, signal } = {}) {
      const answered = await client.post(AccountRouteConstants.signIn, {
        query: signInQuery(clientId),
        body: request,
        response: 'text',
        signal,
      });
      return answered.ok ? decodeSignedIn(answered.value) : answered;
    },
    async signInWithSecondFactor(request, { clientId, signal } = {}) {
      const answered = await client.post(AccountRouteConstants.signInTwoFactor, {
        query: signInQuery(clientId),
        body: request,
        response: 'text',
        signal,
      });
      return answered.ok ? decodeSignedIn(answered.value) : answered;
    },
    confirmEmail: (request, signal) => send(AccountRouteConstants.confirmEmail, request, signal),
    resendConfirmationEmail: (request, signal) => send(AccountRouteConstants.resendConfirmationEmail, request, signal),
    forgotPassword: (request, signal) => send(AccountRouteConstants.forgotPassword, request, signal),
    resetPassword: (request, signal) => send(AccountRouteConstants.resetPassword, request, signal),
    getAccountInfo: (signal) => client.get(AccountRouteConstants.manageInfo, { signal, decode: decodeAccountInfo }),
    startPasswordChange: (request, signal) =>
      client.post(AccountRouteConstants.managePasswordConfirmation, {
        body: request ?? {},
        signal,
        decode: decodeConfirmation,
      }),
    changePassword: (request, signal) => send(AccountRouteConstants.managePassword, request, signal),
    changePasswordWithLink: (request, signal) => send(AccountRouteConstants.passwordChange, request, signal),
    sendPhoneSignInCode: (request, signal) =>
      client.post(AccountRouteConstants.phoneSignInSend, { body: request, signal, decode: decodeCodeSent }),
    getPhoneSignInTargets: (request, signal) =>
      client.post(AccountRouteConstants.phoneSignInTargets, { body: request, signal, decode: decodeTargets }),
    async signInWithPhone(request, { clientId, signal } = {}) {
      const answered = await client.post(AccountRouteConstants.phoneSignIn, {
        query: signInQuery(clientId),
        body: request,
        response: 'text',
        signal,
      });
      return answered.ok ? decodePhoneSignedIn(answered.value) : answered;
    },
    async choosePhoneSignInAccount(request, { clientId, signal } = {}) {
      const answered = await client.post(AccountRouteConstants.phoneSignInChoose, {
        query: signInQuery(clientId),
        body: request,
        response: 'text',
        signal,
      });
      return answered.ok ? decodeChosen(answered.value) : answered;
    },
    async confirmPhoneSignIn(request, { clientId, signal } = {}) {
      const answered = await client.post(AccountRouteConstants.phoneSignInConfirmation, {
        query: signInQuery(clientId),
        body: request,
        response: 'text',
        signal,
      });
      return answered.ok ? decodeConfirmationPoll(answered.value) : answered;
    },
    getPhone: (signal) => client.get(AccountRouteConstants.managePhone, { signal, decode: decodePhone }),
    createPhoneTelegramLink: (signal) =>
      client.post(AccountRouteConstants.managePhoneTelegramLink, { signal, decode: decodePhoneLink }),
    getTrustedContacts: (signal) =>
      client.get(AccountRouteConstants.manageTrustedContacts, { signal, decode: decodeTrustedContacts }),
    revokeTrustedContact: (userId, signal) =>
      client.delete(`${AccountRouteConstants.manageTrustedContacts}/${encodeURIComponent(userId)}`, {
        response: 'empty',
        signal,
      }),
    getTrustedBy: (signal) => client.get(AccountRouteConstants.manageTrustedBy, { signal, decode: decodeTrustedBy }),
    leaveTrustedContact: (userId, signal) =>
      client.delete(`${AccountRouteConstants.manageTrustedBy}/${encodeURIComponent(userId)}`, {
        response: 'empty',
        signal,
      }),
    getSessions: (signal) => client.get(AccountRouteConstants.manageSessions, { signal, decode: decodeSessions }),
    getTwoFactor: (signal) =>
      client.get(AccountRouteConstants.manageTwoFactor, { signal, decode: decodeTwoFactorStatus }),
    resetAuthenticator: (proof, signal) =>
      client.post(AccountRouteConstants.manageTwoFactorAuthenticator, {
        body: proofBody(proof),
        signal,
        decode: decodeAuthenticatorSetup,
      }),
    enableTwoFactor: (request, signal) =>
      client.post(AccountRouteConstants.manageTwoFactorEnable, {
        body: { code: request.code.trim(), ...(request.password ? { password: request.password } : {}) },
        signal,
        decode: decodeRecoveryCodes,
      }),
    disableTwoFactor: (proof, signal) =>
      client.post(AccountRouteConstants.manageTwoFactorDisable, { body: proofBody(proof), response: 'empty', signal }),
    regenerateRecoveryCodes: (proof, signal) =>
      client.post(AccountRouteConstants.manageTwoFactorRecoveryCodes, {
        body: proofBody(proof),
        signal,
        decode: decodeRecoveryCodes,
      }),
    deleteAccount: (request, signal) =>
      client.post(AccountRouteConstants.manageDeleteAccount, {
        body: deleteAccountBody(request),
        response: 'empty',
        signal,
      }),
    signOut: (signal) => client.post(AccountRouteConstants.signOut, { response: 'empty', signal }),
  };
}
