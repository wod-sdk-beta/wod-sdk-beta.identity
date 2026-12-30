import { flushPromises } from '@vue/test-utils';
import { pickOption } from '@wod-sdk-beta/fe/testing';
import { describe, expect, it } from 'vitest';
import { InvitationsPanel } from '../src/admin';
import { noContent, problem } from './FakeAccountApi';
import { fakeOrganizationApi, invitation, member, organizationId } from './FakeOrganizationApi';
import { button, held, labelledControl, render } from './Mounting';

const pending = invitation('i2', 'editor', { phoneNumber: '+998901234567' });
const accepted = invitation('i1', 'viewer', {
  status: 'accepted',
  acceptedAt: '2026-11-02T08:00:00+00:00',
  acceptedByUserId: 'u9',
});
const link = 'https://id.example.test/sign-up?invitation=tok-3';

async function mountPanel(answers: Parameters<typeof fakeOrganizationApi>[0], props: { currentUserId?: string } = {}) {
  const api = fakeOrganizationApi({
    'GET /invitations': () => Response.json({ data: [pending, accepted] }),
    ...answers,
  });
  const wrapper = render(InvitationsPanel, {
    props: { organizationId, client: api.client, countries: ['UZ'], ...props },
  });
  await flushPromises();
  return { ...api, wrapper };
}

const rows = (wrapper: Awaited<ReturnType<typeof mountPanel>>['wrapper']) => wrapper.findAll('li');

/** The requests the invitations themselves made: the form's read of the members for its contact picker is left out. */
const invitationCalls = (received: Awaited<ReturnType<typeof mountPanel>>['received']) =>
  received.filter((request) => !request.url.pathname.endsWith('/members'));

