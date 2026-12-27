import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import { CommandSearchModal } from "./components/CommandSearchModal";
import { IconClose } from "./components/Icons";
import { InRaidHudView } from "./components/InRaidHudView";
import { KeyboardShortcutsModal } from "./components/KeyboardShortcutsModal";
import { LiveAlertsBar } from "./components/LiveAlertsBar";
import { BootScreen } from "./components/StatusViews";
import { TaskDetailDrawer } from "./components/TaskDetailDrawer";
import { TopBar } from "./components/TopBar";
import { useMinWidth } from "./components/useMinWidth";
import { DOCKED_TREE_INSPECTOR_MIN_WIDTH } from "./domain/breakpoints";
import { translateWithFallback as tr } from "./i18n";
import { useTranslation } from "./i18n/useTranslation";
import type { AppView } from "./state/router";
import { appStore, useAppStore } from "./state/store";
import { DashboardView } from "./views/DashboardView";
import { SettingsView } from "./views/SettingsView";
import { StoryView } from "./views/StoryView";
import { TasksView } from "./views/TasksView";
import { TaskTreeView } from "./views/TaskTreeView";

const NUMERIC_VIEW_HOTKEYS_WITH_STORY: Record<string, AppView> = {
  "1": "raid-prep",
  "2": "story",
  "3": "tasks",
  "4": "tree",
  "5": "stash",
  "6": "dossier",
  "7": "settings",
};

const NUMERIC_VIEW_HOTKEYS_NO_STORY: Record<string, AppView> = {
  "1": "raid-prep",
  "2": "tasks",
  "3": "tree",
  "4": "stash",
  "5": "dossier",
  "6": "settings",
};

