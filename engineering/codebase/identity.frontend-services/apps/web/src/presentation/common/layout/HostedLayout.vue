<script lang="ts">
import type { SignInRequest } from '../../../domain/account';

/** Defines props for the hosted pages' layout. */
export interface HostedLayoutProps {
  /** The app the pages serve, decoded from the route; names the client the declaration is loaded for. */
  readonly request: SignInRequest;

  /** Opens a hosted page in the app, in place of the full load its link would make. */
  readonly onNavigate: (path: string) => void;
}
</script>
<script setup lang="ts">
import { PressExtensions } from '@wod-sdk-beta/fe/foundation/dom';
import { SwapTransition } from '@wod-sdk-beta/fe/foundation/primitives';
import { Card } from '@wod-sdk-beta/fe/presentation/display';
import { computed } from 'vue';
import { RouterView } from 'vue-router';
import { provideHostedOptions, readHostedPageLink, useSignInOptions } from '../../../application/account';

/** Renders the frame the hosted pages keep while people move between them, in the instance's look. */
defineOptions({ name: 'HostedLayout' });

const props = defineProps<HostedLayoutProps>();

const { options, failure } = useSignInOptions(() => props.request.clientId);
provideHostedOptions({ options, failure });

/** A registry theme id as a class name; anything else falls back to the document's theme. */
const themeClass = computed(() => {
  const theme = options.value?.theme ?? '';
  return /^[a-z0-9-]+$/.test(theme) ? `theme-${theme}` : '';
});

/** Whether `url` is a path on this origin or an absolute HTTPS URL, the two the service accepts in its settings. */
function isBackgroundUrl(url: string): boolean {
  if (url.startsWith('/')) return !url.startsWith('//') && !url.includes('\\');
  try {
    return new URL(url).protocol === 'https:';
  } catch {
    return false;
  }
}

/** A same-origin or HTTPS image only; anything else keeps the theme's own backdrop. */
const backgroundImage = computed(() => {
  const url = options.value?.backgroundImageUrl;
  return url && isBackgroundUrl(url) ? `url("${encodeURI(url).replace(/"/g, '%22')}")` : null;
});

/** Turns a plain click on a link to another hosted page into in-app navigation, so the card persists. */
function followHostedLink(event: MouseEvent) {
  if (!PressExtensions.isPlainClick(event)) return;
  const link = event.target instanceof Element ? event.target.closest('a[href]') : null;
  if (!(link instanceof HTMLAnchorElement) || (link.target && link.target !== '_self') || link.hasAttribute('download'))
    return;
  const path = readHostedPageLink(link.href, window.location.origin);
  if (!path) return;
  event.preventDefault();
  props.onNavigate(path);
}
</script>

<template>
  <div
    :class="[
      themeClass,
      'min-h-dvh bg-background font-sans text-foreground',
      backgroundImage ? 'bg-cover bg-fixed bg-center' : 'surface-ambient',
    ]"
    :style="backgroundImage ? { backgroundImage } : undefined"
  >
    <main class="mx-auto flex min-h-dvh w-full max-w-md flex-col justify-center px-4 py-10" @click="followHostedLink">
      <Card class="hosted-card p-6 shadow-xl sm:p-8">
        <p class="mb-1 text-sm font-medium text-muted-foreground">{{ options?.brandName ?? 'Identity' }}</p>
        <RouterView v-slot="{ Component, route }">
          <SwapTransition>
            <component :is="Component" :key="route.path" />
          </SwapTransition>
        </RouterView>
      </Card>
    </main>
  </div>
</template>
