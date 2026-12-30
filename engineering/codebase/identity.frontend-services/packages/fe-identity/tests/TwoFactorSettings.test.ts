import { flushPromises } from '@vue/test-utils';
import type { FakeRequest } from '@wod-sdk-beta/fe/testing';
import { describe, expect, it } from 'vitest';
import { TwoFactorSettings } from '../src/kit';
import { fakeAccountApi, noContent, problem } from './FakeAccountApi';
import { button, held, render } from './Mounting';

const setup = {
  sharedKey: 'JBSWY3DPEHPK3PXP',
  authenticatorUri: 'otpauth://totp/Identity:ann?secret=JBSWY3DPEHPK3PXP',
};
const codes = { recoveryCodes: ['AAAA-1111', 'BBBB-2222'] };
const on = { isEnabled: true, hasAuthenticator: true, recoveryCodesLeft: 7, methods: ['authenticator'] };
const off = { isEnabled: false, hasAuthenticator: false, recoveryCodesLeft: 0, methods: [] };

const withCode =
  (identityCode: string, status = 403) =>
  () =>
    problem(status, 'Refused.', { identityCode });

/** Mounts the block over the states answered in turn, the last one repeating. */
async function mountBlock(
  states: ReadonlyArray<Record<string, unknown>>,
  answers: Record<string, (request: FakeRequest) => Response> = {},
) {
  const queue = [...states];
  const api = fakeAccountApi({
    'GET /manage/2fa': () => Response.json({ data: queue.length > 1 ? queue.shift() : queue[0] }),
    ...answers,
  });
  const wrapper = render(TwoFactorSettings, { props: { client: api.client } });
  await flushPromises();
  return { ...api, wrapper };
}

const writes = (received: ReadonlyArray<FakeRequest>) =>
  received
    .filter((request) => request.method === 'POST')
    .map((request) => [request.url.pathname.replace('/api/account', ''), request.body]);

async function submit(wrapper: ReturnType<typeof render>, field: string, value: string) {
  await wrapper.get(`input[name="${field}"]`).setValue(value);
  await wrapper.get('form').trigger('submit');
  await flushPromises();
}

