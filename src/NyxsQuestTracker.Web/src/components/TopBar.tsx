import type { JSX } from "preact";
import { formatTime, type TranslationKey } from "../i18n";
import { getAvailableLanguageOptions, useTranslation } from "../i18n/useTranslation";
import type { AppView } from "../state/router";
import { type AppStoreState, appStore } from "../state/store";
import {
  IconCatalog,
  IconMap,
  IconProgress,
  IconSearch,
  IconSettings,
  IconTree,
  IconUsers,
} from "./Icons";

interface TopBarProps {
  state: AppStoreState;
  onOpenSearch: () => void;
}

const NAV_ITEMS: Array<{
  view: AppView;
  labelKey: TranslationKey;
  renderIcon: () => JSX.Element;
}> = [
  { view: "tree", labelKey: "topbar.navTree", renderIcon: () => <IconTree size={15} /> },
  { view: "traders", labelKey: "topbar.navTraders", renderIcon: () => <IconUsers size={15} /> },
  { view: "maps", labelKey: "topbar.navMaps", renderIcon: () => <IconMap size={15} /> },
  { view: "catalog", labelKey: "topbar.navCatalog", renderIcon: () => <IconCatalog size={15} /> },
  {
    view: "progress",
    labelKey: "topbar.navProgress",
    renderIcon: () => <IconProgress size={15} />,
  },
  {
    view: "settings",
    labelKey: "topbar.navSettings",
    renderIcon: () => <IconSettings size={15} />,
  },
];

export function TopBar({ state, onOpenSearch }: TopBarProps): JSX.Element {
  const { locale, t } = useTranslation();
  const { route, profiles, selectedProfileId, activeProfile, syncHealth, rebuildState } = state;
  const isRebuilding = rebuildState?.state === "Building";
  const languages = getAvailableLanguageOptions(state.localeSettings);

  const syncLabel = isRebuilding
    ? t("topbar.syncRebuilding")
    : syncHealth === "live"
      ? t("topbar.syncLive")
      : syncHealth === "syncing"
        ? t("topbar.syncSyncing")
        : syncHealth === "paused"
          ? t("topbar.syncPaused")
          : t("topbar.syncRetrying");

  return (
    <header class="nqt-topbar">
      <div class="nqt-topbar-left">
        <button
          type="button"
          class="nqt-brand-btn"
          onClick={() => appStore.setView("tree")}
          title={t("topbar.brandTitle")}
        >
          <span class="nqt-brand-mark">NQT</span>
          <span class="nqt-brand-text">{t("topbar.brandName")}</span>
        </button>

        <nav class="nqt-nav" aria-label={t("topbar.navLabel")}>
          {NAV_ITEMS.map((item) => {
            const active = route.view === item.view;
            return (
              <button
                key={item.view}
                type="button"
                class={`nqt-nav-tab ${active ? "is-active" : ""}`}
                aria-current={active ? "page" : undefined}
                onClick={() => appStore.setView(item.view)}
              >
                {item.renderIcon()}
                <span>{t(item.labelKey)}</span>
              </button>
            );
          })}
        </nav>
      </div>

      <div class="nqt-topbar-right">
        <button
          type="button"
          class="nqt-search-trigger"
          onClick={onOpenSearch}
          title={t("topbar.searchTooltip")}
        >
          <IconSearch size={14} />
          <span class="nqt-search-trigger-label">{t("topbar.searchPlaceholder")}</span>
          <kbd class="nqt-kbd">Ctrl K</kbd>
        </button>

        <div class="nqt-profile-box">
          <select
            class="nqt-select nqt-profile-select"
            aria-label={t("topbar.profileAria")}
            value={selectedProfileId}
            onChange={(e) => {
              const target = e.currentTarget;
              void appStore.selectProfile(target.value);
            }}
          >
            {profiles.length === 0 ? (
              <option value="">{t("topbar.noProfile")}</option>
            ) : (
              profiles.map((p) => (
                <option key={p.profileId} value={p.profileId}>
                  {p.nickname || p.profileId}
                </option>
              ))
            )}
          </select>
          {activeProfile && (
            <div class="nqt-profile-pill">
              <span class="nqt-profile-side">{(activeProfile.side || "PMC").toUpperCase()}</span>
              <span class="nqt-profile-lvl">
                {t("common.levelShort", { level: activeProfile.level })}
              </span>
            </div>
          )}
        </div>

        <select
          class="nqt-select nqt-lang-select"
          aria-label={t("topbar.languageAria")}
          title={t("topbar.languageAria")}
          value={locale}
          disabled={state.isUpdatingSettings || isRebuilding}
          onChange={(e) => {
            void appStore.selectLocale(e.currentTarget.value);
          }}
        >
          {languages.map((lang) => (
            <option key={lang.code} value={lang.code}>
              {lang.code.toUpperCase()} · {lang.name}
            </option>
          ))}
        </select>

        <button
          type="button"
          class={`nqt-sync-pill is-${isRebuilding ? "syncing" : syncHealth}`}
          onClick={() => void appStore.pollTick(true)}
          title={
            state.lastSyncedAt
              ? t("topbar.syncTooltipWithTime", {
                  time: formatTime(state.lastSyncedAt, locale),
                })
              : t("topbar.syncTooltipDefault")
          }
        >
          <span class="nqt-sync-dot" />
          <span>{syncLabel}</span>
        </button>
      </div>
    </header>
  );
}
