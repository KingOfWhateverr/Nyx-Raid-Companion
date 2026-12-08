import type { JSX } from "preact";
import {
  extractMapIdsFromRef,
  flattenObjectives,
  formatDurationSeconds,
  formatMapRefLabel,
  formatRewardAmount,
  formatTriggerLabel,
  getQuestDisplayTitle,
  getQuestStatus,
  getTrackableObjectives,
  type BuiltQuestIndex,
  type LiveStatusMaps,
} from "../domain/questIndex";
import { appStore } from "../state/store";
import type {
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestFailRuleDto,
  QuestNumericComparisonDto,
  QuestRewardDto,
  QuestWeaponAssemblyRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import { IconClock, IconCrosshair, IconTree } from "./Icons";
import { QuestStatusBadge } from "./StatusViews";
import { TraderAvatar } from "./TraderBadge";

interface QuestDetailContentProps {
  quest: QuestBranchDto;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
  onSelectQuest: (questId: string) => void;
}

function formatComparison(comp: QuestNumericComparisonDto | null | undefined, suffix = ""): string {
  if (!comp) return "";
  const op =
    comp.compareMethod === ">="
      ? "At least"
      : comp.compareMethod === ">"
        ? "More than"
        : comp.compareMethod === "<="
          ? "At most"
          : comp.compareMethod === "<"
            ? "Less than"
            : comp.compareMethod === "==" || comp.compareMethod === "="
              ? "Exactly"
              : comp.compareMethod;
  return `${op} ${comp.value}${suffix}`;
}

function WeaponAssemblyCard({
  spec,
}: {
  spec: QuestWeaponAssemblyRequirementDto;
}): JSX.Element {
  const rows: Array<[string, string]> = [];
  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  if (weaponLabels.length > 0) {
    rows.push(["Weapon", weaponLabels.join(" or ")]);
  }
  if (spec.durability && spec.durability.value > 0) {
    rows.push(["Durability", formatComparison(spec.durability, "%")]);
  }
  if (spec.ergonomics && spec.ergonomics.value > 0) {
    rows.push(["Ergonomics", formatComparison(spec.ergonomics)]);
  }
  if (spec.recoil && spec.recoil.value > 0) {
    rows.push(["Recoil", formatComparison(spec.recoil)]);
  }
  if (spec.magazineCapacity && spec.magazineCapacity.value > 0) {
    rows.push(["Magazine", formatComparison(spec.magazineCapacity, " rds")]);
  }
  if (spec.weight && spec.weight.value > 0) {
    rows.push(["Weight", formatComparison(spec.weight, " kg")]);
  }
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push(["Dimensions", `${spec.width.compareMethod} ${spec.width.value} × ${spec.height.value} cells`]);
  }
  if (spec.effectiveDistance && spec.effectiveDistance.value > 0) {
    rows.push(["Sighting Range", formatComparison(spec.effectiveDistance, " m")]);
  }
  if (spec.muzzleVelocity && spec.muzzleVelocity.value > 0) {
    rows.push(["Muzzle Velocity", formatComparison(spec.muzzleVelocity, " m/s")]);
  }
  if (spec.emptyTacticalSlot && spec.emptyTacticalSlot.value > 0) {
    rows.push(["Empty Tactical Slots", formatComparison(spec.emptyTacticalSlot)]);
  }
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : spec.containsItemTpls;
  if (partLabels.length > 0) {
    rows.push(["Required Parts", partLabels.join(", ")]);
  }
  const catLabels =
    spec.requiredCategoryLabels && spec.requiredCategoryLabels.length > 0
      ? spec.requiredCategoryLabels
      : spec.requiredCategoryIds;
  if (catLabels.length > 0) {
    rows.push(["Required Categories", catLabels.join(", ")]);
  }

  if (rows.length === 0) return <></>;

  return (
    <div class="nqt-gunsmith-specs">
      {rows.map(([label, val]) => (
        <div key={label} class="nqt-spec-row">
          <span class="nqt-spec-label">{label}</span>
          <span class="nqt-spec-val nqt-mono">{val}</span>
        </div>
      ))}
    </div>
  );
}