describe('invitations panel', () => {
  it('lists the invitations with where each stands, offering to revoke only a pending one', async () => {
    const { wrapper } = await mountPanel({});

    expect(rows(wrapper)).toHaveLength(2);
    expect(rows(wrapper)[0]?.text()).toContain('+998901234567');
    expect(rows(wrapper)[0]?.text()).toContain('Editor');
    expect(rows(wrapper)[0]?.text()).toContain('Pending');
    expect(rows(wrapper)[0]?.text()).toContain('Expires Nov 8, 2026');
    expect(rows(wrapper)[1]?.text()).toContain('Anyone with the link');
    expect(rows(wrapper)[1]?.text()).toContain('Accepted Nov 2, 2026');
    expect(
      rows(wrapper)[0]
        ?.findAll('button')
        .map((found) => found.text()),
    ).toEqual(['Revoke']);
    expect(rows(wrapper)[1]?.findAll('button')).toHaveLength(0);
  });

  it('invites a phone with a role and shows the link once, with a copy button', async () => {
    const made = invitation('i3', 'admin', { phoneNumber: '+998907654321' });
    const { wrapper, received } = await mountPanel({
      'POST /invitations': () => Response.json({ data: { invitation: made, token: 'tok-3', link } }),
    });

    expect(wrapper.find('select').exists()).toBe(false);
    expect(wrapper.text()).toContain('+998');
    await pickOption(wrapper.get('button[aria-label="Role"]').element, 'Admin');
    await flushPromises();
    await wrapper.get('input[type="tel"]').setValue('907654321');
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received)[1]).toMatchObject({
      method: 'POST',
      body: { role: 'admin', phoneNumber: '+998907654321' },
    });
    expect(invitationCalls(received)[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/invitations`);
    expect(wrapper.text()).toContain('Send this link to the person you invite. It shows only this once.');
    expect(wrapper.get('code').text()).toBe(link);
    await wrapper.get('button[aria-label="Copy"]').trigger('click');
    await flushPromises();
    expect(await navigator.clipboard.readText()).toBe(link);
    expect(wrapper.find('button[aria-label="Copied"]').exists()).toBe(true);
    expect(rows(wrapper)).toHaveLength(3);
    expect(rows(wrapper)[0]?.text()).toContain('+998907654321');
    expect(wrapper.emitted('created')).toEqual([[{ invitation: made, token: 'tok-3', link }]]);
    expect(wrapper.get('button[aria-label="Role"]').text()).toBe('Viewer');
    expect((wrapper.get('input[type="tel"]').element as HTMLInputElement).value).toBe('');

    await button(wrapper, 'Done').trigger('click');
    expect(wrapper.find('code').exists()).toBe(false);
  });

  it('makes a link anyone may redeem, showing the token when the instance names no origin', async () => {
    const made = invitation('i3', 'viewer');
    const { wrapper, received } = await mountPanel({
      'POST /invitations': () => Response.json({ data: { invitation: made, token: 'tok-3', link: null } }),
    });

    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received)[1]?.body).toEqual({ role: 'viewer' });
    expect(wrapper.text()).toContain('Send this invitation token to the person you invite.');
    expect(wrapper.get('code').text()).toBe('tok-3');
  });

  it('keeps an invalid phone in the form', async () => {
    const { wrapper, received } = await mountPanel({});

    await wrapper.get('input[type="tel"]').setValue('9012');
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received)).toHaveLength(1);
    expect(wrapper.find('code').exists()).toBe(false);
  });

  it('shows the phone’s message when a half-typed phone is left, before any submit', async () => {
    const { wrapper, received } = await mountPanel({});
    const phone = wrapper.get('input[type="tel"]');
    const errorId = () =>
      phone
        .attributes('aria-describedby')
        ?.split(' ')
        .find((id) => id.endsWith('-error'));

    await phone.setValue('9012');
    expect(errorId()).toBeUndefined();
    await phone.trigger('focusout');
    await flushPromises();

    expect(wrapper.get(`[id="${errorId()}"]`).text()).not.toBe('');
    expect(invitationCalls(received)).toHaveLength(1);
  });

  it('invites an owner like any other role', async () => {
    const made = invitation('i3', 'owner');
    const { wrapper, received } = await mountPanel({
      'POST /invitations': () => Response.json({ data: { invitation: made, token: 'tok-3', link } }),
    });

    await pickOption(wrapper.get('button[aria-label="Role"]').element, 'Owner');
    await flushPromises();
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received)[1]?.body).toEqual({ role: 'owner' });
    expect(wrapper.get('code').text()).toBe(link);
    expect(rows(wrapper)[0]?.text()).toContain('Owner');
  });

  it("shows the server's refusal of an invitation", async () => {
    const { wrapper } = await mountPanel({
      'POST /invitations': () =>
        problem(403, 'Only an owner or admin manages the organization’s members.', {
          identityCode: 'OrganizationManagerRequired',
        }),
    });

    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(wrapper.get('form').text()).toContain('Only an owner or admin manages the organization’s members.');
    expect(wrapper.find('code').exists()).toBe(false);
    expect(rows(wrapper)).toHaveLength(2);
  });

  it('revokes a pending invitation', async () => {
    const { wrapper, received } = await mountPanel({ 'DELETE /invitations/i2': noContent });

    await button(rows(wrapper)[0]!, 'Revoke').trigger('click');
    await flushPromises();

    expect(invitationCalls(received)[1]).toMatchObject({ method: 'DELETE' });
    expect(invitationCalls(received)[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/invitations/i2`);
    expect(rows(wrapper)[0]?.text()).toContain('Revoked');
    expect(rows(wrapper)[0]?.findAll('button')).toHaveLength(0);
    expect(wrapper.emitted('revoked')).toEqual([['i2']]);
  });

  it("shows the server's refusal of a revoke under the invitation", async () => {
    const { wrapper } = await mountPanel({
      'DELETE /invitations/i2': () =>
        problem(404, 'The invitation link is not valid.', { identityCode: 'InvitationNotFound' }),
    });

    await button(rows(wrapper)[0]!, 'Revoke').trigger('click');
    await flushPromises();

    expect(rows(wrapper)[0]?.text()).toContain('The invitation link is not valid.');
    expect(rows(wrapper)[0]?.text()).toContain('Pending');
    expect(wrapper.emitted('revoked')).toBeUndefined();
  });
});

describe('invitation form labels', () => {
  it('names the role picker with the role label', async () => {
    const { wrapper } = await mountPanel({});

    expect(labelledControl(wrapper, 'Role')).toBe(wrapper.get('button[aria-label="Role"]').element);
  });

  it('names the phone input with the phone label', async () => {
    const { wrapper } = await mountPanel({});

    expect(labelledControl(wrapper, 'Phone number')).toBe(wrapper.get('input[type="tel"]').element);
  });
});

