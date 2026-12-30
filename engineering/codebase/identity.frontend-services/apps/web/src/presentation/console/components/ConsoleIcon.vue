<script lang="ts">
import { ConsoleIconName } from './ConsoleIconName';

/** @internal One stroke of a 24 × 24 glyph. */
type Shape =
  | { readonly tag: 'path'; readonly d: string }
  | { readonly tag: 'circle'; readonly cx: number; readonly cy: number; readonly r: number }
  | { readonly tag: 'rect'; readonly x: number; readonly y: number; readonly width: number; readonly height: number };

/** @internal The strokes of each glyph, drawn on a 24 × 24 grid with a 2px round stroke. */
const Glyphs: Readonly<Record<ConsoleIconName, ReadonlyArray<Shape>>> = {
  [ConsoleIconName.Menu]: [{ tag: 'path', d: 'M4 6h16M4 12h16M4 18h16' }],
  [ConsoleIconName.Overview]: [{ tag: 'path', d: 'M3 10.5 12 3l9 7.5V20a1 1 0 0 1-1 1h-5v-6H9v6H4a1 1 0 0 1-1-1z' }],
  [ConsoleIconName.Organization]: [
    { tag: 'rect', x: 4, y: 3, width: 16, height: 18 },
    { tag: 'path', d: 'M9 7h1M14 7h1M9 11h1M14 11h1M9 15h1M14 15h1M10 21v-3h4v3' },
  ],
  [ConsoleIconName.Members]: [
    { tag: 'circle', cx: 9, cy: 8, r: 3.5 },
    { tag: 'path', d: 'M2.5 20a6.5 6.5 0 0 1 13 0M16 4.5a3.5 3.5 0 0 1 0 7M18 14a6 6 0 0 1 3.5 6' },
  ],
  [ConsoleIconName.Invitations]: [
    { tag: 'rect', x: 3, y: 5, width: 18, height: 14 },
    { tag: 'path', d: 'm3 7 9 6 9-6' },
  ],
  [ConsoleIconName.Create]: [{ tag: 'path', d: 'M12 5v14M5 12h14' }],
};

/** Defines props for a console glyph. */
export interface ConsoleIconProps {
  /** The glyph to draw. */
  readonly name: ConsoleIconName;

  /** The rendered size in CSS pixels; the glyph is square. */
  readonly size?: number;
}
</script>
<script setup lang="ts">
import { computed } from 'vue';

/** Renders one console glyph in the current text colour, decorative. */
defineOptions({ name: 'ConsoleIcon' });
const props = withDefaults(defineProps<ConsoleIconProps>(), { size: 16 });

const shapes = computed(() => Glyphs[props.name]);
</script>

<template>
  <svg
    :width="props.size"
    :height="props.size"
    viewBox="0 0 24 24"
    fill="none"
    stroke="currentColor"
    stroke-width="2"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
    class="shrink-0"
  >
    <template v-for="(shape, index) in shapes" :key="index">
      <path v-if="shape.tag === 'path'" :d="shape.d" />
      <circle v-else-if="shape.tag === 'circle'" :cx="shape.cx" :cy="shape.cy" :r="shape.r" />
      <rect v-else :x="shape.x" :y="shape.y" :width="shape.width" :height="shape.height" rx="2" />
    </template>
  </svg>
</template>
