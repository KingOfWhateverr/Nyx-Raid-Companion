import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  analyzeQuestInventory,
  type QuestInventoryLinkedQuest,
  type QuestInventoryRecommendedAction,
} from "../domain/liveLoadout";
import type { Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { type AppStoreState, appStore } from "../state/store";
import { IconAlert, IconClose } from "./Icons";

export function formatQuestInventoryActionLabel(
  action: QuestInventoryRecommendedAction,
  linkedQuest: QuestInventoryLinkedQuest | null | undefined,
  t: Translator,
  isInRaidPouch: boolean
): string {
  if (action === "turn_in_now") {
    return t("alert.actionTurnIn");
  }
  if (action === "plant_on_map") {
    return linkedQuest?.mapName
      ? t("alert.actionPlantOnMap", { map: linkedQuest.mapName })
      : t("alert.actionPlant");
  }
  return isInRaidPouch ? t("alert.actionMoveStash") : t("alert.actionSafe");
}

export function LiveAlertsBar({ state }: { state: AppStoreState }): JSX.Element | null {
  const { t } = useTranslation();

  const analysis = useMemo(() => {
    if (!state.questIndex || !state.loadout) return null;
    return analyzeQuestInventory(
      state.loadout,
      state.questIndex,
      state.statusMaps,
      state.repeatableQuests
    );
  }, [state.loadout, state.questIndex, state.statusMaps, state.repeatableQuests]);

  if (
    !analysis ||
    analysis.atRiskCount === 0 ||
    analysis.riskSignature === state.dismissedQuestRaidSignature
  ) {
    return null;
  }

  return (
    <div class="nqt-live-alert-bar" role="alert">
      <div class="nqt-live-alert-head">
        <span class="nqt-live-alert-title">
          <IconAlert size={15} />
          <strong>{t("alert.questPouchTitle", { count: analysis.atRiskCount })}</strong>
        </span>
        <button
          type="button"
          class="nqt-btn nqt-btn-xs nqt-live-alert-dismiss"
          onClick={() => appStore.dismissQuestRaidWarning(analysis.riskSignature)}
        >
          <IconClose size={12} />
          <span>{t("alert.dismiss")}</span>
        </button>
      </div>

      <div class="nqt-live-alert-items">
        {analysis.raidItems.map((item) => {
          const primaryQuest = item.linkedQuests[0] ?? null;
          const canOpenDrawer = Boolean(
            primaryQuest &&
              !primaryQuest.isRepeatable &&
              state.questIndex?.questById.has(primaryQuest.questId)
          );
          const actionLabel = formatQuestInventoryActionLabel(
            item.recommendedAction,
            primaryQuest,
            t,
            true
          );

          return (
            <div key={item.itemId || item.templateId} class="nqt-live-alert-item">
              <span class="nqt-live-alert-item-label">{item.label}</span>
              <span class={`nqt-tag nqt-live-alert-action is-${item.recommendedAction}`}>
                {actionLabel}
              </span>
              {primaryQuest &&
                (canOpenDrawer ? (
                  <button
                    type="button"
                    class="nqt-link-chip nqt-live-alert-quest-btn"
                    onClick={() => appStore.openQuestDrawer(primaryQuest.questId)}
                  >
                    {primaryQuest.questTitle}
                    {primaryQuest.traderName ? ` · ${primaryQuest.traderName}` : ""}
                    {primaryQuest.mapName ? ` · ${primaryQuest.mapName}` : ""}
                  </button>
                ) : (
                  <span class="nqt-tag">
                    {primaryQuest.questTitle}
                    {primaryQuest.traderName ? ` · ${primaryQuest.traderName}` : ""}
                    {primaryQuest.mapName ? ` · ${primaryQuest.mapName}` : ""}
                  </span>
                ))}
            </div>
          );
        })}
      </div>
    </div>
  );
}
