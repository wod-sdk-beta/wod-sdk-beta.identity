import { describe, expect, it } from 'vitest';
import { isReauthenticationRequired } from '../src/kit';
import { fakeAccountApi, noContent, problem } from './FakeAccountApi';

const setup = {
  sharedKey: 'JBSWY3DPEHPK3PXP',
  authenticatorUri: 'otpauth://totp/Identity:ann?secret=JBSWY3DPEHPK3PXP',
};
const codes = { recoveryCodes: ['AAAA-1111', 'BBBB-2222'] };
const reauthenticationRequired = () =>
  problem(403, 'Confirm it is you, with a two-factor code or by signing in again, to continue.', {
    identityCode: 'ReauthenticationRequired',
  });

describe('two-factor in the account client', () => {
  it('reads the account two-factor state', async () => {
    const { client, received } = fakeAccountApi({
      'GET /manage/2fa': () =>
        Response.json({
          data: {
            isEnabled: true,
            hasAuthenticator: true,
            recoveryCodesLeft: 7,
            methods: ['authenticator'],
            preferredMethod: null,
          },
        }),
    });

    expect(await client.getTwoFactor()).toEqual({
      ok: true,
      value: {
        isEnabled: true,
        hasAuthenticator: true,
        recoveryCodesLeft: 7,
        methods: ['authenticator'],
        preferredMethod: null,
      },
    });
    expect(received[0]?.url.pathname).toBe('/api/account/manage/2fa');
  });

  it('refuses a state with no isEnabled flag', async () => {
    const { client } = fakeAccountApi({ 'GET /manage/2fa': () => Response.json({ data: { hasAuthenticator: true } }) });

    const result = await client.getTwoFactor();

    expect(result.ok).toBe(false);
  });

  it.each([
    ['an authenticator code', { code: ' 123456 ' }, { code: '123456' }],
    ['a recovery code', { recoveryCode: 'ABCD-EFGH' }, { recoveryCode: 'ABCD-EFGH' }],
    ['the code, when both are given', { code: '123456', recoveryCode: 'ABCD-EFGH' }, { code: '123456' }],
    [
      'the recovery code, when the code is blank',
      { code: '  ', recoveryCode: 'ABCD-EFGH' },
      { recoveryCode: 'ABCD-EFGH' },
    ],
    ['nothing, with no proof', undefined, {}],
  ])('sends %s with an authenticator reset, and keeps the new key pending', async (_case, proof, body) => {
    const { client, received } = fakeAccountApi({
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
    });

    const result = await client.resetAuthenticator(proof);

    expect(result).toEqual({ ok: true, value: setup });
    expect(received[0]?.body).toEqual(body);
  });

  it('refuses an authenticator link that is not an otpauth URI', async () => {
    const { client } = fakeAccountApi({
      'POST /manage/2fa/authenticator': () =>
        Response.json({ data: { sharedKey: 'JBSWY3DPEHPK3PXP', authenticatorUri: 'javascript:alert(1)' } }),
    });

    const result = await client.resetAuthenticator({ code: '123456' });

    expect(result.ok).toBe(false);
  });

  it('verifies a code from the new key at enable and reads the fresh recovery codes', async () => {
    const { client, received } = fakeAccountApi({ 'POST /manage/2fa/enable': () => Response.json({ data: codes }) });

    expect(await client.enableTwoFactor({ code: ' 654321 ' })).toEqual({ ok: true, value: codes });
    expect(received[0]?.body).toEqual({ code: '654321' });
  });

  it('sends the password with enable while two-factor is off, and none when there is none', async () => {
    const { client, received } = fakeAccountApi({ 'POST /manage/2fa/enable': () => Response.json({ data: codes }) });

    await client.enableTwoFactor({ code: '654321', password: ' secret pass ' });
    await client.enableTwoFactor({ code: '654321' });

    expect(received.map((request) => request.body)).toEqual([
      { code: '654321', password: ' secret pass ' },
      { code: '654321' },
    ]);
  });

  it('sends the proof with disable and regenerate', async () => {
    const { client, received } = fakeAccountApi({
      'POST /manage/2fa/disable': noContent,
      'POST /manage/2fa/recovery-codes': () => Response.json({ data: codes }),
    });

    expect(await client.disableTwoFactor({ code: '123456' })).toEqual({ ok: true, value: undefined });
    expect(await client.regenerateRecoveryCodes({ recoveryCode: 'ABCD-EFGH' })).toEqual({ ok: true, value: codes });
    expect(received.map((request) => [request.url.pathname, request.body])).toEqual([
      ['/api/account/manage/2fa/disable', { code: '123456' }],
      ['/api/account/manage/2fa/recovery-codes', { recoveryCode: 'ABCD-EFGH' }],
    ]);
  });

  it('names a refused proof by its identityCode', async () => {
    const { client } = fakeAccountApi({ 'POST /manage/2fa/disable': reauthenticationRequired });

    const result = await client.disableTwoFactor({});

    expect(result.ok).toBe(false);
    if (!result.ok) expect(isReauthenticationRequired(result.failure)).toBe(true);
  });

  it.each([
    ['the password', { password: 'secret' }, { password: 'secret' }],
    ['a code, for a passwordless account', { code: '123456' }, { code: '123456' }],
    ['a recovery code, for a passwordless account', { recoveryCode: 'ABCD-EFGH' }, { recoveryCode: 'ABCD-EFGH' }],
    ['no proof, for a session signed in moments ago', {}, {}],
    ['the password alone, when a code comes too', { password: 'secret', code: '123456' }, { password: 'secret' }],
  ])('sends %s with delete-account', async (_case, request, body) => {
    const { client, received } = fakeAccountApi({ 'POST /manage/delete-account': noContent });

    expect(await client.deleteAccount(request)).toEqual({ ok: true, value: undefined });
    expect(received[0]?.url.pathname).toBe('/api/account/manage/delete-account');
    expect(received[0]?.body).toEqual(body);
  });

  it('reads the reauthentication request of a delete-account with no proof to give', async () => {
    const { client } = fakeAccountApi({ 'POST /manage/delete-account': reauthenticationRequired });

    const result = await client.deleteAccount({});

    expect(result.ok).toBe(false);
    if (!result.ok) {
      expect(result.failure.status).toBe(403);
      expect(isReauthenticationRequired(result.failure)).toBe(true);
    }
  });
});
