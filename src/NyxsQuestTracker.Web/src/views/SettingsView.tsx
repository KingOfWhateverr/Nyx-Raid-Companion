import type { JSX } from "preact";
import { IconRefresh } from "../components/Icons";
import { formatDateTime, formatNumber, type TranslationKey } from "../i18n";
import {
  getAvailableLanguageOptions,
  useTranslation,
} from "../i18n/useTranslation";
import { appStore, type AppStoreState } from "../state/store";
import type {
  EventVisibilityMode,
  QuestVisibilitySettingsDto,
  UpdateQuestVisibilityRequestDto,
} from "../types/api";

interface SettingsViewProps {
  state: AppStoreState;
}

const DEFAULT_VISIBILITY: QuestVisibilitySettingsDto = {
  christmasMode: "auto",
  halloweenMode: "auto",
  mortarStrikesMode: "auto",
  otherEventsMode: "auto",
  showArenaQuests: true,
};

type ModeKey =
  | "christmasMode"
  | "halloweenMode"
  | "mortarStrikesMode"
  | "otherEventsMode";

function resolveMode(
  vis: QuestVisibilitySettingsDto,
  modeKey: ModeKey,
  legacyBool?: boolean
): EventVisibilityMode {
  const mode = vis[modeKey];
  if (mode === "auto" || mode === "show" || mode === "hide") {
    return mode;
  }
  return legacyBool ? "show" : "hide";
}