describe('invitation trusted contact', () => {
  const ann = member('u1', 'owner', { displayName: 'Ann', isPhoneConfirmed: true });
  const bob = member('u2', 'editor', { displayName: 'Bob', isPhoneConfirmed: true });
  const cy = member('u3', 'viewer', { displayName: 'Cy', isPhoneConfirmed: false });
  const made = invitation('i3', 'viewer');
  const created = {
    'POST /invitations': () => Response.json({ data: { invitation: made, token: 'tok-3', link } }),
  };

  /** The names the open trusted contact select offers, in order. */
  async function offered(wrapper: Awaited<ReturnType<typeof mountPanel>>['wrapper']) {
    await wrapper.get('button[aria-label="Trusted contact"]').trigger('click');
    await flushPromises();
    const names = [...document.body.querySelectorAll<HTMLElement>('[role="option"]')].map((option) =>
      option.textContent?.trim(),
    );
    await wrapper.get('button[aria-label="Trusted contact"]').trigger('click');
    await flushPromises();
    return names;
  }

  it('offers no one, me, or a member with a confirmed phone, and nothing without a candidate', async () => {
    const { wrapper } = await mountPanel(
      { 'GET /members': () => Response.json({ data: [ann, bob, cy] }), ...created },
      { currentUserId: 'u1' },
    );

    expect(await offered(wrapper)).toEqual(['No trusted contact', 'Me', 'Bob']);
    expect(wrapper.get('button[aria-label="Trusted contact"]').text()).toBe('No trusted contact');
    expect(wrapper.text()).not.toContain('full access');
    const { wrapper: alone } = await mountPanel({ 'GET /members': () => Response.json({ data: [cy] }) });
    expect(alone.find('button[aria-label="Trusted contact"]').exists()).toBe(false);
  });

  it('leaves out "me" while the inviter’s own phone is not confirmed', async () => {
    const { wrapper } = await mountPanel(
      { 'GET /members': () => Response.json({ data: [{ ...ann, isPhoneConfirmed: false }, bob] }) },
      { currentUserId: 'u1' },
    );

    expect(await offered(wrapper)).toEqual(['No trusted contact', 'Bob']);
  });

  it('invites with the inviter as the trusted contact, warning of the full access it gives', async () => {
    const { wrapper, received } = await mountPanel(
      { 'GET /members': () => Response.json({ data: [ann, bob] }), ...created },
      { currentUserId: 'u1' },
    );

    await pickOption(wrapper.get('button[aria-label="Trusted contact"]').element, 'Me');
    await flushPromises();

    expect(wrapper.text()).toContain('full access to the account');
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received).find((request) => request.method === 'POST')?.body).toEqual({
      role: 'viewer',
      trustedContactUserId: 'u1',
    });
    expect(wrapper.get('button[aria-label="Trusted contact"]').text()).toBe('No trusted contact');
    expect(wrapper.text()).not.toContain('full access to the account');
  });

  it('invites with another member as the trusted contact, beside a phone and a role', async () => {
    const { wrapper, received } = await mountPanel(
      { 'GET /members': () => Response.json({ data: [ann, bob] }), ...created },
      { currentUserId: 'u1' },
    );

    await pickOption(wrapper.get('button[aria-label="Role"]').element, 'Owner');
    await flushPromises();
    await wrapper.get('input[type="tel"]').setValue('907654321');
    await pickOption(wrapper.get('button[aria-label="Trusted contact"]').element, 'Bob');
    await flushPromises();
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received).find((request) => request.method === 'POST')?.body).toEqual({
      role: 'owner',
      phoneNumber: '+998907654321',
      trustedContactUserId: 'u2',
    });
  });

  it('invites with no contact once the choice is put back to none', async () => {
    const { wrapper, received } = await mountPanel(
      { 'GET /members': () => Response.json({ data: [ann, bob] }), ...created },
      { currentUserId: 'u1' },
    );

    await pickOption(wrapper.get('button[aria-label="Trusted contact"]').element, 'Bob');
    await flushPromises();
    await pickOption(wrapper.get('button[aria-label="Trusted contact"]').element, 'No trusted contact');
    await flushPromises();
    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(invitationCalls(received).find((request) => request.method === 'POST')?.body).toEqual({ role: 'viewer' });
  });
});

