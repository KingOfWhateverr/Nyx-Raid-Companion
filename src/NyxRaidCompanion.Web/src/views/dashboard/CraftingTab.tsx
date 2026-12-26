import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { isCraftRecipePinned } from "../../components/CraftSuggestionsBadge";
import { IconBolt, IconCrosshair, IconLock, IconPin } from "../../components/Icons";
import { FirBadge } from "../../components/StatusViews";
import {
  computeHideoutUpgradeChain,
  evaluateCraftReadiness,
  getAvailableCraftIngredientCount,
} from "../../domain/hideoutIntel";
import { computeTargetPathCost } from "../../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  formatDurationSeconds,
  type LiveStatusMaps,
} from "../../domain/taskIndex";
import { formatNumber, type Translator, translateWithFallback as tr } from "../../i18n";
import { appStore, useAppStore } from "../../state/store";
import type { HideoutProgressResponseDto } from "../../types/api";
import { formatCountdown } from "./dashboardUtils";

export interface CraftingTabProps {
  hideoutProgress: HideoutProgressResponseDto | null;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  locale: string;
  t: Translator;
}

type CraftFilterMode = "all" | "craftable" | "unlocked" | "locked" | "pinned";

export function CraftingTab({
  hideoutProgress,
  taskIndex,
  statusMaps,
  locale,
  t,
}: CraftingTabProps): JSX.Element {
  const state = useAppStore();
  const areas = hideoutProgress?.areas ?? [];
  const recipes = hideoutProgress?.craftRecipes ?? [];
  const activeCrafts = hideoutProgress?.activeCrafts ?? [];
  const generator = hideoutProgress?.generator ?? null;

  const [selectedStation, setSelectedStation] = useState<number | "all">("all");
  const [search, setSearch] = useState("");
  const [filterMode, setFilterMode] = useState<CraftFilterMode>("all");
  const [hideLocked, setHideLocked] = useState(false);
  const [nowUnix, setNowUnix] = useState(() => Math.floor(Date.now() / 1000));

  const hasActiveTimer = useMemo(
    () =>
      activeCrafts.some(
        (c) =>
          !c.isReadyToCollect &&
          !c.isPaused &&
          Boolean(c.completeTimeUnix && c.completeTimeUnix > 0)
      ),
    [activeCrafts]
  );

  useEffect(() => {
    setNowUnix(Math.floor(Date.now() / 1000));
    if (!hasActiveTimer) return;
    const timer = window.setInterval(() => {
      setNowUnix(Math.floor(Date.now() / 1000));
    }, 1000);
    return () => window.clearInterval(timer);
  }, [hasActiveTimer]);

  const areaLevelByType = useMemo(() => {
    const map = new Map<number, number>();
    for (const a of areas) {
      map.set(a.type, a.currentLevel);
    }
    return map;
  }, [areas]);

  const evaluatedRecipes = useMemo(() => {
    return recipes.map((recipe) => {
      const currentLevel = areaLevelByType.get(recipe.areaType) ?? 0;
      const evalRes = evaluateCraftReadiness(recipe, areaLevelByType, taskIndex, statusMaps);
      const isCraftPinned = isCraftRecipePinned(state.pinnedCraftIds, recipe.recipeId);
      const isUnlockPinned = isCraftRecipePinned(state.pinnedCraftUnlockIds, recipe.recipeId);
      const stationLocked = !evalRes.stationReady;
      const missingTasks = evalRes.missingTaskIds.map((taskId, idx) => ({
        taskId,
        title: evalRes.missingTaskTitles[idx] ?? taskId,
      }));
      const isLocked = stationLocked || missingTasks.length > 0 || evalRes.isLocked;
      return {
        recipe,
        currentLevel,
        ...evalRes,
        isLocked,
        stationLocked,
        missingTasks,
        isCraftPinned,
        isUnlockPinned,
      };
    });
  }, [
    recipes,
    areaLevelByType,
    taskIndex,
    statusMaps,
    state.pinnedCraftIds,
    state.pinnedCraftUnlockIds,
  ]);

  const stations = useMemo(() => {
    const seen = new Map<number, { areaType: number; name: string; count: number }>();
    for (const entry of evaluatedRecipes) {
      if (hideLocked && entry.isLocked) continue;
      const r = entry.recipe;
      const existing = seen.get(r.areaType);
      if (existing) {
        existing.count++;
      } else {
        seen.set(r.areaType, { areaType: r.areaType, name: r.areaName, count: 1 });
      }
    }
    return Array.from(seen.values()).sort((a, b) => a.name.localeCompare(b.name));
  }, [evaluatedRecipes, hideLocked]);

  useEffect(() => {
    if (selectedStation === "all") return;
    if (!stations.some((st) => st.areaType === selectedStation)) {
      setSelectedStation("all");
    }
  }, [stations, selectedStation]);

  const totalVisibleStationRecipeCount = useMemo(
    () => stations.reduce((sum, st) => sum + st.count, 0),
    [stations]
  );

  const pinnedUnlockEntries = useMemo(
    () => evaluatedRecipes.filter((e) => e.isUnlockPinned),
    [evaluatedRecipes]
  );

  const filteredRecipes = useMemo(() => {
    const q = search.trim().toLowerCase();
    return evaluatedRecipes
      .filter((entry) => {
        if (hideLocked && entry.isLocked) return false;
        if (selectedStation !== "all" && entry.recipe.areaType !== selectedStation) return false;
        if (filterMode === "craftable" && !entry.canCraftNow) return false;
        if (filterMode === "unlocked" && entry.isLocked) return false;
        if (filterMode === "locked" && !entry.isLocked) return false;
        if (filterMode === "pinned" && !entry.isCraftPinned && !entry.isUnlockPinned) return false;
        if (q) {
          const hay = [
            entry.recipe.endProductLabel,
            entry.recipe.areaName,
            ...(entry.recipe.ingredients ?? []).map((i) => i.label),
          ]
            .join(" ")
            .toLowerCase();
          if (!hay.includes(q)) return false;
        }
        return true;
      })
      .sort((a, b) => {
        if (a.isCraftPinned !== b.isCraftPinned) return a.isCraftPinned ? -1 : 1;
        if (a.isUnlockPinned !== b.isUnlockPinned) return a.isUnlockPinned ? -1 : 1;
        if (a.canCraftNow !== b.canCraftNow) return a.canCraftNow ? -1 : 1;
        if (a.isLocked !== b.isLocked) return a.isLocked ? 1 : -1;
        return a.recipe.endProductLabel.localeCompare(b.recipe.endProductLabel);
      });
  }, [evaluatedRecipes, hideLocked, selectedStation, filterMode, search]);

  const pausedCraftCount = activeCrafts.filter((c) => c.isPaused).length;
  const readyCraftCount = activeCrafts.filter((c) => c.isReadyToCollect).length;
  const runningCraftCount = activeCrafts.filter((c) => !c.isReadyToCollect && !c.isPaused).length;
  const fuelDurationText =
    generator?.fuelRemainingSeconds && generator.fuelRemainingSeconds > 0
      ? formatDurationSeconds(generator.fuelRemainingSeconds)
      : null;

  const renderUnlockPathCard = (entry: (typeof evaluatedRecipes)[number]): JSX.Element => {
    const { recipe, currentLevel, stationLocked, missingTasks } = entry;
    const upgradeChain =
      stationLocked && hideoutProgress
        ? computeHideoutUpgradeChain(
            recipe.areaType,
            recipe.requiredAreaLevel,
            hideoutProgress,
            state.inventoryStacks,
            { nowUnix }
          )
        : null;
    const missingTaskIds = missingTasks.map((mt) => mt.taskId);
    const taskPathCost =
      missingTaskIds.length > 0
        ? computeTargetPathCost(
            missingTaskIds,
            taskIndex,
            statusMaps,
            state.traderStatusById,
            state.activeProfile?.level ?? 1
          )
        : null;
    const chainKeys = upgradeChain?.stagesToBuild.map((s) => s.pinKey) ?? [];
    const allChainPinned =
      chainKeys.length > 0 && chainKeys.every((k) => state.pinnedHideoutTargets.has(k));
    const isNowUnlocked = !stationLocked && missingTasks.length === 0;

    return (
      <article key={`unlock-${recipe.recipeId}`} class="nrc-crafting-unlock-card">
        <div class="nrc-crafting-unlock-head">
          <div class="nrc-tag-row">
            <strong>{recipe.endProductLabel}</strong>
            {recipe.count > 1 && (
              <span class="nrc-mono nrc-text-secondary">×{formatNumber(recipe.count, locale)}</span>
            )}
            <span class="nrc-tag">
              {recipe.areaName} Lv.{recipe.requiredAreaLevel}
            </span>
            {isNowUnlocked && (
              <span class="nrc-status-badge is-complete is-compact">
                {tr(t, "crafting.nowUnlocked", "Unlocked")}
              </span>
            )}
          </div>
          <div class="nrc-tag-row">
            {isNowUnlocked && !entry.isCraftPinned && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs nrc-btn-primary"
                onClick={() => {
                  appStore.togglePinCraft(recipe.recipeId);
                  appStore.togglePinCraftUnlock(recipe.recipeId);
                }}
              >
                {tr(t, "crafting.moveToCraftPin", "Pin Craft Ingredients")}
              </button>
            )}
            <button
              type="button"
              class="nrc-pin-btn is-compact is-pinned"
              aria-pressed={true}
              onClick={() => appStore.togglePinCraftUnlock(recipe.recipeId)}
            >
              <IconPin size={10} filled />
              <span>{tr(t, "crafting.unpinUnlock", "Unpin Unlock")}</span>
            </button>
          </div>
        </div>

        {stationLocked && (
          <div class="nrc-crafting-unlock-row">
            <div class="nrc-crafting-unlock-row-head">
              <span class="nrc-tag nrc-tag-timegate">
                {recipe.areaName} Lv.{currentLevel} → Lv.{recipe.requiredAreaLevel}
              </span>
              {upgradeChain && upgradeChain.items.length > 0 && (
                <span class="nrc-text-xs nrc-text-secondary nrc-mono">
                  {tr(t, "crafting.upgradeItemsRemaining", "{count} upgrade items needed", {
                    count: formatNumber(
                      upgradeChain.items.filter((i) => i.shortage > 0).length,
                      locale
                    ),
                  })}
                </span>
              )}
              <div class="nrc-tag-row" style={{ marginLeft: "auto" }}>
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.openHideoutStation(recipe.areaType)}
                >
                  {tr(t, "crafting.openStation", "Open Station")}
                </button>
                {chainKeys.length > 0 && (
                  <button
                    type="button"
                    class={`nrc-btn nrc-btn-xs ${allChainPinned ? "is-highlight" : "nrc-btn-primary"}`}
                    onClick={() =>
                      allChainPinned
                        ? appStore.unpinHideoutTargets(chainKeys)
                        : appStore.pinHideoutTargets(chainKeys)
                    }
                  >
                    {allChainPinned
                      ? t("hideout.unpinChain")
                      : tr(t, "crafting.pinStationUpgrades", "Pin Station Upgrades")}
                  </button>
                )}
              </div>
            </div>
            {upgradeChain?.items.some((i) => i.shortage > 0) && (
              <div class="nrc-crafting-unlock-items">
                {upgradeChain.items
                  .filter((i) => i.shortage > 0)
                  .slice(0, 6)
                  .map((item) => (
                    <span
                      key={`${recipe.recipeId}-u-${item.templateId}-${item.requiresFoundInRaid ? 1 : 0}`}
                      class="nrc-station-ing-pill is-missing"
                    >
                      <span>{item.label}</span>
                      <span class="nrc-mono nrc-warn-text">
                        {formatNumber(item.owned, locale)}/{formatNumber(item.needed, locale)}
                      </span>
                      {item.requiresFoundInRaid && <FirBadge />}
                    </span>
                  ))}
                {upgradeChain.items.filter((i) => i.shortage > 0).length > 6 && (
                  <span class="nrc-tag nrc-mono">
                    {t("common.moreCount", {
                      count: upgradeChain.items.filter((i) => i.shortage > 0).length - 6,
                    })}
                  </span>
                )}
              </div>
            )}
          </div>
        )}

        {missingTasks.length > 0 && (
          <div class="nrc-crafting-unlock-row">
            <div class="nrc-crafting-unlock-row-head">
              <span class="nrc-craft-status is-task-locked">
                <IconLock size={11} /> {t("craft.unlockedBy")}:
              </span>
              <div class="nrc-tag-row">
                {missingTasks.map((mt) =>
                  taskIndex.taskById.has(mt.taskId) ? (
                    <button
                      key={mt.taskId}
                      type="button"
                      class="nrc-link-chip"
                      onClick={() => appStore.openTaskDrawer(mt.taskId)}
                    >
                      {mt.title}
                    </button>
                  ) : (
                    <span key={mt.taskId} class="nrc-tag">
                      {mt.title}
                    </span>
                  )
                )}
              </div>
              {taskPathCost && (
                <span class="nrc-tag nrc-mono">
                  {tr(t, "pathCost.summaryNoDelay", "{count} remaining · Lv {level}", {
                    count: taskPathCost.remainingTaskCount,
                    level: taskPathCost.maxMinLevel || state.activeProfile?.level || 1,
                  })}
                </span>
              )}
              {missingTaskIds[0] && taskIndex.taskById.has(missingTaskIds[0]) && (
                <div class="nrc-tag-row" style={{ marginLeft: "auto" }}>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs nrc-btn-primary"
                    onClick={() => appStore.focusTaskPath(missingTaskIds[0])}
                  >
                    <IconCrosshair size={12} />
                    <span>{t("detail.focusPath")}</span>
                  </button>
                </div>
              )}
            </div>
          </div>
        )}
      </article>
    );
  };

  if (!hideoutProgress) {
    return (
      <div class="nrc-empty-state">
        <p>{t("dashboard.noHideout")}</p>
      </div>
    );
  }

  return (
    <div class="nrc-crafting-workspace">
      {/* Top Status Strip: Generator + Active Crafts */}
      <div class="nrc-crafting-top-grid">
        <section class="nrc-kpi-card nrc-generator-card">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading nrc-generator-title">
              <IconBolt size={14} />
              <span>{tr(t, "crafting.generatorHeading", "Generator")}</span>
              {generator && generator.level > 0 && (
                <span class="nrc-mono nrc-text-muted">Lv.{generator.level}</span>
              )}
            </h3>
            {generator && generator.level > 0 ? (
              <span
                class={`nrc-status-badge is-compact ${generator.isActive ? "is-complete" : "is-locked"}`}
              >
                {generator.isActive
                  ? tr(t, "crafting.generatorOn", "Power On")
                  : tr(t, "crafting.generatorOff", "Power Off")}
              </span>
            ) : (
              <span class="nrc-status-badge is-compact is-locked">
                {tr(t, "crafting.generatorNotBuilt", "Not Built")}
              </span>
            )}
          </div>

          {generator && generator.level > 0 ? (
            <>
              <div class="nrc-forecast-head nrc-text-xs nrc-mono">
                <span class="nrc-text-secondary">
                  {tr(t, "crafting.fuelSlots", "Fuel: {filled}/{total} tanks", {
                    filled: formatNumber(generator.fuelSlotsFilled, locale),
                    total: formatNumber(generator.fuelSlotsTotal, locale),
                  })}
                </span>
                <span class={generator.fuelRemainingPercent ? "nrc-ok-text" : "nrc-warn-text"}>
                  {generator.fuelRemainingPercent !== null &&
                  generator.fuelRemainingPercent !== undefined
                    ? `${formatNumber(generator.fuelRemainingPercent, locale)}%`
                    : "0%"}
                  {fuelDurationText ? ` · ~${fuelDurationText}` : ""}
                </span>
              </div>
              <div class="nrc-progress-track is-thin">
                <div
                  class={`nrc-progress-fill ${generator.isActive ? "is-complete" : "is-gold"}`}
                  style={{ width: `${generator.fuelRemainingPercent ?? 0}%` }}
                />
              </div>
              <div class="nrc-tag-row nrc-text-xs nrc-mono">
                {runningCraftCount > 0 && (
                  <span class="nrc-tag nrc-tag-kappa">
                    {tr(t, "crafting.runningCount", "{count} running", {
                      count: formatNumber(runningCraftCount, locale),
                    })}
                  </span>
                )}
                {readyCraftCount > 0 && (
                  <span class="nrc-status-badge is-complete is-compact">
                    {tr(t, "crafting.readyCount", "{count} ready", {
                      count: formatNumber(readyCraftCount, locale),
                    })}
                  </span>
                )}
                {pausedCraftCount > 0 && (
                  <span class="nrc-tag nrc-tag-timegate">
                    {tr(t, "crafting.pausedCount", "{count} paused (no power)", {
                      count: formatNumber(pausedCraftCount, locale),
                    })}
                  </span>
                )}
              </div>
            </>
          ) : (
            <p class="nrc-text-muted nrc-text-xs">
              {tr(
                t,
                "crafting.generatorEmptyHint",
                "Build Generator Lv.1 in your Hideout to power timed crafts."
              )}
            </p>
          )}
        </section>

        <section class="nrc-kpi-card nrc-active-crafts-panel">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">
              {tr(t, "crafting.currentCraftsHeading", "Current Crafts ({count})", {
                count: formatNumber(activeCrafts.length, locale),
              })}
            </h3>
          </div>
          {activeCrafts.length === 0 ? (
            <p class="nrc-text-muted nrc-text-xs">
              {tr(t, "crafting.noActiveCrafts", "No active crafts running in your Hideout.")}
            </p>
          ) : (
            <div class="nrc-active-crafts-grid">
              {activeCrafts.map((craft, idx) => {
                const isPaused = Boolean(craft.isPaused && !craft.isReadyToCollect);
                const countdown =
                  !craft.isReadyToCollect && !isPaused
                    ? formatCountdown(craft.completeTimeUnix, nowUnix)
                    : "";
                const pausedRem =
                  isPaused && craft.remainingSeconds && craft.remainingSeconds > 0
                    ? formatDurationSeconds(craft.remainingSeconds)
                    : "";
                return (
                  <div
                    key={`${craft.recipeId}-${idx}`}
                    class={`nrc-active-craft-pill ${craft.isReadyToCollect ? "is-ready" : isPaused ? "is-paused" : ""}`}
                  >
                    <div class="nrc-active-craft-pill-main">
                      <strong>{craft.productLabel}</strong>
                      {craft.count > 1 && (
                        <span class="nrc-mono nrc-text-secondary">
                          ×{formatNumber(craft.count, locale)}
                        </span>
                      )}
                      {typeof craft.areaType === "number" ? (
                        <button
                          type="button"
                          class="nrc-link-btn nrc-text-xs"
                          onClick={() => {
                            if (typeof craft.areaType === "number") {
                              appStore.openHideoutStation(craft.areaType);
                            }
                          }}
                        >
                          {craft.areaName}
                        </button>
                      ) : (
                        <span class="nrc-text-xs nrc-text-muted">{craft.areaName}</span>
                      )}
                    </div>
                    <div class="nrc-tag-row">
                      {craft.isReadyToCollect ? (
                        <span class="nrc-status-badge is-complete is-compact">
                          {t("hideout.readyToCollect")}
                        </span>
                      ) : isPaused ? (
                        <span class="nrc-tag nrc-tag-timegate">
                          {t("hideout.craftPaused")}
                          {pausedRem ? ` · ${pausedRem}` : ""}
                        </span>
                      ) : countdown ? (
                        <span class="nrc-timegate-pill">{countdown}</span>
                      ) : null}
                    </div>
                  </div>
                );
              })}
            </div>
          )}
        </section>
      </div>

      {/* Pinned Craft Unlock Paths */}
      {pinnedUnlockEntries.length > 0 && (
        <section class="nrc-crafting-unlocks-section">
          <div class="nrc-forecast-head">
            <h3 class="nrc-section-heading">
              {tr(t, "crafting.pinnedUnlocksHeading", "Pinned Craft Unlocks ({count})", {
                count: formatNumber(pinnedUnlockEntries.length, locale),
              })}
            </h3>
            <span class="nrc-text-xs nrc-text-muted">
              {tr(
                t,
                "crafting.pinnedUnlocksHint",
                "Track station upgrades and quest prerequisites to unlock these recipes."
              )}
            </span>
          </div>
          <div class="nrc-crafting-unlocks-list">
            {pinnedUnlockEntries.map((entry) => renderUnlockPathCard(entry))}
          </div>
        </section>
      )}

      {/* Recipe Browser */}
      <section class="nrc-crafting-browser">
        <div class="nrc-crafting-toolbar">
          <input
            type="search"
            class="nrc-input nrc-crafting-search"
            placeholder={t("hideout.craftSearchPlaceholder")}
            value={search}
            onInput={(e) => setSearch(e.currentTarget.value)}
          />
          <div
            class="nrc-segmented"
            role="group"
            aria-label={tr(t, "crafting.filterAria", "Filter crafts")}
          >
            {(
              [
                ["all", tr(t, "story.evidenceFilterAll", "All")],
                ["craftable", t("hideout.craftableNowOnly")],
                ["unlocked", tr(t, "crafting.filterUnlocked", "Unlocked")],
                ["locked", tr(t, "crafting.filterLocked", "Locked")],
                ["pinned", tr(t, "crafting.filterPinned", "Pinned")],
              ] as Array<[CraftFilterMode, string]>
            ).map(([id, label]) => (
              <button
                key={id}
                type="button"
                class={`nrc-seg-btn ${filterMode === id ? "is-active" : ""}`}
                aria-pressed={filterMode === id}
                onClick={() => {
                  if (id === "locked" && hideLocked) {
                    setHideLocked(false);
                  }
                  setFilterMode(id);
                }}
              >
                {label}
              </button>
            ))}
          </div>
          <label class="nrc-toggle-chip">
            <input
              type="checkbox"
              checked={hideLocked}
              onChange={(e) => {
                const checked = e.currentTarget.checked;
                setHideLocked(checked);
                if (checked && filterMode === "locked") {
                  setFilterMode("all");
                }
              }}
            />
            <span>{tr(t, "tasks.hideLocked", "Hide Locked")}</span>
          </label>
        </div>

        <div class="nrc-crafting-station-chips" role="group">
          <button
            type="button"
            class={`nrc-btn nrc-btn-xs ${selectedStation === "all" ? "nrc-btn-primary" : ""}`}
            aria-pressed={selectedStation === "all"}
            onClick={() => setSelectedStation("all")}
          >
            {tr(t, "crafting.allStations", "All Stations")} (
            {formatNumber(totalVisibleStationRecipeCount, locale)})
          </button>
          {stations.map((st) => (
            <button
              key={st.areaType}
              type="button"
              class={`nrc-btn nrc-btn-xs ${selectedStation === st.areaType ? "nrc-btn-primary" : ""}`}
              aria-pressed={selectedStation === st.areaType}
              onClick={() => setSelectedStation(st.areaType)}
            >
              {st.name} ({formatNumber(st.count, locale)})
            </button>
          ))}
        </div>

        {filteredRecipes.length === 0 ? (
          <div class="nrc-empty-inline">
            <p class="nrc-text-muted nrc-text-sm">{t("hideout.noMatchingCrafts")}</p>
            {(search || filterMode !== "all" || selectedStation !== "all" || hideLocked) && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => {
                  setSearch("");
                  setFilterMode("all");
                  setSelectedStation("all");
                  setHideLocked(false);
                }}
              >
                {t("hideout.resetCraftFilters")}
              </button>
            )}
          </div>
        ) : (
          <div class="nrc-crafting-recipe-grid">
            {filteredRecipes.map((entry) => {
              const {
                recipe,
                stationLocked,
                missingTasks,
                hasBusyToolBlock,
                canCraftNow,
                isLocked,
                isCraftPinned,
                isUnlockPinned,
              } = entry;
              const duration = formatDurationSeconds(recipe.productionTimeSeconds);

              return (
                <article
                  key={recipe.recipeId}
                  class={`nrc-station-craft-card ${canCraftNow ? "is-ready" : ""} ${isLocked ? "is-locked-recipe" : ""}`}
                >
                  <div class="nrc-station-craft-head">
                    <div class="nrc-station-craft-title">
                      <strong>{recipe.endProductLabel}</strong>
                      {recipe.count > 1 && (
                        <span class="nrc-mono nrc-text-secondary">
                          ×{formatNumber(recipe.count, locale)}
                        </span>
                      )}
                      <span class="nrc-tag nrc-text-xs">
                        {recipe.areaName} Lv.{recipe.requiredAreaLevel}
                      </span>
                    </div>
                    <div class="nrc-tag-row">
                      {canCraftNow ? (
                        <span class="nrc-status-badge is-complete is-compact">
                          {t("overview.craftableNow")}
                        </span>
                      ) : hasBusyToolBlock && !isLocked ? (
                        <span class="nrc-craft-status is-blocked">
                          {tr(t, "craft.busyToolBlocked", "Tool in Active Craft")}
                        </span>
                      ) : stationLocked ? (
                        <span class="nrc-craft-status is-blocked">
                          {t("hideout.craftRequiresLevel", { level: recipe.requiredAreaLevel })}
                        </span>
                      ) : null}
                      {duration && <span class="nrc-tag nrc-mono">{duration}</span>}

                      {isLocked && (
                        <button
                          type="button"
                          class={`nrc-pin-btn is-compact ${isUnlockPinned ? "is-pinned" : ""}`}
                          aria-pressed={isUnlockPinned}
                          title={tr(
                            t,
                            "crafting.pinUnlockTooltip",
                            "Pin this recipe's Hideout & task unlock path"
                          )}
                          onClick={() => appStore.togglePinCraftUnlock(recipe.recipeId)}
                        >
                          <IconLock size={10} />
                          <span>
                            {isUnlockPinned
                              ? tr(t, "crafting.unlockPinned", "Unlock Pinned")
                              : tr(t, "crafting.pinUnlock", "Pin Unlock")}
                          </span>
                        </button>
                      )}

                      <button
                        type="button"
                        class={`nrc-pin-btn is-compact ${isCraftPinned ? "is-pinned" : ""}`}
                        aria-pressed={isCraftPinned}
                        title={tr(
                          t,
                          "crafting.pinCraftTooltip",
                          "Pin craft ingredients to your loot watchlist"
                        )}
                        onClick={() => appStore.togglePinCraft(recipe.recipeId)}
                      >
                        <IconPin size={10} filled={isCraftPinned} />
                        <span>
                          {isCraftPinned
                            ? t("craft.pinned")
                            : isLocked
                              ? tr(t, "crafting.pinMats", "Pin Mats")
                              : t("craft.pinCraft")}
                        </span>
                      </button>
                    </div>
                  </div>

                  {missingTasks.length > 0 && (
                    <div class="nrc-craft-status-row">
                      <span class="nrc-craft-status is-task-locked">
                        <span>{t("craft.unlockedBy")}:</span>
                        {missingTasks.map((mt) =>
                          taskIndex.taskById.has(mt.taskId) ? (
                            <button
                              key={mt.taskId}
                              type="button"
                              class="nrc-link-btn nrc-craft-task-link"
                              onClick={() => appStore.openTaskDrawer(mt.taskId)}
                            >
                              {mt.title}
                            </button>
                          ) : (
                            <span key={mt.taskId}>{mt.title}</span>
                          )
                        )}
                      </span>
                    </div>
                  )}

                  {(recipe.ingredients ?? []).length > 0 && (
                    <div class="nrc-station-craft-ings">
                      {[...(recipe.ingredients ?? [])]
                        .sort((a, b) => Number(Boolean(b.isTool)) - Number(Boolean(a.isTool)))
                        .map((ing, idx) => {
                          const availableCount = getAvailableCraftIngredientCount(ing);
                          const met = availableCount >= ing.count;
                          const isBusyTool = Boolean(
                            ing.isTool &&
                              ing.inStashCount >= ing.count &&
                              availableCount < ing.count
                          );
                          return (
                            <span
                              key={`${recipe.recipeId}-${ing.templateId}-${idx}`}
                              class={`nrc-station-ing-pill ${met ? "is-met" : "is-missing"}`}
                            >
                              {ing.isTool && (
                                <span class="nrc-craft-tool-tag">
                                  {isBusyTool
                                    ? tr(t, "craft.busyToolBlocked", "Tool in Active Craft")
                                    : t("craft.toolTag")}
                                </span>
                              )}
                              <span>{ing.label}</span>
                              <span class={`nrc-mono ${met ? "nrc-ok-text" : "nrc-warn-text"}`}>
                                {formatNumber(availableCount, locale)}/
                                {formatNumber(ing.count, locale)}
                              </span>
                              {ing.requiresFoundInRaid && <FirBadge />}
                            </span>
                          );
                        })}
                    </div>
                  )}
                </article>
              );
            })}
          </div>
        )}
      </section>
    </div>
  );
}
