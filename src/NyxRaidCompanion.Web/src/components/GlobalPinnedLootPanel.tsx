import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  buildGlobalPinnedLootList,
  buildPinnedCraftSummaries,
  parseHideoutPinKey,
} from "../domain/hideoutIntel";
import { buildLowercaseRecordMap } from "../domain/lookup";
import type { BuiltTaskIndex, LiveStatusMaps } from "../domain/taskIndex";
import { formatNumber, type Translator, t as translate } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutAreaProgressDto,
  HideoutProgressResponseDto,
  ItemHandbookEntryDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { CraftSuggestionsBadge } from "./CraftSuggestionsBadge";

function tr(
  t: Translator,
  key: string,
  englishFallback: string,
  params?: Record<string, string | number>
): string {
  const res = (t as unknown as (k: string, p?: Record<string, string | number>) => string)(
    key,
    params
  );
  if (res !== key) {
    return res;
  }
  if (!params) {
    return englishFallback;
  }
  return englishFallback.replace(/\{([a-zA-Z0-9_]+)\}/g, (full, k: string) =>
    Object.hasOwn(params, k) ? String(params[k]) : full
  );
}

function getHandbookIconUrl(
  handbookByLowerTpl: ReadonlyMap<string, ItemHandbookEntryDto>,
  tpl: string | null | undefined
): string | null {
  if (!tpl) return null;
  const normalized = tpl.trim().toLowerCase();
  if (!normalized) return null;
  return handbookByLowerTpl.get(normalized)?.iconUrl ?? null;
}

export interface GlobalPinnedLootPanelProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
}

