import { useMemo } from "preact/hooks";
import { useActiveLocale } from "../state/store";
import type { LocaleLanguageDto, LocaleSettingsResponseDto } from "../types/api";
import {
  createTranslator,
  getFallbackLanguageName,
  normalizeSptLocaleCode,
  SPT_LANGUAGES,
  type Translator,
} from "./index";

export function useTranslation(): {
  locale: string;
  t: Translator;
} {
  const locale = useActiveLocale();
  const t = useMemo(() => createTranslator(locale), [locale]);
  return { locale, t };
}

export function getAvailableLanguageOptions(
  localeSettings: LocaleSettingsResponseDto | null | undefined
): LocaleLanguageDto[] {
  if (localeSettings?.languages && localeSettings.languages.length > 0) {
    return localeSettings.languages;
  }
  if (
    localeSettings?.availableLocaleCodes &&
    localeSettings.availableLocaleCodes.length > 0
  ) {
    const seen = new Set<string>();
    const list: LocaleLanguageDto[] = [];
    for (const rawCode of localeSettings.availableLocaleCodes) {
      const trimmed = rawCode.trim();
      if (!trimmed) continue;
      const lower = trimmed.toLowerCase();
      if (seen.has(lower)) continue;
      seen.add(lower);
      list.push({
        code: trimmed,
        name: getFallbackLanguageName(normalizeSptLocaleCode(trimmed)),
      });
    }
    if (list.length > 0) {
      return list;
    }
  }
  return SPT_LANGUAGES.map((l) => ({ code: l.code, name: l.name }));
}
