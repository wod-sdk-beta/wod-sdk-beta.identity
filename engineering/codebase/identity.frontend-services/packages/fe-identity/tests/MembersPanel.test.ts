import { flushPromises } from '@vue/test-utils';
import { pickOption } from '@wod-sdk-beta/fe/testing';
import { describe, expect, it } from 'vitest';
import { MembersPanel } from '../src/admin';
import { noContent, problem } from './FakeAccountApi';
import { fakeOrganizationApi, member, organizationId } from './FakeOrganizationApi';
import { button, held, render } from './Mounting';

const ann = member('u1', 'owner', { displayName: 'Ann', email: 'ann@example.test' });
const bob = member('u2', 'editor', { userName: 'bob', phoneNumber: '+998901234567' });

async function mountPanel(answers: Parameters<typeof fakeOrganizationApi>[0]) {
  const api = fakeOrganizationApi({ 'GET /members': () => Response.json({ data: [ann, bob] }), ...answers });
  const wrapper = render(MembersPanel, { props: { organizationId, client: api.client } });
  await flushPromises();
  return { ...api, wrapper };
}

const row = (wrapper: Awaited<ReturnType<typeof mountPanel>>['wrapper'], name: string) => {
  const found = wrapper.findAll('li').find((candidate) => candidate.find('p').text() === name);
  if (!found) throw new Error(`No member "${name}" in: ${wrapper.text()}`);
  return found;
};

