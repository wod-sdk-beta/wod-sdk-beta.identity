import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { ResultExtensions, type Result } from '@wod-sdk-beta/fe/foundation/results';
import { flushPromises } from '@vue/test-utils';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { SignUpProfileDto } from '../src/contracts';
import { InviteSignUpForm, PhoneCodeSignIn } from '../src/kit';
import { startSignInWait } from '../src/kit/presentation/forms/SignInWait';
import { button, render } from './Mounting';
import { fakeAccountApi, problem } from './FakeAccountApi';

/** The `settle` of every wait the forms started, in order: lets a test hand a wait an answer the poller would not. */
const startedWaits = vi.hoisted(() => [] as Array<{ readonly settle: (answer: unknown) => boolean }>);

// Passes straight through to the helper; only records what each wait was given.
vi.mock('../src/kit/presentation/forms/SignInWait', async (importOriginal) => {
  const actual = await importOriginal<typeof import('../src/kit/presentation/forms/SignInWait')>();
  const recording: typeof actual.startSignInWait = (options) => {
    startedWaits.push({ settle: options.settle as (answer: unknown) => boolean });
    return actual.startSignInWait(options);
  };
  return { ...actual, startSignInWait: recording };
});

const telegramLink = 'https://t.me/ocharo_bot?start=su-1';
const profile = {
  displayName: 'off',
  picture: 'off',
  pictureRules: { acceptedTypes: ['image/png'], maxBytes: 5_242_880, minDimension: 256, maxDimension: 4096 },
} as SignUpProfileDto;
const pending = () => Response.json({ data: { status: 'pending' } });
const inviteStatus = (data: Record<string, unknown>) =>
  Response.json({ data: { failureCode: null, isSignedIn: false, ...data } });
const capMs = 30 * 60 * 1000;

/** Hides or shows the tab the way the browser does: the state, then its change event. */
function showTab(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state });
  document.dispatchEvent(new Event('visibilitychange'));
}

/** What a wait on one form looks like to the tests: its answers counted and stamped, whichever the form. */
interface Wait {
  readonly name: string;
  /** The gap before the first poll. */
  readonly intervalMs: number;
  /** The text the page shows while waiting. */
  readonly waitingText: string;
  /** The time of each poll the service answered, by the fake clock. */
  readonly stamps: Array<number>;
  readonly wrapper: ReturnType<typeof render>;
  readonly fetch: ReturnType<typeof fakeAccountApi>['fetch'];
}
type StartWait = (answer: (poll: number) => Response, options?: { expiresInMs?: number }) => Promise<Wait>;

/** Signs in with a phone that answers a device confirmation, and leaves the page waiting for a contact's press. */
const waitOnDevice: StartWait = async (answer) => {
  const stamps: Array<number> = [];
  const api = fakeAccountApi({
    'POST /phone-sign-in/send': () => Response.json({ data: { isCodeSent: true, telegramLinkUrl: null } }),
    'POST /phone-sign-in': () =>
      Response.json({
        data: { deviceConfirmation: { token: 'dc-1', expiresAt: '2026-11-05T10:10:00Z', contacts: ['L*** K.'] } },
      }),
    'POST /phone-sign-in/confirmation': () => {
      stamps.push(Date.now());
      return answer(stamps.length);
    },
  });
  const wrapper = render(PhoneCodeSignIn, { props: { client: api.client, countries: ['UZ'], clientId: 'desk' } });
  await wrapper.get('input[type="tel"]').setValue('901234567');
  await wrapper.get('form').trigger('submit');
  await flushPromises();
  await wrapper.get('input[name="code"]').setValue('123456');
  await wrapper.get('form').trigger('submit');
  await flushPromises();
  return {
    name: 'the device confirmation',
    intervalMs: 3000,
    waitingText: 'This page continues on its own.',
    stamps,
    wrapper,
    fetch: api.fetch,
  };
};

/** Starts an invitation sign-up and leaves the page waiting for the contact to reach the bot. */
const waitOnInvite: StartWait = async (answer, { expiresInMs = capMs } = {}) => {
  const stamps: Array<number> = [];
  const expiresAt = new Date(Date.now() + expiresInMs).toISOString();
  const api = fakeAccountApi({
    'POST /invitations/tok-1/sign-up': () => Response.json({ data: { telegramLinkUrl: telegramLink, expiresAt } }),
    'GET /invitations/sign-up/status': () => {
      stamps.push(Date.now());
      return answer(stamps.length);
    },
  });
  const wrapper = render(InviteSignUpForm, {
    props: { client: api.client, invitationToken: 'tok-1', profile, clientId: 'desk' },
  });
  await wrapper.get('form').trigger('submit');
  await flushPromises();
  return {
    name: 'the invitation',
    intervalMs: 2000,
    waitingText: 'Waiting for your contact',
    stamps,
    wrapper,
    fetch: api.fetch,
  };
};