export function App(): JSX.Element {
  const { t } = useTranslation();
  const state = useAppStore();
  const [searchOpen, setSearchOpen] = useState(false);
  const [recapOpen, setRecapOpen] = useState(false);
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const isDesktopTreeWidth = useMinWidth(DOCKED_TREE_INSPECTOR_MIN_WIDTH);
  const hasStory = (state.storyIndex?.chapters.length ?? 0) > 0;
  const activeDrawerTaskId = state.route.task;
  const hasOpenDrawer = Boolean(
    activeDrawerTaskId && state.taskIndex?.taskById.has(activeDrawerTaskId)
  );
  const isInRaidHudActive = Boolean(state.inRaidHudOpen);
  const isTreeInspectorDocked = Boolean(
    !isInRaidHudActive && state.route.view === "tree" && isDesktopTreeWidth && hasOpenDrawer
  );
  const hasModalDrawer = hasOpenDrawer && !isTreeInspectorDocked;

  useEffect(() => {
    appStore.start();
    return () => appStore.destroy();
  }, []);

  useEffect(() => {
    if (searchOpen || shortcutsOpen) {
      setRecapOpen(false);
    }
  }, [searchOpen, shortcutsOpen]);

  useEffect(() => {
    if (activeDrawerTaskId !== null) {
      setRecapOpen(false);
    }
  }, [activeDrawerTaskId]);

  useEffect(() => {
    if (state.bootStage === "ready" && !hasStory && state.route.view === "story") {
      appStore.setView("raid-prep");
    }
  }, [state.bootStage, hasStory, state.route.view]);

  // Global shortcuts: Ctrl+K / Cmd+K / '/' (Search), '?' (Keyboard Shortcuts), '1'-'7' (Views)
  useEffect(() => {
    const isEditableTarget = (target: HTMLElement | null) =>
      Boolean(
        target &&
          (target.tagName === "INPUT" ||
            target.tagName === "TEXTAREA" ||
            target.tagName === "SELECT" ||
            target.isContentEditable)
      );

    const onKeyDown = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
        e.preventDefault();
        setShortcutsOpen(false);
        setRecapOpen(false);
        setSearchOpen((prev) => !prev);
        return;
      }

      if (e.ctrlKey || e.metaKey || e.altKey) {
        return;
      }

      const target = e.target as HTMLElement | null;
      if (isEditableTarget(target)) {
        return;
      }

      if (searchOpen) {
        return;
      }

      if (e.key === "?") {
        e.preventDefault();
        setSearchOpen(false);
        setRecapOpen(false);
        setShortcutsOpen((prev) => !prev);
        return;
      }

      if (shortcutsOpen) {
        return;
      }

      if (e.key === "/") {
        e.preventDefault();
        setShortcutsOpen(false);
        setRecapOpen(false);
        setSearchOpen(true);
        return;
      }

      if (recapOpen || hasModalDrawer) {
        return;
      }

      const hotkeys = hasStory ? NUMERIC_VIEW_HOTKEYS_WITH_STORY : NUMERIC_VIEW_HOTKEYS_NO_STORY;
      const targetView = hotkeys[e.key];
      if (targetView) {
        e.preventDefault();
        appStore.setView(targetView);
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [searchOpen, shortcutsOpen, recapOpen, hasModalDrawer, hasStory]);

  if (state.bootStage !== "ready" || !state.taskIndex) {
    return <BootScreen state={state} />;
  }

  const { route, taskIndex, statusMaps } = state;
  const waitingForPmcProfile =
    state.profiles.length === 0 ||
    !state.activeProfile?.profileId ||
    !state.activeProfile.side?.trim();

  return (
    <div class="nrc-app-shell">
      <TopBar
        state={state}
        onOpenSearch={() => {
          setShortcutsOpen(false);
          setRecapOpen(false);
          setSearchOpen(true);
        }}
        onOpenShortcuts={() => {
          setSearchOpen(false);
          setRecapOpen(false);
          setShortcutsOpen((prev) => !prev);
        }}
        shortcutsOpen={shortcutsOpen}
        recapOpen={recapOpen}
        onRecapOpenChange={setRecapOpen}
        suppressRecapEscape={searchOpen || shortcutsOpen || hasModalDrawer}
      />
      {waitingForPmcProfile && (
        <div class="nrc-onboarding-banner" role="status">
          <span class="nrc-tag nrc-tag-kappa">
            {tr(t, "topbar.previewModeBadge", "Preview Mode")}
          </span>
          <strong>{t("topbar.noProfileBannerTitle")}</strong>
          <span>
            {tr(
              t,
              "topbar.noProfilePreviewBody",
              "Browsing task catalog in Preview Mode — pins, personal notes, and live stash tracking unlock automatically once a PMC is created in-game."
            )}
          </span>
        </div>
      )}
      {!waitingForPmcProfile && state.discoveredProfileBannerNickname && (
        <div class="nrc-discovered-profile-banner" role="status">
          <span class="nrc-status-badge is-complete is-compact">
            {tr(t, "topbar.discoveredProfileSynced", "Synced PMC: {nickname}", {
              nickname: state.discoveredProfileBannerNickname,
            })}
          </span>
          <span class="nrc-text-sm nrc-text-secondary">
            {tr(
              t,
              "topbar.discoveredProfileDetail",
              "Live task progress, pins, and personal notes are now active."
            )}
          </span>
          <button
            type="button"
            class="nrc-btn nrc-btn-xs"
            aria-label={t("alert.dismiss")}
            onClick={() => appStore.dismissDiscoveredProfileBanner()}
          >
            <IconClose size={12} />
            <span>{t("alert.dismiss")}</span>
          </button>
        </div>
      )}
      {!isInRaidHudActive && route.view !== "raid-prep" && <LiveAlertsBar state={state} />}

      <main
        class={`nrc-app-main ${!isInRaidHudActive && route.view === "tree" ? "is-tree" : ""} ${isInRaidHudActive ? "is-in-raid-hud" : ""}`}
      >
        {isInRaidHudActive ? (
          <InRaidHudView
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={state.inventoryStacks}
            hideoutProgress={state.hideoutProgress}
          />
        ) : (
          <>
            {(route.view === "raid-prep" || route.view === "stash" || route.view === "dossier") && (
              <DashboardView
                mode={route.view}
                tab={route.tab}
                taskIndex={taskIndex}
                statusMaps={statusMaps}
                traderStatusById={state.traderStatusById}
                inventoryStacks={state.inventoryStacks}
                hideoutProgress={state.hideoutProgress}
                skillGroups={state.skillGroups}
              />
            )}

            {route.view === "story" && hasStory && (
              <StoryView
                storyTab={route.storyTab}
                selectedChapterId={route.chapter}
                taskIndex={taskIndex}
              />
            )}

            {route.view === "tasks" && (
              <TasksView
                mode={route.mode}
                taskIndex={taskIndex}
                statusMaps={statusMaps}
                traderStatusById={state.traderStatusById}
                selectedTraderId={route.trader}
                selectedMapId={route.map}
              />
            )}

            {route.view === "tree" && (
              <TaskTreeView
                taskIndex={taskIndex}
                statusMaps={statusMaps}
                selectedTraderId={route.trader}
                focusTaskId={route.focus}
                selectedDrawerTaskId={route.task}
                dockedInspector={isDesktopTreeWidth}
                suppressHotkeys={searchOpen || recapOpen || shortcutsOpen || hasModalDrawer}
                suppressInspectorEscape={searchOpen || recapOpen || shortcutsOpen}
                onOpenSearch={() => {
                  setShortcutsOpen(false);
                  setSearchOpen(true);
                }}
              />
            )}

            {route.view === "settings" && (
              <SettingsView
                state={state}
                onOpenShortcuts={() => {
                  setSearchOpen(false);
                  setShortcutsOpen(true);
                }}
              />
            )}
          </>
        )}
      </main>

      <TaskDetailDrawer
        taskId={isTreeInspectorDocked ? null : route.task}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        suppressEscape={searchOpen || shortcutsOpen}
      />

      <CommandSearchModal
        open={searchOpen}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onClose={() => setSearchOpen(false)}
      />

      <KeyboardShortcutsModal
        open={shortcutsOpen}
        hasStory={hasStory}
        onClose={() => setShortcutsOpen(false)}
      />
    </div>
  );
}
