import { readdirSync, readFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { describe, expect, it } from 'vitest';
import { IdentityErrorCodeConstants } from '../src/contracts';

/** The service's source folders, read-only: where every identity error code is declared. */
const SourceRoots = ['packages', 'service'].map((folder) =>
  resolve(import.meta.dirname, '../../../../identity.backend-services', folder),
);
/** A code declaration of any `*ErrorCodeConstants.cs`: its value is the code, whatever the constant is called. */
const CodeDeclarationRegex = /const string \w+ = "([A-Z]\w*)"/g;
/**
 * The declaration files of other APIs, whose codes the account kit never reads: the app-notice API and the BFF host.
 * Named, so a new `*ErrorCodeConstants.cs` is a mirrored family until it is listed here with its reason.
 */
const OtherApiFiles = new Set(['AppNoticeErrorCodeConstants.cs', 'BffErrorCodeConstants.cs']);
/** The folders a build writes, never read. */
const BuildFolders = new Set(['bin', 'obj']);

interface SourceFile {
  readonly name: string;
  readonly text: string;
}

function sourcesBelow(folder: string): SourceFile[] {
  return readdirSync(folder, { withFileTypes: true }).flatMap((entry) => {
    const path = join(folder, entry.name);
    if (entry.isDirectory()) return BuildFolders.has(entry.name) ? [] : sourcesBelow(path);
    return entry.name.endsWith('.cs') ? [{ name: entry.name, text: readFileSync(path, 'utf8') }] : [];
  });
}

const sources = SourceRoots.flatMap(sourcesBelow);
const declarationFiles = sources.filter((source) => source.name.endsWith('ErrorCodeConstants.cs'));

/** A constant of a declaration file whose value is a code, by name; the class that holds it is the file's one `static class`. */
const MemberDeclarationRegex = /const string (\w+) = "[A-Z]\w*"/g;
/** The calls that raise a coded error, and where the code stands among their arguments (counting from 0). */
const CodeSinks = [
  { call: 'IdentityErrors.Of(', codeAt: 2 },
  { call: 'InvalidCodeError(', codeAt: 0 },
] as const;
/** A code written as a member of a declaration class: `PhoneSignInErrorCodeConstants.InvalidPhoneNumber`. */
const ConstantMemberRegex = /^(\w+ErrorCodeConstants)\.(\w+)$/;
/**
 * A code a caller or an identity result hands on: a parameter named `code`, or the `Code` of an error. Its value is
 * written where the error is made, which is a member of a declaration class or the framework's own identity error.
 */
const ForwardedRegex = /^(code|[\w.!?[\]]+\.Code)$/;
/** A parameter in a helper's own declaration, such as `string code`: no call, so no code to read. */
const ParameterRegex = /^\w+\s+\w+$/;

/** The class a declaration file holds, with the names of its code constants. */
function declaredMembers(): Map<string, Set<string>> {
  return new Map(
    declarationFiles.flatMap((source) => {
      const className = /static class (\w+)/.exec(source.text)?.[1];
      const names = Array.from(source.text.matchAll(MemberDeclarationRegex), (match) => String(match[1]));
      return className ? [[className, new Set(names)] as const] : [];
    }),
  );
}

/** The index of the `"` that closes the string opened at `start`, past its escaped quotes. */
function endOfString(text: string, start: number): number {
  for (let index = start + 1; index < text.length; index++) {
    if (text.charAt(index) === '\\') index += 1;
    else if (text.charAt(index) === '"') return index;
  }
  return text.length - 1;
}

/** The arguments of the call whose `(` ends just before `start`, split at the top level; strings and brackets are read whole. */
function argumentsFrom(text: string, start: number): string[] {
  const args: string[] = [];
  let depth = 0;
  let current = '';
  for (let index = start; index < text.length; index++) {
    const char = text.charAt(index);
    if (char === '"') {
      const end = endOfString(text, index);
      current += text.slice(index, end + 1);
      index = end;
    } else if (char === '/' && text.charAt(index + 1) === '/') {
      index = text.indexOf('\n', index);
      if (index < 0) break;
    } else if ('([{'.includes(char)) {
      depth += 1;
      current += char;
    } else if (')]}'.includes(char) && depth === 0) {
      return [...args, current.trim()];
    } else if (')]}'.includes(char)) {
      depth -= 1;
      current += char;
    } else if (char === ',' && depth === 0) {
      args.push(current.trim());
      current = '';
    } else {
      current += char;
    }
  }
  return args;
}

/** The code each coded error of `text` is raised with, as written. */
function raisedCodes(text: string): string[] {
  return CodeSinks.flatMap(({ call, codeAt }) => {
    const codes: string[] = [];
    for (let at = text.indexOf(call); at >= 0; at = text.indexOf(call, at + call.length)) {
      const code = argumentsFrom(text, at + call.length)[codeAt];
      if (code === undefined) codes.push('(no code argument)');
      else if (!ParameterRegex.test(code)) codes.push(code);
    }
    return codes;
  });
}

/** The codes a written code can be: its two branches when it picks by a condition, else itself. */
function branchesOf(code: string): string[] {
  const picked = /\?\s*(.+?)\s*:\s*([^:]+)$/.exec(code);
  return picked ? [String(picked[1]), String(picked[2])] : [code];
}

/** The codes of `text` that are no member of a declaration class and no forwarded code, as `file: code`. */
function undeclaredCodes(file: string, text: string, members: ReadonlyMap<string, ReadonlySet<string>>): string[] {
  return raisedCodes(text)
    .flatMap(branchesOf)
    .filter((code) => {
      const member = ConstantMemberRegex.exec(code);
      if (member) return !members.get(String(member[1]))?.has(String(member[2]));
      return !ForwardedRegex.test(code);
    })
    .map((code) => `${file}: ${code}`);
}

/** Every code the service declares for its account API, in whichever `*ErrorCodeConstants.cs` it sits. */
function declaredCodes(): string[] {
  return declarationFiles
    .filter((source) => !OtherApiFiles.has(source.name))
    .flatMap((source) => Array.from(source.text.matchAll(CodeDeclarationRegex), (match) => String(match[1])));
}

describe('identity error code mirror', () => {
  it('every code the service declares, in any of its declaration files, has a mirror', () => {
    const declared = declaredCodes();
    const mirrored = new Set<string>(Object.values(IdentityErrorCodeConstants));

    // One code of the catalogue, and one of each family declared beside the feature that raises it.
    expect(declared).toEqual(
      expect.arrayContaining(['TwoFactorRequired', 'LastTrustedContact', 'PhoneCodeRateLimited']),
    );
    expect(declared.filter((code) => !mirrored.has(code))).toEqual([]);
  });

  it('every code a coded error is raised with is a member of a declaration class, or is forwarded', () => {
    const members = declaredMembers();
    const raised = sources.flatMap((source) => raisedCodes(source.text).map((code) => ({ file: source.name, code })));

    expect(raised.length).toBeGreaterThan(60);
    expect(raised).toContainEqual({
      file: 'InviteSignUpEndpointRouteBuilderExtensions.cs',
      code: 'PhoneSignInErrorCodeConstants.InvalidSignUpVerification',
    });
    expect(raised).toContainEqual({
      file: 'ConsoleRoute.cs',
      code: 'IdentityErrorCodeConstants.DuplicateOrganizationId',
    });
    expect(sources.flatMap((source) => undeclaredCodes(source.name, source.text, members))).toEqual([]);
  });

  it('names a code written outside a declaration class, or a member that is not declared', () => {
    const members = new Map([['PhoneSignInErrorCodeConstants', new Set(['PhoneCodeRateLimited'])]]);
    const sample = `
      private const string Local = "LocalCode";
      throw IdentityErrors.Of(AppErrorType.Validation, "A (tricky), message.", Local).ToException();
      throw IdentityErrors.Of(
          AppErrorType.Conflict, // a comment, with a ) in it
          $"Id {id}, taken.",
          "Inline").ToException();
      throw IdentityErrors.Of(AppErrorType.Conflict, "Fine.", PhoneSignInErrorCodeConstants.PhoneCodeRateLimited);
      throw IdentityErrors.Of(AppErrorType.Conflict, "Gone.", PhoneSignInErrorCodeConstants.Missing);
      return IdentityErrors.Of(type, error.Description, error.Code);
      failed = AccountCoreEndpoints.InvalidCodeError(Local);
      throw IdentityErrors.Of(type, "Pick.", isBlank(code) ? PhoneSignInErrorCodeConstants.PhoneCodeRateLimited : Local);
      internal static AppError InvalidCodeError(string code) => IdentityErrors.Of(type, "Wrong.", code);
    `;

    expect(undeclaredCodes('Sample.cs', sample, members)).toEqual([
      'Sample.cs: Local',
      'Sample.cs: "Inline"',
      'Sample.cs: PhoneSignInErrorCodeConstants.Missing',
      'Sample.cs: Local',
      'Sample.cs: Local',
    ]);
  });

  it('reads the declaration files of more than the catalogue, and names the other APIs it leaves out', () => {
    const names = new Set(declarationFiles.map((source) => source.name));

    expect(names.size).toBeGreaterThan(3);
    expect(names).toContain('IdentityErrorCodeConstants.cs');
    expect(names).toContain('TrustedContactErrorCodeConstants.cs');
    for (const other of OtherApiFiles) expect(names).toContain(other);
  });

  it('every mirrored code exists in the service', () => {
    const unknown = Object.values(IdentityErrorCodeConstants).filter(
      (code) => !sources.some((source) => source.text.includes(`"${code}"`)),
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
