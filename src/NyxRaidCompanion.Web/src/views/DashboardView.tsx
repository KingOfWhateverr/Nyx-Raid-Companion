import type { JSX } from "preact";
import type { BuiltQuestIndex, LiveStatusMaps } from "../domain/questIndex";
import { useTranslation } from "../i18n/useTranslation";
import type { DashboardTab } from "../state/router";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  QuestStatusTraderInfoDto,
  RequiredItemInventoryStackDto,
  SkillProgressGroupDto,
} from "../types/api";
import { AchievementsTab } from "./dashboard/AchievementsTab";
import { DashboardOverviewTab } from "./dashboard/DashboardOverviewTab";
import { GunsmithTab } from "./dashboard/GunsmithTab";
import { HideoutTab } from "./dashboard/HideoutTab";
import { RequiredItemsTab } from "./dashboard/RequiredItemsTab";
import { SkillsTab } from "./dashboard/SkillsTab";
import { TradersKappaTab } from "./dashboard/TradersKappaTab";

interface DashboardViewProps {
  tab: DashboardTab;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  traderStatusById: Map<string, QuestStatusTraderInfoDto>;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
  skillGroups: readonly SkillProgressGroupDto[];
}

export function DashboardView({
  tab,
  questIndex,
  statusMaps,
  traderStatusById,
  inventoryStacks,
  hideoutProgress,
  skillGroups,
}: DashboardViewProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();

  const dashboardTabs: Array<{ id: DashboardTab; label: string }> = [
    { id: "overview", label: t("dashboard.tabOverview") },
    { id: "items", label: t("dashboard.tabItems") },
    { id: "hideout", label: t("dashboard.tabHideout") },
    { id: "gunsmith", label: t("dashboard.tabGunsmith") },
    { id: "skills", label: t("dashboard.tabSkills") },
    { id: "achievements", label: t("dashboard.tabAchievements") },
    { id: "kappa", label: t("dashboard.tabTradersKappa") },
  ];

  return (
    <div class="nrc-dashboard-view">
      <div class="nrc-subtabs" role="tablist" aria-label={t("dashboard.tabsAria")}>
        {dashboardTabs.map((item) => (
          <button
            key={item.id}
            type="button"
            role="tab"
            aria-selected={tab === item.id}
            class={`nrc-subtab ${tab === item.id ? "is-active" : ""}`}
            onClick={() => appStore.setDashboardTab(item.id)}
          >
            {item.label}
          </button>
        ))}
      </div>

      <div class="nrc-dashboard-body">
        {tab === "overview" && (
          <DashboardOverviewTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            pmcLevelCumulativeXp={state.meta?.pmcLevelCumulativeXp ?? null}
            activeProfile={state.activeProfile}
            repeatableQuests={state.repeatableQuests}
            pinnedQuestIds={state.pinnedQuestIds}
            pinnedHideoutTargets={state.pinnedHideoutTargets}
            pinnedCraftIds={state.pinnedCraftIds}
            hideoutProgress={hideoutProgress}
            inventoryStacks={inventoryStacks}
            loadout={state.loadout}
            recapEvents={state.recapEvents}
            achievementsProgress={state.achievementsProgress}
            selectedMapId={state.route.map}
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
        {tab === "hideout" && (
          <HideoutTab
            hideoutProgress={hideoutProgress}
            questIndex={questIndex}
            statusMaps={statusMaps}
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
        {tab === "skills" && (
          <SkillsTab skillGroups={skillGroups} statusMaps={statusMaps} locale={locale} t={t} />
        )}
        {tab === "achievements" && (
          <AchievementsTab
            achievementsProgress={state.achievementsProgress}
            questIndex={questIndex}
            locale={locale}
            t={t}
          />
        )}
        {tab === "kappa" && (
          <TradersKappaTab
            questIndex={questIndex}
            statusMaps={statusMaps}
            traderStatusById={traderStatusById}
            pinnedQuestIds={state.pinnedQuestIds}
            t={t}
          />
        )}
      </div>
    </div>
  );
}
