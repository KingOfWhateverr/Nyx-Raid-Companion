import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { IconRefresh } from "../components/Icons";
import { KeyboardShortcutsModal } from "../components/KeyboardShortcutsModal";
import {
  buildSettingsBackupPayload,
  parseSettingsBackupJson,
  type RaidBoardBackupPayload,
} from "../domain/settingsBackup";
import {
  formatNumber,
  getBcp47LocaleTag,
  type TranslationKey,
  translateWithFallback as tr,
} from "../i18n";
import { getAvailableLanguageOptions, useTranslation } from "../i18n/useTranslation";
import { type AppStoreState, appStore, getActiveLocale } from "../state/store";
import type {
  EventVisibilityMode,
  TaskVisibilitySettingsDto,
  UpdateTaskVisibilityRequestDto,
} from "../types/api";

interface SettingsViewProps {
  state: AppStoreState;
  onOpenShortcuts?: () => void;
}

const DEFAULT_VISIBILITY: TaskVisibilitySettingsDto = {
  christmasMode: "auto",
  halloweenMode: "auto",
  mortarStrikesMode: "auto",
  otherEventsMode: "auto",
  showArenaTasks: true,
};

type ModeKey = "christmasMode" | "halloweenMode" | "mortarStrikesMode" | "otherEventsMode";

function resolveMode(vis: TaskVisibilitySettingsDto, modeKey: ModeKey): EventVisibilityMode {
  const mode = vis[modeKey];
  if (mode === "auto" || mode === "show" || mode === "hide") {
    return mode;
  }
  return "auto";
}

