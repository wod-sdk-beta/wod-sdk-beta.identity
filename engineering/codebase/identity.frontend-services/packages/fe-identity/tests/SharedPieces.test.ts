import { flushPromises } from '@vue/test-utils';
import { createFakeFetch, type FakeRequest } from '@wod-sdk-beta/fe/testing';
import { describe, expect, it, vi } from 'vitest';
import { createOrganizationClient } from '../src/admin';
import type { SignUpProfileDto } from '../src/contracts';
import {
  ChangePasswordForm,
  createAccountClient,
  InviteSignUpForm,
  PasswordSignIn,
  PhoneCodeSignIn,
  PhoneSettings,
  SignUpForm,
  TwoFactorSettings,
} from '../src/kit';
import { fakeAccountApi, noContent, problem } from './FakeAccountApi';
import { button, render } from './Mounting';

// What a person sees and the service receives where the kit leans on the fe sdk.

type Wrapper = ReturnType<typeof render>;

async function type(wrapper: Wrapper, name: string, value: string) {
  await wrapper.get(`input[name="${name}"]`).setValue(value);
}

async function submit(wrapper: Wrapper) {
  await wrapper.get('form').trigger('submit');
  await flushPromises();
}

const sent = (received: ReadonlyArray<FakeRequest>) =>
  received
    .filter((request) => request.method === 'POST')
    .map((request) => [request.url.pathname.replace('/api/account', ''), request.body]);

/** The message shown under the input named `name`, found through the input's `aria-describedby`. */
function errorUnder(wrapper: Wrapper, name: string) {
  const ids = wrapper.get(`input[name="${name}"]`).attributes('aria-describedby')?.split(' ') ?? [];
  const id = ids.find((candidate) => candidate.endsWith('-error'));
  return id ? wrapper.get(`[id="${id}"]`).text() : null;
}

/** The accessible name of the radio group: the element that labels it, else its own legend. */
function groupName(wrapper: Wrapper) {
  const group = wrapper.get('[role="radiogroup"]');
  const labelledBy = group.attributes('aria-labelledby');
  return labelledBy ? wrapper.get(`[id="${labelledBy}"]`).text() : group.get('legend').text();
}

const challenge = () =>
  problem(401, 'Enter your two-factor code.', {
    identityCode: 'TwoFactorRequired',
    twoFactorMethod: 'authenticator',
    twoFactorMethods: ['authenticator', 'email'],
    userId: 'u1',
    twoFactorTicket: 'tk-2fa',
  });

async function reachSecondFactor() {
  const api = fakeAccountApi({ 'POST /sign-in': challenge, 'POST /sign-in/two-factor': noContent });
  const wrapper = render(PasswordSignIn, { props: { client: api.client } });
  await type(wrapper, 'identifier', 'ann@example.test');
  await type(wrapper, 'password', 'old-password');
  await submit(wrapper);
  return { ...api, wrapper };
}

describe('a service origin ending in a slash', () => {
  it('doubles none: each client trims it before adding its route base, which the sdk client cannot', async () => {
    const { fetch, requests } = createFakeFetch({});
    const options = { baseUrl: 'https://identity.example.test/', fetch };

    await createAccountClient(options).getSessions();
    await createOrganizationClient(options).listMembers('o1');

    expect(requests.map((request) => request.url.pathname)).toEqual([
      '/api/account/manage/sessions',
      '/api/organizations/o1/members',
    ]);
  });
});

describe('a failed request', () => {
  it('shows the problem detail in one alert', async () => {
    const { client } = fakeAccountApi({ 'GET /manage/2fa': () => problem(500, 'The store is down.') });
    const wrapper = render(TwoFactorSettings, { props: { client } });
    await flushPromises();

    expect(wrapper.findAll('[role="alert"]').map((alert) => alert.text())).toEqual(['The store is down.']);
  });

  it('shows the same safe words for a service that cannot be reached, and no alert before it fails', async () => {
    const { client, fetch } = fakeAccountApi({});
    fetch.mockImplementation(async () => {
      throw new TypeError('secret socket text');
    });
    const wrapper = render(PasswordSignIn, { props: { client } });
    expect(wrapper.find('[role="alert"]').exists()).toBe(false);

    await type(wrapper, 'identifier', 'ann@example.test');
    await type(wrapper, 'password', 'old-password');
    await submit(wrapper);

    const alerts = wrapper.findAll('[role="alert"]').map((alert) => alert.text());
    expect(alerts).toEqual(['The operation is unavailable.']);
  });
});