describe('invitations panel reading the list', () => {
  type Wrapper = Awaited<ReturnType<typeof mountPanel>>['wrapper'];
  const listOf =
    (...data: ReadonlyArray<unknown>) =>
    () =>
      Response.json({ data });
  const refused = () => problem(503, 'The invitations could not be read.');
  const isBusy = (wrapper: Wrapper) => button(wrapper, 'Reload').attributes('aria-busy') === 'true';
  const alerts = (wrapper: Wrapper) => wrapper.findAll('[role="alert"]').map((alert) => alert.text());
  const reload = (wrapper: Wrapper) => (wrapper.vm as unknown as { reload: () => Promise<void> }).reload();
  const link3 = { invitation: invitation('i3', 'viewer'), token: 'tok-3', link };

  /** Answers each read of the list with the next of `reads`, then mounts the panel. */
  async function mountReads(...reads: Array<() => Response | Promise<Response>>) {
    return mountPanel({
      'GET /invitations': () => reads.shift()!(),
      'POST /invitations': () => Response.json({ data: link3 }),
    });
  }

  it('is busy and says nothing of an empty list until the first answer', async () => {
    const first = held(listOf());
    const { wrapper } = await mountReads(first.answer);

    expect(isBusy(wrapper)).toBe(true);
    expect(wrapper.text()).not.toContain('No invitations yet.');
    first.release();
    await flushPromises();

    expect(isBusy(wrapper)).toBe(false);
    expect(wrapper.text()).toContain('No invitations yet.');
  });

  it('keeps the list on screen while it reads again', async () => {
    const next = held(listOf(accepted));
    const { wrapper } = await mountReads(listOf(pending, accepted), next.answer);

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();

    expect(isBusy(wrapper)).toBe(true);
    expect(rows(wrapper)).toHaveLength(2);
    next.release();
    await flushPromises();
    expect(rows(wrapper)).toHaveLength(1);
  });

  it('keeps the alert of a failed read while Reload reads again, with no list beside it', async () => {
    const next = held(listOf(accepted));
    const { wrapper } = await mountReads(listOf(pending, accepted), refused, next.answer);

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toEqual(['The invitations could not be read.']);
    expect(rows(wrapper)).toHaveLength(0);
    expect(wrapper.text()).not.toContain('No invitations yet.');

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();
    expect(isBusy(wrapper)).toBe(true);
    expect(alerts(wrapper)).toEqual(['The invitations could not be read.']);
    expect(rows(wrapper)).toHaveLength(0);

    next.release();
    await flushPromises();
    expect(alerts(wrapper)).toEqual([]);
    expect(rows(wrapper)).toHaveLength(1);
  });

  it('shows an invitation made after a failed read under the alert', async () => {
    const { wrapper } = await mountReads(refused);

    await wrapper.get('form').trigger('submit');
    await flushPromises();

    expect(alerts(wrapper)).toContain('The invitations could not be read.');
    expect(rows(wrapper)).toHaveLength(1);
  });

  it('drops the read a newer one replaced', async () => {
    const slow = held(listOf(pending, accepted));
    const { wrapper, received } = await mountReads(listOf(), slow.answer, listOf(accepted));

    const first = reload(wrapper);
    await flushPromises();
    await Promise.all([first, reload(wrapper)]);
    slow.release();
    await flushPromises();

    expect(invitationCalls(received)[1]?.signal?.aborted).toBe(true);
    expect(rows(wrapper)).toHaveLength(1);
    expect(isBusy(wrapper)).toBe(false);
  });

  it('reads another organization, dropping a shown link and keeping the alert until the answer', async () => {
    const other = '11111111-2222-3333-4444-555555555555';
    const second = held(listOf(accepted));
    const { wrapper } = await mountPanel({
      'GET /invitations': refused,
      'POST /invitations': () => Response.json({ data: link3 }),
      [`GET /api/organizations/${other}/invitations`]: second.answer,
    });
    await wrapper.get('form').trigger('submit');
    await flushPromises();
    expect(wrapper.find('code').exists()).toBe(true);

    await wrapper.setProps({ organizationId: other } as never);
    await flushPromises();
    expect(wrapper.find('code').exists()).toBe(false);
    expect(isBusy(wrapper)).toBe(true);
    expect(alerts(wrapper)).toContain('The invitations could not be read.');
    second.release();
    await flushPromises();

    expect(alerts(wrapper)).toEqual([]);
    expect(rows(wrapper)).toHaveLength(1);
  });

  it('aborts the list read and the members read when the panel goes', async () => {
    const { wrapper, received } = await mountPanel({
      'GET /invitations': held(listOf()).answer,
      'GET /members': held(listOf()).answer,
    });

    wrapper.unmount();

    expect(received.map((request) => request.signal?.aborted)).toEqual([true, true]);
  });

  it('offers "Me" alone, and says nothing, while the members cannot be read', async () => {
    const { wrapper } = await mountPanel(
      { 'GET /members': () => problem(503, 'The members could not be read.') },
      { currentUserId: 'u1' },
    );

    await wrapper.get('button[aria-label="Trusted contact"]').trigger('click');
    await flushPromises();

    const offered = [...document.body.querySelectorAll('[role="option"]')].map((option) => option.textContent?.trim());
    expect(offered).toEqual(['No trusted contact', 'Me']);
    expect(alerts(wrapper)).toEqual([]);
  });
});