describe('members panel', () => {
  it('lists the members with their contacts and roles', async () => {
    const { wrapper } = await mountPanel({});

    expect(wrapper.findAll('li')).toHaveLength(2);
    expect(row(wrapper, 'Ann').text()).toContain('ann@example.test');
    expect(row(wrapper, 'bob').text()).toContain('+998901234567');
    expect(wrapper.get('button[aria-label="Role of Ann"]').text()).toBe('Owner');
    expect(wrapper.get('button[aria-label="Role of bob"]').text()).toBe('Editor');
  });

  it('shows each member’s phone state and the members who receive their sign-in codes', async () => {
    const lola = member('u3', 'editor', {
      displayName: 'Lola',
      isPhoneConfirmed: false,
      trustedContacts: [
        { userId: 'u1', displayName: 'Ann' },
        { userId: 'u2', displayName: null },
      ],
    });
    const { wrapper } = await mountPanel({
      'GET /members': () => Response.json({ data: [{ ...ann, isPhoneConfirmed: true }, bob, lola] }),
    });

    expect(row(wrapper, 'Ann').text()).toContain('Phone confirmed');
    expect(row(wrapper, 'Ann').text()).not.toContain('Trusted contacts');
    expect(row(wrapper, 'bob').text()).toContain('No confirmed phone');
    expect(row(wrapper, 'Lola').text()).toContain('No confirmed phone · Trusted contacts: Ann, Unnamed member');
  });

  it('says so when the organization has no members', async () => {
    const { wrapper } = await mountPanel({ 'GET /members': () => Response.json({ data: [] }) });

    expect(wrapper.text()).toContain('No members yet.');
  });

  it("shows the server's refusal when the list is not the caller's to read, and loads again on request", async () => {
    const answers = [
      () =>
        problem(403, 'Only an owner or admin manages the organization’s members.', {
          identityCode: 'OrganizationManagerRequired',
        }),
      () => Response.json({ data: [bob] }),
    ];
    const { wrapper } = await mountPanel({ 'GET /members': () => answers.shift()!() });

    expect(wrapper.text()).toContain('Only an owner or admin manages the organization’s members.');
    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();

    expect(wrapper.text()).not.toContain('Only an owner or admin');
    expect(wrapper.findAll('li')).toHaveLength(1);
  });

  it('re-roles a member through the catalog', async () => {
    const { wrapper, received } = await mountPanel({ 'PUT /members/u2': noContent });

    await pickOption(wrapper.get('button[aria-label="Role of bob"]').element, 'Admin');
    await flushPromises();

    expect(received[1]).toMatchObject({ method: 'PUT', body: { role: 'admin' } });
    expect(received[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/members/u2`);
    expect(wrapper.get('button[aria-label="Role of bob"]').text()).toBe('Admin');
    expect(wrapper.emitted('roleChanged')).toEqual([[{ ...bob, role: 'admin' }]]);
  });

  it('promotes a member to owner', async () => {
    const { wrapper, received } = await mountPanel({ 'PUT /members/u2': noContent });

    await pickOption(wrapper.get('button[aria-label="Role of bob"]').element, 'Owner');
    await flushPromises();

    expect(received[1]).toMatchObject({ method: 'PUT', body: { role: 'owner' } });
    expect(wrapper.get('button[aria-label="Role of bob"]').text()).toBe('Owner');
    expect(wrapper.emitted('roleChanged')).toEqual([[{ ...bob, role: 'owner' }]]);
  });

  it("keeps the role and shows the server's refusal under the member", async () => {
    const { wrapper } = await mountPanel({
      'PUT /members/u1': () =>
        problem(404, 'The person is not a member of the organization.', { identityCode: 'UserNotMember' }),
    });

    await pickOption(wrapper.get('button[aria-label="Role of Ann"]').element, 'Viewer');
    await flushPromises();

    expect(row(wrapper, 'Ann').text()).toContain('The person is not a member of the organization.');
    expect(row(wrapper, 'bob').text()).not.toContain('not a member');
    expect(wrapper.get('button[aria-label="Role of Ann"]').text()).toBe('Owner');
    expect(wrapper.emitted('roleChanged')).toBeUndefined();
  });

  it('removes a member only after the confirm step', async () => {
    const { wrapper, received } = await mountPanel({ 'DELETE /members/u2': noContent });

    await button(row(wrapper, 'bob'), 'Remove').trigger('click');
    expect(row(wrapper, 'bob').text()).toContain('Remove bob from the organization? Their sessions end at once.');
    await button(row(wrapper, 'bob'), 'Cancel').trigger('click');
    expect(row(wrapper, 'bob').text()).not.toContain('Their sessions end');
    expect(received).toHaveLength(1);

    await button(row(wrapper, 'bob'), 'Remove').trigger('click');
    await button(row(wrapper, 'bob'), 'Yes, remove').trigger('click');
    await flushPromises();

    expect(received[1]).toMatchObject({ method: 'DELETE' });
    expect(received[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/members/u2`);
    expect(wrapper.findAll('li')).toHaveLength(1);
    expect(wrapper.text()).not.toContain('bob');
    expect(wrapper.emitted('removed')).toEqual([['u2']]);
  });

  it('shows a pending Telegram account change and approves it', async () => {
    const lola = member('u3', 'editor', { displayName: 'Lola', hasPendingTelegramChange: true });
    const { wrapper, received } = await mountPanel({
      'GET /members': () => Response.json({ data: [ann, lola] }),
      'POST /members/u3/telegram-change/approve': noContent,
    });

    expect(row(wrapper, 'Lola').text()).toContain('Telegram account change pending');
    expect(row(wrapper, 'Ann').text()).not.toContain('Telegram account change pending');
    await button(row(wrapper, 'Lola'), 'Approve').trigger('click');
    await flushPromises();

    expect(received[1]).toMatchObject({ method: 'POST' });
    expect(received[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/members/u3/telegram-change/approve`);
    expect(row(wrapper, 'Lola').text()).not.toContain('Telegram account change pending');
    expect(wrapper.emitted('telegramChangeResolved')).toEqual([['u3', true]]);
  });

  it('denies a pending Telegram account change', async () => {
    const lola = member('u3', 'editor', { displayName: 'Lola', hasPendingTelegramChange: true });
    const { wrapper, received } = await mountPanel({
      'GET /members': () => Response.json({ data: [lola] }),
      'POST /members/u3/telegram-change/deny': noContent,
    });

    await button(row(wrapper, 'Lola'), 'Deny').trigger('click');
    await flushPromises();

    expect(received[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/members/u3/telegram-change/deny`);
    expect(row(wrapper, 'Lola').text()).not.toContain('Telegram account change pending');
    expect(wrapper.emitted('telegramChangeResolved')).toEqual([['u3', false]]);
  });

  it("keeps the pending change and shows the server's refusal under the member", async () => {
    const lola = member('u3', 'owner', { displayName: 'Lola', hasPendingTelegramChange: true });
    const { wrapper } = await mountPanel({
      'GET /members': () => Response.json({ data: [lola] }),
      'POST /members/u3/telegram-change/approve': () =>
        problem(403, 'Only an owner or admin manages the organization’s members.', {
          identityCode: 'OrganizationManagerRequired',
        }),
    });

    await button(row(wrapper, 'Lola'), 'Approve').trigger('click');
    await flushPromises();

    expect(row(wrapper, 'Lola').text()).toContain('Telegram account change pending');
    expect(row(wrapper, 'Lola').text()).toContain('Only an owner or admin manages the organization’s members.');
    expect(wrapper.emitted('telegramChangeResolved')).toBeUndefined();
  });

  it('removes the last owner like any member', async () => {
    const { wrapper, received } = await mountPanel({ 'DELETE /members/u1': noContent });

    await button(row(wrapper, 'Ann'), 'Remove').trigger('click');
    await button(row(wrapper, 'Ann'), 'Yes, remove').trigger('click');
    await flushPromises();

    expect(received[1]?.url.pathname).toBe(`/api/organizations/${organizationId}/members/u1`);
    expect(wrapper.findAll('li')).toHaveLength(1);
    expect(wrapper.text()).not.toContain('Ann');
    expect(wrapper.emitted('removed')).toEqual([['u1']]);
  });
});

describe('members panel reading the list', () => {
  type Wrapper = Awaited<ReturnType<typeof mountPanel>>['wrapper'];
  const listOf =
    (...data: ReadonlyArray<unknown>) =>
    () =>
      Response.json({ data });
  const refused = () => problem(503, 'The members could not be read.');
  const isBusy = (wrapper: Wrapper) => button(wrapper, 'Reload').attributes('aria-busy') === 'true';
  const names = (wrapper: Wrapper) => wrapper.findAll('li').map((item) => item.find('p').text());
  const alerts = (wrapper: Wrapper) => wrapper.findAll('[role="alert"]').map((alert) => alert.text());
  const reload = (wrapper: Wrapper) => (wrapper.vm as unknown as { reload: () => Promise<void> }).reload();

  /** Answers each read of the list with the next of `reads`, then mounts the panel. */
  async function mountReads(...reads: Array<() => Response | Promise<Response>>) {
    return mountPanel({ 'GET /members': () => reads.shift()!() });
  }

  it('is busy and says nothing of an empty list until the first answer', async () => {
    const first = held(listOf());
    const { wrapper } = await mountReads(first.answer);

    expect(isBusy(wrapper)).toBe(true);
    expect(wrapper.text()).not.toContain('No members yet.');
    first.release();
    await flushPromises();

    expect(isBusy(wrapper)).toBe(false);
    expect(wrapper.text()).toContain('No members yet.');
  });

  it('keeps the list on screen while it reads again', async () => {
    const next = held(listOf(bob));
    const { wrapper } = await mountReads(listOf(ann, bob), next.answer);

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();

    expect(isBusy(wrapper)).toBe(true);
    expect(names(wrapper)).toEqual(['Ann', 'bob']);
    next.release();
    await flushPromises();
    expect(names(wrapper)).toEqual(['bob']);
  });

  it('keeps the alert of a failed read while Reload reads again, with no list beside it', async () => {
    const next = held(listOf(bob));
    const { wrapper } = await mountReads(listOf(ann, bob), refused, next.answer);

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();
    expect(alerts(wrapper)).toEqual(['The members could not be read.']);
    expect(names(wrapper)).toEqual([]);
    expect(wrapper.text()).not.toContain('No members yet.');

    await button(wrapper, 'Reload').trigger('click');
    await flushPromises();
    expect(isBusy(wrapper)).toBe(true);
    expect(alerts(wrapper)).toEqual(['The members could not be read.']);
    expect(names(wrapper)).toEqual([]);
    expect(wrapper.text()).not.toContain('No members yet.');

    next.release();
    await flushPromises();
    expect(alerts(wrapper)).toEqual([]);
    expect(names(wrapper)).toEqual(['bob']);
  });

  it('empties the list again on a second failed read', async () => {
    const { wrapper } = await mountReads(refused, refused);

    await reload(wrapper);
    await flushPromises();

    expect(alerts(wrapper)).toEqual(['The members could not be read.']);
    expect(names(wrapper)).toEqual([]);
  });

  it('drops the read a newer one replaced', async () => {
    const slow = held(listOf(ann));
    const { wrapper, received } = await mountReads(listOf(ann, bob), slow.answer, listOf(bob));

    const first = reload(wrapper);
    await flushPromises();
    await Promise.all([first, reload(wrapper)]);
    slow.release();
    await flushPromises();

    expect(received[1]?.signal?.aborted).toBe(true);
    expect(names(wrapper)).toEqual(['bob']);
    expect(isBusy(wrapper)).toBe(false);
  });

  it('reads another organization, keeping the first one’s list or alert until the answer', async () => {
    const other = '11111111-2222-3333-4444-555555555555';
    const second = held(listOf(bob));
    const third = held(listOf(ann));
    const reads = [refused, third.answer];
    const { wrapper } = await mountPanel({
      'GET /members': () => reads.shift()!(),
      [`GET /api/organizations/${other}/members`]: second.answer,
    });

    await wrapper.setProps({ organizationId: other } as never);
    await flushPromises();
    expect(isBusy(wrapper)).toBe(true);
    expect(alerts(wrapper)).toEqual(['The members could not be read.']);
    second.release();
    await flushPromises();
    expect(alerts(wrapper)).toEqual([]);
    expect(names(wrapper)).toEqual(['bob']);

    await wrapper.setProps({ organizationId } as never);
    await flushPromises();
    expect(isBusy(wrapper)).toBe(true);
    expect(names(wrapper)).toEqual(['bob']);
    third.release();
    await flushPromises();
    expect(names(wrapper)).toEqual(['Ann']);
  });

  it('aborts the read when the panel goes', async () => {
    const { wrapper, received } = await mountReads(held(listOf()).answer);

    wrapper.unmount();

    expect(received[0]?.signal?.aborted).toBe(true);
  });
});