const waits: ReadonlyArray<readonly [string, StartWait]> = [
  ['the device confirmation', waitOnDevice],
  ['the invitation', waitOnInvite],
];

/** The gaps the polls kept, in milliseconds: from `since` to the first poll, then from each poll to the next. */
function gapsOf(stamps: ReadonlyArray<number>, since: number) {
  return stamps.map((stamp, index) => stamp - (index === 0 ? since : stamps[index - 1]!));
}

const unavailable = () => problem(503, 'The service is unavailable.');

// The test utils flush with setImmediate, so only the timers and the clock are faked.
beforeEach(() => {
  startedWaits.length = 0;
  vi.spyOn(window, 'open').mockReturnValue(null);
  vi.useFakeTimers({ toFake: ['setTimeout', 'clearTimeout', 'Date'] });
});

afterEach(() => {
  vi.useRealTimers();
  Reflect.deleteProperty(document, 'visibilityState');
});

describe('sign-in waits', () => {
  it('the device-confirmation wait pauses in a hidden tab', async () => {
    const { stamps } = await waitOnDevice(pending);

    await vi.advanceTimersByTimeAsync(3000);
    expect(stamps).toHaveLength(1);
    showTab('hidden');
    await vi.advanceTimersByTimeAsync(60_000);
    expect(stamps).toHaveLength(1);

    showTab('visible');
    await flushPromises();
    expect(stamps).toHaveLength(2);
    await vi.advanceTimersByTimeAsync(3000);
    expect(stamps).toHaveLength(3);
  });

  it('the invite wait pauses in a hidden tab', async () => {
    const { stamps } = await waitOnInvite(pending);

    await vi.advanceTimersByTimeAsync(2000);
    expect(stamps).toHaveLength(1);
    showTab('hidden');
    await vi.advanceTimersByTimeAsync(60_000);
    expect(stamps).toHaveLength(1);

    showTab('visible');
    await flushPromises();
    expect(stamps).toHaveLength(2);
  });

  it.each(waits)('a 429 backs off instead of polling at the fixed interval (%s)', async (_name, start) => {
    const { stamps } = await start((poll) => (poll === 1 ? problem(429, 'Too many requests.') : pending()));
    const started = Date.now();

    await vi.advanceTimersByTimeAsync(120_000);

    expect(stamps.length).toBeGreaterThanOrEqual(2);
    const firstGap = stamps[0]! - started;
    const secondGap = stamps[1]! - stamps[0]!;
    expect(secondGap).toBeGreaterThan(firstGap);
  });

  it.each(waits)('a 429 LockedOut ends the wait: final, no retry, the page says why (%s)', async (_name, start) => {
    const { stamps, wrapper, waitingText } = await start(() =>
      problem(429, 'The account is temporarily locked out.', { identityCode: 'LockedOut' }, { 'Retry-After': '30' }),
    );

    await vi.advanceTimersByTimeAsync(10 * 60 * 1000);

    expect(stamps).toHaveLength(1);
    expect(wrapper.text()).toContain('locked out');
    expect(wrapper.text()).not.toContain(waitingText);
  });

  it.each(waits)('any other coded 429 is final too, an uncoded one is retried (%s)', async (_name, start) => {
    const coded = await start(() =>
      problem(429, 'Wait before asking again.', { identityCode: 'PhoneCodeRateLimited' }),
    );
    await vi.advanceTimersByTimeAsync(10 * 60 * 1000);
    expect(coded.stamps).toHaveLength(1);

    const uncoded = await start((poll) => (poll < 3 ? problem(429, 'Too many requests.') : pending()));
    await vi.advanceTimersByTimeAsync(10 * 60 * 1000);
    expect(uncoded.stamps.length).toBeGreaterThan(2);
  });

  it("the invite wait ends on the server's Expired status, not the browser clock", async () => {
    const answers = [pending, pending, () => inviteStatus({ status: 'expired' })];
    const { stamps, wrapper } = await waitOnInvite((poll) => answers[poll - 1]!(), { expiresInMs: -3_600_000 });

    await vi.advanceTimersByTimeAsync(2000);
    expect(stamps).toHaveLength(1);
    expect(wrapper.text()).toContain('Waiting for your contact');
    expect(wrapper.text()).not.toContain('The time to share your contact ran out.');
    await vi.advanceTimersByTimeAsync(2000);
    expect(stamps).toHaveLength(2);
    expect(wrapper.text()).toContain('Waiting for your contact');

    await vi.advanceTimersByTimeAsync(2000);
    expect(stamps).toHaveLength(3);
    expect(wrapper.text()).toContain('The time to share your contact ran out.');
  });

  it('the invite wait stops at its 30 min cap', async () => {
    const { stamps, wrapper } = await waitOnInvite(pending);

    await vi.advanceTimersByTimeAsync(capMs - 1);
    expect(wrapper.text()).toContain('Waiting for your contact');
    await vi.advanceTimersByTimeAsync(1);
    expect(wrapper.text()).toContain('The time to share your contact ran out.');

    const polled = stamps.length;
    await vi.advanceTimersByTimeAsync(60_000);
    expect(stamps).toHaveLength(polled);
  });

  it.each([
    [
      'the device confirmation',
      waitOnDevice,
      () => problem(403, 'A contact denied this sign-in.', { identityCode: 'DeviceConfirmationDenied' }),
    ],
    ['the invitation', waitOnInvite, () => inviteStatus({ status: 'failed', failureCode: 'InvitationRevoked' })],
  ] as const)('a terminal answer stops the poller (%s)', async (_name, start, terminal) => {
    const { stamps } = await start(terminal);

    await vi.advanceTimersByTimeAsync(10_000);
    expect(stamps).toHaveLength(1);
    await vi.advanceTimersByTimeAsync(60_000);

    expect(stamps).toHaveLength(1);
  });

  it.each(waits)('unmounting aborts the poll in flight (%s)', async (_name, start) => {
    const { wrapper, fetch, intervalMs } = await start(pending);
    const original = fetch.getMockImplementation()!;
    const signals: Array<AbortSignal> = [];
    fetch.mockImplementation(async (input, init) => {
      const path = new URL(String(input)).pathname;
      if (!path.endsWith('/confirmation') && !path.endsWith('/status')) return original(input, init);
      if (init?.signal) signals.push(init.signal);
      return new Promise<Response>(() => undefined);
    });

    await vi.advanceTimersByTimeAsync(intervalMs);
    expect(signals).toHaveLength(1);
    expect(signals[0]!.aborted).toBe(false);
    wrapper.unmount();

    expect(signals[0]!.aborted).toBe(true);
  });

  describe('a service that keeps failing', () => {
    // The gap before each poll, from the start of the wait: the interval, then twice it, doubling on each failure.
    it.each([
      ['the device confirmation', waitOnDevice, [3000, 6000, 12_000]],
      ['the invitation', waitOnInvite, [2000, 4000, 8000]],
    ] as const)('doubles the gap on each transient failure (%s)', async (_name, start, gaps) => {
      const { stamps } = await start(unavailable);
      const started = Date.now();

      await vi.advanceTimersByTimeAsync(gaps.reduce((total, gap) => total + gap, 0) + 1);

      expect(gapsOf(stamps, started)).toEqual(gaps);
    });

    it.each([
      ['the device confirmation', waitOnDevice, 136_000],
      ['the invitation', waitOnInvite, 121_000],
    ] as const)('never lets the gap grow past 30 s (%s)', async (_name, start, runMs) => {
      const { stamps } = await start(unavailable);
      const started = Date.now();

      await vi.advanceTimersByTimeAsync(runMs);

      const gaps = gapsOf(stamps, started);
      expect(gaps.length).toBeGreaterThanOrEqual(6);
      expect(gaps.slice(-3)).toEqual([30_000, 30_000, 30_000]);
      expect(Math.max(...gaps)).toBe(30_000);
    });

    it.each([
      ['the device confirmation', waitOnDevice, [3000, 6000, 12_000, 3000, 3000]],
      ['the invitation', waitOnInvite, [2000, 4000, 8000, 2000, 2000]],
    ] as const)('goes back to the interval after an answer that is not a failure (%s)', async (_name, start, gaps) => {
      const { stamps } = await start((poll) => (poll <= 2 ? unavailable() : pending()));
      const started = Date.now();

      await vi.advanceTimersByTimeAsync(gaps.reduce((total, gap) => total + gap, 0) + 1);

      expect(gapsOf(stamps, started)).toEqual(gaps);
    });
  });

  describe('which failures end the wait', () => {
    it.each(waits)('a 408 keeps the wait going (%s)', async (_name, start) => {
      const { stamps, wrapper, intervalMs, waitingText } = await start((poll) =>
        poll === 1 ? problem(408, 'The request timed out.') : pending(),
      );

      await vi.advanceTimersByTimeAsync(intervalMs);
      expect(stamps).toHaveLength(1);
      expect(wrapper.text()).toContain(waitingText);
      expect(wrapper.text()).not.toContain('Start again');

      await vi.advanceTimersByTimeAsync(intervalMs * 2);
      expect(stamps).toHaveLength(2);
      expect(wrapper.text()).toContain(waitingText);
    });

    it.each([
      ['the device confirmation', waitOnDevice, 'The service does not do this.'],
      ['the invitation', waitOnInvite, 'We could not finish signing you up.'],
    ] as const)('a 501 ends the wait and shows the problem (%s)', async (_name, start, shown) => {
      const { stamps, wrapper, intervalMs, waitingText } = await start(() =>
        problem(501, 'The service does not do this.'),
      );

      await vi.advanceTimersByTimeAsync(intervalMs);

      expect(stamps).toHaveLength(1);
      expect(wrapper.text()).toContain(shown);
      expect(wrapper.text()).toContain('Start again');
      expect(wrapper.text()).not.toContain(waitingText);
      await vi.advanceTimersByTimeAsync(120_000);
      expect(stamps).toHaveLength(1);
    });
  });

  describe('an answer that lands after its wait stopped', () => {
    it('is not settled by the helper, and nothing is asked again', async () => {
      const answers: Array<(answer: Result<boolean, ApiFailure>) => void> = [];
      const ask = vi.fn(() => new Promise<Result<boolean, ApiFailure>>((resolve) => answers.push(resolve)));
      const settle = vi.fn(() => true);
      const poller = startSignInWait({ intervalMs: 1000, ask, settle });

      await vi.advanceTimersByTimeAsync(1000);
      expect(ask).toHaveBeenCalledTimes(1);
      poller.stop();
      answers[0]!(ResultExtensions.ok(true));
      await vi.advanceTimersByTimeAsync(60_000);

      expect(settle).not.toHaveBeenCalled();
      expect(ask).toHaveBeenCalledTimes(1);
    });

    it('leaves the invite form where the person started over', async () => {
      const { wrapper, fetch, intervalMs } = await waitOnInvite(pending);
      const original = fetch.getMockImplementation()!;
      const answers: Array<(response: Response) => void> = [];
      fetch.mockImplementation(async (input, init) => {
        if (!new URL(String(input)).pathname.endsWith('/status')) return original(input, init);
        return new Promise<Response>((resolve) => answers.push(resolve));
      });

      await vi.advanceTimersByTimeAsync(intervalMs);
      expect(answers).toHaveLength(1);
      await button(wrapper, 'Start over').trigger('click');
      answers[0]!(inviteStatus({ status: 'completed', isSignedIn: true }));
      await flushPromises();
      await vi.advanceTimersByTimeAsync(60_000);

      expect(answers).toHaveLength(1);
      expect(wrapper.emitted('signedUp')).toBeUndefined();
      expect(wrapper.emitted('signInRequired')).toBeUndefined();
      expect(wrapper.find('form').exists()).toBe(true);
    });
  });

  it('the phone form ignores an answer of a wait it has left', async () => {
    const { wrapper, waitingText } = await waitOnDevice(pending);
    const left = startedWaits[0]!;
    await button(wrapper, 'Use another number').trigger('click');
    await wrapper.get('input[type="tel"]').setValue('901234567');
    await wrapper.get('form').trigger('submit');
    await flushPromises();
    await wrapper.get('input[name="code"]').setValue('123456');
    await wrapper.get('form').trigger('submit');
    await flushPromises();
    expect(startedWaits).toHaveLength(2);

    left.settle(ResultExtensions.ok(true));

    expect(wrapper.emitted('signedIn')).toBeUndefined();
    expect(wrapper.text()).toContain(waitingText);
    startedWaits[1]!.settle(ResultExtensions.ok(true));
    expect(wrapper.emitted('signedIn')).toEqual([[]]);
  });
});
