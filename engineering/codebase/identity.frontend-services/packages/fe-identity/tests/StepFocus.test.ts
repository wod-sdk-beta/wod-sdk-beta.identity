import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { SignUpProfileDto } from '../src/contracts';
import { InviteSignUpForm, PasswordSignIn, PhoneCodeSignIn } from '../src/kit';
import { fakeAccountApi, problem } from './FakeAccountApi';
import { button, render } from './Mounting';

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

/** The `401` a sign-in answers an account with a second factor: the challenge and its ticket. */
const challenge = () =>
  problem(401, 'Enter your two-factor code.', {
    identityCode: 'TwoFactorRequired',
    twoFactorMethod: 'authenticator',
    userId: 'u1',
    twoFactorTicket: 'tk-2fa',
  });

const codeSent = () => Response.json({ data: { isCodeSent: true, telegramLinkUrl: null } });

/**
 * Checks that the element in focus is the heading of a step: a heading that takes focus by script only (`tabindex="-1"`),
 * reading `text`, and standing before `control`, the step's own field or button, so it names that step.
 */
function expectFocusOnHeading(wrapper: VueWrapper, text: string, control: string) {
  const active = document.activeElement as HTMLElement | null;
  expect({
    tag: active?.tagName,
    tabindex: active?.getAttribute('tabindex'),
    text: active?.textContent?.trim(),
  }).toEqual({ tag: 'H2', tabindex: '-1', text });
  const target = wrapper.get(control).element;
  expect(Boolean(active!.compareDocumentPosition(target) & Node.DOCUMENT_POSITION_FOLLOWING)).toBe(true);
}

/** What a consumer puts on a form it embeds; every step of the form must keep it, so each step has one root. */
const consumerAttrs = { class: 'consumer-x', 'data-testid': 'sign-in', 'aria-label': 'Sign in to Acme' };

/** The one element that carries the consumer's class, which must also carry the rest of its attributes. */
function expectConsumerAttrs(wrapper: VueWrapper) {
  const carriers = wrapper.findAll('.consumer-x');
  expect(carriers).toHaveLength(1);
  expect(carriers[0]!.attributes('data-testid')).toBe('sign-in');
  expect(carriers[0]!.attributes('aria-label')).toBe('Sign in to Acme');
}

async function submit(wrapper: VueWrapper) {
  await wrapper.get('form').trigger('submit');
  await flushPromises();
}

describe('PasswordSignIn focus', () => {
  async function reachSecondFactor(answers: Parameters<typeof fakeAccountApi>[0] = {}) {
    const { client } = fakeAccountApi({ 'POST /sign-in': challenge, ...answers });
    const wrapper = render(PasswordSignIn, { props: { client } });
    await wrapper.get('input[name="identifier"]').setValue('ann@example.test');
    await wrapper.get('input[name="password"]').setValue('old-password');
    await submit(wrapper);
    return wrapper;
  }

  it('PasswordSignIn moves focus to the second-factor step', async () => {
    const wrapper = await reachSecondFactor();

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectFocusOnHeading(wrapper, 'Two-factor sign-in', 'input[name="twoFactorCode"]');
  });

  it('PasswordSignIn moves focus back to the sign-in step when the person starts again', async () => {
    const wrapper = await reachSecondFactor();

    await button(wrapper, 'Start again').trigger('click');
    await flushPromises();

    expectFocusOnHeading(wrapper, 'Sign in', 'input[name="identifier"]');
  });
});

