import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { buildGlobalPinnedLootList, parseHideoutPinKey } from "../domain/hideoutIntel";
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
  const [expanded, setExpanded] = useState(true);

  const items = useMemo(
    () =>
      buildGlobalPinnedLootList(
        questIndex,
        statusMaps,
        inventoryStacks,
        hideoutProgress,
        state.pinnedQuestIds,
        state.pinnedHideoutTargets,
        state.repeatableQuests
      ),
    [
      questIndex,
      statusMaps,
      inventoryStacks,
      hideoutProgress,
      state.pinnedQuestIds,
      state.pinnedHideoutTargets,
      state.repeatableQuests,
    ]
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

  if (state.pinnedHideoutTargets.size === 0 && items.length === 0) {
    return null;
  }

  return (
    <section class="nqt-global-loot-panel" aria-label={t("globalLoot.title")}>
      <div class="nqt-global-loot-head">
        <button
          type="button"
          class="nqt-raidprep-toggle"
          aria-expanded={expanded}
          onClick={() => setExpanded((v) => !v)}
        >
          <span>{expanded ? "▾" : "▸"}</span>
          <strong>{t("globalLoot.title")}</strong>
          <span class="nqt-tag-row nqt-mono">
            {pinnedHideoutChips.length > 0 && (
              <span class="nqt-tag">
                {t("globalLoot.hideoutPinsCount", {
                  count: formatNumber(pinnedHideoutChips.length, locale),
                })}
              </span>
            )}
            <span class="nqt-tag">
              {t("globalLoot.itemsCount", {
                count: formatNumber(items.length, locale),
              })}
            </span>
          </span>
        </button>

        {state.pinnedHideoutTargets.size > 0 && (
          <button
            type="button"
            class="nqt-btn nqt-btn-xs"
            onClick={() => appStore.clearPinnedHideoutTargets()}
          >
            {t("globalLoot.clearHideoutPins")}
          </button>
        )}
      </div>

      {expanded && (
        <div class="nqt-global-loot-body">
          {pinnedHideoutChips.length > 0 && (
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
                    {chip.isBuilt && (
                      <span class="nqt-global-built-badge">{t("hideout.built")}</span>
                    )}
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
                              <span class="nqt-fir-badge">{t("common.fir")}</span>
                            )}
                            {item.shortage > 0 && item.craftSuggestions.length > 0 && (
                              <CraftSuggestionsBadge suggestions={item.craftSuggestions} compact />
                            )}
                          </div>
                        </td>
                        <td class="nqt-mono nqt-text-right">{formatNumber(item.needed, locale)}</td>
                        <td class="nqt-mono nqt-text-right">
                          {formatNumber(item.inStash, locale)}
                        </td>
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
      )}
    </section>
  );
}
