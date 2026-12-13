// The package carries no `@types/node`; `ErrorCodeMirror.test.ts` reads the service sources with this much of it.
declare module 'node:fs' {
  export function readFileSync(path: string, encoding: 'utf8'): string;
  export function readdirSync(
    path: string,
    options: { withFileTypes: true },
  ): { readonly name: string; isDirectory(): boolean }[];
}

declare module 'node:path' {
  export function join(...parts: string[]): string;
  export function resolve(...parts: string[]): string;
}

interface ImportMeta {
  readonly dirname: string;
}
