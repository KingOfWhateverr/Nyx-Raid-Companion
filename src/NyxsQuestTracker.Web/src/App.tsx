import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import { CommandSearchModal } from "./components/CommandSearchModal";
import { KeyboardShortcutsModal } from "./components/KeyboardShortcutsModal";
import { LiveAlertsBar } from "./components/LiveAlertsBar";
import { QuestDetailDrawer } from "./components/QuestDetailDrawer";
import { BootScreen } from "./components/StatusViews";
import { TopBar } from "./components/TopBar";
import { appStore, useAppStore } from "./state/store";
import { DashboardView } from "./views/DashboardView";
import { QuestTreeView } from "./views/QuestTreeView";
import { SettingsView } from "./views/SettingsView";
import { TasksView } from "./views/TasksView";

export function App(): JSX.Element {
  const state = useAppStore();
  const [searchOpen, setSearchOpen] = useState(false);
  const [recapOpen, setRecapOpen] = useState(false);
  const [shortcutsOpen, setShortcutsOpen] = useState(false);

  useEffect(() => {
    appStore.start();
    return () => appStore.destroy();
  }, []);

  // Global shortcuts: Ctrl+K / Cmd+K / '/' (Search), '?' (Keyboard Shortcuts)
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
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);

  if (state.bootPhase !== "ready" || !state.questIndex) {
    return <BootScreen state={state} />;
  }

  const { route, questIndex, statusMaps } = state;

  return (
    <div class="nqt-app-shell">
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
      <LiveAlertsBar state={state} />

      <main class={`nqt-app-main ${route.view === "tree" ? "is-tree" : ""}`}>
        {route.view === "dashboard" && (
          <DashboardView
            tab={route.tab}
            questIndex={questIndex}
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
            questIndex={questIndex}
            statusMaps={statusMaps}
            traderStatusById={state.traderStatusById}
            selectedTraderId={route.trader}
            selectedMapId={route.map}
          />
        )}

        {route.view === "tree" && (
          <QuestTreeView
            questIndex={questIndex}
            statusMaps={statusMaps}
            selectedTraderId={route.trader}
            focusQuestId={route.focus}
            selectedDrawerQuestId={route.quest}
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

      <QuestDetailDrawer
        questId={route.quest}
        questIndex={questIndex}
        statusMaps={statusMaps}
        suppressEscape={searchOpen || recapOpen || shortcutsOpen}
      />

      <CommandSearchModal
        open={searchOpen}
        questIndex={questIndex}
        statusMaps={statusMaps}
        onClose={() => setSearchOpen(false)}
      />

      <KeyboardShortcutsModal open={shortcutsOpen} onClose={() => setShortcutsOpen(false)} />
    </div>
  );
}
