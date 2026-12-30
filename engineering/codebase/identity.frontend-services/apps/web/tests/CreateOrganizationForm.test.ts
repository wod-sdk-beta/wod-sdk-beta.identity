import { flushPromises, mount } from '@vue/test-utils';
import { ResultExtensions } from '@wod-sdk-beta/fe/foundation/results';
import { afterEach, describe, expect, it, vi } from 'vitest';
import CreateOrganizationForm from '../src/presentation/console/components/CreateOrganizationForm.vue';

const wrappers: Array<ReturnType<typeof mount>> = [];

afterEach(() => {
  for (const wrapper of wrappers.splice(0)) wrapper.unmount();
});

function render() {
  const create = vi.fn(async () => ResultExtensions.ok({ id: 'o1', name: 'Acme', slug: 'acme' }));
  const wrapper = mount(CreateOrganizationForm, { props: { create: create as never }, attachTo: document.body });
  wrappers.push(wrapper);
  return { wrapper, create };
}

/** The error shown under the input named `name`, found through the input's `aria-describedby`; not its helper. */
function errorUnder(wrapper: ReturnType<typeof mount>, name: string) {
  const ids = wrapper.get(`input[name="${name}"]`).attributes('aria-describedby')?.split(' ') ?? [];
  const id = ids.find((candidate) => candidate.endsWith('-error'));
  return id ? wrapper.get(`[id="${id}"]`).text() : null;
}

describe('CreateOrganizationForm validation on blur', () => {
  it('shows the message of a blurred empty required field, before any submit', async () => {
    const { wrapper, create } = render();

    expect(errorUnder(wrapper, 'name')).toBeNull();
    await wrapper.get('input[name="name"]').trigger('blur');
    await flushPromises();

    expect(errorUnder(wrapper, 'name')).toBe('Enter the organization’s name.');
    expect(errorUnder(wrapper, 'slug')).toBeNull();
    expect(create).not.toHaveBeenCalled();
  });

  it('shows the handle’s message when the blurred handle is empty, and clears it once the handle is valid', async () => {
    const { wrapper } = render();

    await wrapper.get('input[name="slug"]').trigger('blur');
    await flushPromises();
    expect(errorUnder(wrapper, 'slug')).toBe('Use lowercase letters, digits and single hyphens, such as ocharo.');

    await wrapper.get('input[name="slug"]').setValue('acme');
    await wrapper.get('input[name="slug"]').trigger('blur');
    await flushPromises();
    expect(errorUnder(wrapper, 'slug')).toBeNull();
  });
});
