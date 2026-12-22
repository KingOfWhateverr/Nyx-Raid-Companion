import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { normalizeMapBucketId } from "../domain/taskIndex";
import { formatNumber, getBcp47LocaleTag, type TranslationKey, type Translator } from "../i18n";
import { getAvailableLanguageOptions, useTranslation } from "../i18n/useTranslation";
import type { AppView } from "../state/router";
import { type AppStoreState, appStore } from "../state/store";
import {
  IconActivity,
  IconCrosshair,
  IconDashboard,
  IconSearch,
  IconSettings,
  IconStory,
  IconTasks,
  IconTree,
  IconTrophy,
} from "./Icons";
import { PostRaidRecapPopover } from "./PostRaidRecapPopover";
import { TarkovClockPill } from "./TarkovClockPill";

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
    view: "raid-prep",
    labelKey: "topbar.navRaidPrep",
    renderIcon: () => <IconCrosshair size={15} />,
  },
  {
    view: "story",
    labelKey: "topbar.navStory",
    renderIcon: () => <IconStory size={15} />,
  },
  { view: "tasks", labelKey: "topbar.navTasks", renderIcon: () => <IconTasks size={15} /> },
  { view: "tree", labelKey: "topbar.navTree", renderIcon: () => <IconTree size={15} /> },
  {
    view: "stash",
    labelKey: "topbar.navStashHideout",
    renderIcon: () => <IconDashboard size={15} />,
  },
  {
    view: "dossier",
    labelKey: "topbar.navDossier",
    renderIcon: () => <IconTrophy size={15} />,
  },
  {
    view: "settings",
    labelKey: "topbar.navSettings",
    renderIcon: () => <IconSettings size={15} />,
  },
];

function tr(
  t: Translator,
  key: string,
  englishFallback: string,
  params?: Record<string, string | number>
): string {
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    params
  );
  if (res !== key) {
    return res;
  }
  if (!params) {
    return englishFallback;
  }
  return englishFallback.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, k: string) =>
    Object.hasOwn(params, k) ? String(params[k]) : full
  );
}

