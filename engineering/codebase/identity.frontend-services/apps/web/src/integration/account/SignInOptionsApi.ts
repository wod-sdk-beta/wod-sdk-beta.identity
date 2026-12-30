import type { ApiFailure } from '@wod-sdk-beta/fe/foundation/http';
import { ResultExtensions, type Result } from '@wod-sdk-beta/fe/foundation/results';
import {
  type SignInMethodDto,
  SignInMethodIdConstants,
  type SignInOptionsDto,
} from '@wod-sdk-beta/fe-identity/contracts';
import type { SignInMethod, SignInOptions } from '../../domain/account';
import { accountApi } from './AccountApi';

/** Reads a declared method the pages can lay out; `null` for an id they do not know. */
function toMethod(method: SignInMethodDto): SignInMethod | null {
  switch (method.id) {
    case SignInMethodIdConstants.password:
      return { id: SignInMethodIdConstants.password };
    case SignInMethodIdConstants.phoneCode:
      return {
        id: SignInMethodIdConstants.phoneCode,
        countries: method.fields.find((field) => field.kind === 'phone')?.countries ?? [],
        codeRules: method.fields.find((field) => field.name === 'code')?.rules ?? [],
      };
    default:
      return null;
  }
}

/** Maps the service's declaration onto what the pages show. */
export function toSignInOptions(declaration: SignInOptionsDto): SignInOptions {
  return {
    brandName: declaration.brandName,
    theme: declaration.theme,
    backgroundImageUrl: declaration.backgroundUrl,
    signUpMode: declaration.signUpMode,
    isPersistenceOffered: declaration.isPersistenceOffered,
    isEmailEnabled: declaration.isEmailEnabled,
    isTrustedContactSignInEnabled: declaration.isTrustedContactSignInEnabled,
    methods: declaration.methods.map(toMethod).filter((method): method is SignInMethod => method !== null),
    passwordRules:
      declaration.methods.find((method) => method.id === SignInMethodIdConstants.password)?.passwordRules ?? [],
    signUpProfile: {
      displayName: declaration.signUpProfile.displayName,
      picture: declaration.signUpProfile.picture,
      pictureRules: declaration.signUpProfile.pictureRules,
    },
  };
}

/** Provides the sign-in declaration from `GET /api/account/sign-in-options`, in the browser's language. */
export const signInOptionsApi = {
  async get(clientId: string | null, signal?: AbortSignal): Promise<Result<SignInOptions, ApiFailure>> {
    const result = await accountApi.getSignInOptions({ clientId, signal });
    return result.ok ? ResultExtensions.ok(toSignInOptions(result.value)) : result;
  },
} as const;
