import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { formatTime, type TranslationKey } from "../i18n";
import { getAvailableLanguageOptions, useTranslation } from "../i18n/useTranslation";
import type { AppView } from "../state/router";
import { type AppStoreState, appStore } from "../state/store";
import {
  IconActivity,
  IconDashboard,
  IconSearch,
  IconSettings,
  IconTasks,
  IconTree,
} from "./Icons";
import { PostRaidRecapPopover } from "./PostRaidRecapPopover";

interface TopBarProps {
  state: AppStoreState;
  onOpenSearch: () => void;
  onOpenShortcuts?: () => void;
  shortcutsOpen?: boolean;
  recapOpen?: boolean;
  onRecapOpenChange?: (open: boolean) => void;
  suppressRecapEscape?: boolean;
}

const NAV_ITEMS: Array<{
  view: AppView;
  labelKey: TranslationKey;
  renderIcon: () => JSX.Element;
}> = [
  {
    view: "dashboard",
    labelKey: "topbar.navDashboard",
    renderIcon: () => <IconDashboard size={15} />,
  },
  { view: "tasks", labelKey: "topbar.navTasks", renderIcon: () => <IconTasks size={15} /> },
  { view: "tree", labelKey: "topbar.navTree", renderIcon: () => <IconTree size={15} /> },
  {
    view: "settings",
    labelKey: "topbar.navSettings",
    renderIcon: () => <IconSettings size={15} />,
  },
];

export function TopBar({
  state,
  onOpenSearch,
  onOpenShortcuts,
  shortcutsOpen = false,
  recapOpen: controlledRecapOpen,
  onRecapOpenChange,
  suppressRecapEscape = false,
}: TopBarProps): JSX.Element {
  const { locale, t } = useTranslation();
  const { route, profiles, selectedProfileId, activeProfile, syncHealth, rebuildState } = state;
  const isRebuilding = rebuildState?.state === "Building";
  const languages = getAvailableLanguageOptions(state.localeSettings);
  const [localRecapOpen, setLocalRecapOpen] = useState(false);
  const recapOpen = controlledRecapOpen !== undefined ? controlledRecapOpen : localRecapOpen;
  const setRecapOpen = (next: boolean | ((prev: boolean) => boolean)) => {
    const resolved = typeof next === "function" ? next(recapOpen) : next;
    if (onRecapOpenChange) {
      onRecapOpenChange(resolved);
    } else {
      setLocalRecapOpen(resolved);
    }
  };
  const recapRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!recapOpen) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape" && !suppressRecapEscape) {
        e.preventDefault();
        e.stopPropagation();
        e.stopImmediatePropagation?.();
        setRecapOpen(false);
      }
    };
    const onPointerDown = (e: MouseEvent) => {
      const target = e.target as Node | null;
      if (target && recapRef.current && !recapRef.current.contains(target)) {
        setRecapOpen(false);
      }
    };
    window.addEventListener("keydown", onKeyDown, true);
    window.addEventListener("mousedown", onPointerDown);
    return () => {
      window.removeEventListener("keydown", onKeyDown, true);
      window.removeEventListener("mousedown", onPointerDown);
    };
  }, [recapOpen, suppressRecapEscape]);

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
          onClick={() => appStore.setView("dashboard")}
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
          aria-label={t("topbar.searchTooltip")}
          title={t("topbar.searchTooltip")}
        >
          <IconSearch size={14} />
          <span class="nqt-search-trigger-label">{t("topbar.searchPlaceholder")}</span>
          <kbd class="nqt-kbd">Ctrl K</kbd>
        </button>

        {onOpenShortcuts && (
          <button
            type="button"
            class={`nqt-shortcuts-trigger ${shortcutsOpen ? "is-open" : ""}`}
            onClick={onOpenShortcuts}
            aria-label={t("shortcuts.triggerAria")}
            aria-expanded={shortcutsOpen}
            aria-haspopup="dialog"
            title={t("shortcuts.triggerTitle")}
          >
            <span class="nqt-mono">?</span>
          </button>
        )}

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

        <div class="nqt-recap-wrap" ref={recapRef}>
          <button
            type="button"
            class={`nqt-recap-trigger ${recapOpen ? "is-open" : ""} ${state.unreadRecapCount > 0 ? "has-unread" : ""}`}
            aria-expanded={recapOpen}
            aria-haspopup="dialog"
            title={t("recap.triggerTitle")}
            onClick={() => {
              setRecapOpen((prev) => {
                const next = !prev;
                if (next) {
                  appStore.markRecapRead();
                }
                return next;
              });
            }}
          >
            <IconActivity size={14} />
            <span class="nqt-recap-trigger-label">{t("recap.triggerLabel")}</span>
            {state.unreadRecapCount > 0 && (
              <span class="nqt-recap-badge nqt-mono">{state.unreadRecapCount}</span>
            )}
          </button>
          {recapOpen && (
            <PostRaidRecapPopover
              events={state.recapEvents}
              questIndex={state.questIndex}
              onClose={() => setRecapOpen(false)}
              onOpenQuest={(questId) => {
                appStore.openQuestDrawer(questId);
                setRecapOpen(false);
              }}
              onClear={() => appStore.clearRecapEvents()}
            />
          )}
        </div>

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
