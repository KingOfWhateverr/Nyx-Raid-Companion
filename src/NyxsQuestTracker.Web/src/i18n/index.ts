import {
  formatDateTime,
  formatNumber,
  formatTime,
  getBcp47LocaleTag,
  getFallbackLanguageName,
  normalizeSptLocaleCode,
  SPT_LANGUAGES,
  SPT_LOCALE_CODES,
  type LocaleCode,
  type LocaleLanguageInfo,
} from "./bcp47";
import ch from "./translations/ch";
import cz from "./translations/cz";
import en from "./translations/en";
import es from "./translations/es";
import esMx from "./translations/es-mx";
import fr from "./translations/fr";
import ge from "./translations/ge";
import hu from "./translations/hu";
import it from "./translations/it";
import jp from "./translations/jp";
import kr from "./translations/kr";
import pl from "./translations/pl";
import po from "./translations/po";
import ro from "./translations/ro";
import ru from "./translations/ru";
import sk from "./translations/sk";
import tu from "./translations/tu";
import type {
  TranslationDictionary,
  TranslationKey,
  TranslationParams,
} from "./types";

export const LOCALE_DICTIONARIES: Record<LocaleCode, TranslationDictionary> = {
  ch,
  cz,
  en,
  es,
  "es-mx": esMx,
  fr,
  ge,
  hu,
  it,
  jp,
  kr,
  pl,
  po,
  ro,
  ru,
  sk,
  tu,
};

function interpolate(template: string, params?: TranslationParams): string {
  if (!params) return template;
  return template.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, key: string) => {
    if (Object.prototype.hasOwnProperty.call(params, key)) {
      return String(params[key]);
    }
    return full;
  });
}

export function t(
  localeCode: string | null | undefined,
  key: TranslationKey,
  params?: TranslationParams
): string {
  const code = normalizeSptLocaleCode(localeCode);
  const dict = LOCALE_DICTIONARIES[code] ?? en;
  const raw = dict[key] ?? en[key] ?? key;
  return interpolate(raw, params);
}

export type Translator = (key: TranslationKey, params?: TranslationParams) => string;

export function createTranslator(localeCode: string | null | undefined): Translator {
  const code = normalizeSptLocaleCode(localeCode);
  return (key, params) => t(code, key, params);
}

export {
  formatDateTime,
  formatNumber,
  formatTime,
  getBcp47LocaleTag,
  getFallbackLanguageName,
  normalizeSptLocaleCode,
  SPT_LANGUAGES,
  SPT_LOCALE_CODES,
};
export type {
  LocaleCode,
  LocaleLanguageInfo,
  TranslationDictionary,
  TranslationKey,
  TranslationParams,
};