export function SettingsView({ state }: SettingsViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const vis = state.questVisibility ?? DEFAULT_VISIBILITY;
  const rebuild = state.rebuildState ?? state.meta?.indexState ?? null;
  const isBuilding = rebuild?.state === "Building";
  const controlsDisabled = state.isUpdatingSettings || isBuilding;
  const languages = getAvailableLanguageOptions(state.localeSettings);

  const updateVisibility = (patch: Partial<UpdateQuestVisibilityRequestDto>) => {
    void appStore.saveQuestVisibility(patch);
  };

  const eventControls: Array<{
    modeKey: ModeKey;
    labelKey: TranslationKey;
    mode: EventVisibilityMode;
    sptActive: boolean | undefined;
  }> = [
    {
      modeKey: "christmasMode",
      labelKey: "settings.visChristmas",
      mode: resolveMode(vis, "christmasMode", vis.showChristmasEventQuests),
      sptActive: vis.sptState?.christmasActive ?? vis.effective?.christmas,
    },
    {
      modeKey: "halloweenMode",
      labelKey: "settings.visHalloween",
      mode: resolveMode(vis, "halloweenMode", vis.showHalloweenEventQuests),
      sptActive: vis.sptState?.halloweenActive ?? vis.effective?.halloween,
    },
    {
      modeKey: "mortarStrikesMode",
      labelKey: "settings.visMortar",
      mode: resolveMode(vis, "mortarStrikesMode", vis.showMortarStrikesEventQuests),
      sptActive:
        vis.sptState?.showNonSeasonalEventQuests ?? vis.effective?.mortarStrikes,
    },
    {
      modeKey: "otherEventsMode",
      labelKey: "settings.visOtherEvents",
      mode: resolveMode(vis, "otherEventsMode", vis.showAllEventQuests),
      sptActive:
        vis.sptState?.showNonSeasonalEventQuests ?? vis.effective?.otherEvents,
    },
  ];

  const buildStateLabel = (() => {
    const raw = rebuild?.state ?? "Ready";
    if (raw === "Building") return t("settings.stateBuilding");
    if (raw === "Error") return t("settings.stateError");
    if (raw === "Ready") return t("settings.stateReady");
    return raw;
  })();

  return (
    <div class="nqt-settings-view">
      <div class="nqt-settings-grid">
        {/* Profile Card */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">{t("settings.profileTitle")}</h2>
          <p class="nqt-text-muted nqt-text-sm">{t("settings.profileDesc")}</p>
          <div class="nqt-form-row">
            <label class="nqt-label" for="nqt-settings-profile">
              {t("settings.profileLabel")}
            </label>
            <select
              id="nqt-settings-profile"
              class="nqt-select"
              value={state.selectedProfileId}
              onChange={(e) => void appStore.selectProfile(e.currentTarget.value)}
            >
              {state.profiles.map((p) => (
                <option key={p.profileId} value={p.profileId}>
                  {p.nickname || p.profileId} · {(p.side || "PMC").toUpperCase()} ·{" "}
                  {t("common.levelShort", { level: p.level })}
                </option>
              ))}
            </select>
          </div>
          {state.activeProfile && (
            <div class="nqt-settings-meta nqt-mono">
              <span>{t("settings.profileId", { id: state.activeProfile.profileId })}</span>
              <span>
                {state.activeProfile.nickname} ({state.activeProfile.side.toUpperCase()}{" "}
                {t("common.levelShort", { level: state.activeProfile.level })})
              </span>
            </div>
          )}
        </section>

        {/* Quest Visibility */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">{t("settings.visibilityTitle")}</h2>
          <p class="nqt-text-muted nqt-text-sm">{t("settings.visibilityDesc")}</p>
          <div class="nqt-visibility-stack">
            {eventControls.map((ctrl) => (
              <div key={ctrl.modeKey} class="nqt-visibility-row">
                <div class="nqt-visibility-info">
                  <label class="nqt-label" for={`nqt-vis-${ctrl.modeKey}`}>
                    {t(ctrl.labelKey)}
                  </label>
                  {ctrl.mode === "auto" && ctrl.sptActive !== undefined && (
                    <span
                      class={`nqt-visibility-hint ${ctrl.sptActive ? "is-active" : "is-hidden"}`}
                    >
                      {ctrl.sptActive
                        ? t("settings.sptActiveHint")
                        : t("settings.sptHiddenHint")}
                    </span>
                  )}
                </div>
                <select
                  id={`nqt-vis-${ctrl.modeKey}`}
                  class="nqt-select nqt-mode-select"
                  value={ctrl.mode}
                  disabled={controlsDisabled}
                  onChange={(e) =>
                    updateVisibility({
                      [ctrl.modeKey]: e.currentTarget.value as EventVisibilityMode,
                    })
                  }
                >
                  <option value="auto">{t("settings.modeAuto")}</option>
                  <option value="show">{t("settings.modeShow")}</option>
                  <option value="hide">{t("settings.modeHide")}</option>
                </select>
              </div>
            ))}

            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showArenaQuests}
                disabled={controlsDisabled}
                onChange={(e) =>
                  updateVisibility({ showArenaQuests: e.currentTarget.checked })
                }
              />
              <span>{t("settings.visArena")}</span>
            </label>
          </div>
        </section>

        {/* Language & Diagnostics */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">{t("settings.localeTitle")}</h2>
          <div class="nqt-form-row">
            <label class="nqt-label" for="nqt-settings-language">
              {t("settings.languageLabel")}
            </label>
            <select
              id="nqt-settings-language"
              class="nqt-select"
              value={locale}
              disabled={controlsDisabled}
              onChange={(e) => void appStore.selectLocale(e.currentTarget.value)}
            >
              {languages.map((lang) => (
                <option key={lang.code} value={lang.code}>
                  {lang.code.toUpperCase()} · {lang.name}
                </option>
              ))}
            </select>
          </div>
          <div class="nqt-settings-kv">
            <div>
              <span class="nqt-text-muted">{t("settings.activeLocale")}</span>
              <strong class="nqt-mono">{locale}</strong>
            </div>
            <div>
              <span class="nqt-text-muted">{t("settings.discoveredLocales")}</span>
              <span class="nqt-mono">
                {state.localeSettings?.availableLocaleCodes?.join(", ") || locale}
              </span>
            </div>
            <div>
              <span class="nqt-text-muted">{t("settings.modVersion")}</span>
              <span class="nqt-mono">{state.meta?.modVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nqt-text-muted">{t("settings.catalogStats")}</span>
              <span class="nqt-mono">
                {state.tree
                  ? t("settings.catalogStatsValue", {
                      quests: formatNumber(state.tree.stats.questCount, locale),
                      objectives: formatNumber(state.tree.stats.leafCount, locale),
                      ms: formatNumber(state.tree.buildDurationMs, locale),
                    })
                  : "—"}
              </span>
            </div>
          </div>
        </section>

        {/* Index Rebuild */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">{t("settings.indexTitle")}</h2>
          <div class="nqt-settings-kv">
            <div>
              <span class="nqt-text-muted">{t("settings.buildState")}</span>
              <span
                class={`nqt-status-badge is-compact ${isBuilding ? "is-active" : rebuild?.lastError ? "is-failed" : "is-complete"}`}
              >
                {buildStateLabel}
              </span>
            </div>
            <div>
              <span class="nqt-text-muted">{t("settings.indexVersion")}</span>
              <span class="nqt-mono">{state.meta?.indexVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nqt-text-muted">{t("settings.completedUtc")}</span>
              <span class="nqt-mono">
                {rebuild?.completedUtc
                  ? formatDateTime(rebuild.completedUtc, locale)
                  : "—"}
              </span>
            </div>
            {rebuild?.lastError && (
              <div>
                <span class="nqt-text-muted">{t("settings.lastError")}</span>
                <span class="nqt-mono nqt-warn-text">{rebuild.lastError}</span>
              </div>
            )}
          </div>

          <div class="nqt-settings-actions">
            <button
              type="button"
              class="nqt-btn nqt-btn-primary"
              disabled={isBuilding || state.isUpdatingSettings}
              onClick={() => void appStore.triggerIndexRebuild()}
            >
              <IconRefresh size={14} />
              <span>
                {isBuilding ? t("settings.rebuilding") : t("settings.rebuildIndex")}
              </span>
            </button>
            <button
              type="button"
              class="nqt-btn nqt-btn-secondary"
              onClick={() => void appStore.refreshRebuildStatus()}
            >
              {t("settings.refreshStatus")}
            </button>
          </div>
        </section>
      </div>
    </div>
  );
}
