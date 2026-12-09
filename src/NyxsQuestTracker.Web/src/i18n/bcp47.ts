export const SPT_LOCALE_CODES = [
  "ch",
  "cz",
  "en",
  "es",
  "es-mx",
  "fr",
  "ge",
  "hu",
  "it",
  "jp",
  "kr",
  "pl",
  "po",
  "ro",
  "ru",
  "sk",
  "tu",
] as const;

export type LocaleCode = (typeof SPT_LOCALE_CODES)[number];

export interface LocaleLanguageInfo {
  code: LocaleCode;
  name: string;
  bcp47: string;
}

export const SPT_LANGUAGES: ReadonlyArray<LocaleLanguageInfo> = [
  { code: "en", name: "English", bcp47: "en-US" },
  { code: "ch", name: "简体中文", bcp47: "zh-CN" },
  { code: "cz", name: "Čeština", bcp47: "cs-CZ" },
  { code: "es", name: "Español", bcp47: "es-ES" },
  { code: "es-mx", name: "Español (México)", bcp47: "es-MX" },
  { code: "fr", name: "Français", bcp47: "fr-FR" },
  { code: "ge", name: "Deutsch", bcp47: "de-DE" },
  { code: "hu", name: "Magyar", bcp47: "hu-HU" },
  { code: "it", name: "Italiano", bcp47: "it-IT" },
  { code: "jp", name: "日本語", bcp47: "ja-JP" },
  { code: "kr", name: "한국어", bcp47: "ko-KR" },
  { code: "pl", name: "Polski", bcp47: "pl-PL" },
  { code: "po", name: "Português", bcp47: "pt-PT" },
  { code: "ro", name: "Română", bcp47: "ro-RO" },
  { code: "ru", name: "Русский", bcp47: "ru-RU" },
  { code: "sk", name: "Slovenčina", bcp47: "sk-SK" },
  { code: "tu", name: "Türkçe", bcp47: "tr-TR" },
];

const SPT_SET = new Set<string>(SPT_LOCALE_CODES);

const ALIAS_TO_SPT: Record<string, LocaleCode> = {
  zh: "ch",
  "zh-cn": "ch",
  "zh-hans": "ch",
  cs: "cz",
  "cs-cz": "cz",
  "en-us": "en",
  "en-gb": "en",
  "es-es": "es",
  "fr-fr": "fr",
  de: "ge",
  "de-de": "ge",
  "hu-hu": "hu",
  "it-it": "it",
  ja: "jp",
  "ja-jp": "jp",
  ko: "kr",
  "ko-kr": "kr",
  "pl-pl": "pl",
  pt: "po",
  "pt-pt": "po",
  "pt-br": "po",
  "ro-ro": "ro",
  "ru-ru": "ru",
  "sk-sk": "sk",
  tr: "tu",
  "tr-tr": "tu",
};

const BCP47_BY_SPT: Record<LocaleCode, string> = Object.fromEntries(
  SPT_LANGUAGES.map((l) => [l.code, l.bcp47])
) as Record<LocaleCode, string>;

const NAME_BY_SPT: Record<LocaleCode, string> = Object.fromEntries(
  SPT_LANGUAGES.map((l) => [l.code, l.name])
) as Record<LocaleCode, string>;

export function normalizeSptLocaleCode(code?: string | null): LocaleCode {
  if (!code) return "en";
  const lower = code.trim().toLowerCase();
  if (SPT_SET.has(lower)) {
    return lower as LocaleCode;
  }
  return ALIAS_TO_SPT[lower] ?? "en";
}

export function getBcp47LocaleTag(code?: string | null): string {
  const spt = normalizeSptLocaleCode(code);
  return BCP47_BY_SPT[spt] ?? "en-US";
}

export function getFallbackLanguageName(code?: string | null): string {
  const spt = normalizeSptLocaleCode(code);
  return NAME_BY_SPT[spt] ?? "English";
}

export function formatNumber(value: number, localeCode?: string | null): string {
  return new Intl.NumberFormat(getBcp47LocaleTag(localeCode)).format(value);
}

export function formatTime(
  value: string | number | Date,
  localeCode?: string | null
): string {
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat(getBcp47LocaleTag(localeCode), {
    hour: "2-digit",
    minute: "2-digit",
    second: "2-digit",
  }).format(date);
}

export function formatDateTime(
  value: string | number | Date,
  localeCode?: string | null
): string {
  const date = value instanceof Date ? value : new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat(getBcp47LocaleTag(localeCode), {
    dateStyle: "medium",
    timeStyle: "short",
  }).format(date);
}
