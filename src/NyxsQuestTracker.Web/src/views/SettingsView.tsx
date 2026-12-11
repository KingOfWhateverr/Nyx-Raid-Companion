import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { IconRefresh } from "../components/Icons";
import {
  buildKeyboardShortcutGroups,
  KeyboardShortcutsModal,
} from "../components/KeyboardShortcutsModal";
import { buildSettingsBackupPayload, parseSettingsBackupJson } from "../domain/settingsBackup";
import { formatDateTime, formatNumber, type TranslationKey } from "../i18n";
import { getAvailableLanguageOptions, useTranslation } from "../i18n/useTranslation";
import { type AppStoreState, appStore } from "../state/store";
import type {
  EventVisibilityMode,
  QuestVisibilitySettingsDto,
  UpdateQuestVisibilityRequestDto,
} from "../types/api";

interface SettingsViewProps {
  state: AppStoreState;
  onOpenShortcuts?: () => void;
}

const DEFAULT_VISIBILITY: QuestVisibilitySettingsDto = {
  christmasMode: "auto",
  halloweenMode: "auto",
  mortarStrikesMode: "auto",
  otherEventsMode: "auto",
  showArenaQuests: true,
};

type ModeKey = "christmasMode" | "halloweenMode" | "mortarStrikesMode" | "otherEventsMode";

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