function formatSyncTime(value: string, localeCode: string): string {
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return "";
  return new Intl.DateTimeFormat(getBcp47LocaleTag(localeCode), {
    hour: "2-digit",
    minute: "2-digit",
  }).format(date);
}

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
  const activityLabel = tr(t, "recap.triggerLabel", "Activity");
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

  const formattedSyncTime = state.lastSyncedAt ? formatSyncTime(state.lastSyncedAt, locale) : "";
  const rawSideLower = (activeProfile?.side || "").trim().toLowerCase();
  const sideSlug = rawSideLower === "usec" || rawSideLower === "bear" ? rawSideLower : null;
  const raidMapId = normalizeMapBucketId(state.inRaidLocation);
  const raidMapName = raidMapId
    ? (state.taskIndex?.mapById.get(raidMapId)?.name ?? raidMapId)
    : null;
  const crestUrl = sideSlug ? `/raidboard/assets/factions/${sideSlug}` : null;
  const [crestFailed, setCrestFailed] = useState(false);

  useEffect(() => {
    setCrestFailed(false);
  }, [crestUrl]);

  const hasCriticalStoryHazard = Boolean(
    state.storyStatus?.activeHazards?.some((h) => h.severity === "Critical")
  );

  return (
    <header class="nrc-topbar">
      <div class="nrc-topbar-inner">
        <div class="nrc-topbar-left">
          <button
            type="button"
            class="nrc-brand-btn"
            onClick={() => appStore.setView("raid-prep")}
            title={t("topbar.brandTitle")}
          >
            <span class="nrc-brand-mark">NRC</span>
            <span class="nrc-brand-text">{t("topbar.brandName")}</span>
          </button>

          <nav class="nrc-nav" aria-label={t("topbar.navLabel")}>
            {NAV_ITEMS.map((item) => {
              const active = route.view === item.view;
              return (
                <button
                  key={item.view}
                  type="button"
                  class={`nrc-nav-tab ${active ? "is-active" : ""}`}
                  aria-current={active ? "page" : undefined}
                  onClick={() => appStore.setView(item.view)}
                >
                  {item.renderIcon()}
                  <span>{t(item.labelKey)}</span>
                  {item.view === "story" && hasCriticalStoryHazard && (
                    <span class="nrc-nav-hazard-dot" aria-hidden="true" />
                  )}
                </button>
              );
            })}
          </nav>
        </div>

        <div class="nrc-topbar-right">
          <button
            type="button"
            class="nrc-search-trigger"
            onClick={onOpenSearch}
            aria-label={t("topbar.searchTooltip")}
            title={t("topbar.searchTooltip")}
          >
            <IconSearch size={14} />
            <span class="nrc-search-trigger-label">
              {tr(t, "topbar.searchEverything", "Search tasks, items, crafts…")}
            </span>
            <kbd class="nrc-kbd">Ctrl K</kbd>
          </button>

          {onOpenShortcuts && (
            <button
              type="button"
              class={`nrc-shortcuts-trigger ${shortcutsOpen ? "is-open" : ""}`}
              onClick={onOpenShortcuts}
              aria-label={t("shortcuts.triggerAria")}
              aria-expanded={shortcutsOpen}
              aria-haspopup="dialog"
              title={t("shortcuts.triggerTitle")}
            >
              <span class="nrc-mono">?</span>
            </button>
          )}

          <div class="nrc-profile-box">
            <select
              class="nrc-select nrc-profile-select"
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
            <TarkovClockPill selectedMapId={route.map} meta={state.meta} />
            {state.inRaid && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs nrc-in-raid-badge"
                disabled={!raidMapId}
                onClick={() => appStore.jumpToActiveRaid()}
              >
                In Raid{state.inRaidCharacter === "scav" && " (Scav)"}
                {raidMapName && `: ${raidMapName}`}
              </button>
            )}
            {activeProfile && (
              <div class="nrc-profile-pill">
                {crestUrl && !crestFailed && (
                  <img
                    class="nrc-profile-faction-crest"
                    src={crestUrl}
                    alt={activeProfile.side}
                    onError={() => setCrestFailed(true)}
                  />
                )}
                <span class="nrc-profile-side">{(activeProfile.side || "PMC").toUpperCase()}</span>
                <span class="nrc-profile-lvl">
                  {t("common.levelShort", { level: activeProfile.level })}
                </span>
                {(activeProfile.prestigeLevel ?? 0) > 0 && (
                  <span class="nrc-tag nrc-gold-text">P{activeProfile.prestigeLevel}</span>
                )}
              </div>
            )}
            {state.cashBalances !== null && (
              <div
                class="nrc-profile-cash-strip nrc-mono"
                style={{ fontVariantNumeric: "tabular-nums" }}
              >
                <span>₽{formatNumber(state.cashBalances.rub, locale)}</span>
                <span>${formatNumber(state.cashBalances.usd, locale)}</span>
                <span>€{formatNumber(state.cashBalances.eur, locale)}</span>
              </div>
            )}
          </div>

          <select
            class="nrc-select nrc-lang-select nrc-topbar-locale-select"
            style={{ maxWidth: "76px" }}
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
                {lang.code.toLowerCase() === locale.toLowerCase()
                  ? lang.code.toUpperCase()
                  : `${lang.code.toUpperCase()} · ${lang.name}`}
              </option>
            ))}
          </select>

          <div class="nrc-recap-wrap" ref={recapRef}>
            <button
              type="button"
              class={`nrc-recap-trigger ${recapOpen ? "is-open" : ""} ${state.unreadRecapCount > 0 ? "has-unread" : ""}`}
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
              <span class="nrc-recap-trigger-label">
                {activityLabel === "Recap" ? "Activity" : activityLabel}
              </span>
              {state.unreadRecapCount > 0 && (
                <span class="nrc-recap-badge nrc-mono">{state.unreadRecapCount}</span>
              )}
            </button>
            {recapOpen && (
              <PostRaidRecapPopover
                events={state.recapEvents}
                taskIndex={state.taskIndex}
                onClose={() => setRecapOpen(false)}
                onOpenTask={(taskId) => {
                  appStore.openTaskDrawer(taskId);
                  setRecapOpen(false);
                }}
                onClear={() => appStore.clearRecapEvents()}
              />
            )}
          </div>

          <button
            type="button"
            class={`nrc-sync-pill is-${isRebuilding ? "syncing" : syncHealth}`}
            onClick={() => void appStore.pollTick(true)}
            title={
              formattedSyncTime
                ? t("topbar.syncTooltipWithTime", {
                    time: formattedSyncTime,
                  })
                : t("topbar.syncTooltipDefault")
            }
          >
            <span class="nrc-sync-dot" />
            <span>{syncLabel}</span>
          </button>
        </div>
      </div>
    </header>
  );
}
