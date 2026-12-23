import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  analyzeTaskInventory,
  type TaskInventoryLinkedTask,
  type TaskInventoryRecommendedAction,
} from "../domain/liveLoadout";
import type { Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { type AppStoreState, appStore } from "../state/store";
import { IconAlert, IconClose } from "./Icons";

export function formatTaskInventoryActionLabel(
  action: TaskInventoryRecommendedAction,
  linkedTask: TaskInventoryLinkedTask | null | undefined,
  t: Translator,
  isInRaidPouch: boolean
): string {
  if (action === "turn_in_now") {
    return t("alert.actionTurnIn");
  }
  if (action === "plant_on_map") {
    return linkedTask?.mapName
      ? t("alert.actionPlantOnMap", { map: linkedTask.mapName })
      : t("alert.actionPlant");
  }
  return isInRaidPouch ? t("alert.actionMoveStash") : t("alert.actionSafe");
}

export function LiveAlertsBar({ state }: { state: AppStoreState }): JSX.Element | null {
  const { t } = useTranslation();

  const analysis = useMemo(() => {
    if (!state.taskIndex || !state.loadout) return null;
    return analyzeTaskInventory(
      state.loadout,
      state.taskIndex,
      state.statusMaps,
      state.repeatableTasks
    );
  }, [state.loadout, state.taskIndex, state.statusMaps, state.repeatableTasks]);

  if (
    !analysis ||
    analysis.atRiskCount === 0 ||
    analysis.riskSignature === state.dismissedTaskRaidSignature
  ) {
    return null;
  }

  return (
    <div class="nrc-live-alert-bar" role="alert">
      <div class="nrc-live-alert-inner">
        <span class="nrc-live-alert-title">
          <IconAlert size={14} />
          <strong>{t("alert.questPouchTitle", { count: analysis.atRiskCount })}</strong>
        </span>

        <div class="nrc-live-alert-items">
          {analysis.raidItems.map((item) => {
            const primaryTask = item.linkedTasks[0] ?? null;
            const canOpenDrawer = Boolean(
              primaryTask &&
                !primaryTask.isRepeatable &&
                state.taskIndex?.taskById.has(primaryTask.taskId)
            );
            const repTraderId = primaryTask?.isRepeatable
              ? primaryTask.traderId ||
                state.repeatableTasks.find((rq) => rq.taskId === primaryTask.taskId)?.traderId ||
                ""
              : "";
            const canOpenOperational = Boolean(primaryTask?.isRepeatable && repTraderId);
            const actionLabel = formatTaskInventoryActionLabel(
              item.recommendedAction,
              primaryTask,
              t,
              true
            );

            return (
              <div key={item.itemId || item.templateId} class="nrc-live-alert-item">
                <span class="nrc-live-alert-item-label">{item.label}</span>
                <span class={`nrc-tag nrc-live-alert-action is-${item.recommendedAction}`}>
                  {actionLabel}
                </span>
                {primaryTask &&
                  (canOpenDrawer ? (
                    <button
                      type="button"
                      class="nrc-link-chip nrc-live-alert-task-btn"
                      onClick={() => appStore.openTaskDrawer(primaryTask.taskId)}
                    >
                      {primaryTask.taskTitle}
                      {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                      {primaryTask.mapName ? ` · ${primaryTask.mapName}` : ""}
                    </button>
                  ) : canOpenOperational ? (
                    <button
                      type="button"
                      class="nrc-link-chip nrc-live-alert-task-btn"
                      onClick={() => appStore.openOperationalTask(repTraderId, primaryTask.taskId)}
                    >
                      {primaryTask.taskTitle}
                      {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                      {primaryTask.mapName ? ` · ${primaryTask.mapName}` : ""}
                    </button>
                  ) : (
                    <span class="nrc-tag">
                      {primaryTask.taskTitle}
                      {primaryTask.traderName ? ` · ${primaryTask.traderName}` : ""}
                      {primaryTask.mapName ? ` · ${primaryTask.mapName}` : ""}
                    </span>
                  ))}
              </div>
            );
          })}
        </div>

        <button
          type="button"
          class="nrc-btn nrc-btn-xs nrc-live-alert-dismiss"
          onClick={() => appStore.dismissTaskRaidWarning(analysis.riskSignature)}
        >
          <IconClose size={12} />
          <span>{t("alert.dismiss")}</span>
        </button>
      </div>
    </div>
  );
}