export function SettingsView({ state, onOpenShortcuts }: SettingsViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const vis = state.questVisibility ?? DEFAULT_VISIBILITY;
  const rebuild = state.rebuildState ?? state.meta?.indexState ?? null;
  const isBuilding = rebuild?.state === "Building";
  const controlsDisabled = state.isUpdatingSettings || isBuilding;
  const languages = getAvailableLanguageOptions(state.localeSettings);

  const fileInputRef = useRef<HTMLInputElement>(null);
  const [backupFeedback, setBackupFeedback] = useState<{
    kind: "success" | "error";
    text: string;
  } | null>(null);
  const [confirmClearPins, setConfirmClearPins] = useState(false);
  const [isImportingBackup, setIsImportingBackup] = useState(false);
  const [localShortcutsOpen, setLocalShortcutsOpen] = useState(false);

  useEffect(() => {
    setConfirmClearPins(false);
  }, [state.selectedProfileId]);

  const questPinCount = state.pinnedQuestIds.size;
  const hideoutPinCount = state.pinnedHideoutTargets.size;
  const craftPinCount = state.pinnedCraftIds.size;
  const totalPinCount = questPinCount + hideoutPinCount + craftPinCount;
  const shortcutGroups = buildKeyboardShortcutGroups(t);

  const handleExportBackup = () => {
    const payload = buildSettingsBackupPayload(state);
    const json = JSON.stringify(payload, null, 2);
    const profileLabel = (state.activeProfile?.nickname || state.selectedProfileId || "profile")
      .trim()
      .replace(/[^a-zA-Z0-9_-]+/g, "-")
      .replace(/^-+|-+$/g, "");
    const dateStamp = new Date().toISOString().slice(0, 10);
    const filename = `nyxs-quest-tracker-backup-${profileLabel || "profile"}-${dateStamp}.json`;

    const blob = new Blob([json], { type: "application/json" });
    const url = URL.createObjectURL(blob);
    const link = document.createElement("a");
    link.href = url;
    link.download = filename;
    document.body.appendChild(link);
    link.click();
    link.remove();
    window.setTimeout(() => URL.revokeObjectURL(url), 1000);

    setBackupFeedback({
      kind: "success",
      text: t("settings.exportSuccess", {
        profile: state.activeProfile?.nickname || state.selectedProfileId || "PMC",
      }),
    });
  };

  const handleImportFileChange = async (e: JSX.TargetedEvent<HTMLInputElement>) => {
    const inputEl = e.currentTarget;
    const file = inputEl.files?.[0];
    if (!file) return;

    setIsImportingBackup(true);
    try {
      const raw = await file.text();
      const parsed = parseSettingsBackupJson(raw);
      if (!parsed.ok) {
        const errorKey =
          parsed.error === "invalid_json"
            ? "settings.importErrorInvalidJson"
            : parsed.error === "unsupported_schema"
              ? "settings.importErrorUnsupportedSchema"
              : parsed.error === "unsupported_version"
                ? "settings.importErrorUnsupportedVersion"
                : "settings.importErrorInvalidPayload";
        setBackupFeedback({ kind: "error", text: t(errorKey) });
        return;
      }

      await appStore.importSettingsBackup(parsed.data);
      setConfirmClearPins(false);
      setBackupFeedback({
        kind: "success",
        text: t("settings.importSuccess", {
          quests: formatNumber(parsed.data.pins.pinnedQuestIds.length, locale),
          hideout: formatNumber(parsed.data.pins.pinnedHideoutTargets.length, locale),
          crafts: formatNumber(parsed.data.pins.pinnedCraftIds.length, locale),
        }),
      });
    } catch (err) {
      setBackupFeedback({
        kind: "error",
        text: t("settings.importErrorFailed", {
          error: err instanceof Error ? err.message : "Unknown error",
        }),
      });
    } finally {
      inputEl.value = "";
      setIsImportingBackup(false);
    }
  };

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
      sptActive: vis.sptState?.showNonSeasonalEventQuests ?? vis.effective?.mortarStrikes,
    },
    {
      modeKey: "otherEventsMode",
      labelKey: "settings.visOtherEvents",
      mode: resolveMode(vis, "otherEventsMode", vis.showAllEventQuests),
      sptActive: vis.sptState?.showNonSeasonalEventQuests ?? vis.effective?.otherEvents,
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
                      {ctrl.sptActive ? t("settings.sptActiveHint") : t("settings.sptHiddenHint")}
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
                onChange={(e) => updateVisibility({ showArenaQuests: e.currentTarget.checked })}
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
                {rebuild?.completedUtc ? formatDateTime(rebuild.completedUtc, locale) : "—"}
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
              <span>{isBuilding ? t("settings.rebuilding") : t("settings.rebuildIndex")}</span>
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

        {/* Backup & Pin Management */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">{t("settings.backupTitle")}</h2>
          <p class="nqt-text-muted nqt-text-sm">{t("settings.backupDesc")}</p>

          <div class="nqt-backup-pin-summary nqt-mono">
            {t("settings.pinCounts", {
              quests: formatNumber(questPinCount, locale),
              hideout: formatNumber(hideoutPinCount, locale),
              crafts: formatNumber(craftPinCount, locale),
            })}
          </div>

          <div class="nqt-settings-actions">
            <button type="button" class="nqt-btn nqt-btn-primary" onClick={handleExportBackup}>
              {t("settings.exportBackup")}
            </button>

            <input
              ref={fileInputRef}
              type="file"
              accept=".json,application/json"
              class="nqt-file-input-hidden"
              aria-label={t("settings.importBackup")}
              onChange={(e) => void handleImportFileChange(e)}
            />
            <button
              type="button"
              class="nqt-btn nqt-btn-secondary"
              disabled={isImportingBackup || controlsDisabled}
              onClick={() => fileInputRef.current?.click()}
            >
              {t("settings.importBackup")}
            </button>

            {!confirmClearPins ? (
              <button
                type="button"
                class="nqt-btn nqt-btn-secondary"
                disabled={totalPinCount === 0 || isImportingBackup}
                onClick={() => setConfirmClearPins(true)}
              >
                {t("settings.clearAllPins")}
              </button>
            ) : (
              <div class="nqt-confirm-inline">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-danger"
                  onClick={() => {
                    appStore.clearAllPinsForActiveProfile();
                    setConfirmClearPins(false);
                    setBackupFeedback({ kind: "success", text: t("settings.pinsCleared") });
                  }}
                >
                  {t("settings.confirmClearAllPins")}
                </button>
                <button
                  type="button"
                  class="nqt-btn nqt-btn-xs"
                  onClick={() => setConfirmClearPins(false)}
                >
                  {t("settings.cancelClearPins")}
                </button>
              </div>
            )}
          </div>

          {backupFeedback && (
            <div
              class={`nqt-backup-feedback ${backupFeedback.kind === "success" ? "is-success" : "is-error"}`}
              role="status"
            >
              {backupFeedback.text}
            </div>
          )}
        </section>

        {/* Keyboard Shortcuts Reference */}
        <section class="nqt-settings-card">
          <div class="nqt-settings-card-head">
            <div>
              <h2 class="nqt-settings-title">{t("settings.shortcutsTitle")}</h2>
              <p class="nqt-text-muted nqt-text-sm">{t("settings.shortcutsDesc")}</p>
            </div>
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => (onOpenShortcuts ? onOpenShortcuts() : setLocalShortcutsOpen(true))}
            >
              {t("shortcuts.openModalBtn")}
            </button>
          </div>

          <div class="nqt-settings-shortcuts-list">
            {shortcutGroups.flatMap((group) =>
              group.rows.map((row) => (
                <div key={row.id} class="nqt-shortcut-row">
                  <span class="nqt-text-secondary nqt-text-sm">{row.label}</span>
                  <span class="nqt-shortcut-keys">
                    {row.keys.map((keyLabel) => (
                      <kbd key={`${row.id}-${keyLabel}`} class="nqt-kbd">
                        {keyLabel}
                      </kbd>
                    ))}
                  </span>
                </div>
              ))
            )}
          </div>
        </section>
      </div>

      {!onOpenShortcuts && (
        <KeyboardShortcutsModal
          open={localShortcutsOpen}
          onClose={() => setLocalShortcutsOpen(false)}
        />
      )}
    </div>
  );
}
