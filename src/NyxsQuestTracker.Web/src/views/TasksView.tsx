import type { JSX } from "preact";
import type { BuiltQuestIndex, LiveStatusMaps } from "../domain/questIndex";
import { useTranslation } from "../i18n/useTranslation";
import type { TasksMode } from "../state/router";
import { appStore } from "../state/store";
import type { QuestStatusTraderInfoDto } from "../types/api";
import { ByMapView } from "./ByMapView";
import { ByTraderView } from "./ByTraderView";
import { UnlocksView } from "./UnlocksView";

interface TasksViewProps {
  mode: TasksMode;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  selectedTraderId: string | null;
  selectedMapId: string | null;
}

export function TasksView({
  mode,
  questIndex,
  statusMaps,
  traderStatusById,
  selectedTraderId,
  selectedMapId,
}: TasksViewProps): JSX.Element {
  const { t } = useTranslation();

  const taskModes: Array<{ id: TasksMode; label: string }> = [
    { id: "trader", label: t("tasks.modeByTrader") },
    { id: "map", label: t("tasks.modeByMap") },
    { id: "unlocks", label: t("tasks.modeUnlocks") },
  ];

  return (
    <div class="nqt-tasks-view">
      <div class="nqt-subtabs" role="tablist" aria-label={t("tasks.tabsAria")}>
        {taskModes.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={mode === item.id}
            class={`nqt-subtab ${mode === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setTasksMode(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div class="nqt-tasks-body">
        {mode === "trader" && (
          <ByTraderView
            questIndex={questIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            selectedTraderId={selectedTraderId}
          />
        )}
        {mode === "map" && (
          <ByMapView
            questIndex={questIndex}
            statusMaps={statusMaps}
            selectedMapId={selectedMapId}
          />
        )}
        {mode === "unlocks" && <UnlocksView questIndex={questIndex} statusMaps={statusMaps} />}
      </div>
    </div>
  );
}
