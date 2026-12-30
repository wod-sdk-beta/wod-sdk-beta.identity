import { mount, type DOMWrapper } from '@vue/test-utils';
import { afterEach } from 'vitest';

const wrappers: Array<ReturnType<typeof mount>> = [];

afterEach(() => {
  for (const wrapper of wrappers.splice(0)) wrapper.unmount();
});

/** Mounts a kit component into the document, so focus and form submission behave as in the browser. */
export function render(...args: Parameters<typeof mount>) {
  const [component, options] = args;
  const wrapper = mount(component, { attachTo: document.body, ...options });
  wrappers.push(wrapper);
  return wrapper;
}

/** Finds the button whose text is `text`, in a mounted component or one of its elements. */
export function button(wrapper: ReturnType<typeof mount> | DOMWrapper<Element>, text: string) {
  const found = wrapper.findAll('button').find((candidate) => candidate.text() === text);
  if (!found) throw new Error(`No button "${text}" in: ${wrapper.text()}`);
  return found;
}

/** The control the label reading `text` points at, its required asterisk aside; `null` without one. */
export function labelledControl(wrapper: ReturnType<typeof mount>, text: string): Element | null {
  const label = wrapper.findAll('label').find((candidate) => candidate.text().replace(/\s*\*$/, '') === text);
  const id = label?.attributes('for');
  const control = id ? wrapper.find(`[id="${id}"]`) : null;
  return control?.exists() ? control.element : null;
}

/** An answer that waits until `release`, for what a screen shows while its request runs. */
export function held(answer: () => Response) {
  let release!: () => void;
  const gate = new Promise<void>((resolve) => {
    release = resolve;
  });
  return { answer: () => gate.then(answer), release };
}
