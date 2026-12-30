import { useLocale } from '@wod-sdk-beta/fe/foundation/i18n';

/** Resolves one kit message: its key under `IdentityKit.`, the English fallback, and the values it interpolates. */
export type AccountText = (key: string, fallback: string, values?: Readonly<Record<string, string | number>>) => string;

/** Returns the message resolver: `IdentityKit.{key}` of the `LocaleProvider`, else the English fallback. */
export function useAccountText(): AccountText {
  const locale = useLocale();
  return (key, fallback, values) => locale.t(`IdentityKit.${key}`, values, fallback);
}
