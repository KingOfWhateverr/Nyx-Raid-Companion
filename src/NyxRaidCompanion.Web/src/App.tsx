import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import { CommandSearchModal } from "./components/CommandSearchModal";
import { KeyboardShortcutsModal } from "./components/KeyboardShortcutsModal";
import { LiveAlertsBar } from "./components/LiveAlertsBar";
import { BootScreen } from "./components/StatusViews";
import { TaskDetailDrawer } from "./components/TaskDetailDrawer";
import { TopBar } from "./components/TopBar";
import type { AppView } from "./state/router";
import { appStore, useAppStore } from "./state/store";
import { DashboardView } from "./views/DashboardView";
import { SettingsView } from "./views/SettingsView";
import { TasksView } from "./views/TasksView";
import { TaskTreeView } from "./views/TaskTreeView";

const NUMERIC_VIEW_HOTKEYS: Record<string, AppView> = {
  "1": "raid-prep",
  "2": "tasks",
  "3": "tree",
  "4": "stash",
  "5": "dossier",
  "6": "settings",
};

export function App(): JSX.Element {
  const state = useAppStore();
  const [searchOpen, setSearchOpen] = useState(false);
  const [recapOpen, setRecapOpen] = useState(false);
  const [shortcutsOpen, setShortcutsOpen] = useState(false);
  const activeDrawerTaskId = state.route.task;

  useEffect(() => {
    appStore.start();
    return () => appStore.destroy();
  }, []);

  // Global shortcuts: Ctrl+K / Cmd+K / '/' (Search), '?' (Keyboard Shortcuts), '1'-'6' (Views)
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

      if (e.key === "/") {
        e.preventDefault();
        setShortcutsOpen(false);
        setSearchOpen(true);
        return;
      }

      if (e.key === "?") {
        e.preventDefault();
        setSearchOpen(false);
        setShortcutsOpen((prev) => !prev);
        return;
      }

      if (!searchOpen && !shortcutsOpen && !activeDrawerTaskId) {
        const targetView = NUMERIC_VIEW_HOTKEYS[e.key];
        if (targetView) {
          e.preventDefault();
          appStore.setView(targetView);
        }
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [searchOpen, shortcutsOpen, activeDrawerTaskId]);

  if (state.bootPhase !== "ready" || !state.taskIndex) {
    return <BootScreen state={state} />;
  }

  const { route, taskIndex, statusMaps } = state;

  return (
    <div class="nrc-app-shell">
      <TopBar
        state={state}
        onOpenSearch={() => {
          setShortcutsOpen(false);
          setSearchOpen(true);
        }}
        onOpenShortcuts={() => {
          setSearchOpen(false);
          setShortcutsOpen((prev) => !prev);
        }}
        shortcutsOpen={shortcutsOpen}
        recapOpen={recapOpen}
        onRecapOpenChange={setRecapOpen}
        suppressRecapEscape={searchOpen || shortcutsOpen}
      />
      {route.view !== "raid-prep" && <LiveAlertsBar state={state} />}

      <main class={`nrc-app-main ${route.view === "tree" ? "is-tree" : ""}`}>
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
            suppressHotkeys={searchOpen || recapOpen || shortcutsOpen}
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
      </main>

      <TaskDetailDrawer
        taskId={route.task}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        suppressEscape={searchOpen || recapOpen || shortcutsOpen}
      />

      <CommandSearchModal
        open={searchOpen}
        taskIndex={taskIndex}
        statusMaps={statusMaps}
        onClose={() => setSearchOpen(false)}
      />

      <KeyboardShortcutsModal open={shortcutsOpen} onClose={() => setShortcutsOpen(false)} />
    </div>
  );
}
