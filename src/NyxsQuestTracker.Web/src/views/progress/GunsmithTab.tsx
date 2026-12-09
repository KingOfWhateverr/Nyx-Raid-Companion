import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../../components/StatusViews";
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
} from "../../types/api";

function formatComp(c: QuestNumericComparisonDto | null, unit = ""): string {
  if (!c || c.value <= 0) return "";
  return `${c.compareMethod} ${c.value}${unit}`;
}

function renderWeaponRows(
  spec: QuestWeaponAssemblyRequirementDto,
  t: Translator
): Array<[string, string]> {
  const rows: Array<[string, string]> = [];
  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  if (weaponLabels.length > 0) {
    rows.push([t("detail.specWeapon"), weaponLabels.join(` ${t("common.or")} `)]);
  }
  const add = (label: string, comp: QuestNumericComparisonDto | null, unit = "") => {
    const val = formatComp(comp, unit);
    if (val) rows.push([label, val]);
  };
  add(t("detail.specDurability"), spec.durability, "%");
  add(t("detail.specErgonomics"), spec.ergonomics);
  add(t("progress.recoilSum"), spec.recoil);
  add(t("progress.magCapacity"), spec.magazineCapacity, ` ${t("detail.unitRounds")}`);
  add(t("detail.specWeight"), spec.weight, ` ${t("detail.unitKg")}`);
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push([
      t("progress.maxSize"),
      t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    ]);
  }
  add(t("detail.specSightingRange"), spec.effectiveDistance, ` ${t("detail.unitMeters")}`);
  add(t("detail.specMuzzleVelocity"), spec.muzzleVelocity, ` ${t("detail.unitMps")}`);
  add(t("detail.specEmptyTactical"), spec.emptyTacticalSlot);
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : spec.containsItemTpls;
  if (partLabels.length > 0) {
    rows.push([t("detail.specRequiredParts"), partLabels.join(", ")]);
  }
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : spec.requiredCategoryIds;
  if (catLabels.length > 0) {
    rows.push([t("detail.specRequiredCategories"), catLabels.join(", ")]);
  }
  return rows;
}

export interface GunsmithTabProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  t: Translator;
}

export function GunsmithTab({ questIndex, statusMaps, t }: GunsmithTabProps): JSX.Element {
  const gunsmithQuests = useMemo(() => extractGunsmithQuests(questIndex), [questIndex]);
  const [selectedId, setSelectedId] = useState<string | null>(null);

  useEffect(() => {
    if (selectedId && gunsmithQuests.some((e) => e.quest.questId === selectedId)) {
      return;
    }
    const firstActive =
      gunsmithQuests.find((e) =>
        isQuestActiveStatus(getQuestStatus(e.quest.questId, statusMaps))
      ) ?? gunsmithQuests[0];
    setSelectedId(firstActive?.quest.questId ?? null);
  }, [gunsmithQuests, selectedId, statusMaps]);

  const activeEntry =
    gunsmithQuests.find((e) => e.quest.questId === selectedId) ?? gunsmithQuests[0] ?? null;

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
        <div class="nqt-panel-head">
          {t("progress.gunsmithBuilds", { count: gunsmithQuests.length })}
        </div>
        <div class="nqt-quest-list-scroll">
          {gunsmithQuests.map((entry) => {
            const status = getQuestStatus(entry.quest.questId, statusMaps);
            const active = entry.quest.questId === activeEntry?.quest.questId;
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
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeEntry && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeEntry.title}</h3>
                <QuestStatusBadge status={getQuestStatus(activeEntry.quest.questId, statusMaps)} />
              </div>
              <div class="nqt-detail-actions">
                <button
                  type="button"
                  class="nqt-btn nqt-btn-secondary"
                  onClick={() => appStore.openQuestDrawer(activeEntry.quest.questId)}
                >
                  {t("progress.openFullDossier")}
                </button>
                <button
                  type="button"
                  class="nqt-btn nqt-btn-primary"
                  onClick={() => appStore.focusQuestPath(activeEntry.quest.questId)}
                >
                  {t("detail.focusPath")}
                </button>
              </div>
            </div>

            {activeEntry.objectives.map((obj, idx) => {
              const live = statusMaps.objectiveById.get(obj.objectiveId);
              const done =
                getQuestStatus(activeEntry.quest.questId, statusMaps) === QuestStatus.Success ||
                live?.state === ObjectiveProgressState.Complete;
              const specRows = obj.weaponAssembly ? renderWeaponRows(obj.weaponAssembly, t) : [];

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
                      {specRows.map(([k, v]) => (
                        <div key={k} class="nqt-spec-row">
                          <span class="nqt-spec-label">{k}</span>
                          <span class="nqt-spec-val nqt-mono">{v}</span>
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
