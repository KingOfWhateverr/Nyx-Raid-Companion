import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../../components/StatusViews";
import {
  computeGunsmithReadiness,
  type GunsmithReadinessResult,
} from "../../domain/itemAllocation";
import {
  type BuiltQuestIndex,
  extractGunsmithQuests,
  getQuestStatus,
  isQuestActiveStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import type { Translator } from "../../i18n";
import { appStore } from "../../state/store";
import {
  ObjectiveProgressState,
  type QuestNumericComparisonDto,
  QuestStatus,
  type QuestWeaponAssemblyRequirementDto,
  type RequiredItemCategoryCountDto,
  type RequiredItemInventoryStackDto,
} from "../../types/api";

function formatComp(c: QuestNumericComparisonDto | null, unit = ""): string {
  if (!c || c.value <= 0) return "";
  return `${c.compareMethod} ${c.value}${unit}`;
}

function renderWeaponRows(
  spec: QuestWeaponAssemblyRequirementDto,
  readiness: GunsmithReadinessResult | null,
  t: Translator
): Array<{ key: string; label: string; value: JSX.Element | string }> {
  const rows: Array<{ key: string; label: string; value: JSX.Element | string }> = [];
  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  if (weaponLabels.length > 0) {
    rows.push({
      key: "weapon",
      label: t("detail.specWeapon"),
      value: (
        <span class="nqt-spec-chip-wrap">
          <span>{weaponLabels.join(` ${t("common.or")} `)}</span>
          {readiness && (
            <span class={`nqt-stash-tag ${readiness.weaponOwned ? "is-owned" : "is-missing"}`}>
              {readiness.weaponOwned
                ? `✓ ${t("progress.inStashTag")}`
                : `· ${t("progress.missingTag")}`}
            </span>
          )}
        </span>
      ),
    });
  }
  const add = (key: string, label: string, comp: QuestNumericComparisonDto | null, unit = "") => {
    const val = formatComp(comp, unit);
    if (val) rows.push({ key, label, value: val });
  };
  add("dur", t("detail.specDurability"), spec.durability, "%");
  add("ergo", t("detail.specErgonomics"), spec.ergonomics);
  add("recoil", t("progress.recoilSum"), spec.recoil);
  add("mag", t("progress.magCapacity"), spec.magazineCapacity, ` ${t("detail.unitRounds")}`);
  add("weight", t("detail.specWeight"), spec.weight, ` ${t("detail.unitKg")}`);
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push({
      key: "size",
      label: t("progress.maxSize"),
      value: t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    });
  }
  add("range", t("detail.specSightingRange"), spec.effectiveDistance, ` ${t("detail.unitMeters")}`);
  add("vel", t("detail.specMuzzleVelocity"), spec.muzzleVelocity, ` ${t("detail.unitMps")}`);
  add("tac", t("detail.specEmptyTactical"), spec.emptyTacticalSlot);

  const partTpls = spec.containsItemTpls ?? [];
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : partTpls;
  if (partLabels.length > 0) {
    rows.push({
      key: "parts",
      label: t("detail.specRequiredParts"),
      value: (
        <span class="nqt-spec-chip-wrap">
          {partLabels.map((lbl, idx) => {
            const tpl = partTpls[idx];
            const ownedCount = tpl && readiness ? (readiness.partOwnedByTpl[tpl] ?? 0) : null;
            const owned = ownedCount !== null && ownedCount > 0;
            return (
              <span
                key={`${tpl ?? lbl}-${idx}`}
                class={`nqt-stash-tag ${ownedCount === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {ownedCount !== null && (owned ? "✓ " : "· ")}
                {lbl}
              </span>
            );
          })}
        </span>
      ),
    });
  }

  const catIds = spec.requiredCategoryIds ?? [];
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : catIds;
  if (catLabels.length > 0) {
    rows.push({
      key: "cats",
      label: t("detail.specRequiredCategories"),
      value: (
        <span class="nqt-spec-chip-wrap">
          {catLabels.map((lbl, idx) => {
            const catId = catIds[idx];
            const ownedCount =
              catId && readiness ? (readiness.categoryOwnedById[catId] ?? 0) : null;
            const owned = ownedCount !== null && ownedCount > 0;
            return (
              <span
                key={`${catId ?? lbl}-${idx}`}
                class={`nqt-stash-tag ${ownedCount === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {ownedCount !== null && (owned ? "✓ " : "· ")}
                {lbl}
              </span>
            );
          })}
        </span>
      ),
    });
  }
  return rows;
}

function ReadinessBadge({
  readiness,
  t,
}: {
  readiness: GunsmithReadinessResult;
  t: Translator;
}): JSX.Element {
  const label =
    readiness.status === "ready"
      ? t("progress.readinessReady", {
          owned: readiness.ownedCount,
          total: readiness.totalChecks,
        })
      : readiness.status === "partial"
        ? t("progress.readinessPartial", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          })
        : t("progress.readinessMissing", {
            owned: readiness.ownedCount,
            total: readiness.totalChecks,
          });

  return <span class={`nqt-readiness-badge is-${readiness.status} nqt-mono`}>{label}</span>;
}

export interface GunsmithTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks?: readonly RequiredItemInventoryStackDto[];
  categoryCounts?: Readonly<Record<string, RequiredItemCategoryCountDto>>;
  t: Translator;
}

type ReadinessFilter = "all" | "ready" | "missing";