describe('two-factor settings', () => {
  it('replaces the authenticator: asks for the current code first, then keeps the new key pending until a code from it verifies', async () => {
    const { wrapper, received } = await mountBlock([on, { ...on, recoveryCodesLeft: 10 }], {
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
      'POST /manage/2fa/enable': () => Response.json({ data: codes }),
    });

    expect(wrapper.text()).toContain('Two-factor authentication is on. Recovery codes left: 7');
    await button(wrapper, 'Replace the authenticator').trigger('click');
    expect(wrapper.text()).toContain('Enter the code from your authenticator app to continue.');
    expect(writes(received)).toEqual([]);

    await submit(wrapper, 'code', '123456');
    expect(writes(received)).toEqual([['/manage/2fa/authenticator', { code: '123456' }]]);
    expect(wrapper.get('code').text()).toBe(setup.sharedKey);
    expect(wrapper.find('input[name="password"]').exists()).toBe(false);
    expect(wrapper.get(`a[href="${setup.authenticatorUri}"]`).text()).toBe('Open in your authenticator app');
    expect(wrapper.text()).toContain(
      'Your current authenticator keeps working until you enter a code from the new key below.',
    );
    expect(wrapper.emitted('changed')).toBeUndefined();

    await submit(wrapper, 'code', '654321');
    expect(writes(received)).toEqual([
      ['/manage/2fa/authenticator', { code: '123456' }],
      ['/manage/2fa/enable', { code: '654321' }],
    ]);
    expect(wrapper.findAll('li').map((item) => item.text())).toEqual(codes.recoveryCodes);
    expect(wrapper.text()).toContain('they are shown only now');
    expect(wrapper.emitted('changed')).toEqual([
      [{ ...on, recoveryCodesLeft: 10, hasAuthenticator: true, preferredMethod: null }],
    ]);

    await button(wrapper, 'I saved the codes').trigger('click');
    expect(wrapper.find('li').exists()).toBe(false);
    expect(wrapper.text()).toContain('Recovery codes left: 10');
  });

  it('turns two-factor off with a recovery code', async () => {
    const { wrapper, received } = await mountBlock([on, off], { 'POST /manage/2fa/disable': noContent });

    await button(wrapper, 'Turn off').trigger('click');
    await button(wrapper, 'Use a recovery code').trigger('click');
    await submit(wrapper, 'recoveryCode', ' ABCD-EFGH ');

    expect(writes(received)).toEqual([['/manage/2fa/disable', { recoveryCode: 'ABCD-EFGH' }]]);
    expect(wrapper.text()).toContain('Two-factor authentication is off.');
    expect(wrapper.text()).toContain('Set up an authenticator');
  });

  it('replaces the recovery codes with the code asked for, and shows the new ones once', async () => {
    const { wrapper, received } = await mountBlock([on], {
      'POST /manage/2fa/recovery-codes': () => Response.json({ data: codes }),
    });

    await button(wrapper, 'New recovery codes').trigger('click');
    await submit(wrapper, 'code', '123456');

    expect(writes(received)).toEqual([['/manage/2fa/recovery-codes', { code: '123456' }]]);
    expect(wrapper.findAll('li').map((item) => item.text())).toEqual(codes.recoveryCodes);
  });

  it.each([
    ['InvalidAuthenticatorCode', 403, 'That code is wrong or was already used. Wait for the next code'],
    ['InvalidRecoveryCode', 403, 'That recovery code is wrong or was already used.'],
    [
      'ReauthenticationRequired',
      403,
      'Confirm it is you first: enter a code from your authenticator app, or a recovery code.',
    ],
    ['LockedOut', 429, 'Too many wrong codes. The account is locked for a while; try again later.'],
  ])('says what a refused %s means and keeps the typed code', async (identityCode, status, message) => {
    const { wrapper, received } = await mountBlock([on], {
      'POST /manage/2fa/disable': withCode(identityCode, status),
    });

    await button(wrapper, 'Turn off').trigger('click');
    await submit(wrapper, 'code', '111111');

    expect(wrapper.text()).toContain(message);
    expect((wrapper.get('input[name="code"]').element as HTMLInputElement).value).toBe('111111');
    expect(writes(received)).toEqual([['/manage/2fa/disable', { code: '111111' }]]);
    expect(wrapper.text()).toContain('Enter the code from your authenticator app to continue.');
  });

  it('sets up the first authenticator with no proof, and says a code that does not match the new key', async () => {
    const answers = [withCode('InvalidAuthenticatorCode')(), Response.json({ data: codes })];
    const { wrapper, received } = await mountBlock([off, on], {
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
      'POST /manage/2fa/enable': () => answers.shift()!,
    });

    await button(wrapper, 'Set up an authenticator').trigger('click');
    await flushPromises();
    expect(writes(received)).toEqual([['/manage/2fa/authenticator', {}]]);
    expect(wrapper.text()).not.toContain('Your current authenticator keeps working');

    await submit(wrapper, 'code', '000000');
    expect(wrapper.text()).toContain('That code does not match the new key.');
    expect((wrapper.get('input[name="code"]').element as HTMLInputElement).value).toBe('000000');

    await submit(wrapper, 'code', '654321');
    expect(wrapper.findAll('li').map((item) => item.text())).toEqual(codes.recoveryCodes);
  });

  it('asks the account password with the first code, and says a wrong one without losing what was typed', async () => {
    const answers = [withCode('PasswordMismatch')(), Response.json({ data: codes })];
    const { wrapper, received } = await mountBlock([off, on], {
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
      'POST /manage/2fa/enable': () => answers.shift()!,
    });

    await button(wrapper, 'Set up an authenticator').trigger('click');
    await flushPromises();
    await wrapper.get('input[name="password"]').setValue('wrong pass');
    await submit(wrapper, 'code', '654321');

    expect(wrapper.text()).toContain('That password is wrong.');
    expect((wrapper.get('input[name="password"]').element as HTMLInputElement).value).toBe('wrong pass');
    expect(writes(received).at(-1)).toEqual(['/manage/2fa/enable', { code: '654321', password: 'wrong pass' }]);

    await wrapper.get('input[name="password"]').setValue('right pass');
    await submit(wrapper, 'code', '654321');
    expect(writes(received).at(-1)).toEqual(['/manage/2fa/enable', { code: '654321', password: 'right pass' }]);
    expect(wrapper.findAll('li').map((item) => item.text())).toEqual(codes.recoveryCodes);
  });

  it('offers a fresh sign-in when the account has no password to ask', async () => {
    const { wrapper } = await mountBlock([off], {
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
      'POST /manage/2fa/enable': withCode('ReauthenticationRequired'),
    });

    await button(wrapper, 'Set up an authenticator').trigger('click');
    await flushPromises();
    await submit(wrapper, 'code', '654321');

    expect(wrapper.text()).toContain('This account has no password. Sign in again');
    expect(wrapper.emitted('signInRequired')).toBeUndefined();
    await button(wrapper, 'Sign in again').trigger('click');
    expect(wrapper.emitted('signInRequired')).toEqual([[]]);
  });

  it('asks for the proof when the service says two-factor is on although the block showed it off', async () => {
    const { wrapper, received } = await mountBlock([off, on], {
      'POST /manage/2fa/authenticator': (request) =>
        (request.body as { code?: string }).code
          ? Response.json({ data: setup })
          : withCode('ReauthenticationRequired')(),
    });

    await button(wrapper, 'Set up an authenticator').trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('Two-factor authentication is already on for this account.');
    expect(wrapper.find('input[name="code"]').exists()).toBe(true);
    expect(wrapper.emitted('changed')).toBeUndefined();
    await submit(wrapper, 'code', '123456');
    expect(writes(received)).toEqual([
      ['/manage/2fa/authenticator', {}],
      ['/manage/2fa/authenticator', { code: '123456' }],
    ]);
    expect(wrapper.get('code').text()).toBe(setup.sharedKey);
  });

  it('cancels a pending key and a proof form without a change', async () => {
    const { wrapper, received } = await mountBlock([on]);

    await button(wrapper, 'Replace the authenticator').trigger('click');
    await button(wrapper, 'Cancel').trigger('click');

    expect(wrapper.text()).toContain('Recovery codes left: 7');
    expect(writes(received)).toEqual([]);
  });

  it('renders nothing while the service has no two-factor route', async () => {
    const api = fakeAccountApi({});
    const wrapper = render(TwoFactorSettings, { props: { client: api.client } });
    await flushPromises();

    expect(wrapper.find('section').exists()).toBe(false);
  });
});

