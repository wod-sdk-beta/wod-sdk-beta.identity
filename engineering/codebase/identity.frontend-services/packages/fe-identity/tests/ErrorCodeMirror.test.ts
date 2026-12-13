import { readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { IdentityErrorCodeConstants } from '../src/contracts';

/** The service's packages, where the codes declared outside the catalogue live. */
const PackagesPath = resolve(import.meta.dirname, '../../../../identity.backend-services/packages');
/** The service's catalogue of codes, read from the sibling backend workspace. */
const CataloguePath = join(PackagesPath, 'Abstractions/Core/IdentityErrorCodeConstants.cs');
/** A catalogue constant, whose name is its value; `ProblemCodeKey` (the extension's name) is therefore not a code. */
const CodeDeclarationRegex = /const string (\w+) = "\1"/g;
/** The folders a build writes, never read. */
const BuildFolders = new Set(['bin', 'obj']);

function declaredCodes(): string[] {
  return Array.from(readFileSync(CataloguePath, 'utf8').matchAll(CodeDeclarationRegex), (match) => String(match[1]));
}

function sourcesBelow(folder: string): string[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);
    if (entry.isDirectory()) return BuildFolders.has(entry.name) ? [] : sourcesBelow(path);
    return entry.name.endsWith('.cs') ? [readFileSync(path, 'utf8')] : [];
  });
}

describe('identity error code mirror', () => {
  it('every code the service catalogue declares has a mirror', () => {
    const declared = declaredCodes();
    const mirrored = new Set<string>(Object.values(IdentityErrorCodeConstants));

    expect(declared).toContain('TwoFactorRequired');
    expect(declared.filter((code) => !mirrored.has(code))).toEqual([]);
  });

  it('every mirrored code exists in the service', () => {
    const sources = sourcesBelow(PackagesPath);

    const unknown = Object.values(IdentityErrorCodeConstants).filter(
      (code) => !sources.some((source) => source.includes(`"${code}"`)),
    );

    expect(unknown).toEqual([]);
  });

  it('every mirrored key is its code in camelCase', () => {
    const misnamed = Object.entries(IdentityErrorCodeConstants).filter(
      ([key, code]) => key !== code.charAt(0).toLowerCase() + code.slice(1),
    );

    expect(misnamed).toEqual([]);
  });
});
