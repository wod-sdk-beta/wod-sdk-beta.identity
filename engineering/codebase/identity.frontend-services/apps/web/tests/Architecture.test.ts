import { ESLint } from 'eslint';
import { describe, expect, it } from 'vitest';
import kitManifest from '../../../packages/fe-identity/package.json?raw';
import webManifest from '../package.json?raw';

const eslint = new ESLint();

/** The fe sdk ranges a workspace package declares, read from its manifest. */
function feRanges(manifestJson: string) {
  const manifest = JSON.parse(manifestJson) as {
    dependencies?: Record<string, string>;
    devDependencies?: Record<string, string>;
    peerDependencies?: Record<string, string>;
  };
  const sdk = '@wod-sdk-beta/fe';
  return {
    dependency: manifest.dependencies?.[sdk],
    dev: manifest.devDependencies?.[sdk],
    peer: manifest.peerDependencies?.[sdk],
  };
}

describe('fe sdk pin', () => {
  it('the frontend pins one fe sdk version', () => {
    const web = feRanges(webManifest);
    const kit = feRanges(kitManifest);

    const pin = web.dependency;
    expect(pin, 'apps/web pins the sdk exactly').toMatch(/^\d+\.\d+\.\d+$/);
    expect(kit.dev, 'fe-identity builds against the same version').toBe(pin);
    expect(kit.peer, 'fe-identity asks for that version or newer, below 0.1.0').toBe(`>=${pin} <0.1.0`);
  });
});

describe('application boundaries', () => {
  it('rejects a presentation import from application orchestration', async () => {
    const [result] = await eslint.lintText(
      "import Page from '../../presentation/console/pages/ConsolePage.vue'; void Page;",
      { filePath: 'src/application/system/Invalid.ts' },
    );
    expect(result?.messages.some((message) => message.ruleId === 'no-restricted-imports')).toBe(true);
  });

  it('allows the system integration seam', async () => {
    const [result] = await eslint.lintText("import { systemApi } from '../../integration/system'; void systemApi;", {
      filePath: 'src/application/system/Valid.ts',
    });
    expect(result?.messages).toEqual([]);
  });
});
