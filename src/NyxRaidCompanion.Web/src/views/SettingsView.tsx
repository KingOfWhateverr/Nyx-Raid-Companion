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

function resolveMode(vis: QuestVisibilitySettingsDto, modeKey: ModeKey): EventVisibilityMode {
  const mode = vis[modeKey];
  if (mode === "auto" || mode === "show" || mode === "hide") {
    return mode;
  }
  return "auto";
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
    const filename = `nyx-raid-companion-backup-${profileLabel || "profile"}-${dateStamp}.json`;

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
      mode: resolveMode(vis, "christmasMode"),
      sptActive: vis.sptState?.christmasActive ?? vis.effective?.christmas,
    },
    {
      modeKey: "halloweenMode",
      labelKey: "settings.visHalloween",
      mode: resolveMode(vis, "halloweenMode"),
      sptActive: vis.sptState?.halloweenActive ?? vis.effective?.halloween,
    },
    {
      modeKey: "mortarStrikesMode",
      labelKey: "settings.visMortar",
      mode: resolveMode(vis, "mortarStrikesMode"),
      sptActive: vis.sptState?.showNonSeasonalEventQuests ?? vis.effective?.mortarStrikes,
    },
    {
      modeKey: "otherEventsMode",
      labelKey: "settings.visOtherEvents",
      mode: resolveMode(vis, "otherEventsMode"),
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
    <div class="nrc-settings-view">
      <div class="nrc-settings-grid">
        {/* Profile Card */}
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.profileTitle")}</h2>
          <p class="nrc-text-muted nrc-text-sm">{t("settings.profileDesc")}</p>
          <div class="nrc-form-row">
            <label class="nrc-label" for="nrc-settings-profile">
              {t("settings.profileLabel")}
            </label>
            <select
              id="nrc-settings-profile"
              class="nrc-select"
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
            <div class="nrc-settings-meta nrc-mono">
              <span>{t("settings.profileId", { id: state.activeProfile.profileId })}</span>
              <span>
                {state.activeProfile.nickname} ({state.activeProfile.side.toUpperCase()}{" "}
                {t("common.levelShort", { level: state.activeProfile.level })})
              </span>
            </div>
          )}
        </section>

        {/* Quest Visibility */}
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.visibilityTitle")}</h2>
          <p class="nrc-text-muted nrc-text-sm">{t("settings.visibilityDesc")}</p>
          <div class="nrc-visibility-stack">
            {eventControls.map((ctrl) => (
              <div key={ctrl.modeKey} class="nrc-visibility-row">
                <div class="nrc-visibility-info">
                  <label class="nrc-label" for={`nrc-vis-${ctrl.modeKey}`}>
                    {t(ctrl.labelKey)}
                  </label>
                  {ctrl.mode === "auto" && ctrl.sptActive !== undefined && (
                    <span
                      class={`nrc-visibility-hint ${ctrl.sptActive ? "is-active" : "is-hidden"}`}
                    >
                      {ctrl.sptActive ? t("settings.sptActiveHint") : t("settings.sptHiddenHint")}
                    </span>
                  )}
                </div>
                <select
                  id={`nrc-vis-${ctrl.modeKey}`}
                  class="nrc-select nrc-mode-select"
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

            <label class="nrc-checkbox-row">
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
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.localeTitle")}</h2>
          <div class="nrc-form-row">
            <label class="nrc-label" for="nrc-settings-language">
              {t("settings.languageLabel")}
            </label>
            <select
              id="nrc-settings-language"
              class="nrc-select"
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
          <div class="nrc-settings-kv">
            <div>
              <span class="nrc-text-muted">{t("settings.activeLocale")}</span>
              <strong class="nrc-mono">{locale}</strong>
            </div>
            <div>
              <span class="nrc-text-muted">{t("settings.discoveredLocales")}</span>
              <span class="nrc-mono">
                {state.localeSettings?.availableLocaleCodes?.join(", ") || locale}
              </span>
            </div>
            <div>
              <span class="nrc-text-muted">{t("settings.modVersion")}</span>
              <span class="nrc-mono">{state.meta?.modVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nrc-text-muted">{t("settings.catalogStats")}</span>
              <span class="nrc-mono">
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
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.indexTitle")}</h2>
          <div class="nrc-settings-kv">
            <div>
              <span class="nrc-text-muted">{t("settings.buildState")}</span>
              <span
                class={`nrc-status-badge is-compact ${isBuilding ? "is-active" : rebuild?.lastError ? "is-failed" : "is-complete"}`}
              >
                {buildStateLabel}
              </span>
            </div>
            <div>
              <span class="nrc-text-muted">{t("settings.indexVersion")}</span>
              <span class="nrc-mono">{state.meta?.indexVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nrc-text-muted">{t("settings.completedUtc")}</span>
              <span class="nrc-mono">
                {rebuild?.completedUtc ? formatDateTime(rebuild.completedUtc, locale) : "—"}
              </span>
            </div>
            {rebuild?.lastError && (
              <div>
                <span class="nrc-text-muted">{t("settings.lastError")}</span>
                <span class="nrc-mono nrc-warn-text">{rebuild.lastError}</span>
              </div>
            )}
          </div>

          <div class="nrc-settings-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-primary"
              disabled={isBuilding || state.isUpdatingSettings}
              onClick={() => void appStore.triggerIndexRebuild()}
            >
              <IconRefresh size={14} />
              <span>{isBuilding ? t("settings.rebuilding") : t("settings.rebuildIndex")}</span>
            </button>
            <button
              type="button"
              class="nrc-btn nrc-btn-secondary"
              onClick={() => void appStore.refreshRebuildStatus()}
            >
              {t("settings.refreshStatus")}
            </button>
          </div>
        </section>

        {/* Backup & Pin Management */}
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.backupTitle")}</h2>
          <p class="nrc-text-muted nrc-text-sm">{t("settings.backupDesc")}</p>

          <div class="nrc-backup-pin-summary nrc-mono">
            {t("settings.pinCounts", {
              quests: formatNumber(questPinCount, locale),
              hideout: formatNumber(hideoutPinCount, locale),
              crafts: formatNumber(craftPinCount, locale),
            })}
          </div>

          <div class="nrc-settings-actions">
            <button type="button" class="nrc-btn nrc-btn-primary" onClick={handleExportBackup}>
              {t("settings.exportBackup")}
            </button>

            <input
              ref={fileInputRef}
              type="file"
              accept=".json,application/json"
              class="nrc-file-input-hidden"
              aria-label={t("settings.importBackup")}
              onChange={(e) => void handleImportFileChange(e)}
            />
            <button
              type="button"
              class="nrc-btn nrc-btn-secondary"
              disabled={isImportingBackup || controlsDisabled}
              onClick={() => fileInputRef.current?.click()}
            >
              {t("settings.importBackup")}
            </button>

            {!confirmClearPins ? (
              <button
                type="button"
                class="nrc-btn nrc-btn-secondary"
                disabled={totalPinCount === 0 || isImportingBackup}
                onClick={() => setConfirmClearPins(true)}
              >
                {t("settings.clearAllPins")}
              </button>
            ) : (
              <div class="nrc-confirm-inline">
                <button
                  type="button"
                  class="nrc-btn nrc-btn-danger"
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
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => setConfirmClearPins(false)}
                >
                  {t("settings.cancelClearPins")}
                </button>
              </div>
            )}
          </div>

          {backupFeedback && (
            <div
              class={`nrc-backup-feedback ${backupFeedback.kind === "success" ? "is-success" : "is-error"}`}
              role="status"
            >
              {backupFeedback.text}
            </div>
          )}
        </section>

        {/* Keyboard Shortcuts Reference */}
        <section class="nrc-settings-card">
          <div class="nrc-settings-card-head">
            <div>
              <h2 class="nrc-settings-title">{t("settings.shortcutsTitle")}</h2>
              <p class="nrc-text-muted nrc-text-sm">{t("settings.shortcutsDesc")}</p>
            </div>
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => (onOpenShortcuts ? onOpenShortcuts() : setLocalShortcutsOpen(true))}
            >
              {t("shortcuts.openModalBtn")}
            </button>
          </div>

          <div class="nrc-settings-shortcuts-list">
            {shortcutGroups.flatMap((group) =>
              group.rows.map((row) => (
                <div key={row.id} class="nrc-shortcut-row">
                  <span class="nrc-text-secondary nrc-text-sm">{row.label}</span>
                  <span class="nrc-shortcut-keys">
                    {row.keys.map((keyLabel) => (
                      <kbd key={`${row.id}-${keyLabel}`} class="nrc-kbd">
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