describe('PhoneCodeSignIn focus', () => {
  async function sendCode(wrapper: VueWrapper) {
    await wrapper.get('input[type="tel"]').setValue('901234567');
    await submit(wrapper);
  }

  async function enterCode(wrapper: VueWrapper) {
    await wrapper.get('input[name="code"]').setValue('123456');
    await submit(wrapper);
  }

  function mountPhone(answers: Parameters<typeof fakeAccountApi>[0], props: Record<string, unknown> = {}) {
    const { client } = fakeAccountApi({ 'POST /phone-sign-in/send': codeSent, ...answers });
    return render(PhoneCodeSignIn, { props: { client, countries: ['UZ'], ...props } });
  }

  it('PhoneCodeSignIn moves focus to the code step', async () => {
    const wrapper = mountPhone({});

    await sendCode(wrapper);

    expectFocusOnHeading(wrapper, 'Enter the code', 'input[name="code"]');
  });

  it('PhoneCodeSignIn moves focus to the destination step', async () => {
    const wrapper = mountPhone(
      {
        'POST /phone-sign-in/targets': () =>
          Response.json({ data: { trustedContacts: [{ id: 't1', label: 'L*** K.' }] } }),
      },
      { isTrustedContactSignInEnabled: true },
    );

    await sendCode(wrapper);

    expect(wrapper.find('input[type="radio"]').exists()).toBe(true);
    expectFocusOnHeading(wrapper, 'Choose where to send the code', 'input[type="radio"]');
  });

  it('PhoneCodeSignIn moves focus to the Telegram step', async () => {
    const link = 'https://t.me/ocharo_bot?start=abc';
    const wrapper = mountPhone({
      'POST /phone-sign-in/send': () => Response.json({ data: { isCodeSent: false, telegramLinkUrl: link } }),
    });

    await sendCode(wrapper);

    expect(wrapper.find(`a[href="${link}"]`).exists()).toBe(true);
    expectFocusOnHeading(wrapper, 'Open the Telegram bot', 'a');
  });

  it('PhoneCodeSignIn moves focus to the account step', async () => {
    const choice = {
      token: 'choice-1',
      accounts: [
        { userId: 'u1', displayName: 'Anvar', pictureUrl: null, isSelf: true },
        { userId: 'u2', displayName: 'Lola', pictureUrl: null, isSelf: false },
      ],
    };
    const wrapper = mountPhone({ 'POST /phone-sign-in': () => Response.json({ data: { accountChoice: choice } }) });

    await sendCode(wrapper);
    await enterCode(wrapper);

    expect(wrapper.findAll('li')).toHaveLength(2);
    expectFocusOnHeading(wrapper, 'Choose an account', 'ul');
  });

  it('PhoneCodeSignIn moves focus to the second-factor step', async () => {
    const wrapper = mountPhone({ 'POST /phone-sign-in': challenge });

    await sendCode(wrapper);
    await enterCode(wrapper);

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectFocusOnHeading(wrapper, 'Two-factor sign-in', 'input[name="twoFactorCode"]');
  });

  it('PhoneCodeSignIn moves focus to the device-confirmation step', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
    const wrapper = mountPhone({
      'POST /phone-sign-in': () =>
        Response.json({
          data: { deviceConfirmation: { token: 'dc-1', expiresAt: '2099-01-01T00:00:00Z', contacts: ['L*** K.'] } },
        }),
    });

    await sendCode(wrapper);
    await enterCode(wrapper);

    expect(wrapper.text()).toContain('This is a new device.');
    expectFocusOnHeading(wrapper, 'Confirm this device', 'button');
  });

  it('PhoneCodeSignIn moves focus back to the phone step when the person uses another number', async () => {
    const wrapper = mountPhone({});

    await sendCode(wrapper);
    await button(wrapper, 'Use another number').trigger('click');
    await flushPromises();

    expectFocusOnHeading(wrapper, 'Sign in with your phone', 'input[type="tel"]');
  });
});

describe('InviteSignUpForm focus', () => {
  const profile = { displayName: 'optional', picture: 'off', pictureRules: {} } as SignUpProfileDto;
  const hint = 'L*** K.';
  const sentToContact = () =>
    Response.json({ data: { telegramLinkUrl: null, expiresAt: '', isCodeSentToTrustedContact: true } });

  function mountInvite(answers: Parameters<typeof fakeAccountApi>[0], attrs: Record<string, string> = {}) {
    vi.spyOn(window, 'open').mockReturnValue(null);
    const { client } = fakeAccountApi({ 'POST /invitations/tok-1/sign-up': sentToContact, ...answers });
    return render(InviteSignUpForm, {
      props: { client, invitationToken: 'tok-1', profile, trustedContactHint: hint },
      attrs,
    });
  }

  async function sendCodeToContact(wrapper: VueWrapper) {
    await wrapper.findAll('input[type="radio"]')[1]?.setValue(true);
    await submit(wrapper);
  }

  async function reachSecondFactor(wrapper: VueWrapper) {
    await sendCodeToContact(wrapper);
    await wrapper.get('input[name="code"]').setValue('123456');
    await submit(wrapper);
  }

  it('InviteSignUpForm moves focus to the code step', async () => {
    const wrapper = mountInvite({});

    await sendCodeToContact(wrapper);

    expectFocusOnHeading(wrapper, 'Enter the code', 'input[name="code"]');
  });

  it('InviteSignUpForm moves focus to the second-factor step', async () => {
    const wrapper = mountInvite({ 'POST /invitations/sign-up/verify': challenge });

    await reachSecondFactor(wrapper);

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectFocusOnHeading(wrapper, 'Two-factor sign-in', 'input[name="twoFactorCode"]');
  });

  it('InviteSignUpForm moves focus to the Telegram step', async () => {
    vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
    const wrapper = mountInvite({
      'POST /invitations/tok-1/sign-up': () =>
        Response.json({ data: { telegramLinkUrl: 'https://t.me/ocharo_bot?start=su-1', expiresAt: '' } }),
    });

    await submit(wrapper);

    expect(wrapper.text()).toContain('Waiting for your contact');
    expectFocusOnHeading(wrapper, 'Verify your phone in Telegram', 'a');
  });

  it('InviteSignUpForm keeps a consumer class on the second-factor step', async () => {
    const wrapper = mountInvite({ 'POST /invitations/sign-up/verify': challenge }, consumerAttrs);
    expectConsumerAttrs(wrapper);

    await reachSecondFactor(wrapper);

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectConsumerAttrs(wrapper);
  });

  it('InviteSignUpForm moves focus to the ended step', async () => {
    const wrapper = mountInvite({
      'POST /invitations/sign-up/verify': () =>
        problem(409, 'This invitation has expired.', { identityCode: 'InvitationExpired' }),
    });

    await reachSecondFactor(wrapper);

    expect(wrapper.text()).toContain('This invitation has expired. Ask for a new link.');
    expectFocusOnHeading(wrapper, 'The sign-up stopped', '[role="alert"]');
  });
});

