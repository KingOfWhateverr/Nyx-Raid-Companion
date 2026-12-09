import type { JSX } from "preact";
import type { BuiltQuestIndex, LiveStatusMaps } from "../domain/questIndex";
import { useTranslation } from "../i18n/useTranslation";
import type { ProgressTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  QuestStatusTraderInfoDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
} from "../types/api";
import { GunsmithTab } from "./progress/GunsmithTab";
import { HideoutTab } from "./progress/HideoutTab";
import { OverviewTab } from "./progress/OverviewTab";
import { RequiredItemsTab } from "./progress/RequiredItemsTab";
import { SkillsTab } from "./progress/SkillsTab";

interface ProgressViewProps {
  tab: ProgressTab;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: readonly SkillProgressGroupDto[];
}

export function ProgressView({
  tab,
  questIndex,
  statusMaps,
  traderStatusById,
  inventoryStacks,
  hideoutProgress,
  skillGroups,
}: ProgressViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();

  const progressTabs: Array<{ id: ProgressTab; label: string }> = [
    { id: "overview", label: t("progress.tabOverview") },
    { id: "items", label: t("progress.tabItems") },
    { id: "gunsmith", label: t("progress.tabGunsmith") },
    { id: "hideout", label: t("progress.tabHideout") },
    { id: "skills", label: t("progress.tabSkills") },
  ];

  return (
    <div class="nqt-progress-view">
      <div class="nqt-subtabs" role="tablist" aria-label={t("progress.tabsAria")}>
        {progressTabs.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={tab === item.id}
            class={`nqt-subtab ${tab === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setProgressTab(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div class="nqt-progress-body">
        {tab === "overview" && (
          <OverviewTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            pmcLevelCumulativeXp={state.meta?.pmcLevelCumulativeXp ?? null}
            activeProfile={state.activeProfile}
            repeatableQuests={state.repeatableQuests}
            pinnedQuestIds={state.pinnedQuestIds}
            pinnedHideoutTargets={state.pinnedHideoutTargets}
            hideoutProgress={hideoutProgress}
            inventoryStacks={inventoryStacks}
            loadout={state.loadout}
            recapEvents={state.recapEvents}
            t={t}
          />
        )}
        {tab === "items" && (
          <RequiredItemsTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            hideoutProgress={hideoutProgress}
            locale={locale}
            t={t}
          />
        )}
        {tab === "gunsmith" && (
          <GunsmithTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
            categoryCounts={state.categoryCounts}
            t={t}
          />
        )}
        {tab === "hideout" && (
          <HideoutTab hideoutProgress={hideoutProgress} locale={locale} t={t} />
        )}
        {tab === "skills" && (
          <SkillsTab skillGroups={skillGroups} statusMaps={statusMaps} locale={locale} t={t} />
        )}
      </div>
    </div>
  );
}
