import { watch } from 'vue';

/**
 * Moves focus to the heading of the step a multi-step form just opened, so a keyboard or screen-reader user lands on the
 * new step instead of on a control that is gone. Focus moves only when `step` changes, after the new step rendered
 * (`flush: 'post'`); the first render takes no focus, and a re-render of the same step, such as a refused submit's
 * alert, leaves focus where the person is. A step with no heading (`headingOf` answers none) takes none.
 *
 * Each step's heading is a `tabindex="-1"` element, which a script can focus and Tab never stops at.
 */
export function useStepFocus<TStep>(step: () => TStep, headingOf: (step: TStep) => HTMLElement | null | undefined) {
  watch(
    step,
    (current) => {
      headingOf(current)?.focus();
    },
    { flush: 'post' },
  );
}
