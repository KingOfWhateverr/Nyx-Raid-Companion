import type { JSX } from "preact";
import type { BuiltTaskIndex, LiveStatusMaps } from "../domain/taskIndex";
import { useTranslation } from "../i18n/useTranslation";
import type { TasksMode } from "../state/router";
import { appStore } from "../state/store";
import type { TaskStatusTraderInfoDto } from "../types/api";
import { ByMapView } from "./ByMapView";
import { ByTraderView } from "./ByTraderView";
import { UnlocksView } from "./UnlocksView";

interface TasksViewProps {
  mode: TasksMode;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, TaskStatusTraderInfoDto>;
  selectedTraderId: string | null;
  selectedMapId: string | null;
}

export function TasksView({
  mode,
  taskIndex,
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
    <div class="nrc-tasks-view">
      <div class="nrc-subtabs" role="tablist" aria-label={t("tasks.tabsAria")}>
        {taskModes.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={mode === item.id}
            class={`nrc-subtab ${mode === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setTasksMode(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      {mode === "trader" && (
        <style>{`
          .nrc-trader-sidebar-badges .nrc-trader-rail-item {
            display: grid;
            grid-template-columns: auto minmax(0, 1fr);
            gap: 4px 8px;
          }
          .nrc-trader-sidebar-badges .nrc-trader-rail-info {
            display: contents;
          }
          .nrc-trader-sidebar-badges .nrc-trader-rail-top {
            flex-wrap: wrap;
          }
          .nrc-trader-sidebar-badges .nrc-trader-rail-name {
            overflow: visible;
            white-space: normal;
            overflow-wrap: anywhere;
          }
          .nrc-trader-sidebar-badges :is(.nrc-progress-track, .nrc-trader-rail-meta) {
            grid-column: 1 / -1;
          }
          .nrc-trader-sidebar-badges .nrc-trader-rail-meta {
            flex-wrap: wrap;
            align-items: center;
            justify-content: flex-start;
            gap: 4px 8px;
          }
          .nrc-trader-sidebar-badges .nrc-trader-rail-meta > span {
            white-space: nowrap;
          }
        `}</style>
      )}
      <div
        class={mode === "trader" ? "nrc-tasks-body nrc-trader-sidebar-badges" : "nrc-tasks-body"}
      >
        {mode === "trader" && (
          <ByTraderView
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            selectedTraderId={selectedTraderId}
          />
        )}
        {mode === "map" && (
          <ByMapView taskIndex={taskIndex} statusMaps={statusMaps} selectedMapId={selectedMapId} />
        )}
        {mode === "unlocks" && <UnlocksView taskIndex={taskIndex} statusMaps={statusMaps} />}
      </div>
    </div>
  );
}