export function GunsmithTab({
  questIndex,
  statusMaps,
  inventoryStacks,
  categoryCounts,
  t,
}: GunsmithTabProps): JSX.Element {
  const gunsmithQuests = useMemo(() => extractGunsmithQuests(questIndex), [questIndex]);
  const [readinessFilter, setReadinessFilter] = useState<ReadinessFilter>("all");
  const [hideCompleted, setHideCompleted] = useState(false);
  const [selectedId, setSelectedId] = useState<string | null>(null);

  const enriched = useMemo(() => {
    return gunsmithQuests.map((entry) => ({
      entry,
      status: getQuestStatus(entry.quest.questId, statusMaps),
      readiness: computeGunsmithReadiness(entry, inventoryStacks, categoryCounts),
    }));
  }, [gunsmithQuests, statusMaps, inventoryStacks, categoryCounts]);

  const counts = useMemo(() => {
    let all = 0;
    let ready = 0;
    let missing = 0;
    for (const item of enriched) {
      if (hideCompleted && item.status === QuestStatus.Success) continue;
      all++;
      if (item.readiness.status === "ready") ready++;
      else missing++;
    }
    return { all, ready, missing };
  }, [enriched, hideCompleted]);

  const filtered = useMemo(() => {
    return enriched.filter((item) => {
      if (hideCompleted && item.status === QuestStatus.Success) return false;
      if (readinessFilter === "ready" && item.readiness.status !== "ready") return false;
      if (readinessFilter === "missing" && item.readiness.status === "ready") return false;
      return true;
    });
  }, [enriched, hideCompleted, readinessFilter]);

  useEffect(() => {
    if (selectedId && filtered.some((e) => e.entry.quest.questId === selectedId)) {
      return;
    }
    const firstActive = filtered.find((e) => isQuestActiveStatus(e.status)) ?? filtered[0];
    setSelectedId(firstActive?.entry.quest.questId ?? null);
  }, [filtered, selectedId]);

  const activeItem =
    filtered.find((e) => e.entry.quest.questId === selectedId) ?? filtered[0] ?? null;

  if (gunsmithQuests.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noGunsmith")}</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-gunsmith-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">{t("progress.gunsmithBuilds", { count: filtered.length })}</div>
        <div class="nqt-filter-bar">
          <div class="nqt-segmented">
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "all" ? "is-active" : ""}`}
              onClick={() => setReadinessFilter("all")}
            >
              {t("progress.gunsmithAll", { count: counts.all })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "ready" ? "is-active" : ""}`}
              onClick={() => setReadinessFilter("ready")}
            >
              {t("progress.gunsmithPartsReady", { count: counts.ready })}
            </button>
            <button
              type="button"
              class={`nqt-seg-btn ${readinessFilter === "missing" ? "is-active" : ""}`}
              onClick={() => setReadinessFilter("missing")}
            >
              {t("progress.gunsmithMissingParts", { count: counts.missing })}
            </button>
          </div>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={hideCompleted}
              onChange={(e) => setHideCompleted(e.currentTarget.checked)}
            />
            <span>{t("progress.gunsmithHideCompleted")}</span>
          </label>
        </div>

        <div class="nqt-quest-list-scroll">
          {filtered.map(({ entry, status, readiness }) => {
            const active = entry.quest.questId === activeItem?.entry.quest.questId;
            return (
              <button
                key={entry.quest.questId}
                type="button"
                class={`nqt-quest-row ${active ? "is-active" : ""}`}
                onClick={() => setSelectedId(entry.quest.questId)}
              >
                <div class="nqt-quest-row-top">
                  <span class="nqt-quest-row-title">{entry.title}</span>
                  <QuestStatusBadge status={status} compact />
                </div>
                <div class="nqt-quest-row-meta nqt-mono">
                  <span>
                    {entry.quest.minLevel !== null
                      ? t("common.levelPlus", { level: entry.quest.minLevel })
                      : "Lv —"}
                  </span>
                  <ReadinessBadge readiness={readiness} t={t} />
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeItem && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeItem.entry.title}</h3>
                <div class="nqt-tag-row">
                  <ReadinessBadge readiness={activeItem.readiness} t={t} />
                  <QuestStatusBadge status={activeItem.status} />
                </div>
              </div>
              <div class="nqt-detail-actions">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-secondary"
                  onClick={() => appStore.openQuestDrawer(activeItem.entry.quest.questId)}
                >
                  {t("progress.openFullDossier")}
                </button>
                <button
                  type="button"
                  class="nqt-btn nqt-btn-primary"
                  onClick={() => appStore.focusQuestPath(activeItem.entry.quest.questId)}
                >
                  {t("detail.focusPath")}
                </button>
              </div>
            </div>

            {activeItem.entry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                activeItem.status === QuestStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const objReadiness = obj.weaponAssembly
                ? computeGunsmithReadiness({ objectives: [obj] }, inventoryStacks, categoryCounts)
                : null;
              const specRows = obj.weaponAssembly
                ? renderWeaponRows(obj.weaponAssembly, objReadiness, t)
                : [];

              return (
                <div key={obj.objectiveId || idx} class="nqt-obj-card">
                  <div class="nqt-obj-top">
                    <span class={`nqt-obj-glyph ${done ? "is-complete" : ""}`}>
                      {done ? "✓" : "·"}
                    </span>
                    <div class="nqt-obj-text">
                      {obj.conditionText || t("progress.buildWeaponFallback")}
                    </div>
                  </div>
                  {specRows.length > 0 && (
                    <div class="nqt-gunsmith-specs">
                      {specRows.map((row) => (
                        <div key={row.key} class="nqt-spec-row">
                          <span class="nqt-spec-label">{row.label}</span>
                          <span class="nqt-spec-val nqt-mono">{row.value}</span>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              );
            })}
          </div>
        )}
      </div>
    </div>
  );
}