const HOME_DIR_PATTERNS: readonly RegExp[] = [
  /[A-Za-z]:\\Users\\(?:[^\\/:*?"<>|\r\n]+(?=\\)|[^\\/\s"']+)/gi,
  /\/Users\/(?:[^/\r\n"']+(?=\/)|[^/\s"']+)/gi,
  /\/home\/[^/\s"']+/gi,
];

function scrubLocalUserPaths(text: string): string {
  let scrubbed = text;
  for (const pattern of HOME_DIR_PATTERNS) {
    scrubbed = scrubbed.replace(pattern, "<redacted-path>");
  }
  return scrubbed;
}

export function buildRedactedDiagnosticsReport(state: AppStoreState): string {
  const modVersion = state.meta?.modVersion ?? "unknown";
  const apiVersion = state.tree?.apiVersion ?? "unknown";
  const indexVersion = state.meta?.indexVersion ?? state.tree?.indexVersion ?? "unknown";
  const stats = state.tree?.stats;
  const statsText = stats
    ? `${stats.taskCount} tasks, ${stats.leafCount} objectives, ${stats.unresolvedLeafCount} unresolved, ${state.tree?.buildDurationMs ?? 0} ms`
    : "unavailable";

  const rebuild = state.rebuildState ?? state.meta?.indexState ?? null;
  const buildState = rebuild?.state ?? "Ready";
  const serverLocale = state.localeSettings?.currentLocaleCode || state.meta?.localeCode || "en";
  const activeLocale = getActiveLocale(state);
  const discoveredLocales = state.localeSettings?.availableLocaleCodes?.join(", ") || serverLocale;
  const localeSummary =
    state.uiLocaleOverride && activeLocale.toLowerCase() !== serverLocale.toLowerCase()
      ? `${activeLocale} (server: ${serverLocale}, discovered: ${discoveredLocales})`
      : `${activeLocale} (discovered: ${discoveredLocales})`;

  const hasPmc = Boolean(state.activeProfile?.profileId);
  const sideLabel = state.activeProfile?.side?.trim()
    ? state.activeProfile.side.trim().toUpperCase()
    : hasPmc
      ? "UNINITIALIZED"
      : "NO_PROFILE";
  const levelLabel = hasPmc ? `Lv.${state.activeProfile?.level ?? 0}` : "—";
  const hideoutFir = state.hideoutProgress?.hideoutFirPolicy ?? "unknown";

  const vis = state.taskVisibility ?? DEFAULT_VISIBILITY;
  const eff = vis.effective;
  const visSummary = eff
    ? `christmas=${eff.christmas}, halloween=${eff.halloween}, mortar=${eff.mortarStrikes}, other=${eff.otherEvents}, arena=${eff.arena}`
    : `christmas=${vis.christmasMode ?? "auto"}, halloween=${vis.halloweenMode ?? "auto"}, mortar=${vis.mortarStrikesMode ?? "auto"}, other=${vis.otherEventsMode ?? "auto"}, arena=${vis.showArenaTasks}`;

  const lines = [
    `Nyx Raid Companion: ${modVersion} (API ${apiVersion})`,
    `Index: ${indexVersion} (${statsText})`,
    `Build / Sync: ${buildState} / ${state.syncHealth}`,
    `Locale: ${localeSummary}`,
    `PMC Context: ${sideLabel} ${levelLabel} · Hideout FIR: ${hideoutFir}`,
    `Event Visibility: ${visSummary}`,
  ];
  if (state.meta?.isFikaServer || state.meta?.isRemoteClient) {
    lines.push(
      `Co-op: fika=${Boolean(state.meta?.isFikaServer)}, remoteClient=${Boolean(state.meta?.isRemoteClient)}`
    );
  }
  if (rebuild?.lastError) {
    lines.push(`Last Error: ${scrubLocalUserPaths(rebuild.lastError)}`);
  }
  return lines.join("\n");
}

async function copyTextToClipboard(text: string): Promise<void> {
  if (typeof navigator !== "undefined" && navigator.clipboard?.writeText) {
    try {
      await navigator.clipboard.writeText(text);
      return;
    } catch {
      // Fall through to legacy textarea copy when Clipboard API is restricted on LAN origins.
    }
  }

  const area = document.createElement("textarea");
  area.value = text;
  area.setAttribute("readonly", "true");
  area.style.position = "fixed";
  area.style.opacity = "0";
  document.body.appendChild(area);
  area.select();
  document.execCommand?.("copy");
  area.remove();
}

export function SettingsView({ state, onOpenShortcuts }: SettingsViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const vis = state.taskVisibility ?? DEFAULT_VISIBILITY;
  const rebuild = state.rebuildState ?? state.meta?.indexState ?? null;
  const isBuilding = rebuild?.state === "Building";
  const isRemoteClient = state.meta?.isRemoteClient === true;
  const controlsDisabled = state.isUpdatingSettings || isBuilding;
  const hostOnlyDisabled = controlsDisabled || isRemoteClient;
  const languages = getAvailableLanguageOptions(state.localeSettings);

  const fileInputRef = useRef<HTMLInputElement>(null);
  const [backupFeedback, setBackupFeedback] = useState<{
    kind: "success" | "error";
    text: string;
  } | null>(null);
  const [visibilityError, setVisibilityError] = useState<string | null>(null);
  const [confirmClearPins, setConfirmClearPins] = useState(false);
  const [isImportingBackup, setIsImportingBackup] = useState(false);
  const [pendingCrossProfileBackup, setPendingCrossProfileBackup] = useState<{
    payload: RaidBoardBackupPayload;
    targetProfileId: string;
  } | null>(null);
  const [localShortcutsOpen, setLocalShortcutsOpen] = useState(false);
  const [diagnosticsCopied, setDiagnosticsCopied] = useState(false);
  const copyFeedbackTimerRef = useRef<number | null>(null);

  useEffect(() => {
    return () => {
      if (copyFeedbackTimerRef.current !== null) {
        window.clearTimeout(copyFeedbackTimerRef.current);
      }
    };
  }, []);

  useEffect(() => {
    setConfirmClearPins(false);
    setPendingCrossProfileBackup(null);
  }, [state.selectedProfileId]);

  const taskPinCount = state.pinnedTaskIds.size;
  const hideoutPinCount = state.pinnedHideoutTargets.size;
  const craftPinCount = state.pinnedCraftIds.size + state.pinnedCraftUnlockIds.size;
  const itemPinCount = state.pinnedItemTpls.size;
  const achievementPinCount = state.pinnedAchievementIds.size;
  const endingPinCount = state.pinnedEndingId ? 1 : 0;
  const totalPinCount =
    taskPinCount +
    hideoutPinCount +
    craftPinCount +
    itemPinCount +
    achievementPinCount +
    endingPinCount;

  const handleExportBackup = () => {
    const payload = buildSettingsBackupPayload(state);
    const json = JSON.stringify(payload, null, 2);
    const profileLabel = (
      state.activeProfile?.nickname ||
      (state.showInternalIds && state.selectedProfileId) ||
      "profile"
    )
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
        profile:
          state.activeProfile?.nickname ||
          (state.showInternalIds && state.selectedProfileId) ||
          "PMC",
      }),
    });
  };

  const applyParsedBackup = async (payload: RaidBoardBackupPayload, targetProfileId?: string) => {
    const result = await appStore.importSettingsBackup(payload, targetProfileId);
    if (!result.ok) {
      if (result.error === "save_failed") {
        setBackupFeedback({
          kind: "error",
          text: t("settings.importErrorFailed", {
            error: t("settings.stateError"),
          }),
        });
        return;
      }
      const errorKey =
        result.error === "invalid_json"
          ? "settings.importErrorInvalidJson"
          : result.error === "unsupported_schema"
            ? "settings.importErrorUnsupportedSchema"
            : result.error === "unsupported_version"
              ? "settings.importErrorUnsupportedVersion"
              : "settings.importErrorInvalidPayload";
      setBackupFeedback({ kind: "error", text: t(errorKey) });
      return;
    }

    setConfirmClearPins(false);
    setPendingCrossProfileBackup(null);
    const importedNotesCount =
      result.data.notes !== undefined ? Object.keys(result.data.notes).length : 0;
    const text =
      importedNotesCount > 0
        ? t("settings.importSuccessWithNotes", {
            quests: formatNumber(result.data.pins.pinnedTaskIds.length, locale),
            hideout: formatNumber(result.data.pins.pinnedHideoutTargets.length, locale),
            crafts: formatNumber(result.data.pins.pinnedCraftIds.length, locale),
            notes: formatNumber(importedNotesCount, locale),
          })
        : t("settings.importSuccess", {
            quests: formatNumber(result.data.pins.pinnedTaskIds.length, locale),
            hideout: formatNumber(result.data.pins.pinnedHideoutTargets.length, locale),
            crafts: formatNumber(result.data.pins.pinnedCraftIds.length, locale),
          });
    setBackupFeedback({ kind: "success", text });
  };

  const handleImportFileChange = async (e: JSX.TargetedEvent<HTMLInputElement>) => {
    const inputEl = e.currentTarget;
    const file = inputEl.files?.[0];
    if (!file) return;
    const activeProfileId = state.selectedProfileId || state.activeProfile?.profileId || "";

    setIsImportingBackup(true);
    setPendingCrossProfileBackup(null);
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

      if (parsed.data.profileId && activeProfileId && parsed.data.profileId !== activeProfileId) {
        setBackupFeedback(null);
        setPendingCrossProfileBackup({
          payload: parsed.data,
          targetProfileId: activeProfileId,
        });
        return;
      }

      await applyParsedBackup(parsed.data, activeProfileId || undefined);
    } catch (err) {
      setBackupFeedback({
        kind: "error",
        text: t("settings.importErrorFailed", {
          error: err instanceof Error && err.message ? err.message : t("settings.stateError"),
        }),
      });
    } finally {
      inputEl.value = "";
      setIsImportingBackup(false);
    }
  };

  const updateVisibility = (patch: Partial<UpdateTaskVisibilityRequestDto>) => {
    setVisibilityError(null);
    void appStore.saveTaskVisibility(patch).catch((err: unknown) => {
      const message = err instanceof Error && err.message ? err.message : t("settings.stateError");
      setVisibilityError(message);
    });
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
      sptActive: vis.sptState?.showNonSeasonalEventTasks ?? vis.effective?.mortarStrikes,
    },
    {
      modeKey: "otherEventsMode",
      labelKey: "settings.visOtherEvents",
      mode: resolveMode(vis, "otherEventsMode"),
      sptActive: vis.sptState?.showNonSeasonalEventTasks ?? vis.effective?.otherEvents,
    },
  ];

  const hasActiveOrOverriddenEvents = eventControls.some(
    (ctrl) => ctrl.mode !== "auto" || ctrl.sptActive === true
  );
  const hasEventTasksInCatalog = Boolean(
    state.taskIndex?.allTasks.some((q) =>
      Boolean(q.event && (q.event.isOfferGate || q.event.categories.length > 0))
    )
  );
  const expandSeasonalByDefault = hasActiveOrOverriddenEvents || hasEventTasksInCatalog;
  const archivedAchievementCount = (state.achievementsProgress?.achievements ?? []).filter(
    (a) => a.isUnobtainable && !a.isUnlocked
  ).length;
  const showArchivedAchievementsControl =
    archivedAchievementCount > 0 || state.showArchivedAchievements;

  const buildStateRaw = rebuild?.state ?? "Ready";
  const buildStateLabel = (() => {
    if (buildStateRaw === "NotStarted") return t("settings.stateNotStarted");
    if (buildStateRaw === "Building") return t("settings.stateBuilding");
    if (buildStateRaw === "Failed" || buildStateRaw === "Error") return t("settings.stateError");
    if (buildStateRaw === "Ready") return t("settings.stateReady");
    return buildStateRaw;
  })();
  const isBuildFailed =
    rebuild?.state === "Failed" || rebuild?.state === "Error" || Boolean(rebuild?.lastError);
  const buildStateBadgeClass = isBuilding
    ? "is-active"
    : isBuildFailed
      ? "is-failed"
      : buildStateRaw === "Ready"
        ? "is-complete"
        : "is-locked";

  return (
    <div class="nrc-settings-view">
      <div class="nrc-settings-grid nrc-settings-layout">
        <section class="nrc-settings-card">
          <h2 class="nrc-settings-title">{t("settings.appearanceTitle")}</h2>
          <div class="nrc-form-row">
            <span class="nrc-label" id="nrc-theme-label">
              {t("settings.themeLabel")}
            </span>
            <div class="nrc-segmented" role="group" aria-labelledby="nrc-theme-label">
              {(["dark", "light", "system"] as const).map((theme) => (
                <button
                  key={theme}
                  type="button"
                  class={`nrc-seg-btn ${state.theme === theme ? "is-active" : ""}`}
                  aria-pressed={state.theme === theme}
                  onClick={() => appStore.setTheme(theme)}
                >
                  {t(
                    {
                      dark: "settings.themeDark",
                      light: "settings.themeLight",
                      system: "settings.themeSystem",
                    }[theme] as TranslationKey
                  )}
                </button>
              ))}
            </div>
          </div>
          <div class="nrc-form-row">
            <label class="nrc-label" for="nrc-settings-language">
              {t("settings.languageLabel")}
            </label>
            <select
              id="nrc-settings-language"
              class="nrc-select"
              value={locale}
              disabled={!isRemoteClient && controlsDisabled}
              onChange={(e) => void appStore.selectLocale(e.currentTarget.value)}
            >
              {languages.map((lang) => {
                const displayName =
                  lang.code.toLowerCase() === "po" && lang.name.toLowerCase() === "portugal"
                    ? "Português"
                    : lang.name;
                return (
                  <option key={lang.code} value={lang.code}>
                    {lang.code.toUpperCase()} · {displayName}
                  </option>
                );
              })}
            </select>
          </div>
          {isRemoteClient && (
            <div class="nrc-settings-meta">
              {tr(
                t,
                "settings.browserUiLocaleHint",
                "Browser UI only — host controls game data language"
              )}
            </div>
          )}
          <div class="nrc-form-row">
            <label class="nrc-label" for="nrc-settings-profile">
              {t("settings.profileTitle")}
            </label>
            <select
              id="nrc-settings-profile"
              class="nrc-select"
              value={state.selectedProfileId}
              onChange={(e) => void appStore.selectProfile(e.currentTarget.value)}
            >
              {state.profiles.map((p, index) => (
                <option key={p.profileId} value={p.profileId}>
                  {p.nickname || (state.showInternalIds ? p.profileId : `PMC ${index + 1}`)} ·{" "}
                  {(p.side || "PMC").toUpperCase()} · {t("common.levelShort", { level: p.level })}
                </option>
              ))}
            </select>
          </div>
          {state.showInternalIds && state.activeProfile && (
            <div class="nrc-settings-meta nrc-mono">
              {t("settings.profileId", { id: state.activeProfile.profileId })}
            </div>
          )}
          <label class="nrc-checkbox-row">
            <input
              type="checkbox"
              checked={state.autoFocusRaidMap}
              onChange={(e) => appStore.setAutoFocusRaidMap(e.currentTarget.checked)}
            />
            <span>{t("settings.autoFocusRaidMap")}</span>
          </label>
          <label class="nrc-checkbox-row">
            <input
              type="checkbox"
              checked={state.autoInRaidHud}
              onChange={(e) => appStore.setAutoInRaidHud(e.currentTarget.checked)}
            />
            <span>
              {tr(t, "settings.autoInRaidHud", "Switch to In-Raid View when a raid starts")}
            </span>
          </label>
          <label class="nrc-checkbox-row">
            <input
              type="checkbox"
              checked={state.autoUnpinCompleted}
              onChange={(e) => appStore.setAutoUnpinCompleted(e.currentTarget.checked)}
            />
            <span>{tr(t, "settings.autoUnpinCompleted", "Auto-unpin completed objectives")}</span>
          </label>
          <div class="nrc-settings-actions">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={onOpenShortcuts ?? (() => setLocalShortcutsOpen(true))}
            >
              {t("settings.viewKeyboardShortcuts")}
            </button>
          </div>
        </section>

        <section class="nrc-settings-card">
          <div
            class="nrc-card-head-row"
            style={{ display: "flex", alignItems: "center", gap: "8px" }}
          >
            <h2 class="nrc-settings-title" style={{ margin: 0 }}>
              {t("settings.visibilityTitle")}
            </h2>
            {isRemoteClient && (
              <span class="nrc-tag nrc-host-only-badge">
                {tr(t, "settings.hostOnlyBadge", "Host only")}
              </span>
            )}
          </div>
          <div class="nrc-visibility-stack">
            <label class="nrc-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showArenaTasks}
                disabled={hostOnlyDisabled}
                onChange={(e) => updateVisibility({ showArenaTasks: e.currentTarget.checked })}
              />
              <span>{t("settings.visArena")}</span>
            </label>

            {showArchivedAchievementsControl && (
              <label class="nrc-checkbox-row">
                <input
                  type="checkbox"
                  checked={state.showArchivedAchievements}
                  onChange={(e) => appStore.setShowArchivedAchievements(e.currentTarget.checked)}
                />
                <span>
                  {tr(t, "settings.visArchivedAchievements", "Show Archived Event Achievements")}
                  {archivedAchievementCount > 0 ? ` (${archivedAchievementCount})` : ""}
                </span>
              </label>
            )}

            <details class="nrc-visibility-seasonal" open={expandSeasonalByDefault}>
              <summary class="nrc-label" style={{ cursor: "pointer", padding: "4px 0" }}>
                {tr(t, "settings.seasonalEventsSummary", "Seasonal & Event Tasks ({count})", {
                  count: eventControls.length,
                })}
              </summary>
              <div class="nrc-visibility-stack" style={{ marginTop: "8px" }}>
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
                          {ctrl.sptActive
                            ? t("settings.sptActiveHint")
                            : t("settings.sptHiddenHint")}
                        </span>
                      )}
                    </div>
                    <select
                      id={`nrc-vis-${ctrl.modeKey}`}
                      class="nrc-select nrc-mode-select"
                      value={ctrl.mode}
                      disabled={hostOnlyDisabled}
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
              </div>
            </details>
          </div>
          {visibilityError && (
            <div class="nrc-backup-feedback is-error" role="alert">
              {visibilityError}
            </div>
          )}
        </section>

        <details class="nrc-settings-advanced nrc-settings-card" style={{ display: "block" }}>
          <summary class="nrc-settings-title" style={{ cursor: "pointer" }}>
            {t("settings.advancedDiagnosticsTitle")}
          </summary>
          <div style={{ display: "grid", gap: 14, marginTop: 12, overflowWrap: "anywhere" }}>
            <div style={{ display: "grid", gap: 8 }}>
              <h3 class="nrc-settings-title" style={{ margin: 0, fontSize: "13px" }}>
                {t("settings.backupTitle")}
              </h3>

              <div class="nrc-backup-pin-summary nrc-mono">
                {t("settings.pinCounts", {
                  quests: formatNumber(taskPinCount, locale),
                  hideout: formatNumber(hideoutPinCount, locale),
                  crafts: formatNumber(craftPinCount, locale),
                  items: formatNumber(itemPinCount, locale),
                })}
                {" · "}
                {formatNumber(achievementPinCount, locale)} {t("dashboard.tabAchievements")}
                {((state.storyIndex?.chapters.length ?? 0) > 0 || endingPinCount > 0) && (
                  <>
                    {" · "}
                    {formatNumber(endingPinCount, locale)} {t("story.targetEndingLabel")}
                  </>
                )}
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
                  tabIndex={-1}
                  aria-hidden="true"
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
                    class="nrc-btn nrc-btn-danger-outline nrc-settings-clear-btn"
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

              {pendingCrossProfileBackup && (
                <div class="nrc-backup-feedback is-error" role="alert">
                  <div>
                    {t(
                      pendingCrossProfileBackup.payload.notes !== undefined
                        ? "settings.importCrossProfileWarningWithNotes"
                        : "settings.importCrossProfileWarning",
                      {
                        source:
                          pendingCrossProfileBackup.payload.profileNickname ||
                          (state.showInternalIds
                            ? pendingCrossProfileBackup.payload.profileId
                            : t("settings.backupProfileFallback")),
                        target:
                          state.activeProfile?.nickname ||
                          (state.showInternalIds
                            ? pendingCrossProfileBackup.targetProfileId
                            : t("settings.activePmcFallback")),
                      }
                    )}
                  </div>
                  <div class="nrc-confirm-inline" style={{ marginTop: "8px" }}>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-danger nrc-btn-xs"
                      disabled={isImportingBackup}
                      onClick={() => {
                        const pending = pendingCrossProfileBackup;
                        setIsImportingBackup(true);
                        void applyParsedBackup(pending.payload, pending.targetProfileId)
                          .catch((err) => {
                            setBackupFeedback({
                              kind: "error",
                              text: t("settings.importErrorFailed", {
                                error:
                                  err instanceof Error && err.message
                                    ? err.message
                                    : t("settings.stateError"),
                              }),
                            });
                          })
                          .finally(() => {
                            setIsImportingBackup(false);
                          });
                      }}
                    >
                      {t("settings.importBackup")}
                    </button>
                    <button
                      type="button"
                      class="nrc-btn nrc-btn-xs"
                      disabled={isImportingBackup}
                      onClick={() => setPendingCrossProfileBackup(null)}
                    >
                      {t("settings.cancelClearPins")}
                    </button>
                  </div>
                </div>
              )}

              {backupFeedback && (
                <div
                  class={`nrc-backup-feedback ${backupFeedback.kind === "success" ? "is-success" : "is-error"}`}
                  role="status"
                >
                  {backupFeedback.text}
                </div>
              )}
            </div>

            <hr
              style={{
                border: 0,
                borderTop: "1px solid var(--nrc-border-subtle)",
                margin: "2px 0",
              }}
            />

            <label class="nrc-checkbox-row nrc-settings-internal-ids-row">
              <input
                type="checkbox"
                checked={state.showInternalIds}
                onChange={(e) => appStore.setShowInternalIds(e.currentTarget.checked)}
              />
              <span>{t("settings.showInternalIds")}</span>
            </label>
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
                        quests: formatNumber(state.tree.stats.taskCount, locale),
                        objectives: formatNumber(state.tree.stats.leafCount, locale),
                        ms: formatNumber(state.tree.buildDurationMs, locale),
                      })
                    : "—"}
                </span>
              </div>
              <div>
                <span class="nrc-text-muted">{t("settings.buildState")}</span>
                <span class={`nrc-status-badge is-compact ${buildStateBadgeClass}`}>
                  {buildStateLabel}
                </span>
              </div>
              <div>
                <span class="nrc-text-muted">{t("settings.indexVersion")}</span>
                {(() => {
                  const rawVer = state.meta?.indexVersion ?? state.tree?.indexVersion ?? "—";
                  const shortVer =
                    !state.showInternalIds && rawVer.length > 16
                      ? `${rawVer.slice(0, 12)}…`
                      : rawVer;
                  return (
                    <span class="nrc-mono" title={rawVer !== "—" ? rawVer : undefined}>
                      {shortVer}
                    </span>
                  );
                })()}
              </div>
              <div>
                <span class="nrc-text-muted">{t("settings.completedUtc")}</span>
                <span class="nrc-mono">
                  {rebuild?.completedUtc
                    ? new Intl.DateTimeFormat(getBcp47LocaleTag(locale), {
                        dateStyle: "medium",
                        timeStyle: "medium",
                        timeZone: "UTC",
                      }).format(new Date(rebuild.completedUtc))
                    : "—"}
                </span>
              </div>
              {rebuild?.lastError && (
                <div>
                  <span class="nrc-text-muted">{t("settings.lastError")}</span>
                  <span class="nrc-mono nrc-warn-text">
                    {scrubLocalUserPaths(rebuild.lastError)}
                  </span>
                </div>
              )}
            </div>
            <div class="nrc-settings-actions">
              <button
                type="button"
                class="nrc-btn nrc-btn-primary"
                disabled={isBuilding || state.isUpdatingSettings || isRemoteClient}
                title={isRemoteClient ? tr(t, "settings.hostOnlyBadge", "Host only") : undefined}
                onClick={() => void appStore.triggerIndexRebuild()}
              >
                <IconRefresh size={14} />
                <span>{isBuilding ? t("settings.rebuilding") : t("settings.rebuildIndex")}</span>
              </button>
              {isRemoteClient && (
                <span class="nrc-tag nrc-host-only-badge">
                  {tr(t, "settings.hostOnlyBadge", "Host only")}
                </span>
              )}
              <button
                type="button"
                class="nrc-btn nrc-btn-secondary"
                disabled={controlsDisabled}
                onClick={() => void appStore.refreshRebuildStatus().catch(() => {})}
              >
                {t("settings.refreshStatus")}
              </button>
              <button
                type="button"
                class="nrc-btn nrc-btn-secondary"
                onClick={() => {
                  const report = buildRedactedDiagnosticsReport(state);
                  void copyTextToClipboard(report).then(() => {
                    setDiagnosticsCopied(true);
                    if (copyFeedbackTimerRef.current !== null) {
                      window.clearTimeout(copyFeedbackTimerRef.current);
                    }
                    copyFeedbackTimerRef.current = window.setTimeout(() => {
                      setDiagnosticsCopied(false);
                      copyFeedbackTimerRef.current = null;
                    }, 3000);
                  });
                }}
              >
                {t("settings.copyDiagnostics")}
              </button>
              {diagnosticsCopied && (
                <span class="nrc-text-xs nrc-ok-text" role="status">
                  {t("settings.diagnosticsCopied")}
                </span>
              )}
            </div>
          </div>
        </details>
      </div>

      {!onOpenShortcuts && localShortcutsOpen && (
        <KeyboardShortcutsModal
          open={localShortcutsOpen}
          onClose={() => setLocalShortcutsOpen(false)}
        />
      )}
    </div>
  );
}