describe('a value of spaces', () => {
  it('is a password like any other on sign-up', async () => {
    const { client, received } = fakeAccountApi({ 'POST /sign-up': () => Response.json({ data: { userId: 'u1' } }) });
    const wrapper = render(SignUpForm, { props: { client } });

    await type(wrapper, 'email', 'ann@example.test');
    await type(wrapper, 'password', '        ');
    await submit(wrapper);

    expect(sent(received)).toEqual([['/sign-up', { email: 'ann@example.test', password: '        ' }]]);
  });

  it('is no email, and an empty email is required', async () => {
    const { client, received } = fakeAccountApi({});
    const wrapper = render(SignUpForm, { props: { client } });
    await type(wrapper, 'password', 'a-long-password');

    await submit(wrapper);
    expect(errorUnder(wrapper, 'email')).toBe('is required');

    await type(wrapper, 'email', '   ');
    await submit(wrapper);
    expect(errorUnder(wrapper, 'email')).toBe('is required');
    expect(received).toHaveLength(0);
  });

  it('is sent as the current password of a change', async () => {
    const { client, received } = fakeAccountApi({
      'POST /manage/password/confirmation': () => Response.json({ data: { confirmation: 'None', isSent: false } }),
      'POST /manage/password': noContent,
    });
    const wrapper = render(ChangePasswordForm, { props: { client } });
    await button(wrapper, 'Change the password').trigger('click');
    await flushPromises();

    await type(wrapper, 'currentPassword', '   ');
    await type(wrapper, 'newPassword', 'a-new-long-password');
    await submit(wrapper);

    expect(sent(received)[1]).toEqual([
      '/manage/password',
      { currentPassword: '   ', newPassword: 'a-new-long-password' },
    ]);
  });

  it('reaches the service as an empty code of a password change', async () => {
    const { client, received } = fakeAccountApi({
      'POST /manage/password/confirmation': () => Response.json({ data: { confirmation: 'Code', isSent: true } }),
      'POST /manage/password': noContent,
    });
    const wrapper = render(ChangePasswordForm, { props: { client, ticket: 'tk', confirmation: 'Code' } });
    await flushPromises();

    await type(wrapper, 'newPassword', 'a-new-long-password');
    await type(wrapper, 'code', '   ');
    await submit(wrapper);

    expect(sent(received)[1]).toEqual([
      '/manage/password',
      { ticket: 'tk', newPassword: 'a-new-long-password', code: '' },
    ]);
  });

  it('reaches the service as an empty second-factor code, while nothing typed is asked for', async () => {
    const { wrapper, received } = await reachSecondFactor();

    await submit(wrapper);
    expect(errorUnder(wrapper, 'twoFactorCode')).toBe('is required');
    expect(sent(received)).toHaveLength(1);

    await type(wrapper, 'twoFactorCode', '   ');
    await submit(wrapper);
    expect(sent(received)[1]?.[1]).toMatchObject({ twoFactorCode: '' });
  });

  it('reaches the service as the proof and the new code of the two-factor settings', async () => {
    const { client, received } = fakeAccountApi({
      'GET /manage/2fa': () =>
        Response.json({ data: { isEnabled: true, hasAuthenticator: true, recoveryCodesLeft: 7, methods: [] } }),
      'POST /manage/2fa/authenticator': () =>
        Response.json({ data: { sharedKey: 'JBSW', authenticatorUri: 'otpauth://totp/Identity:ann' } }),
      'POST /manage/2fa/enable': () => problem(400, 'The code is wrong.'),
    });
    const wrapper = render(TwoFactorSettings, { props: { client } });
    await flushPromises();
    await button(wrapper, 'Replace the authenticator').trigger('click');

    await submit(wrapper);
    expect(errorUnder(wrapper, 'code')).toBe('is required');
    expect(sent(received)).toHaveLength(0);

    await type(wrapper, 'code', '   ');
    await submit(wrapper);
    await type(wrapper, 'code', '   ');
    await submit(wrapper);

    expect(sent(received)).toEqual([
      ['/manage/2fa/authenticator', {}],
      ['/manage/2fa/enable', { code: '' }],
    ]);
  });

  it('is no phone sign-in code: it is asked for, and nothing is sent', async () => {
    const { client, received } = fakeAccountApi({
      'POST /phone-sign-in/send': () => Response.json({ data: { isCodeSent: true, telegramLinkUrl: null } }),
    });
    const wrapper = render(PhoneCodeSignIn, { props: { client, countries: ['UZ'] } });
    await wrapper.get('input[type="tel"]').setValue('901234567');
    await submit(wrapper);

    await type(wrapper, 'code', '   ');
    await submit(wrapper);

    expect(errorUnder(wrapper, 'code')).toBe('is required');
    expect(sent(received)).toHaveLength(1);
  });
});