function formatFailRuleLine(
  rule: QuestFailRuleDto,
  questIndex: BuiltQuestIndex
): { badge: string; text: string; targetQuestId?: string | null } {
  if (rule.category.toLowerCase() === "questconsequence" && rule.targetQuestId) {
    const targetQ = questIndex.questById.get(rule.targetQuestId);
    const targetName = targetQ ? getQuestDisplayTitle(targetQ) : rule.targetQuestId;
    const isCompleteOnly =
      rule.targetStatuses &&
      rule.targetStatuses.length > 0 &&
      rule.targetStatuses.every((s) => s === QuestStatus.Success);
    return {
      badge: "CHOICE",
      text: isCompleteOnly
        ? `Fails if ${targetName} is completed`
        : `Fails based on ${targetName} status`,
      targetQuestId: rule.targetQuestId,
    };
  }

  switch (rule.triggerKind) {
    case "Kill":
      return {
        badge: "KILL RULE",
        text: `Fail if you kill ${(rule.killBotRoles ?? rule.killTargets ?? ["prohibited target"]).join(", ")}`,
      };
    case "Extract":
      return {
        badge: "EXTRACT",
        text:
          rule.exitStatuses && rule.exitStatuses.length > 0
            ? `Fail on raid exit status: ${rule.exitStatuses.join(", ")}`
            : "Fail if you do not survive the raid",
      };
    case "Standing": {
      const traderName = rule.traderId
        ? questIndex.traderById.get(rule.traderId)?.name ?? rule.traderId
        : "Trader";
      return {
        badge: "STANDING",
        text: `Fail if ${traderName} rep ${rule.compareMethod ?? "<"} ${rule.value ?? "?"}`,
      };
    }
    case "UseItem":
      return { badge: "PROHIBITED ITEM", text: "Fail if you use a prohibited item" };
    case "Shots":
      return { badge: "NO SHOTS", text: "Fail if prohibited shots are fired" };
    default:
      return {
        badge: (rule.triggerKind || "FAIL").toUpperCase(),
        text: rule.rootConditionType || "Failure condition active",
      };
  }
}

function RewardList({
  rewards,
  questIndex,
  onSelectQuest,
}: {
  rewards: readonly QuestRewardDto[];
  questIndex: BuiltQuestIndex;
  onSelectQuest: (questId: string) => void;
}): JSX.Element {
  if (rewards.length === 0) {
    return <p class="nqt-text-muted nqt-text-sm">None</p>;
  }

  return (
    <ul class="nqt-reward-list">
      {rewards.map((reward, idx) => {
        const amt = formatRewardAmount(reward);
        const isSpecial =
          Boolean(reward.sourceItemTpl) &&
          questIndex.specialItemTplSet.has(reward.sourceItemTpl!.toLowerCase());
        const isQuestUnlock =
          reward.type.toLowerCase() === "questunlock" &&
          reward.sourceItemTpl &&
          questIndex.questById.has(reward.sourceItemTpl);

        return (
          <li key={`${reward.type}-${idx}`} class="nqt-reward-item">
            <span class={`nqt-reward-type ${isSpecial ? "is-special" : ""}`}>
              {reward.type}
            </span>
            {amt && <span class="nqt-reward-amt nqt-mono">{amt}</span>}
            {isQuestUnlock && reward.sourceItemTpl ? (
              <button
                type="button"
                class="nqt-link-btn"
                onClick={() => onSelectQuest(reward.sourceItemTpl!)}
              >
                {reward.label || reward.sourceItemTpl}
              </button>
            ) : (
              <span class="nqt-reward-label">{reward.label || reward.sourceItemTpl || "Reward"}</span>
            )}
          </li>
        );
      })}
    </ul>
  );
}