export function GlobalPinnedLootPanel({
  taskIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
}: GlobalPinnedLootPanelProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const handbookByLowerTpl = useMemo(
    () => buildLowercaseRecordMap(state.meta?.itemHandbook),
    [state.meta?.itemHandbook]
  );

  const items = useMemo(
    () =>
      buildGlobalPinnedLootList(
        taskIndex,
        statusMaps,
        inventoryStacks,
        hideoutProgress,
        state.pinnedTaskIds,
        state.pinnedHideoutTargets,
        state.repeatableTasks,
        state.pinnedCraftIds,
        hideoutProgress
      ),
    [
      taskIndex,
      statusMaps,
      inventoryStacks,
      hideoutProgress,
      state.pinnedTaskIds,
      state.pinnedHideoutTargets,
      state.repeatableTasks,
      state.pinnedCraftIds,
    ]
  );

  const pinnedCraftSummaries = useMemo(
    () => buildPinnedCraftSummaries(state.pinnedCraftIds, hideoutProgress, taskIndex, statusMaps),
    [state.pinnedCraftIds, hideoutProgress, taskIndex, statusMaps]
  );

  const pinnedCraftAreaById = useMemo(() => {
    const map = new Map<string, number>();
    for (const craft of pinnedCraftSummaries) {
      const norm = craft.recipeId.trim().toLowerCase();
      if (norm) {
        map.set(norm, craft.areaType);
      }
    }
    return map;
  }, [pinnedCraftSummaries]);

  const areaByType = useMemo(() => {
    const map = new Map<number, HideoutAreaProgressDto>();
    for (const area of hideoutProgress?.areas ?? []) {
      map.set(area.type, area);
    }
    return map;
  }, [hideoutProgress]);

  const pinnedHideoutChips = useMemo(() => {
    const chips: Array<{
      key: string;
      areaType: number;
      level: number;
      label: string;
      canUpgradeNow: boolean;
      isBuilt: boolean;
    }> = [];

    for (const rawKey of state.pinnedHideoutTargets) {
      const parsed = parseHideoutPinKey(rawKey);
      if (!parsed) continue;
      const area = areaByType.get(parsed.areaType);
      const areaName = area?.name ?? `Station ${parsed.areaType}`;
      const isBuilt = Boolean(area && area.currentLevel >= parsed.level);
      const canUpgradeNow = Boolean(
        area && !isBuilt && parsed.level === area.currentLevel + 1 && area.canUpgradeNow
      );
      chips.push({
        key: rawKey,
        areaType: parsed.areaType,
        level: parsed.level,
        label: `${areaName} ${translate(locale, "hideout.craftLevelTag", { level: parsed.level })}`,
        canUpgradeNow,
        isBuilt,
      });
    }

    chips.sort((a, b) => a.label.localeCompare(b.label));
    return chips;
  }, [state.pinnedHideoutTargets, areaByType, locale]);

  if (
    state.pinnedTaskIds.size === 0 &&
    state.pinnedHideoutTargets.size === 0 &&
    state.pinnedCraftIds.size === 0 &&
    items.length === 0
  ) {
    return null;
  }

  const isCollapsed = state.pinnedRailCollapsed;

  return (
    <section
      class={`nrc-global-loot-panel ${isCollapsed ? "is-collapsed" : ""}`}
      aria-label={t("globalLoot.title")}
    >
      <div class="nrc-global-loot-head">
        <div class="nrc-global-loot-title">
          <strong>{t("globalLoot.title")}</strong>
          <span class="nrc-tag-row nrc-mono">
            {state.pinnedTaskIds.size > 0 && (
              <span class="nrc-tag">
                {t("pin.countBadge", {
                  count: formatNumber(state.pinnedTaskIds.size, locale),
                })}
              </span>
            )}
            {pinnedHideoutChips.length > 0 && (
              <span class="nrc-tag">
                {t("globalLoot.hideoutPinsCount", {
                  count: formatNumber(pinnedHideoutChips.length, locale),
                })}
              </span>
            )}
            {state.pinnedCraftIds.size > 0 && (
              <span class="nrc-tag">
                {t("globalLoot.craftPinsCount", {
                  count: formatNumber(state.pinnedCraftIds.size, locale),
                })}
              </span>
            )}
            <span class="nrc-tag">
              {t("globalLoot.itemsCount", {
                count: formatNumber(items.length, locale),
              })}
            </span>
          </span>
        </div>

        <div class="nrc-tag-row">
          {!isCollapsed && state.pinnedHideoutTargets.size > 0 && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.clearPinnedHideoutTargets()}
            >
              {t("globalLoot.clearHideoutPins")}
            </button>
          )}
          {!isCollapsed && state.pinnedCraftIds.size > 0 && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => appStore.clearPinnedCrafts()}
            >
              {t("globalLoot.clearCraftPins")}
            </button>
          )}
          <button
            type="button"
            class="nrc-btn nrc-btn-xs nrc-global-loot-toggle"
            aria-expanded={!isCollapsed}
            onClick={() => appStore.togglePinnedRailCollapsed()}
          >
            {isCollapsed
              ? tr(t, "globalLoot.expandRail", "Expand")
              : tr(t, "globalLoot.collapseRail", "Collapse")}
          </button>
        </div>
      </div>

      {!isCollapsed && (
        <div class="nrc-global-loot-body">
          {(pinnedHideoutChips.length > 0 || pinnedCraftSummaries.length > 0) && (
            <div class="nrc-global-hideout-chips">
              {pinnedHideoutChips.map((chip) => (
                <div
                  key={chip.key}
                  class={`nrc-global-hideout-chip ${chip.canUpgradeNow ? "is-ready" : ""}`}
                >
                  <button
                    type="button"
                    class="nrc-global-hideout-chip-btn"
                    onClick={() => appStore.openHideoutStation(chip.areaType)}
                  >
                    <span>{chip.label}</span>
                    {chip.canUpgradeNow && (
                      <span class="nrc-global-ready-badge">{t("globalLoot.readyToBuild")}</span>
                    )}
                    {chip.isBuilt && (
                      <span class="nrc-global-built-badge">{t("hideout.built")}</span>
                    )}
                  </button>
                  <button
                    type="button"
                    class="nrc-global-unpin-btn"
                    aria-label={t("globalLoot.unpinAria", { target: chip.label })}
                    title={t("globalLoot.unpinAria", { target: chip.label })}
                    onClick={() => appStore.togglePinHideout(chip.areaType, chip.level)}
                  >
                    ×
                  </button>
                </div>
              ))}

              {pinnedCraftSummaries.map((craft) => {
                const statusClass = craft.isReadyToCollect
                  ? "is-ready"
                  : craft.isPaused
                    ? "is-missing"
                    : craft.isCurrentlyCrafting || craft.canCraftNow
                      ? "is-ready"
                      : craft.stationLocked || !craft.taskUnlocked
                        ? "is-locked"
                        : "is-missing";
                const statusLabel = craft.isReadyToCollect
                  ? t("hideout.readyToCollect")
                  : craft.isPaused
                    ? translate(locale, "hideout.craftPaused")
                    : craft.isCurrentlyCrafting
                      ? t("overview.craftInProgress")
                      : craft.canCraftNow
                        ? t("globalLoot.craftable")
                        : craft.stationLocked || !craft.taskUnlocked
                          ? t("globalLoot.craftLocked")
                          : t("globalLoot.craftMissing", {
                              count: formatNumber(craft.missingIngredientCount, locale),
                            });
                const chipLabel = `${craft.areaName} · ${craft.title}`;
                return (
                  <div
                    key={`craft-${craft.recipeId}`}
                    class={`nrc-global-hideout-chip nrc-global-craft-chip ${statusClass}`}
                  >
                    <button
                      type="button"
                      class="nrc-global-hideout-chip-btn"
                      onClick={() => appStore.openHideoutStation(craft.areaType)}
                    >
                      <span class={`nrc-craft-dot ${statusClass}`} aria-hidden="true" />
                      <span>
                        {chipLabel}
                        {craft.count > 1 ? ` ×${formatNumber(craft.count, locale)}` : ""}
                      </span>
                      <span class={`nrc-global-craft-status ${statusClass}`}>{statusLabel}</span>
                    </button>
                    <button
                      type="button"
                      class="nrc-global-unpin-btn"
                      aria-label={t("globalLoot.unpinAria", { target: chipLabel })}
                      title={t("globalLoot.unpinAria", { target: chipLabel })}
                      onClick={() => appStore.togglePinCraft(craft.recipeId)}
                    >
                      ×
                    </button>
                  </div>
                );
              })}
            </div>
          )}

          {items.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("globalLoot.emptyForPinned")}</p>
          ) : (
            <div class="nrc-table-wrap">
              <table class="nrc-table nrc-global-loot-table">
                <thead>
                  <tr>
                    <th>{t("globalLoot.colItem")}</th>
                    <th class="nrc-text-right">{t("globalLoot.colNeeded")}</th>
                    <th class="nrc-text-right">{t("globalLoot.colInStash")}</th>
                    <th class="nrc-text-right">{t("globalLoot.colShortage")}</th>
                    <th>{t("globalLoot.colSources")}</th>
                  </tr>
                </thead>
                <tbody>
                  {items.map((item) => {
                    const rowKey = `${item.templateId}|${item.requiresFoundInRaid ? 1 : 0}`;
                    const iconUrl = getHandbookIconUrl(handbookByLowerTpl, item.templateId);
                    return (
                      <tr key={rowKey} class={item.shortage === 0 ? "is-satisfied" : ""}>
                        <td>
                          <div class="nrc-global-loot-item-cell">
                            {iconUrl && (
                              <img
                                class="nrc-item-icon"
                                src={iconUrl}
                                alt=""
                                loading="lazy"
                                onError={(e) => {
                                  (e.currentTarget as HTMLImageElement).style.display = "none";
                                }}
                              />
                            )}
                            <span class="nrc-global-loot-item-name">{item.label}</span>
                            {item.requiresFoundInRaid && (
                              <span class="nrc-fir-badge" title={t("tooltip.fir")}>
                                {t("common.fir")}
                              </span>
                            )}
                            {item.shortage > 0 && item.craftSuggestions.length > 0 && (
                              <CraftSuggestionsBadge suggestions={item.craftSuggestions} compact />
                            )}
                          </div>
                        </td>
                        <td class="nrc-mono nrc-text-right">{formatNumber(item.needed, locale)}</td>
                        <td class="nrc-mono nrc-text-right">
                          {formatNumber(item.inStash, locale)}
                        </td>
                        <td class="nrc-mono nrc-text-right">
                          {item.shortage === 0 ? (
                            <span class="nrc-covered-badge">{t("globalLoot.shortageDone")}</span>
                          ) : (
                            <span class="nrc-shortage-badge">
                              -{formatNumber(item.shortage, locale)}
                            </span>
                          )}
                        </td>
                        <td>
                          <div class="nrc-tag-row">
                            {item.sources.map((src) => {
                              if (src.kind === "hideout") {
                                const parsedPin = parseHideoutPinKey(src.id);
                                const hideoutArea = parsedPin
                                  ? areaByType.get(parsedPin.areaType)
                                  : undefined;
                                const hideoutLabel =
                                  parsedPin && hideoutArea
                                    ? `${hideoutArea.name} ${translate(locale, "hideout.craftLevelTag", { level: parsedPin.level })}`
                                    : src.label;
                                return (
                                  <button
                                    key={`hideout-${src.id}`}
                                    type="button"
                                    class={`nrc-link-chip is-hideout ${src.canUpgradeNow ? "is-ready" : ""}`}
                                    onClick={() => {
                                      if (parsedPin) {
                                        appStore.openHideoutStation(parsedPin.areaType);
                                      } else {
                                        appStore.setDashboardTab("hideout");
                                      }
                                    }}
                                  >
                                    {hideoutLabel}
                                    {src.canUpgradeNow ? ` · ${t("globalLoot.readyToBuild")}` : ""}
                                  </button>
                                );
                              }
                              if (src.kind === "craft") {
                                const title = src.title ?? src.label;
                                const badgeLabel = src.areaName
                                  ? t("globalLoot.craftSourceLabel", { area: src.areaName, title })
                                  : t("globalLoot.craftSourceSimple", { title });
                                const craftAreaType = pinnedCraftAreaById.get(
                                  src.id.trim().toLowerCase()
                                );
                                return (
                                  <button
                                    key={`craft-${src.id}-${src.isTool ? "tool" : "mat"}`}
                                    type="button"
                                    class={`nrc-link-chip is-craft ${src.canCraftNow ? "is-ready" : ""}`}
                                    onClick={() => {
                                      if (craftAreaType !== undefined) {
                                        appStore.openHideoutStation(craftAreaType);
                                      } else {
                                        appStore.setDashboardTab("hideout");
                                      }
                                    }}
                                  >
                                    <span>{badgeLabel}</span>
                                    {src.isTool && (
                                      <span class="nrc-craft-tool-tag">{t("craft.toolTag")}</span>
                                    )}
                                  </button>
                                );
                              }
                              const canOpen = taskIndex.taskById.has(src.id);
                              if (canOpen) {
                                return (
                                  <button
                                    key={`task-${src.id}`}
                                    type="button"
                                    class="nrc-link-chip"
                                    onClick={() => appStore.openTaskDrawer(src.id)}
                                  >
                                    {src.label}
                                  </button>
                                );
                              }
                              const rep = state.repeatableTasks.find((rq) => rq.taskId === src.id);
                              if (rep?.traderId) {
                                return (
                                  <button
                                    key={`task-${src.id}`}
                                    type="button"
                                    class="nrc-link-chip"
                                    onClick={() =>
                                      appStore.openOperationalTask(rep.traderId, rep.taskId)
                                    }
                                  >
                                    {src.label}
                                  </button>
                                );
                              }
                              return (
                                <span key={`task-${src.id}`} class="nrc-tag">
                                  {src.label}
                                </span>
                              );
                            })}
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          )}
        </div>
      )}
    </section>
  );
}