describe('radio groups', () => {
  it('names the second-factor choice', async () => {
    const { wrapper } = await reachSecondFactor();

    expect(groupName(wrapper)).toBe('How do you want to confirm?');
  });

  it('names the verification choice of an invitation that names a contact', () => {
    const { client } = fakeAccountApi({});
    const profile = { displayName: 'off', picture: 'off', pictureRules: null } as unknown as SignUpProfileDto;
    const wrapper = render(InviteSignUpForm, {
      props: { client, invitationToken: 'tok-1', profile, trustedContactHint: 'A*** K.' },
    });

    expect(groupName(wrapper)).toBe('How should we verify you?');
  });

  it('names the destination choice of a phone with trusted contacts', async () => {
    const { client } = fakeAccountApi({
      'POST /phone-sign-in/targets': () =>
        Response.json({ data: { trustedContacts: [{ id: 't1', label: 'L*** K.' }] } }),
    });
    const wrapper = render(PhoneCodeSignIn, {
      props: { client, countries: ['UZ'], isTrustedContactSignInEnabled: true },
    });
    await wrapper.get('input[type="tel"]').setValue('901234567');
    await submit(wrapper);

    expect(groupName(wrapper)).toBe('Where should we send the code for +998901234567?');
  });
});

describe('a wait for Telegram', () => {
  const telegramLinkUrl = 'https://t.me/ocharo_bot?start=ap-1';

  /** The live regions that read the waiting line out. */
  const waitingRegions = (wrapper: Wrapper) =>
    wrapper.findAll('[role="status"]').filter((region) => region.text().includes('Waiting for your contact'));

  it('is announced by one live region on the phone settings', async () => {
    vi.spyOn(window, 'open').mockReturnValue(null);
    const { client } = fakeAccountApi({
      'GET /manage/phone': () => Response.json({ data: { isConfirmed: false, canChange: true } }),
      'POST /manage/phone/telegram-link': () => Response.json({ data: { telegramLinkUrl } }),
    });
    const wrapper = render(PhoneSettings, { props: { client } });
    await flushPromises();
    await button(wrapper, 'Add a phone').trigger('click');
    await flushPromises();

    expect(waitingRegions(wrapper)).toHaveLength(1);
  });

  it('is announced by one live region on an invitation sign-up', async () => {
    vi.spyOn(window, 'open').mockReturnValue(null);
    const { client } = fakeAccountApi({
      'POST /invitations/tok-1/sign-up': () => Response.json({ data: { telegramLinkUrl, expiresAt: '' } }),
    });
    const profile = { displayName: 'off', picture: 'off', pictureRules: null } as unknown as SignUpProfileDto;
    const wrapper = render(InviteSignUpForm, { props: { client, invitationToken: 'tok-1', profile } });
    await button(wrapper, 'Verify phone in Telegram').trigger('click');
    await flushPromises();

    expect(waitingRegions(wrapper)).toHaveLength(1);
  });
});
