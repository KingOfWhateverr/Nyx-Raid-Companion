import type { JSX } from "preact";
import { useMemo } from "preact/hooks";
import {
  buildGlobalPinnedLootList,
  buildPinnedCraftSummaries,
  parseHideoutPinKey,
} from "../domain/hideoutIntel";
import type { BuiltQuestIndex, LiveStatusMaps } from "../domain/questIndex";
import { formatNumber } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutAreaProgressDto,
  HideoutProgressResponseDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { CraftSuggestionsBadge } from "./CraftSuggestionsBadge";

export interface GlobalPinnedLootPanelProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  hideoutProgress: HideoutProgressResponseDto | null;
}

export function GlobalPinnedLootPanel({
  questIndex,
  statusMaps,
  inventoryStacks,
  hideoutProgress,
}: GlobalPinnedLootPanelProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();

  const items = useMemo(
    () =>
      buildGlobalPinnedLootList(
        questIndex,
        statusMaps,
        inventoryStacks,
        hideoutProgress,
        state.pinnedQuestIds,
        state.pinnedHideoutTargets,
        state.repeatableQuests,
        state.pinnedCraftIds,
        hideoutProgress
      ),
    [
      questIndex,
      statusMaps,
      inventoryStacks,
      hideoutProgress,
      state.pinnedQuestIds,
      state.pinnedHideoutTargets,
      state.repeatableQuests,
      state.pinnedCraftIds,
    ]
  );

  const pinnedCraftSummaries = useMemo(
    () => buildPinnedCraftSummaries(state.pinnedCraftIds, hideoutProgress, questIndex, statusMaps),
    [state.pinnedCraftIds, hideoutProgress, questIndex, statusMaps]
  );

  const pinnedHideoutChips = useMemo(() => {
    const areaByType = new Map<number, HideoutAreaProgressDto>();
    for (const area of hideoutProgress?.areas ?? []) {
      areaByType.set(area.type, area);
    }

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
        label: `${areaName} Lv.${parsed.level}`,
        canUpgradeNow,
        isBuilt,
      });
    }

    chips.sort((a, b) => a.label.localeCompare(b.label));
    return chips;
  }, [state.pinnedHideoutTargets, hideoutProgress]);

  if (
    state.pinnedQuestIds.size === 0 &&
    state.pinnedHideoutTargets.size === 0 &&
    state.pinnedCraftIds.size === 0 &&
    items.length === 0
  ) {
    return null;
  }

  return (
    <section class="nqt-global-loot-panel" aria-label={t("globalLoot.title")}>
      <div class="nqt-global-loot-head">
        <div class="nqt-global-loot-title">
          <strong>{t("globalLoot.title")}</strong>
          <span class="nqt-tag-row nqt-mono">
            {pinnedHideoutChips.length > 0 && (
              <span class="nqt-tag">
                {t("globalLoot.hideoutPinsCount", {
                  count: formatNumber(pinnedHideoutChips.length, locale),
                })}
              </span>
            )}
            {state.pinnedCraftIds.size > 0 && (
              <span class="nqt-tag">
                {t("globalLoot.craftPinsCount", {
                  count: formatNumber(state.pinnedCraftIds.size, locale),
                })}
              </span>
            )}
            <span class="nqt-tag">
              {t("globalLoot.itemsCount", {
                count: formatNumber(items.length, locale),
              })}
            </span>
          </span>
        </div>

        <div class="nqt-tag-row">
          {state.pinnedHideoutTargets.size > 0 && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => appStore.clearPinnedHideoutTargets()}
            >
              {t("globalLoot.clearHideoutPins")}
            </button>
          )}
          {state.pinnedCraftIds.size > 0 && (
            <button
              type="button"
              class="nqt-btn nqt-btn-xs"
              onClick={() => appStore.clearPinnedCrafts()}
            >
              {t("globalLoot.clearCraftPins")}
            </button>
          )}
        </div>
      </div>

      <div class="nqt-global-loot-body">
        {(pinnedHideoutChips.length > 0 || pinnedCraftSummaries.length > 0) && (
          <div class="nqt-global-hideout-chips">
            {pinnedHideoutChips.map((chip) => (
              <div
                key={chip.key}
                class={`nqt-global-hideout-chip ${chip.canUpgradeNow ? "is-ready" : ""}`}
              >
                <button
                  type="button"
                  class="nqt-global-hideout-chip-btn"
                  onClick={() => appStore.setDashboardTab("hideout")}
                >
                  <span>{chip.label}</span>
                  {chip.canUpgradeNow && (
                    <span class="nqt-global-ready-badge">{t("globalLoot.readyToBuild")}</span>
                  )}
                  {chip.isBuilt && <span class="nqt-global-built-badge">{t("hideout.built")}</span>}
                </button>
                <button
                  type="button"
                  class="nqt-global-unpin-btn"
                  aria-label={t("globalLoot.unpinAria", { target: chip.label })}
                  title={t("globalLoot.unpinAria", { target: chip.label })}
                  onClick={() => appStore.togglePinHideout(chip.areaType, chip.level)}
                >
                  ×
                </button>
              </div>
            ))}

            {pinnedCraftSummaries.map((craft) => {
              const statusClass =
                craft.isReadyToCollect || craft.canCraftNow
                  ? "is-ready"
                  : craft.stationLocked || !craft.questUnlocked
                    ? "is-locked"
                    : "is-missing";
              const statusLabel = craft.isReadyToCollect
                ? t("hideout.readyToCollect")
                : craft.canCraftNow
                  ? t("globalLoot.craftable")
                  : craft.stationLocked || !craft.questUnlocked
                    ? t("globalLoot.craftLocked")
                    : t("globalLoot.craftMissing", {
                        count: formatNumber(craft.missingIngredientCount, locale),
                      });
              const chipLabel = `${craft.areaName} · ${craft.title}`;
              return (
                <div
                  key={`craft-${craft.recipeId}`}
                  class={`nqt-global-hideout-chip nqt-global-craft-chip ${statusClass}`}
                >
                  <button
                    type="button"
                    class="nqt-global-hideout-chip-btn"
                    onClick={() => appStore.setDashboardTab("hideout")}
                  >
                    <span class={`nqt-craft-dot ${statusClass}`} aria-hidden="true" />
                    <span>
                      {chipLabel}
                      {craft.count > 1 ? ` ×${formatNumber(craft.count, locale)}` : ""}
                    </span>
                    <span class={`nqt-global-craft-status ${statusClass}`}>{statusLabel}</span>
                  </button>
                  <button
                    type="button"
                    class="nqt-global-unpin-btn"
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
          <p class="nqt-text-muted nqt-text-sm">{t("globalLoot.emptyForPinned")}</p>
        ) : (
          <div class="nqt-table-wrap">
            <table class="nqt-table nqt-global-loot-table">
              <thead>
                <tr>
                  <th>{t("globalLoot.colItem")}</th>
                  <th class="nqt-text-right">{t("globalLoot.colNeeded")}</th>
                  <th class="nqt-text-right">{t("globalLoot.colInStash")}</th>
                  <th class="nqt-text-right">{t("globalLoot.colShortage")}</th>
                  <th>{t("globalLoot.colSources")}</th>
                </tr>
              </thead>
              <tbody>
                {items.map((item) => {
                  const rowKey = `${item.templateId}|${item.requiresFoundInRaid ? 1 : 0}`;
                  return (
                    <tr key={rowKey} class={item.shortage === 0 ? "is-satisfied" : ""}>
                      <td>
                        <div class="nqt-global-loot-item-cell">
                          <span class="nqt-global-loot-item-name">{item.label}</span>
                          {item.requiresFoundInRaid && (
                            <span class="nqt-fir-badge" title={t("tooltip.fir")}>
                              {t("common.fir")}
                            </span>
                          )}
                          {item.shortage > 0 && item.craftSuggestions.length > 0 && (
                            <CraftSuggestionsBadge suggestions={item.craftSuggestions} compact />
                          )}
                        </div>
                      </td>
                      <td class="nqt-mono nqt-text-right">{formatNumber(item.needed, locale)}</td>
                      <td class="nqt-mono nqt-text-right">{formatNumber(item.inStash, locale)}</td>
                      <td class="nqt-mono nqt-text-right">
                        {item.shortage === 0 ? (
                          <span class="nqt-covered-badge">{t("globalLoot.shortageDone")}</span>
                        ) : (
                          <span class="nqt-shortage-badge">
                            -{formatNumber(item.shortage, locale)}
                          </span>
                        )}
                      </td>
                      <td>
                        <div class="nqt-tag-row">
                          {item.sources.map((src) => {
                            if (src.kind === "hideout") {
                              return (
                                <button
                                  key={`hideout-${src.id}`}
                                  type="button"
                                  class={`nqt-link-chip is-hideout ${src.canUpgradeNow ? "is-ready" : ""}`}
                                  onClick={() => appStore.setDashboardTab("hideout")}
                                >
                                  {src.label}
                                  {src.canUpgradeNow ? ` · ${t("globalLoot.readyToBuild")}` : ""}
                                </button>
                              );
                            }
                            if (src.kind === "craft") {
                              const title = src.title ?? src.label;
                              const badgeLabel = src.areaName
                                ? t("globalLoot.craftSourceLabel", { area: src.areaName, title })
                                : t("globalLoot.craftSourceSimple", { title });
                              return (
                                <button
                                  key={`craft-${src.id}-${src.isTool ? "tool" : "mat"}`}
                                  type="button"
                                  class={`nqt-link-chip is-craft ${src.canCraftNow ? "is-ready" : ""}`}
                                  onClick={() => appStore.setDashboardTab("hideout")}
                                >
                                  <span>{badgeLabel}</span>
                                  {src.isTool && (
                                    <span class="nqt-craft-tool-tag">{t("craft.toolTag")}</span>
                                  )}
                                </button>
                              );
                            }
                            const canOpen = questIndex.questById.has(src.id);
                            if (canOpen) {
                              return (
                                <button
                                  key={`quest-${src.id}`}
                                  type="button"
                                  class="nqt-link-chip"
                                  onClick={() => appStore.openQuestDrawer(src.id)}
                                >
                                  {src.label}
                                </button>
                              );
                            }
                            return (
                              <span key={`quest-${src.id}`} class="nqt-tag">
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
    </section>
  );
}