describe('a second-factor step keeps the attributes of the consumer', () => {
  it('PasswordSignIn keeps a consumer class on the second-factor step', async () => {
    const { client } = fakeAccountApi({ 'POST /sign-in': challenge });
    const wrapper = render(PasswordSignIn, { props: { client }, attrs: consumerAttrs });
    expectConsumerAttrs(wrapper);

    await wrapper.get('input[name="identifier"]').setValue('ann@example.test');
    await wrapper.get('input[name="password"]').setValue('old-password');
    await submit(wrapper);

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectConsumerAttrs(wrapper);
  });

  it('PhoneCodeSignIn keeps a consumer class on the second-factor step', async () => {
    const { client } = fakeAccountApi({ 'POST /phone-sign-in/send': codeSent, 'POST /phone-sign-in': challenge });
    const wrapper = render(PhoneCodeSignIn, { props: { client, countries: ['UZ'] }, attrs: consumerAttrs });
    expectConsumerAttrs(wrapper);

    await wrapper.get('input[type="tel"]').setValue('901234567');
    await submit(wrapper);
    await wrapper.get('input[name="code"]').setValue('123456');
    await submit(wrapper);

    expect(wrapper.find('input[name="twoFactorCode"]').exists()).toBe(true);
    expectConsumerAttrs(wrapper);
  });
});

describe('focus stays put when the step does not change', () => {
  it('leaves focus where it was while a form first renders', async () => {
    const outside = document.createElement('button');
    document.body.append(outside);
    outside.focus();
    const { client } = fakeAccountApi({});
    const profile = { displayName: 'optional', picture: 'off', pictureRules: {} } as SignUpProfileDto;

    render(PasswordSignIn, { props: { client } });
    render(PhoneCodeSignIn, { props: { client } });
    render(InviteSignUpForm, { props: { client, invitationToken: 'tok-1', profile } });
    await flushPromises();

    expect(document.activeElement).toBe(outside);
    outside.remove();
  });

  it('leaves focus in the field when a refused sign-in re-renders the same step', async () => {
    const { client } = fakeAccountApi({
      'POST /sign-in': () => problem(401, 'The password is wrong.', { identityCode: 'InvalidCredentials' }),
    });
    const wrapper = render(PasswordSignIn, { props: { client } });
    await wrapper.get('input[name="identifier"]').setValue('ann@example.test');
    const password = wrapper.get<HTMLInputElement>('input[name="password"]');
    await password.setValue('old-password');
    password.element.focus();

    await submit(wrapper);

    expect(wrapper.text()).toContain('The password is wrong.');
    expect(document.activeElement).toBe(password.element);
  });

  it('leaves focus in the code field when a wrong second-factor code re-renders the step', async () => {
    const { client } = fakeAccountApi({
      'POST /sign-in': challenge,
      'POST /sign-in/two-factor': () =>
        problem(401, 'The code is incorrect.', { identityCode: 'InvalidTwoFactorCode' }),
    });
    const wrapper = render(PasswordSignIn, { props: { client } });
    await wrapper.get('input[name="identifier"]').setValue('ann@example.test');
    await wrapper.get('input[name="password"]').setValue('old-password');
    await submit(wrapper);
    const code = wrapper.get<HTMLInputElement>('input[name="twoFactorCode"]');
    await code.setValue('000000');
    code.element.focus();

    await submit(wrapper);

    expect(wrapper.text()).toContain('The code is incorrect.');
    expect(document.activeElement).toBe(code.element);
  });

  it('leaves focus in the code field when a wrong code re-renders the phone code step', async () => {
    const { client } = fakeAccountApi({
      'POST /phone-sign-in/send': codeSent,
      'POST /phone-sign-in': () => problem(400, 'The code is incorrect.', { identityCode: 'InvalidCode' }),
    });
    const wrapper = render(PhoneCodeSignIn, { props: { client, countries: ['UZ'] } });
    await wrapper.get('input[type="tel"]').setValue('901234567');
    await submit(wrapper);
    const code = wrapper.get<HTMLInputElement>('input[name="code"]');
    await code.setValue('000000');
    code.element.focus();

    await submit(wrapper);

    expect(wrapper.text()).toContain('The code is incorrect.');
    expect(document.activeElement).toBe(code.element);
  });
});