export function QuestDetailContent({
  quest,
  questIndex,
  statusMaps,
  onSelectQuest,
}: QuestDetailContentProps): JSX.Element {
  const title = getQuestDisplayTitle(quest);
  const trader = questIndex.traderById.get(quest.traderId);
  const traderColor = questIndex.traderColorById.get(quest.traderId) ?? "#64748b";
  const status = getQuestStatus(quest.questId, statusMaps);
  const isKappa = questIndex.kappaRequiredIds.has(quest.questId);
  const isCollector = quest.questId.toLowerCase() === questIndex.collectorQuestId.toLowerCase();

  const flattened =
    questIndex.flattenedObjectivesByQuestId.get(quest.questId) ??
    flattenObjectives(quest.objectives);
  const trackable = getTrackableObjectives(flattened);
  const completedSet = statusMaps.completedConditionIdsByQuestId.get(quest.questId);

  const acceptDelay = formatDurationSeconds(
    quest.acceptDelaySecondsMin ?? quest.acceptDelaySecondsMax
  );

  // Prerequisites & follow-ups
  const prereqLinks = quest.unlockedBy ?? [];
  const followUpLinks = quest.leadsTo ?? [];

  const nonQuestStartReqs = (quest.startRequirements ?? []).filter(
    (r) => r.kind.toLowerCase() !== "quest"
  );

  const renderObjectiveItem = (obj: QuestConditionNodeDto, idx: number) => {
    const live = statusMaps.objectiveById.get(obj.objectiveId);
    const isComplete =
      status === QuestStatus.Success ||
      live?.state === ObjectiveProgressState.Complete ||
      (obj.conditionId && completedSet?.has(obj.conditionId));
    const isInProgress = !isComplete && live?.state === ObjectiveProgressState.InProgress;

    const current = live?.progress?.current ?? live?.quantity?.current ?? 0;
    const required = live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 0;
    const percent = isComplete
      ? 100
      : live?.progress?.percent ??
        (required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0);

    const mapIds = extractMapIdsFromRef(obj.map);
    const mapLabel = formatMapRefLabel(obj.map, questIndex.mapById);

    return (
      <div
        key={obj.objectiveId || `${obj.conditionId}-${idx}`}
        class={`nqt-obj-card ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}
      >
        <div class="nqt-obj-top">
          <span class={`nqt-obj-glyph ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}>
            {isComplete ? "✓" : isInProgress ? "◐" : "·"}
          </span>
          <div class="nqt-obj-body">
            <div class="nqt-obj-text">
              <span class="nqt-text-muted nqt-mono">{idx + 1}.</span>{" "}
              <span>{obj.conditionText?.trim() || "Complete objective"}</span>
            </div>
            <div class="nqt-obj-tags">
              {obj.questType && <span class="nqt-tag">{obj.questType}</span>}
              {mapIds.length > 0 ? (
                mapIds.map((mid) => (
                  <button
                    key={mid}
                    type="button"
                    class="nqt-map-chip"
                    onClick={() => appStore.navigate({ view: "maps", map: mid })}
                    title="Open in By Map view"
                  >
                    {questIndex.mapById.get(mid)?.name ?? mid}
                  </button>
                ))
              ) : mapLabel ? (
                <span class="nqt-tag">{mapLabel}</span>
              ) : null}
            </div>
          </div>
          {required > 0 && (
            <div class="nqt-obj-count nqt-mono">
              {isComplete ? `${required}/${required}` : `${current}/${required}`}
            </div>
          )}
        </div>

        {required > 1 && (
          <div class="nqt-progress-track">
            <div
              class={`nqt-progress-fill ${isComplete ? "is-complete" : ""}`}
              style={{ width: `${percent}%` }}
            />
          </div>
        )}

        {obj.requiredItems && obj.requiredItems.length > 0 && (
          <div class="nqt-obj-items">
            {obj.requiredItems.map((req, rIdx) => {
              const label =
                req.targetItemLabels?.filter(Boolean).join(" / ") ||
                req.targetItemTpls.join(" / ");
              return (
                <span key={rIdx} class="nqt-item-pill">
                  <strong class="nqt-mono">{req.quantity}×</strong> {label}
                  {req.foundInRaid && <span class="nqt-fir-badge">FIR</span>}
                  {req.dogtagLevel ? <span class="nqt-mono">Lv{req.dogtagLevel}+</span> : null}
                  {req.isEncoded ? <span class="nqt-mono">Encoded</span> : null}
                </span>
              );
            })}
          </div>
        )}

        {obj.weaponAssembly && <WeaponAssemblyCard spec={obj.weaponAssembly} />}
      </div>
    );
  };

  return (
    <div class="nqt-detail-content">
      <div class="nqt-detail-hero">
        <div class="nqt-detail-trader-row">
          <TraderAvatar
            traderId={quest.traderId}
            name={trader?.name ?? quest.traderId}
            avatarUrl={trader?.avatarUrl}
            color={traderColor}
            size={34}
          />
          <div class="nqt-detail-title-wrap">
            <h2 class="nqt-detail-title">{title}</h2>
            <div class="nqt-detail-meta">
              <span style={{ color: traderColor, fontWeight: 600 }}>
                {trader?.name ?? quest.traderId}
              </span>
              <span class="nqt-mono nqt-text-muted">{quest.questId}</span>
            </div>
          </div>
        </div>

        <div class="nqt-detail-badges">
          <QuestStatusBadge status={status} />
          {quest.minLevel !== null && (
            <span class="nqt-tag">Lv {quest.minLevel}+</span>
          )}
          {quest.requiredSide && quest.requiredSide.toLowerCase() !== "pmc" && (
            <span class="nqt-tag">{quest.requiredSide.toUpperCase()}</span>
          )}
          {isCollector ? (
            <span class="nqt-tag nqt-tag-kappa">Collector (Kappa)</span>
          ) : isKappa ? (
            <span class="nqt-tag nqt-tag-kappa">Kappa Required</span>
          ) : null}
          {quest.isModded && <span class="nqt-tag nqt-tag-modded">Modded</span>}
          {quest.event && (
            <span class="nqt-tag nqt-tag-event">
              Event{quest.event.categories.length ? `: ${quest.event.categories.join(", ")}` : ""}
            </span>
          )}
          {acceptDelay && (
            <span class="nqt-tag nqt-tag-timegate">
              <IconClock size={11} /> Delay {acceptDelay}
            </span>
          )}
        </div>

        <div class="nqt-detail-actions">
          <button
            type="button"
            class="nqt-btn nqt-btn-secondary"
            onClick={() => appStore.showQuestInTraderTree(quest.questId)}
          >
            <IconTree size={14} />
            <span>Show in Tree</span>
          </button>
          <button
            type="button"
            class="nqt-btn nqt-btn-primary"
            onClick={() => appStore.focusQuestPath(quest.questId)}
          >
            <IconCrosshair size={14} />
            <span>Focus Path</span>
          </button>
        </div>
      </div>

      {nonQuestStartReqs.length > 0 && (
        <section class="nqt-detail-section">
          <h3 class="nqt-section-heading">Start Requirements</h3>
          <div class="nqt-chip-wrap">
            {nonQuestStartReqs.map((req, idx) => {
              const label =
                req.kind === "Level"
                  ? `Player Level ${req.compareMethod ?? ">="} ${req.value}`
                  : req.kind === "TraderLoyalty"
                    ? `${questIndex.traderById.get(req.traderId ?? "")?.name ?? req.traderId} LL ${req.compareMethod ?? ">="} ${req.value}`
                    : req.kind === "TraderStanding"
                      ? `${questIndex.traderById.get(req.traderId ?? "")?.name ?? req.traderId} Rep ${req.compareMethod ?? ">="} ${req.value}`
                      : `${req.kind} ${req.value ?? ""}`;
              return (
                <span key={idx} class="nqt-tag">
                  {label}
                </span>
              );
            })}
          </div>
        </section>
      )}

      <section class="nqt-detail-section">
        <h3 class="nqt-section-heading">
          Objectives ({trackable.length})
        </h3>
        {trackable.length === 0 ? (
          <p class="nqt-text-muted nqt-text-sm">No objective details available.</p>
        ) : (
          <div class="nqt-obj-list">
            {trackable.map((obj, idx) => renderObjectiveItem(obj, idx))}
          </div>
        )}
      </section>

      {(quest.failRules.length > 0 || quest.failConditions.length > 0) && (
        <section class="nqt-detail-section">
          <h3 class="nqt-section-heading">Fail Rules</h3>
          <ul class="nqt-fail-list">
            {quest.failRules.map((rule, idx) => {
              const formatted = formatFailRuleLine(rule, questIndex);
              return (
                <li key={`${rule.rootConditionId}-${idx}`} class="nqt-fail-item">
                  <span class="nqt-fail-badge">{formatted.badge}</span>
                  {formatted.targetQuestId ? (
                    <button
                      type="button"
                      class="nqt-link-btn"
                      onClick={() => onSelectQuest(formatted.targetQuestId!)}
                    >
                      {formatted.text}
                    </button>
                  ) : (
                    <span>{formatted.text}</span>
                  )}
                </li>
              );
            })}
            {quest.failRules.length === 0 &&
              quest.failConditions.map((fc, idx) => (
                <li key={idx} class="nqt-fail-item">
                  <span class="nqt-fail-badge">FAIL</span>
                  <span>{fc.conditionText || "Fail condition"}</span>
                </li>
              ))}
          </ul>
        </section>
      )}

      <div class="nqt-detail-links-grid">
        <section class="nqt-detail-section">
          <h3 class="nqt-section-heading">Prerequisites ({prereqLinks.length})</h3>
          {prereqLinks.length === 0 ? (
            <p class="nqt-text-muted nqt-text-sm">Root quest (no prerequisite quests)</p>
          ) : (
            <div class="nqt-quest-link-list">
              {prereqLinks.map((link) => {
                const src = questIndex.questById.get(link.sourceQuestId);
                const srcTrader = src ? questIndex.traderById.get(src.traderId) : null;
                const srcColor = src
                  ? questIndex.traderColorById.get(src.traderId) ?? "#64748b"
                  : "#64748b";
                const srcStatus = getQuestStatus(link.sourceQuestId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                return (
                  <button
                    key={`${link.sourceQuestId}-${link.trigger}`}
                    type="button"
                    class="nqt-quest-link-card"
                    onClick={() => onSelectQuest(link.sourceQuestId)}
                  >
                    <span class="nqt-trader-dot" style={{ backgroundColor: srcColor }} />
                    <span class="nqt-quest-link-title">
                      {src ? getQuestDisplayTitle(src) : link.sourceQuestId}
                    </span>
                    <span class="nqt-text-muted nqt-text-xs">{srcTrader?.name}</span>
                    <span class="nqt-trigger-pill">{formatTriggerLabel(link.trigger)}</span>
                    {delay && <span class="nqt-timegate-pill">+{delay}</span>}
                    <QuestStatusBadge status={srcStatus} compact />
                  </button>
                );
              })}
            </div>
          )}
        </section>

        <section class="nqt-detail-section">
          <h3 class="nqt-section-heading">Unlocks / Follow-ups ({followUpLinks.length})</h3>
          {followUpLinks.length === 0 ? (
            <p class="nqt-text-muted nqt-text-sm">No downstream quests unlocked</p>
          ) : (
            <div class="nqt-quest-link-list">
              {followUpLinks.map((link) => {
                const dst = questIndex.questById.get(link.targetQuestId);
                const dstTrader = dst ? questIndex.traderById.get(dst.traderId) : null;
                const dstColor = dst
                  ? questIndex.traderColorById.get(dst.traderId) ?? "#64748b"
                  : "#64748b";
                const dstStatus = getQuestStatus(link.targetQuestId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                return (
                  <button
                    key={`${link.targetQuestId}-${link.trigger}`}
                    type="button"
                    class="nqt-quest-link-card"
                    onClick={() => onSelectQuest(link.targetQuestId)}
                  >
                    <span class="nqt-trader-dot" style={{ backgroundColor: dstColor }} />
                    <span class="nqt-quest-link-title">
                      {dst ? getQuestDisplayTitle(dst) : link.targetQuestId}
                    </span>
                    <span class="nqt-text-muted nqt-text-xs">{dstTrader?.name}</span>
                    <span class="nqt-trigger-pill">{formatTriggerLabel(link.trigger)}</span>
                    {delay && <span class="nqt-timegate-pill">+{delay}</span>}
                    <QuestStatusBadge status={dstStatus} compact />
                  </button>
                );
              })}
            </div>
          )}
        </section>
      </div>

      {quest.startingItems.length > 0 && (
        <section class="nqt-detail-section">
          <h3 class="nqt-section-heading">Starting Equipment</h3>
          <RewardList
            rewards={quest.startingItems}
            questIndex={questIndex}
            onSelectQuest={onSelectQuest}
          />
        </section>
      )}

      <section class="nqt-detail-section">
        <h3 class="nqt-section-heading">Rewards</h3>
        <RewardList
          rewards={quest.rewards}
          questIndex={questIndex}
          onSelectQuest={onSelectQuest}
        />
      </section>
    </div>
  );
}
