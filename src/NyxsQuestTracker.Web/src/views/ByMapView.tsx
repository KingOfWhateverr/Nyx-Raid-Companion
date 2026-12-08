import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../components/StatusViews";
import {
  extractMapIdsFromRef,
  flattenObjectives,
  getObjectiveProgressSummary,
  getQuestDisplayTitle,
  getQuestStatus,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  normalizeMapBucketId,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { buildRaidPrepSummary, objectiveMatchesMap } from "../domain/raidPrep";
import { appStore } from "../state/store";
import type { QuestBranchDto, RequiredItemInventoryStackDto } from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";

interface ByMapViewProps {
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  selectedMapId: string | null;
}

export function ByMapView({
  questIndex,
  statusMaps,
  inventoryStacks,
  selectedMapId,
}: ByMapViewProps): JSX.Element {
  const [showSynthetic, setShowSynthetic] = useState(false);
  const [includeAvailableInPrep, setIncludeAvailableInPrep] = useState(false);
  const [prepExpanded, setPrepExpanded] = useState(true);
  const [hideCompletedQuests, setHideCompletedQuests] = useState(true);

  const normalizedSelected =
    normalizeMapBucketId(selectedMapId) ??
    questIndex.maps.find((m) => !m.isSynthetic)?.mapId ??
    questIndex.maps[0]?.mapId ??
    "bigmap";

  // Count active and available objectives per map
  const mapObjectiveCounts = useMemo(() => {
    const counts = new Map<string, { activeObj: number; availableObj: number; totalQuests: number }>();
    for (const m of questIndex.maps) {
      counts.set(m.mapId, { activeObj: 0, availableObj: 0, totalQuests: 0 });
    }

    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      const isActive = isQuestActiveStatus(status);
      const isAvail = isQuestAvailableStatus(status);
      const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);

      const touchedMapsForQuest = new Set<string>();
      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length) continue;
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== QuestStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete;

        for (const mid of mapIds) {
          touchedMapsForQuest.add(mid);
          const bucket = counts.get(mid) ?? { activeObj: 0, availableObj: 0, totalQuests: 0 };
          if (objIncomplete) {
            if (isActive) bucket.activeObj++;
            else if (isAvail) bucket.availableObj++;
          }
          counts.set(mid, bucket);
        }
      }

      for (const mid of touchedMapsForQuest) {
        const bucket = counts.get(mid);
        if (bucket) bucket.totalQuests++;
      }
    }
    return counts;
  }, [questIndex, statusMaps]);

  const visibleMaps = useMemo(() => {
    return questIndex.maps.filter(
      (m) => showSynthetic || !m.isSynthetic || m.mapId === normalizedSelected
    );
  }, [questIndex.maps, showSynthetic, normalizedSelected]);

  const activeMapMeta = questIndex.mapById.get(normalizedSelected);
  const isRaidMap = !isNonRaidMapId(normalizedSelected);

  const raidPrep = useMemo(() => {
    if (!isRaidMap) return null;
    return buildRaidPrepSummary(
      normalizedSelected,
      questIndex,
      statusMaps,
      inventoryStacks,
      { includeAvailable: includeAvailableInPrep }
    );
  }, [isRaidMap, normalizedSelected, questIndex, statusMaps, inventoryStacks, includeAvailableInPrep]);

  const mapQuests = useMemo(() => {
    const result: QuestBranchDto[] = [];
    for (const quest of questIndex.allQuests) {
      const status = getQuestStatus(quest.questId, statusMaps);
      if (hideCompletedQuests && status === QuestStatus.Success) continue;

      const flat = questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [];
      const hasMatch = flat.some(({ node }) => objectiveMatchesMap(node.map, normalizedSelected));
      if (hasMatch) {
        result.push(quest);
      }
    }

    result.sort((a, b) => {
      const sA = getQuestStatus(a.questId, statusMaps);
      const sB = getQuestStatus(b.questId, statusMaps);
      const prio = (s: QuestStatus) =>
        isQuestActiveStatus(s) ? 0 : isQuestAvailableStatus(s) ? 1 : s === QuestStatus.Success ? 3 : 2;
      const pDiff = prio(sA) - prio(sB);
      if (pDiff !== 0) return pDiff;
      return (a.minLevel ?? 999) - (b.minLevel ?? 999);
    });
    return result;
  }, [questIndex, normalizedSelected, statusMaps, hideCompletedQuests]);

  return (
    <div class="nqt-maps-view">
      {/* Map Selector Grid */}
      <section class="nqt-maps-header">
        <div class="nqt-maps-controls">
          <h2 class="nqt-view-title">By Map &amp; Raid Prep</h2>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={showSynthetic}
              onChange={(e) => setShowSynthetic(e.currentTarget.checked)}
            />
            <span>Show Non-Raid Categories</span>
          </label>
        </div>

        <div class="nqt-map-cards-grid">
          {visibleMaps.map((m) => {
            const c = mapObjectiveCounts.get(m.mapId) ?? {
              activeObj: 0,
              availableObj: 0,
              totalQuests: 0,
            };
            const active = m.mapId === normalizedSelected;
            return (
              <button
                key={m.mapId}
                type="button"
                class={`nqt-map-card ${active ? "is-active" : ""} ${m.isSynthetic ? "is-synthetic" : ""}`}
                onClick={() => appStore.selectMap(m.mapId)}
              >
                {m.bannerUrl && (
                  <img
                    src={m.bannerUrl}
                    alt=""
                    class="nqt-map-card-banner"
                    loading="lazy"
                    onError={(e) => {
                      e.currentTarget.style.display = "none";
                    }}
                  />
                )}
                <div class="nqt-map-card-overlay">
                  <div class="nqt-map-card-name">{m.name}</div>
                  <div class="nqt-map-card-counts nqt-mono">
                    {c.activeObj > 0 && (
                      <span class="nqt-badge-active">{c.activeObj} active</span>
                    )}
                    {c.availableObj > 0 && (
                      <span class="nqt-badge-avail">{c.availableObj} avail</span>
                    )}
                    {c.activeObj === 0 && c.availableObj === 0 && (
                      <span class="nqt-text-muted">{c.totalQuests} total</span>
                    )}
                  </div>
                </div>
              </button>
            );
          })}
        </div>
      </section>

      {/* Collapsible Raid Prep Summary */}
      {isRaidMap && (
        <section class="nqt-raidprep-panel">
          <div class="nqt-raidprep-head">
            <button
              type="button"
              class="nqt-raidprep-toggle"
              onClick={() => setPrepExpanded((v) => !v)}
              aria-expanded={prepExpanded}
            >
              <span>{prepExpanded ? "▾" : "▸"}</span>
              <strong>
                Raid Prep: {activeMapMeta?.name ?? normalizedSelected}
              </strong>
              {raidPrep && (
                <span class="nqt-mono nqt-text-muted">
                  ({raidPrep.questCount} {includeAvailableInPrep ? "active + available" : "active"} quests)
                </span>
              )}
            </button>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={includeAvailableInPrep}
                onChange={(e) => setIncludeAvailableInPrep(e.currentTarget.checked)}
              />
              <span>Include Available Quests</span>
            </label>
          </div>

          {prepExpanded && (
            <div class="nqt-raidprep-body">
              {!raidPrep ||
              (raidPrep.bringIntoRaid.length === 0 &&
                raidPrep.questItemsToExtract.length === 0 &&
                raidPrep.actionChecklist.length === 0) ? (
                <p class="nqt-text-muted">
                  No incomplete raid objectives on {activeMapMeta?.name ?? normalizedSelected}.
                  {!includeAvailableInPrep && " Toggle 'Include Available Quests' to preview upcoming tasks."}
                </p>
              ) : (
                <div class="nqt-raidprep-grid">
                  {/* Bring Into Raid */}
                  <div class="nqt-prep-card">
                    <h3 class="nqt-prep-card-title">
                      Bring Into Raid ({raidPrep.bringIntoRaid.length})
                    </h3>
                    {raidPrep.bringIntoRaid.length === 0 ? (
                      <p class="nqt-text-muted nqt-text-sm">No markers, flares, or plant items needed.</p>
                    ) : (
                      <ul class="nqt-prep-list">
                        {raidPrep.bringIntoRaid.map((item) => (
                          <li key={item.key} class="nqt-prep-item">
                            <div class="nqt-prep-item-top">
                              <span class="nqt-prep-item-label">
                                <strong class="nqt-mono">{item.totalNeeded}×</strong> {item.label}
                                {item.isSpecialItem && (
                                  <span class="nqt-tag nqt-tag-event">Special</span>
                                )}
                              </span>
                              {item.tpl && (
                                <span
                                  class={`nqt-mono nqt-text-xs ${item.inStashCount >= item.totalNeeded ? "nqt-ok-text" : "nqt-warn-text"}`}
                                >
                                  Stash: {item.inStashCount}
                                </span>
                              )}
                            </div>
                            <div class="nqt-prep-item-quests">
                              {item.quests.map((q) => (
                                <button
                                  key={q.questId}
                                  type="button"
                                  class="nqt-link-chip"
                                  onClick={() => appStore.openQuestDrawer(q.questId)}
                                >
                                  {q.title} ({q.count}×)
                                </button>
                              ))}
                            </div>
                          </li>
                        ))}
                      </ul>
                    )}

                    {raidPrep.specialConstraints.length > 0 && (
                      <div class="nqt-prep-constraints">
                        <h4>Keys &amp; Gear Notes</h4>
                        <ul>
                          {raidPrep.specialConstraints.map((c, idx) => (
                            <li key={idx}>
                              <span class="nqt-tag">{c.kind}</span>{" "}
                              <span>{c.summary}</span>
                            </li>
                          ))}
                        </ul>
                      </div>
                    )}
                  </div>

                  {/* Quest Items to Extract */}
                  <div class="nqt-prep-card">
                    <h3 class="nqt-prep-card-title">
                      Quest Items to Extract ({raidPrep.questItemsToExtract.length})
                    </h3>
                    {raidPrep.questItemsToExtract.length === 0 ? (
                      <p class="nqt-text-muted nqt-text-sm">No quest-inventory items to pick up.</p>
                    ) : (
                      <ul class="nqt-prep-list">
                        {raidPrep.questItemsToExtract.map((item) => (
                          <li key={item.key} class="nqt-prep-item">
                            <div class="nqt-prep-item-top">
                              <span class="nqt-prep-item-label">
                                <strong class="nqt-mono">{item.totalNeeded}×</strong> {item.label}
                              </span>
                            </div>
                            <div class="nqt-prep-item-quests">
                              {item.quests.map((q) => (
                                <button
                                  key={q.questId}
                                  type="button"
                                  class="nqt-link-chip"
                                  onClick={() => appStore.openQuestDrawer(q.questId)}
                                >
                                  {q.title}
                                </button>
                              ))}
                            </div>
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>

                  {/* Action Checklist */}
                  <div class="nqt-prep-card nqt-prep-card-wide">
                    <h3 class="nqt-prep-card-title">
                      Action Checklist ({raidPrep.actionChecklist.length} quests)
                    </h3>
                    {raidPrep.actionChecklist.length === 0 ? (
                      <p class="nqt-text-muted nqt-text-sm">No raid action objectives remaining.</p>
                    ) : (
                      <div class="nqt-checklist-groups">
                        {raidPrep.actionChecklist.map((group) => (
                          <div key={group.questId} class="nqt-checklist-quest">
                            <div class="nqt-checklist-quest-head">
                              <button
                                type="button"
                                class="nqt-link-btn"
                                onClick={() => appStore.openQuestDrawer(group.questId)}
                              >
                                <span
                                  class="nqt-trader-dot"
                                  style={{ backgroundColor: group.traderColor }}
                                />
                                <strong>{group.title}</strong>
                              </button>
                              <span class="nqt-text-muted nqt-text-xs">{group.traderName}</span>
                              <QuestStatusBadge status={group.status} compact />
                            </div>
                            <ul class="nqt-checklist-objs">
                              {group.objectives.map((obj) => (
                                <li key={obj.objectiveId} class="nqt-checklist-obj">
                                  <span class="nqt-tag">{obj.questType}</span>
                                  <span class="nqt-checklist-obj-text">{obj.text}</span>
                                  {obj.required > 1 && (
                                    <span class="nqt-mono nqt-text-muted">
                                      {obj.current}/{obj.required}
                                    </span>
                                  )}
                                </li>
                              ))}
                            </ul>
                          </div>
                        ))}
                      </div>
                    )}
                  </div>
                </div>
              )}
            </div>
          )}
        </section>
      )}

      {/* Map Quests List */}
      <section class="nqt-map-quests-section">
        <div class="nqt-section-bar">
          <h3>
            Quests on {activeMapMeta?.name ?? normalizedSelected} ({mapQuests.length})
          </h3>
          <label class="nqt-toggle-chip">
            <input
              type="checkbox"
              checked={hideCompletedQuests}
              onChange={(e) => setHideCompletedQuests(e.currentTarget.checked)}
            />
            <span>Hide Completed</span>
          </label>
        </div>

        <div class="nqt-quest-cards-grid">
          {mapQuests.map((quest) => {
            const trader = questIndex.traderById.get(quest.traderId);
            const color = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
            const status = getQuestStatus(quest.questId, statusMaps);
            const progress = getObjectiveProgressSummary(
              quest,
              statusMaps,
              questIndex.flattenedObjectivesByQuestId.get(quest.questId)
            );
            const mapObjs = (questIndex.flattenedObjectivesByQuestId.get(quest.questId) ?? [])
              .filter(({ node, isLeaf }) => isLeaf && objectiveMatchesMap(node.map, normalizedSelected));

            return (
              <button
                key={quest.questId}
                type="button"
                class="nqt-map-quest-card"
                style={{ borderLeftColor: color }}
                onClick={() => appStore.openQuestDrawer(quest.questId)}
              >
                <div class="nqt-quest-row-top">
                  <span class="nqt-quest-row-title">{getQuestDisplayTitle(quest)}</span>
                  <QuestStatusBadge status={status} compact />
                </div>
                <div class="nqt-quest-row-meta">
                  <span style={{ color }}>{trader?.name ?? quest.traderId}</span>
                  {quest.minLevel !== null && (
                    <span class="nqt-mono nqt-text-muted">Lv {quest.minLevel}+</span>
                  )}
                  {questIndex.kappaRequiredIds.has(quest.questId) && (
                    <span class="nqt-tag nqt-tag-kappa">Kappa</span>
                  )}
                </div>
                {mapObjs.length > 0 && (
                  <ul class="nqt-map-quest-objs">
                    {mapObjs.slice(0, 3).map(({ node }) => (
                      <li key={node.objectiveId}>
                        {node.conditionText || node.questType || "Objective"}
                      </li>
                    ))}
                    {mapObjs.length > 3 && (
                      <li class="nqt-text-muted">+{mapObjs.length - 3} more…</li>
                    )}
                  </ul>
                )}
                {progress.total > 0 && (
                  <div class="nqt-quest-row-progress">
                    <div class="nqt-progress-track is-thin">
                      <div
                        class={`nqt-progress-fill ${status === QuestStatus.Success ? "is-complete" : ""}`}
                        style={{ width: `${progress.percent}%` }}
                      />
                    </div>
                    <span class="nqt-mono nqt-text-muted">
                      {progress.completed}/{progress.total}
                    </span>
                  </div>
                )}
              </button>
            );
          })}
        </div>
      </section>
    </div>
  );
}