describe('two-factor settings reading the state again', () => {
  /** Mounts the block over `reads`, one answer for each read of the state, with `answers` over accepted changes. */
  async function mountReads(
    reads: Array<() => Response | Promise<Response>>,
    answers: Record<string, (request: FakeRequest) => Response> = {},
  ) {
    const api = fakeAccountApi({
      'GET /manage/2fa': () => reads.shift()!(),
      'POST /manage/2fa/authenticator': () => Response.json({ data: setup }),
      'POST /manage/2fa/enable': () => Response.json({ data: codes }),
      'POST /manage/2fa/recovery-codes': () => Response.json({ data: codes }),
      'POST /manage/2fa/disable': noContent,
      ...answers,
    });
    const wrapper = render(TwoFactorSettings, { props: { client: api.client } });
    await flushPromises();
    return { ...api, wrapper };
  }

  const state = (data: Record<string, unknown>) => () => Response.json({ data });
  const unreadable = () => problem(500, 'The state could not be read.');
  const alerts = (wrapper: ReturnType<typeof render>) => wrapper.findAll('[role="alert"]').map((alert) => alert.text());
  const buttons = (wrapper: ReturnType<typeof render>) => wrapper.findAll('button').map((found) => found.text());
  const onActions = ['Replace the authenticator', 'New recovery codes', 'Turn off'];

  async function press(wrapper: ReturnType<typeof render>, text: string) {
    await button(wrapper, text).trigger('click');
    await flushPromises();
  }

  async function newCodes(wrapper: ReturnType<typeof render>) {
    await press(wrapper, 'New recovery codes');
    await submit(wrapper, 'code', '123456');
  }

  it('tells the host the newest state alone when a change lands before the read of the last one did', async () => {
    const slow = held(state(on));
    const { wrapper } = await mountReads([state(on), slow.answer, state(off)]);

    await press(wrapper, 'Replace the authenticator');
    await submit(wrapper, 'code', '123456');
    await submit(wrapper, 'code', '654321');
    await press(wrapper, 'I saved the codes');
    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');
    slow.release();
    await flushPromises();

    expect(wrapper.emitted('changed')).toEqual([[{ ...off, preferredMethod: null }]]);
  });

  it('tells the host nothing when the state cannot be read after a change', async () => {
    const { wrapper } = await mountReads([state(off), unreadable]);

    await press(wrapper, 'Set up an authenticator');
    await submit(wrapper, 'code', '654321');

    expect(wrapper.findAll('li').map((item) => item.text())).toEqual(codes.recoveryCodes);
    expect(alerts(wrapper)).toContain('The state could not be read.');
    expect(wrapper.emitted('changed')).toBeUndefined();
  });

  it('keeps the alert of a failed read until the next one settles', async () => {
    const next = held(state({ ...on, recoveryCodesLeft: 10 }));
    const { wrapper } = await mountReads([state(on), unreadable, next.answer]);

    await newCodes(wrapper);
    await press(wrapper, 'I saved the codes');
    expect(alerts(wrapper)).toEqual(['The state could not be read.']);
    expect(wrapper.text()).not.toContain('Recovery codes left');
    await newCodes(wrapper);
    expect(alerts(wrapper)).toContain('The state could not be read.');
    await press(wrapper, 'I saved the codes');
    expect(wrapper.text()).not.toContain('Recovery codes left');

    next.release();
    await flushPromises();

    expect(alerts(wrapper)).not.toContain('The state could not be read.');
    expect(wrapper.text()).toContain('Recovery codes left: 10');
  });

  it('does not say two-factor is on beside a failed read after turning it off', async () => {
    const { wrapper } = await mountReads([state(on), unreadable]);

    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');

    expect(wrapper.text()).toContain('Two-factor authentication is off.');
    expect(alerts(wrapper)).toContain('The state could not be read.');
    expect(wrapper.text()).not.toContain('Two-factor authentication is on.');
  });

  it('does not say two-factor is off beside a failed read after turning it on', async () => {
    const { wrapper } = await mountReads([state(off), unreadable]);

    await press(wrapper, 'Set up an authenticator');
    await submit(wrapper, 'code', '654321');
    await press(wrapper, 'I saved the codes');

    expect(alerts(wrapper)).toEqual(['The state could not be read.']);
    expect(wrapper.text()).not.toContain('Add a second step to sign-in');
    expect(buttons(wrapper)).toEqual(onActions);
  });

  it('offers setup again beside a failed read after turning it off, asking the password with the code', async () => {
    const { wrapper, received } = await mountReads([state(on), unreadable, unreadable]);

    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');
    expect(alerts(wrapper)).toContain('The state could not be read.');
    expect(wrapper.text()).toContain('Two-factor authentication is off.');
    expect(buttons(wrapper)).toEqual(['Set up an authenticator']);

    await press(wrapper, 'Set up an authenticator');
    expect(wrapper.text()).not.toContain('Your current authenticator keeps working');
    await wrapper.get('input[name="password"]').setValue('right pass');
    await submit(wrapper, 'code', '654321');
    expect(writes(received).at(-1)).toEqual(['/manage/2fa/enable', { code: '654321', password: 'right pass' }]);
  });

  it('follows an accepted change while its read runs, quoting no count from the state read before it', async () => {
    const next = held(state({ ...on, recoveryCodesLeft: 10 }));
    const { wrapper } = await mountReads([state(off), next.answer]);

    await press(wrapper, 'Set up an authenticator');
    await submit(wrapper, 'code', '654321');
    await press(wrapper, 'I saved the codes');
    expect(buttons(wrapper)).toEqual(onActions);
    expect(wrapper.text()).not.toContain('Recovery codes left');

    next.release();
    await flushPromises();
    expect(wrapper.text()).toContain('Recovery codes left: 10');
  });

  it('opens no proof form from a state read before it was turned off', async () => {
    const { wrapper } = await mountReads([state(on), unreadable, unreadable], {
      'POST /manage/2fa/authenticator': withCode('ReauthenticationRequired'),
    });

    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');
    await press(wrapper, 'Set up an authenticator');

    expect(wrapper.find('form').exists()).toBe(false);
    expect(alerts(wrapper)).toContain('Refused.');
  });

  it('tells the host once through the read that replaces the one a change started', async () => {
    const slow = held(state(off));
    const { wrapper } = await mountReads([state(on), slow.answer, state(on)], {
      'POST /manage/2fa/authenticator': withCode('ReauthenticationRequired'),
    });

    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');
    await press(wrapper, 'Set up an authenticator');
    slow.release();
    await flushPromises();

    expect(wrapper.emitted('changed')).toEqual([[{ ...on, preferredMethod: null }]]);
  });

  it('tells the host of a change through the next read that succeeds, after one that failed', async () => {
    const { wrapper } = await mountReads([state(on), unreadable, state(on)], {
      'POST /manage/2fa/authenticator': withCode('ReauthenticationRequired'),
    });

    await press(wrapper, 'Turn off');
    await submit(wrapper, 'code', '111222');
    expect(wrapper.emitted('changed')).toBeUndefined();
    await press(wrapper, 'Set up an authenticator');

    expect(wrapper.emitted('changed')).toEqual([[{ ...on, preferredMethod: null }]]);
  });
});
