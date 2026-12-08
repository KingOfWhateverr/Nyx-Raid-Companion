import type { JSX } from "preact";
import { appStore, type AppStoreState } from "../state/store";
import type { AppView } from "../state/router";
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
  label: string;
  renderIcon: () => JSX.Element;
}> = [
  { view: "tree", label: "Quest Tree", renderIcon: () => <IconTree size={15} /> },
  { view: "traders", label: "By Trader", renderIcon: () => <IconUsers size={15} /> },
  { view: "maps", label: "By Map", renderIcon: () => <IconMap size={15} /> },
  { view: "catalog", label: "Catalog", renderIcon: () => <IconCatalog size={15} /> },
  { view: "progress", label: "Progress", renderIcon: () => <IconProgress size={15} /> },
  { view: "settings", label: "Settings", renderIcon: () => <IconSettings size={15} /> },
];

export function TopBar({ state, onOpenSearch }: TopBarProps): JSX.Element {
  const { route, profiles, selectedProfileId, activeProfile, syncHealth, rebuildState } = state;
  const isRebuilding = rebuildState?.state === "Building";

  const syncLabel = isRebuilding
    ? "Rebuilding"
    : syncHealth === "live"
      ? "Live"
      : syncHealth === "syncing"
        ? "Syncing"
        : syncHealth === "paused"
          ? "Paused"
          : "Retrying";

  return (
    <header class="nqt-topbar">
      <div class="nqt-topbar-left">
        <button
          type="button"
          class="nqt-brand-btn"
          onClick={() => appStore.setView("tree")}
          title="Nyx's Quest Tracker"
        >
          <span class="nqt-brand-mark">NQT</span>
          <span class="nqt-brand-text">Quest Tracker</span>
        </button>

        <nav class="nqt-nav" aria-label="Primary views">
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
                <span>{item.label}</span>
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
          title="Search quests (Ctrl+K or /)"
        >
          <IconSearch size={14} />
          <span class="nqt-search-trigger-label">Search quests…</span>
          <kbd class="nqt-kbd">Ctrl K</kbd>
        </button>

        <div class="nqt-profile-box">
          <select
            class="nqt-select nqt-profile-select"
            aria-label="Active PMC Profile"
            value={selectedProfileId}
            onChange={(e) => {
              const target = e.currentTarget;
              void appStore.selectProfile(target.value);
            }}
          >
            {profiles.length === 0 ? (
              <option value="">No profile</option>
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
              <span class="nqt-profile-lvl">Lv {activeProfile.level}</span>
            </div>
          )}
        </div>

        <button
          type="button"
          class={`nqt-sync-pill is-${isRebuilding ? "syncing" : syncHealth}`}
          onClick={() => void appStore.pollTick(true)}
          title={
            state.lastSyncedAt
              ? `Last synced ${new Date(state.lastSyncedAt).toLocaleTimeString()} · Click to refresh`
              : "Click to refresh live status"
          }
        >
          <span class="nqt-sync-dot" />
          <span>{syncLabel}</span>
        </button>
      </div>
    </header>
  );
}
