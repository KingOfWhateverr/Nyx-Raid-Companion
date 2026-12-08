import type { JSX } from "preact";
import { IconRefresh } from "../components/Icons";
import { appStore, type AppStoreState } from "../state/store";
import type { QuestVisibilitySettingsDto } from "../types/api";

interface SettingsViewProps {
  state: AppStoreState;
}

const DEFAULT_VISIBILITY: QuestVisibilitySettingsDto = {
  showAllEventQuests: false,
  showChristmasEventQuests: false,
  showHalloweenEventQuests: false,
  showMortarStrikesEventQuests: false,
  showArenaQuests: false,
};

export function SettingsView({ state }: SettingsViewProps): JSX.Element {
  const vis = state.questVisibility ?? DEFAULT_VISIBILITY;
  const rebuild = state.rebuildState ?? state.meta?.indexState ?? null;
  const isBuilding = rebuild?.state === "Building";

  const toggleVisibility = (key: keyof QuestVisibilitySettingsDto, value: boolean) => {
    void appStore.saveQuestVisibility({
      ...vis,
      [key]: value,
    });
  };

  return (
    <div class="nqt-settings-view">
      <div class="nqt-settings-grid">
        {/* Profile Card */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">Active PMC Profile</h2>
          <p class="nqt-text-muted nqt-text-sm">
            Select which SPT profile is tracked across live status, stash allocation, hideout, and skills.
          </p>
          <div class="nqt-form-row">
            <label class="nqt-label" for="nqt-settings-profile">
              Profile
            </label>
            <select
              id="nqt-settings-profile"
              class="nqt-select"
              value={state.selectedProfileId}
              onChange={(e) => void appStore.selectProfile(e.currentTarget.value)}
            >
              {state.profiles.map((p) => (
                <option key={p.profileId} value={p.profileId}>
                  {p.nickname || p.profileId} · {(p.side || "PMC").toUpperCase()} · Lv {p.level}
                </option>
              ))}
            </select>
          </div>
          {state.activeProfile && (
            <div class="nqt-settings-meta nqt-mono">
              <span>ID: {state.activeProfile.profileId}</span>
              <span>
                {state.activeProfile.nickname} ({state.activeProfile.side.toUpperCase()} Lv{" "}
                {state.activeProfile.level})
              </span>
            </div>
          )}
        </section>

        {/* Quest Visibility */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">Quest Visibility Filters</h2>
          <p class="nqt-text-muted nqt-text-sm">
            Changing visibility triggers a background index rebuild and automatically refreshes all views.
          </p>
          <div class="nqt-checkbox-stack">
            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showArenaQuests}
                disabled={state.isUpdatingSettings || isBuilding}
                onChange={(e) => toggleVisibility("showArenaQuests", e.currentTarget.checked)}
              />
              <span>Show Arena Quests</span>
            </label>
            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showChristmasEventQuests}
                disabled={state.isUpdatingSettings || isBuilding}
                onChange={(e) =>
                  toggleVisibility("showChristmasEventQuests", e.currentTarget.checked)
                }
              />
              <span>Show Christmas Event Quests</span>
            </label>
            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showHalloweenEventQuests}
                disabled={state.isUpdatingSettings || isBuilding}
                onChange={(e) =>
                  toggleVisibility("showHalloweenEventQuests", e.currentTarget.checked)
                }
              />
              <span>Show Halloween Event Quests</span>
            </label>
            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showMortarStrikesEventQuests}
                disabled={state.isUpdatingSettings || isBuilding}
                onChange={(e) =>
                  toggleVisibility("showMortarStrikesEventQuests", e.currentTarget.checked)
                }
              />
              <span>Show Mortar Strikes Event Quests</span>
            </label>
            <label class="nqt-checkbox-row">
              <input
                type="checkbox"
                checked={vis.showAllEventQuests}
                disabled={state.isUpdatingSettings || isBuilding}
                onChange={(e) =>
                  toggleVisibility("showAllEventQuests", e.currentTarget.checked)
                }
              />
              <span>Show Misc Event Quests</span>
            </label>
          </div>
        </section>

        {/* Locale */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">Locale &amp; Diagnostics</h2>
          <div class="nqt-settings-kv">
            <div>
              <span class="nqt-text-muted">Active Locale</span>
              <strong class="nqt-mono">
                {state.localeSettings?.currentLocaleCode ?? "en"}
              </strong>
            </div>
            <div>
              <span class="nqt-text-muted">Discovered Locales</span>
              <span class="nqt-mono">
                {state.localeSettings?.availableLocaleCodes?.join(", ") || "en"}
              </span>
            </div>
            <div>
              <span class="nqt-text-muted">Mod Version</span>
              <span class="nqt-mono">{state.meta?.modVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nqt-text-muted">Catalog Stats</span>
              <span class="nqt-mono">
                {state.tree
                  ? `${state.tree.stats.questCount} quests · ${state.tree.stats.leafCount} objectives (${state.tree.buildDurationMs} ms)`
                  : "—"}
              </span>
            </div>
          </div>
        </section>

        {/* Index Rebuild */}
        <section class="nqt-settings-card">
          <h2 class="nqt-settings-title">Quest Index Management</h2>
          <div class="nqt-settings-kv">
            <div>
              <span class="nqt-text-muted">Build State</span>
              <span
                class={`nqt-status-badge is-compact ${isBuilding ? "is-active" : rebuild?.lastError ? "is-failed" : "is-complete"}`}
              >
                {rebuild?.state ?? "Ready"}
              </span>
            </div>
            <div>
              <span class="nqt-text-muted">Index Version</span>
              <span class="nqt-mono">{state.meta?.indexVersion ?? "—"}</span>
            </div>
            <div>
              <span class="nqt-text-muted">Completed UTC</span>
              <span class="nqt-mono">
                {rebuild?.completedUtc
                  ? new Date(rebuild.completedUtc).toLocaleString()
                  : "—"}
              </span>
            </div>
            {rebuild?.lastError && (
              <div>
                <span class="nqt-text-muted">Last Error</span>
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
              <span>{isBuilding ? "Rebuilding…" : "Rebuild Index"}</span>
            </button>
            <button
              type="button"
              class="nqt-btn nqt-btn-secondary"
              onClick={() => void appStore.refreshRebuildStatus()}
            >
              Refresh Status
            </button>
          </div>
        </section>
      </div>
    </div>
  );
}
