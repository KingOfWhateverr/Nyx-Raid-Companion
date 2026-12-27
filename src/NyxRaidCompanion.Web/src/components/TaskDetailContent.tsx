import type { JSX } from "preact";
import { useEffect, useMemo, useRef, useState } from "preact/hooks";
import { findCraftSuggestionsForTpls, type HideoutCraftSuggestion } from "../domain/hideoutIntel";
import {
  computeGunsmithReadiness,
  evaluateGunsmithSpecPartRows,
  type GunsmithReadinessResult,
  isHandInObjectiveType,
} from "../domain/itemAllocation";
import { findHandInReadyObjectives } from "../domain/liveLoadout";
import {
  buildChoiceForkMap,
  collectTaskDerankRisks,
  computeTargetPathCost,
  getChoiceComparisonForTask,
} from "../domain/progressionIntel";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  formatDurationSeconds,
  formatMapRefLabel,
  formatRewardAmount,
  formatTriggerLabel,
  getTaskDisplayTitle,
  getTaskStatus,
  getTrackableObjectives,
  isNonRaidMapId,
  isTaskAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { type EvaluatedTraderOffer, evaluateTraderOffersForTpls } from "../domain/traderOffers";
import {
  formatNumber,
  type Translator,
  translateWithFallback as tr,
  t as translate,
} from "../i18n";
import { formatObjectiveTypeLabel, formatRewardDisplay } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  CashBalancesDto,
  ItemHandbookEntryDto,
  MapBossSpawnDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskFailRuleDto,
  TaskNumericComparisonDto,
  TaskRewardDto,
  TaskWeaponAssemblyRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { CraftSuggestionsBadge } from "./CraftSuggestionsBadge";
import { IconAlert, IconClock, IconCrosshair, IconLock, IconTree } from "./Icons";
import {
  DerankRiskBadge,
  EventCategoryBadge,
  FirBadge,
  PinTaskButton,
  RaidConstraintsPills,
  TaskStatusBadge,
  UnlockDelayBadge,
} from "./StatusViews";
import { StoryImpactBadge, StoryImpactBanner } from "./StoryImpactBadge";
import { TraderAvatar } from "./TraderBadge";
import { TraderOffersBadge } from "./TraderOffersBadge";

const RAW_ITEM_VARIANT_SUFFIX = /\s+—\s+variant\s+[a-f0-9]+\s*$/i;

function RequiredItemOffers({
  offers,
  itemLabelsByTpl,
  cashBalances,
  requiresFir,
  traderPurchasesAreFir,
  t,
}: {
  offers: EvaluatedTraderOffer[];
  itemLabelsByTpl: Map<string, string>;
  cashBalances: CashBalancesDto | null | undefined;
  requiresFir: boolean;
  traderPurchasesAreFir: boolean;
  t: Translator;
}): JSX.Element {
  const renderOffer = (item: EvaluatedTraderOffer) => {
    const { offer } = item;
    const label = itemLabelsByTpl.get(offer.itemTpl.trim().toLowerCase());
    return (
      <div key={`${offer.traderId}|${offer.assortId}|${offer.itemTpl}`}>
        {label && <strong class="nrc-text-xs">{label}</strong>}
        <TraderOffersBadge offers={[item]} cashBalances={cashBalances} compact />
      </div>
    );
  };
  const visibleLimit = 3;
  return (
    <div class="nrc-trader-offers-list">
      {offers.slice(0, visibleLimit).map(renderOffer)}
      {offers.length > visibleLimit && (
        <details>
          <summary class="nrc-trader-offers-more">
            {t("traderOffer.showMore", { count: offers.length - visibleLimit })}
          </summary>
          <div class="nrc-trader-offers-list">{offers.slice(visibleLimit).map(renderOffer)}</div>
        </details>
      )}
      {requiresFir && !traderPurchasesAreFir && (
        <div class="nrc-trader-offers-fir-note">{t("traderOffer.nonFirWarning")}</div>
      )}
    </div>
  );
}

interface TaskDetailContentProps {
  task: TaskBranchDto;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  onSelectTask: (taskId: string) => void;
}

function HandbookItemIcon({
  iconUrl,
  alt = "",
}: {
  iconUrl?: string | null;
  alt?: string;
}): JSX.Element | null {
  const [failed, setFailed] = useState(false);
  useEffect(() => {
    setFailed(false);
  }, [iconUrl]);
  if (!iconUrl || failed) return null;
  return (
    <img
      src={iconUrl}
      alt={alt}
      class="nrc-item-icon"
      loading="lazy"
      onError={() => setFailed(true)}
    />
  );
}

function formatComparisonOp(compareMethod: string, t: Translator): string {
  switch (compareMethod) {
    case ">=":
      return t("detail.compAtLeast");
    case ">":
      return t("detail.compMoreThan");
    case "<=":
      return t("detail.compAtMost");
    case "<":
      return t("detail.compLessThan");
    case "==":
    case "=":
      return t("detail.compExactly");
    default:
      return compareMethod;
  }
}

function formatComparison(
  comp: TaskNumericComparisonDto | null | undefined,
  t: Translator,
  suffix = ""
): string {
  if (!comp) return "";
  const op = formatComparisonOp(comp.compareMethod, t);
  return `${op} ${comp.value}${suffix}`;
}

const MULTI_ITEM_COLON_RE = /:\s*(.+?)[.,!?]*$/;
const MULTI_ITEM_TEXT_RE =
  /\b(?:hand\s+over|find|locate|obtain|deliver|collect)\s+(?:(?:any|the|\d+|found\s+in\s+raid|fir)\s+)*(.+?)(?:\s+(?:to|for|on|at|inside)\s+.*|\s+in\s+raid\s*(?:$|[.,!?])|[.,!?]*$)/i;

function cleanCategoryCandidate(raw: string): string {
  let candidate = raw.trim();
  for (let i = 0; i < 4; i++) {
    const next = candidate
      .replace(/^(?:any|the|\d+|found\s+in\s+raid|fir)\s+/i, "")
      .replace(/^items?\s+from\s+(?:the\s+)?/i, "")
      .replace(/^items?\s*:\s*/i, "")
      .trim();
    if (next === candidate) break;
    candidate = next;
  }
  return candidate
    .replace(/\s+(?:in\s+raid|found\s+in\s+raid)$/i, "")
    .replace(/\s+category$/i, "")
    .trim();
}

function deriveMultiItemCategoryLabel(
  objectiveText: string | null | undefined,
  fallback: string
): string {
  const raw = (objectiveText ?? "").trim();
  if (!raw) return fallback;

  const colonMatch = raw.match(MULTI_ITEM_COLON_RE);
  if (colonMatch?.[1]) {
    const candidate = cleanCategoryCandidate(colonMatch[1]);
    if (candidate.length >= 3 && candidate.length <= 56 && !/^items?$/i.test(candidate)) {
      return candidate;
    }
  }

  const match = raw.match(MULTI_ITEM_TEXT_RE);
  if (!match?.[1]) return fallback;
  const candidate = cleanCategoryCandidate(match[1]);
  if (candidate.length < 3 || candidate.length > 56 || /^items?$/i.test(candidate)) {
    return fallback;
  }
  return candidate;
}

function isCraftSuggestionLocked(craft: HideoutCraftSuggestion): boolean {
  return !craft.stationReady || !craft.taskUnlocked || Boolean(craft.isLocked);
}

function pickPreferredCraft(
  current: HideoutCraftSuggestion | undefined,
  candidate: HideoutCraftSuggestion
): HideoutCraftSuggestion {
  if (!current) return candidate;
  const curLocked = isCraftSuggestionLocked(current);
  const nextLocked = isCraftSuggestionLocked(candidate);
  if (curLocked !== nextLocked) return nextLocked ? current : candidate;
  if (current.canCraftNow !== candidate.canCraftNow) {
    return candidate.canCraftNow ? candidate : current;
  }
  return candidate.requiredAreaLevel < current.requiredAreaLevel ? candidate : current;
}

function buildTarkovWikiUrl(title: string): string {
  return `https://escapefromtarkov.fandom.com/wiki/${encodeURIComponent(title.trim().replace(/\s+/g, "_"))}`;
}

function CompactBuildOffers({
  offers,
  cashBalances,
  locale,
  t,
}: {
  offers: readonly EvaluatedTraderOffer[];
  cashBalances?: CashBalancesDto | null;
  locale: string;
  t: Translator;
}): JSX.Element | null {
  if (offers.length === 0) return null;
  const allOutOfStock = offers.every((o) => o.readiness === "out_of_stock");
  const firstOffer = offers[0];
  const summaryPrice = firstOffer?.primaryCostText ? ` · ${firstOffer.primaryCostText}` : "";
  const label = allOutOfStock
    ? `${tr(t, "traderOffer.outOfStock", "Out of Stock")} · ${formatNumber(offers.length, locale)}${summaryPrice}`
    : offers.length === 1
      ? tr(t, "detail.gunsmithBuySingle", "Buy · 1 offer{price}", { price: summaryPrice })
      : tr(t, "detail.gunsmithBuyMultiple", "Buy · {count} offers{price}", {
          count: formatNumber(offers.length, locale),
          price: summaryPrice,
        });
  return (
    <details class="nrc-gunsmith-offers-details">
      <summary class="nrc-gunsmith-offers-summary nrc-mono">
        <span>{label}</span>
      </summary>
      <div class="nrc-gunsmith-check-offers">
        <TraderOffersBadge offers={offers} cashBalances={cashBalances} compact />
      </div>
    </details>
  );
}

export function WeaponAssemblyCard({
  spec,
  readiness,
  t,
  locale = "en",
  resolveOffers,
  cashBalances,
}: {
  spec: TaskWeaponAssemblyRequirementDto;
  readiness?: GunsmithReadinessResult | null;
  t: Translator;
  locale?: string;
  resolveOffers?: (tpls: readonly string[]) => EvaluatedTraderOffer[];
  cashBalances?: CashBalancesDto | null;
}): JSX.Element | null {
  const specRows = readiness ? evaluateGunsmithSpecPartRows(spec, readiness) : null;
  const rows: Array<{ key: string; label: string; value: JSX.Element | string; wide?: boolean }> =
    [];

  const weaponLabels =
    spec.targetItemLabels && spec.targetItemLabels.length > 0
      ? spec.targetItemLabels
      : spec.targetItemTpls;
  const weaponOffers =
    resolveOffers && spec.targetItemTpls && spec.targetItemTpls.length > 0
      ? resolveOffers(spec.targetItemTpls)
      : [];
  if (weaponLabels.length > 0) {
    rows.push({
      key: "weapon",
      label: t("detail.specWeapon"),
      wide: weaponOffers.length > 0,
      value: (
        <div class="nrc-spec-part-list">
          <span class="nrc-spec-chip-wrap">
            <span>{weaponLabels.join(` ${t("common.or")} `)}</span>
            {readiness && (
              <span class={`nrc-stash-tag ${readiness.weaponOwned ? "is-owned" : "is-missing"}`}>
                {readiness.weaponOwned
                  ? `✓ ${t("dashboard.inStashTag")}`
                  : `· ${t("dashboard.missingTag")}`}
              </span>
            )}
          </span>
          {weaponOffers.length > 0 && (
            <CompactBuildOffers
              offers={weaponOffers}
              cashBalances={cashBalances}
              locale={locale}
              t={t}
            />
          )}
        </div>
      ),
    });
  }
  if (spec.durability && spec.durability.value > 0) {
    rows.push({
      key: "durability",
      label: t("detail.specDurability"),
      value: formatComparison(spec.durability, t, "%"),
    });
  }
  if (spec.ergonomics && spec.ergonomics.value > 0) {
    rows.push({
      key: "ergonomics",
      label: t("detail.specErgonomics"),
      value: formatComparison(spec.ergonomics, t),
    });
  }
  if (spec.recoil && spec.recoil.value > 0) {
    rows.push({
      key: "recoil",
      label: t("detail.specRecoil"),
      value: formatComparison(spec.recoil, t),
    });
  }
  if (spec.magazineCapacity && spec.magazineCapacity.value > 0) {
    rows.push({
      key: "mag",
      label: t("detail.specMagazine"),
      value: formatComparison(spec.magazineCapacity, t, ` ${t("detail.unitRds")}`),
    });
  }
  if (spec.weight && spec.weight.value > 0) {
    rows.push({
      key: "weight",
      label: t("detail.specWeight"),
      value: formatComparison(spec.weight, t, ` ${t("detail.unitKg")}`),
    });
  }
  if (spec.width && spec.height && spec.width.value > 0 && spec.height.value > 0) {
    rows.push({
      key: "size",
      label: t("detail.specDimensions"),
      value: t("detail.unitCells", {
        op: spec.width.compareMethod,
        w: spec.width.value,
        h: spec.height.value,
      }),
    });
  }
  if (spec.effectiveDistance && spec.effectiveDistance.value > 0) {
    rows.push({
      key: "range",
      label: t("detail.specSightingRange"),
      value: formatComparison(spec.effectiveDistance, t, ` ${t("detail.unitMeters")}`),
    });
  }
  if (spec.muzzleVelocity && spec.muzzleVelocity.value > 0) {
    rows.push({
      key: "velocity",
      label: t("detail.specMuzzleVelocity"),
      value: formatComparison(spec.muzzleVelocity, t, ` ${t("detail.unitMps")}`),
    });
  }
  if (spec.emptyTacticalSlot && spec.emptyTacticalSlot.value > 0) {
    rows.push({
      key: "tactical",
      label: t("detail.specEmptyTactical"),
      value: formatComparison(spec.emptyTacticalSlot, t),
    });
  }

  const partTpls = spec.containsItemTpls ?? [];
  const partLabels =
    spec.containsItemLabels && spec.containsItemLabels.length > 0
      ? spec.containsItemLabels
      : partTpls;
  if (partLabels.length > 0) {
    const partEntries = partLabels.map((lbl, idx) => {
      const tpl = partTpls[idx];
      const offers = resolveOffers && tpl ? resolveOffers([tpl]) : [];
      return { lbl, tpl, idx, offers };
    });
    const hasAnyPartOffers = partEntries.some((entry) => entry.offers.length > 0);
    rows.push({
      key: "parts",
      label: t("detail.specRequiredParts"),
      wide: hasAnyPartOffers,
      value: (
        <div class={hasAnyPartOffers ? "nrc-spec-part-list" : "nrc-spec-chip-wrap"}>
          {partEntries.map(({ lbl, tpl, idx, offers }) => {
            const rowEval = specRows?.partRows[idx] ?? null;
            const owned = rowEval ? rowEval.satisfied : false;
            const chip = (
              <span
                key={`${tpl ?? lbl}-${idx}`}
                class={`nrc-stash-tag ${rowEval === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {rowEval !== null && (owned ? "✓ " : "· ")}
                {lbl}
                {rowEval !== null &&
                  ` (${formatNumber(rowEval.allocatedCount, locale)}/${formatNumber(rowEval.requiredCount, locale)})`}
              </span>
            );
            if (!hasAnyPartOffers) {
              return chip;
            }
            return (
              <div key={`${tpl ?? lbl}-${idx}`} class="nrc-spec-part-entry">
                {chip}
                {offers.length > 0 && (
                  <CompactBuildOffers
                    offers={offers}
                    cashBalances={cashBalances}
                    locale={locale}
                    t={t}
                  />
                )}
              </div>
            );
          })}
        </div>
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
        <span class="nrc-spec-chip-wrap">
          {catLabels.map((lbl, idx) => {
            const catId = catIds[idx];
            const catEval = specRows?.categoryRows[idx] ?? null;
            const owned = catEval ? catEval.satisfied : false;
            return (
              <span
                key={`${catId ?? lbl}-${idx}`}
                class={`nrc-stash-tag ${catEval === null ? "" : owned ? "is-owned" : "is-missing"}`}
              >
                {catEval !== null && (owned ? "✓ " : "· ")}
                {lbl}
                {catEval !== null &&
                  ` (${formatNumber(catEval.allocatedCount, locale)}/${formatNumber(catEval.requiredCount, locale)})`}
              </span>
            );
          })}
        </span>
      ),
    });
  }

  if (rows.length === 0) return null;

  return (
    <div class="nrc-gunsmith-specs">
      {rows.map((row) => (
        <div key={row.key} class={`nrc-spec-row ${row.wide ? "is-wide" : ""}`}>
          <span class="nrc-spec-label">{row.label}</span>
          <span class="nrc-spec-val nrc-mono">{row.value}</span>
        </div>
      ))}
    </div>
  );
}

const BOT_ROLE_DISPLAY_NAMES: Record<string, string> = {
  assault: "Scavs",
  assaultgroup: "Scavs",
  savage: "Scavs",
  marksman: "Sniper Scavs",
  pmcbot: "Raiders",
  exusec: "Rogues",
  sectantpriest: "Cultists",
  sectantwarrior: "Cultists",
  sectantoni: "Cultists",
  sectantpredvestnik: "Cultists",
  sectantprizrak: "Cultists",
  bossbully: "Reshala",
  bossbullyblackdiv: "Reshala",
  bosskilla: "Killa",
  bosskillaagro: "Vengeful Killa",
  bosskojaniy: "Shturman",
  bossgluhar: "Glukhar",
  bosssanitar: "Sanitar",
  bosstagilla: "Tagilla",
  bosstagillaagro: "Shadow of Tagilla",
  bosszryachiy: "Zryachiy",
  bossknight: "The Goons",
  bossboar: "Kaban",
  bossboarsniper: "Kaban's Snipers",
  bosskolontay: "Kollontay",
  bosspartisan: "Partisan",
  bossstormtrooper: "Stormtrooper",
};

function formatKillFailTargets(rawTargets: readonly string[]): string {
  const cleaned = rawTargets.map((v) => v.trim()).filter(Boolean);
  if (cleaned.length === 0) return "";

  let hasScav = false;
  let hasBoss = false;
  let hasGuard = false;
  const named: string[] = [];
  const seen = new Set<string>();

  for (const raw of cleaned) {
    const key = raw.toLowerCase().replace(/[^a-z0-9]/g, "");
    if (key === "assault" || key === "assaultgroup" || key === "savage" || key === "marksman") {
      hasScav = true;
      continue;
    }
    if (key.startsWith("follower")) {
      hasGuard = true;
      continue;
    }
    if (key.startsWith("boss")) {
      hasBoss = true;
      const friendly = BOT_ROLE_DISPLAY_NAMES[key] ?? raw;
      if (seen.add(friendly.toLowerCase())) named.push(friendly);
      continue;
    }
    const friendly = BOT_ROLE_DISPLAY_NAMES[key] ?? raw;
    if (seen.add(friendly.toLowerCase())) named.push(friendly);
  }

  // Broad Scav + Boss/Guard ban (e.g., Fence's No-Scav-Kill tasks with 25+ internal bot tokens)
  if (hasScav && (hasBoss || hasGuard)) {
    const parts = ["Scav"];
    if (hasBoss) parts.push("Boss");
    if (hasGuard) parts.push("Guard");
    return parts.length === 3 ? "any Scav, Boss, or Guard" : `any ${parts.join(" or ")}`;
  }

  if (hasScav && named.length === 0) {
    return "any Scav";
  }

  const combined = hasScav ? ["Scavs", ...named] : named;
  if (hasGuard && combined.length > 0 && !combined.includes("Boss Guards")) {
    combined.push("Boss Guards");
  }
  return combined.join(", ");
}

function formatFailRuleLine(
  rule: TaskFailRuleDto,
  taskIndex: BuiltTaskIndex,
  t: Translator
): { badge: string; text: string; targetTaskId?: string | null } | null {
  const catLower = rule.category.toLowerCase();
  if ((catLower === "taskconsequence" || catLower === "questconsequence") && rule.targetTaskId) {
    const targetQ = taskIndex.taskById.get(rule.targetTaskId);
    if (!targetQ) {
      return null;
    }
    const targetName = getTaskDisplayTitle(targetQ);
    const isCompleteOnly =
      rule.targetStatuses &&
      rule.targetStatuses.length > 0 &&
      rule.targetStatuses.every((s) => s === TaskStatus.Success);
    return {
      badge: t("detail.failBadgeChoice"),
      text: isCompleteOnly
        ? t("detail.failChoiceComplete", { quest: targetName })
        : t("detail.failChoiceStatus", { quest: targetName }),
      targetTaskId: rule.targetTaskId,
    };
  }

  switch (rule.triggerKind) {
    case "Kill": {
      const rawTargets =
        rule.killBotRoles && rule.killBotRoles.length > 0
          ? rule.killBotRoles
          : rule.killTargets && rule.killTargets.length > 0
            ? rule.killTargets
            : [t("detail.failKillDefault")];
      return {
        badge: t("detail.failBadgeKill"),
        text: t("detail.failKillText", {
          targets: formatKillFailTargets(rawTargets) || t("detail.failKillDefault"),
        }),
      };
    }
    case "Extract":
      return {
        badge: t("detail.failBadgeExtract"),
        text:
          rule.exitStatuses && rule.exitStatuses.length > 0
            ? t("detail.failExtractStatuses", {
                statuses: rule.exitStatuses.join(", "),
              })
            : t("detail.failExtractSurvive"),
      };
    case "Standing": {
      const traderName = rule.traderId
        ? (taskIndex.traderById.get(rule.traderId)?.name ?? rule.traderId)
        : t("objectiveType.merchant");
      return {
        badge: t("detail.failBadgeStanding"),
        text: t("detail.failStandingText", {
          trader: traderName,
          op: rule.compareMethod ?? "<",
          value: rule.value ?? "?",
        }),
      };
    }
    case "UseItem":
      return {
        badge: t("detail.failBadgeUseItem"),
        text: t("detail.failUseItemText"),
      };
    case "Shots":
      return {
        badge: t("detail.failBadgeShots"),
        text: t("detail.failShotsText"),
      };
    default:
      return {
        badge: (rule.triggerKind || t("detail.failBadgeDefault")).toUpperCase(),
        text: rule.rootConditionType || t("detail.failDefaultText"),
      };
  }
}

const SELF_DESCRIPTIVE_REWARD_TYPES = new Set([
  "experience",
  "xp",
  "traderstanding",
  "traderstandingrestore",
  "traderstandingreset",
  "item",
  "skill",
  "assortmentunlock",
  "hideout",
  "hideoutcustomization",
]);

const WEAPON_ICON_RE =
  /weapon|rifle|shotgun|pistol|revolver|smg|carbine|sniper|machinegun|launcher|marksman/i;

function RewardList({
  rewards,
  taskIndex,
  handbookByTpl,
  locale,
  t,
  onSelectTask,
  achievements,
}: {
  rewards: readonly TaskRewardDto[];
  taskIndex: BuiltTaskIndex;
  handbookByTpl: ReadonlyMap<string, ItemHandbookEntryDto>;
  locale: string;
  t: Translator;
  onSelectTask: (taskId: string) => void;
  achievements?: ReadonlyArray<{ achievementId: string; name: string }> | null;
}): JSX.Element {
  if (rewards.length === 0) {
    return <p class="nrc-text-muted nrc-text-sm">{t("common.none")}</p>;
  }

  const achievementIdByLowerName = new Map<string, string>();
  for (const ach of achievements ?? []) {
    const nameKey = ach.name?.trim().toLowerCase();
    if (nameKey && ach.achievementId) {
      achievementIdByLowerName.set(nameKey, ach.achievementId);
    }
  }

  return (
    <ul class="nrc-reward-list">
      {rewards.map((reward, idx) => {
        const amt = formatRewardAmount(reward, locale);
        const display = formatRewardDisplay(reward, locale);
        const sourceItemTpl = reward.sourceItemTpl;
        const handbookEntry = sourceItemTpl
          ? handbookByTpl.get(sourceItemTpl.trim().toLowerCase())
          : undefined;
        const isWeaponIcon = Boolean(
          handbookEntry?.icon && WEAPON_ICON_RE.test(handbookEntry.icon)
        );
        const iconUrl = !isWeaponIcon ? (handbookEntry?.iconUrl ?? null) : null;
        const unlockTaskId = reward.targetTaskId ?? sourceItemTpl;
        const isSpecial =
          Boolean(sourceItemTpl) &&
          taskIndex.specialItemTplSet.has((sourceItemTpl ?? "").toLowerCase());
        const typeLower = reward.type.toLowerCase();
        const isTaskUnlock =
          (typeLower === "task" || typeLower === "taskunlock" || typeLower === "questunlock") &&
          Boolean(unlockTaskId) &&
          taskIndex.taskById.has(unlockTaskId ?? "");

        let achievementTargetId: string | null = null;
        if (typeLower === "achievement") {
          if (sourceItemTpl?.trim()) {
            achievementTargetId = sourceItemTpl.trim();
          } else {
            const stripped = display.label
              .replace(/^unlocks?\s+achievement\s+/i, "")
              .trim()
              .toLowerCase();
            achievementTargetId = achievementIdByLowerName.get(stripped) ?? null;
          }
        }

        const isNonCurrencyItem =
          typeLower === "item" &&
          Boolean(amt) &&
          !amt.startsWith("₽") &&
          !amt.startsWith("$") &&
          !amt.startsWith("€");
        const isHideoutSelfDescriptive =
          display.typeLabel.trim().toLowerCase() === "hideout" ||
          display.label.trim().toLowerCase().startsWith("hideout ");
        const showTypeBadge =
          isSpecial || (!SELF_DESCRIPTIVE_REWARD_TYPES.has(typeLower) && !isHideoutSelfDescriptive);

        return (
          <li key={`${reward.type}-${idx}`} class="nrc-reward-item">
            {showTypeBadge && (
              <span class={`nrc-reward-type ${isSpecial ? "is-special" : ""}`}>
                {display.typeLabel}
              </span>
            )}
            {display.isOnAccept && <span class="nrc-reward-stage">{t("reward.onAccept")}</span>}
            <HandbookItemIcon iconUrl={iconUrl} />
            {amt && (
              <span class="nrc-reward-amt nrc-mono">{isNonCurrencyItem ? `${amt}×` : amt}</span>
            )}
            {isTaskUnlock && unlockTaskId ? (
              <button type="button" class="nrc-link-btn" onClick={() => onSelectTask(unlockTaskId)}>
                {display.label}
              </button>
            ) : achievementTargetId ? (
              <button
                type="button"
                class="nrc-link-btn"
                onClick={() => appStore.openAchievementInDossier(achievementTargetId)}
              >
                {display.label}
              </button>
            ) : (
              <span class="nrc-reward-label">{display.label}</span>
            )}
          </li>
        );
      })}
    </ul>
  );
}

const BOSS_TARGET_ALIASES: Record<string, string> = {
  knight: "goons",
  bigpipe: "goons",
  birdeye: "goons",
  bossknight: "goons",
  followerbigpipe: "goons",
  followerbirdeye: "goons",
  gluhar: "glukhar",
  kolontay: "kollontay",
  cultist: "cultists",
  sectantwarrior: "cultists",
  raider: "raiders",
  rogue: "rogues",
  bosstagillaagro: "shadowoftagilla",
  tagillaagro: "shadowoftagilla",
  shadowoftagilla: "shadowoftagilla",
  bosskillaagro: "vengefulkilla",
  killaagro: "vengefulkilla",
  vengefulkilla: "vengefulkilla",
  blackdivision: "blackdivision",
  bossblackdivision: "blackdivision",
  followerblackdivision: "blackdivision",
  pmcblackdivision: "blackdivision",
  wedge: "wedge",
  bosswedge: "wedge",
  followerwedge: "wedge",
  ruaf: "ruaf",
  bossruaf: "ruaf",
  followerruaf: "ruaf",
  ruafsoldier: "ruaf",
};

function normalizeBossTarget(target: string): string {
  const key = target
    .toLowerCase()
    .replace(/[^a-z0-9]/g, "")
    .replace(/^the(?=goons$)/, "");
  return BOSS_TARGET_ALIASES[key] ?? key;
}

function collectBossSpawns(
  objectives: ReturnType<typeof flattenObjectives>,
  spawnsByMap: Record<string, MapBossSpawnDto[]> | undefined,
  mapById: BuiltTaskIndex["mapById"]
) {
  const matches = new Map<string, { spawn: MapBossSpawnDto; mapName: string }>();
  if (!spawnsByMap) return matches;
  for (const { node } of objectives) {
    if (!/^(kills?|elimination)$/i.test(node.taskType ?? "") || !node.killTargets?.length) continue;
    const targets = new Set(node.killTargets.map(normalizeBossTarget));
    const mapIds = extractMapIdsFromRef(node.map)
      .filter((id) => !isNonRaidMapId(id))
      .map((id) => id.toLowerCase());
    for (const [rawMapId, spawns] of Object.entries(spawnsByMap)) {
      const mapId = normalizeMapBucketId(rawMapId) ?? rawMapId;
      if (mapIds.length > 0 && !mapIds.includes(mapId.toLowerCase())) continue;
      for (const spawn of spawns) {
        if (
          !targets.has(normalizeBossTarget(spawn.bossId)) &&
          !targets.has(normalizeBossTarget(spawn.displayName))
        )
          continue;
        const key = `${mapId}/${spawn.bossId}`;
        matches.set(key, {
          spawn,
          mapName:
            mapById.get(mapId)?.name ||
            (mapIds.length === 1 ? formatMapRefLabel(node.map) : "") ||
            rawMapId,
        });
      }
    }
  }
  return matches;
}

export function TaskDetailContent({
  task,
  taskIndex,
  statusMaps,
  onSelectTask,
}: TaskDetailContentProps): JSX.Element {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const isPinned = state.pinnedTaskIds.has(task.taskId);
  const playerLevel = state.activeProfile?.level ?? 1;

  const savedNote = state.taskNotes[task.taskId] ?? "";
  const [noteDraft, setNoteDraft] = useState(savedNote);
  const [isNoteExpanded, setIsNoteExpanded] = useState(Boolean(savedNote));
  const [noteStatus, setNoteStatus] = useState<{
    kind: "saved" | "error";
    message: string;
  } | null>(null);
  const [imgFailed, setImgFailed] = useState(false);
  const [briefingExpanded, setBriefingExpanded] = useState(false);
  const activeContextKey = `${state.selectedProfileId}::${task.taskId}`;
  const prevContextKeyRef = useRef(activeContextKey);
  const latestContextKeyRef = useRef(activeContextKey);
  latestContextKeyRef.current = activeContextKey;
  const savingNoteRef = useRef(false);
  const hasNoteSaveErrorRef = useRef(false);
  hasNoteSaveErrorRef.current = noteStatus?.kind === "error";

  useEffect(() => {
    const contextKey = `${state.selectedProfileId}::${task.taskId}`;
    const contextChanged = prevContextKeyRef.current !== contextKey;
    prevContextKeyRef.current = contextKey;

    if (contextChanged) {
      savingNoteRef.current = false;
      hasNoteSaveErrorRef.current = false;
      setNoteDraft(savedNote);
      setIsNoteExpanded(Boolean(savedNote));
      setNoteStatus(null);
      return;
    }

    if (!savingNoteRef.current && !hasNoteSaveErrorRef.current) {
      setNoteDraft(savedNote);
    }
  }, [task.taskId, savedNote, state.selectedProfileId]);

  useEffect(() => {
    setImgFailed(false);
    setBriefingExpanded(false);
  }, [task.taskId]);

  const handbookByTpl = useMemo(() => {
    const map = new Map<string, ItemHandbookEntryDto>();
    for (const [tpl, entry] of Object.entries(state.meta?.itemHandbook ?? {})) {
      const norm = tpl.trim().toLowerCase();
      if (norm && entry) map.set(norm, entry);
    }
    return map;
  }, [state.meta?.itemHandbook]);

  const ownedKeyByTpl = useMemo(() => {
    const map = new Map<string, (typeof state.ownedKeys)[number]>();
    for (const k of state.ownedKeys ?? []) {
      if (k.templateId) map.set(k.templateId.toLowerCase(), k);
    }
    return map;
  }, [state.ownedKeys]);

  const title = getTaskDisplayTitle(task);
  const wikiUrl =
    !task.isModded && !state.repeatableTasks.some((repeatable) => repeatable.taskId === task.taskId)
      ? buildTarkovWikiUrl((task as TaskBranchDto & { name?: string }).name || title)
      : null;
  const trader = taskIndex.traderById.get(task.traderId);
  const traderColor = taskIndex.traderColorById.get(task.traderId) ?? "#64748b";
  const status = getTaskStatus(task.taskId, statusMaps);
  const isKappa = taskIndex.kappaRequiredIds.has(task.taskId);
  const isCollector = task.taskId.toLowerCase() === taskIndex.collectorTaskId.toLowerCase();
  const unlockUnix =
    status === TaskStatus.AvailableAfter
      ? statusMaps.availableAfterUnlockUnixByTaskId.get(task.taskId)
      : null;

  const flattened =
    taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
  const trackable = getTrackableObjectives(flattened);
  const bossSpawns = collectBossSpawns(flattened, state.meta?.mapBossSpawns, taskIndex.mapById);
  const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);

  const acceptDelay = formatDurationSeconds(
    task.acceptDelaySecondsMin ?? task.acceptDelaySecondsMax
  );

  const choiceForkMap = useMemo(
    () => buildChoiceForkMap(taskIndex, statusMaps, state.traderStatusById),
    [taskIndex, statusMaps, state.traderStatusById]
  );

  const choiceFork = useMemo(
    () => getChoiceComparisonForTask(task.taskId, choiceForkMap),
    [task.taskId, choiceForkMap]
  );

  const derankRisks = useMemo(
    () => collectTaskDerankRisks(task, taskIndex, state.traderStatusById, choiceFork, statusMaps),
    [task, taskIndex, state.traderStatusById, choiceFork, statusMaps]
  );

  const pathCost = useMemo(() => {
    if (status !== TaskStatus.Locked) return null;
    return computeTargetPathCost(
      [task.taskId],
      taskIndex,
      statusMaps,
      state.traderStatusById,
      playerLevel
    );
  }, [status, task.taskId, taskIndex, statusMaps, state.traderStatusById, playerLevel]);

  const handInSummary = useMemo(
    () =>
      findHandInReadyObjectives(taskIndex, statusMaps, state.inventoryStacks, state.loadout, {
        repeatableTasks: state.repeatableTasks,
      }),
    [taskIndex, statusMaps, state.inventoryStacks, state.loadout, state.repeatableTasks]
  );
  const taskHandInAlerts = handInSummary.byTaskId.get(task.taskId) ?? [];
  const handInObjectiveIds = useMemo(
    () => new Set(taskHandInAlerts.map((a) => a.objectiveId)),
    [taskHandInAlerts]
  );

  // Prerequisites & follow-ups
  const prereqLinks = task.unlockedBy ?? [];
  const followUpLinks = task.leadsTo ?? [];
  const briefing = task.description?.trim();
  const showNote = isNoteExpanded;
  const traderPurchasesAreFir =
    state.meta?.traderPurchasesAreFir ?? state.meta?.traderPurchasesAreFoundInRaid ?? false;

  const nonTaskStartReqs = (task.startRequirements ?? []).filter(
    (r) => r.kind.toLowerCase() !== "task" && r.kind.toLowerCase() !== "quest"
  );

  const renderedOfferSignatures = new Set<string>();

  const renderObjectiveItem = (obj: TaskConditionNodeDto, idx: number) => {
    const live = statusMaps.objectiveById.get(obj.objectiveId);
    const isComplete =
      status === TaskStatus.Success ||
      live?.state === ObjectiveProgressState.Complete ||
      (obj.conditionId && completedSet?.has(obj.conditionId));
    const isInProgress = !isComplete && live?.state === ObjectiveProgressState.InProgress;

    const current = live?.progress?.current ?? live?.quantity?.current ?? 0;
    const required = live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 0;
    const percent = isComplete
      ? 100
      : (live?.progress?.percent ??
        (required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0));

    const mapIds = extractMapIdsFromRef(obj.map);
    const isHandIn = isHandInObjectiveType(obj.taskType);
    const visibleMapIds = isHandIn ? mapIds.filter((id) => id.toLowerCase() !== "hand_in") : mapIds;
    const mapLabel = formatMapRefLabel(obj.map, taskIndex.mapById);
    const showMapLabel =
      mapIds.length === 0 && mapLabel && !(isHandIn && /^hand[ _-]in$/i.test(mapLabel));
    const assemblyReadiness = obj.weaponAssembly
      ? computeGunsmithReadiness({ objectives: [obj] }, state.inventoryStacks, state.categoryCounts)
      : null;

    const evaluatedRequiredItems = (obj.requiredItems ?? []).map((req, rIdx) => {
      const labels = req.targetItemLabels ?? [];
      const largeItemList = labels.length > 3;
      let itemIconUrl: string | null = null;
      for (const tpl of req.targetItemTpls ?? []) {
        const icon = handbookByTpl.get(tpl.trim().toLowerCase())?.iconUrl;
        if (icon) {
          itemIconUrl = icon;
          break;
        }
      }
      const craftSuggestions =
        !isComplete && req.foundInRaid && req.targetItemTpls.length > 0 && !req.isTaskItem
          ? findCraftSuggestionsForTpls(
              req.targetItemTpls,
              state.hideoutProgress,
              taskIndex,
              statusMaps
            )
          : [];
      const bestCraftByLowerTpl = new Map<string, HideoutCraftSuggestion>();
      for (const suggestion of craftSuggestions) {
        const key = suggestion.endProductTpl.trim().toLowerCase();
        if (!key) continue;
        bestCraftByLowerTpl.set(key, pickPreferredCraft(bestCraftByLowerTpl.get(key), suggestion));
      }
      const acceptedEntries: Array<{
        tpl: string;
        name: string;
        craft: HideoutCraftSuggestion | null;
      }> = [];
      if (largeItemList) {
        const seenNames = new Set<string>();
        const pairCount = Math.max(labels.length, req.targetItemTpls.length);
        for (let i = 0; i < pairCount; i++) {
          const tpl = (req.targetItemTpls[i] ?? "").trim();
          const cleanName = (labels[i] ?? tpl).replace(RAW_ITEM_VARIANT_SUFFIX, "").trim();
          if (!cleanName || seenNames.has(cleanName.toLowerCase())) continue;
          seenNames.add(cleanName.toLowerCase());
          const craft = tpl ? (bestCraftByLowerTpl.get(tpl.toLowerCase()) ?? null) : null;
          acceptedEntries.push({ tpl: tpl || cleanName, name: cleanName, craft });
        }
        acceptedEntries.sort((a, b) => {
          const aRank = a.craft ? (isCraftSuggestionLocked(a.craft) ? 1 : 0) : 2;
          const bRank = b.craft ? (isCraftSuggestionLocked(b.craft) ? 1 : 0) : 2;
          if (aRank !== bRank) return aRank - bRank;
          return a.name.localeCompare(b.name);
        });
      }
      const acceptedCount = formatNumber(acceptedEntries.length, locale);
      const categoryLabel = largeItemList
        ? deriveMultiItemCategoryLabel(
            obj.conditionText,
            tr(t, "detail.acceptedItemsGeneric", "accepted items")
          )
        : "";
      const label =
        largeItemList && acceptedEntries.length > 0
          ? `${categoryLabel} ${tr(t, "detail.acceptedItemCount", "({count} accepted)", {
              count: acceptedCount,
            })}`
          : labels.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
      const suppressOffers = req.foundInRaid && !traderPurchasesAreFir;
      const rawTraderOffers =
        !isComplete && req.targetItemTpls.length > 0 && !req.isTaskItem && !suppressOffers
          ? evaluateTraderOffersForTpls(req.targetItemTpls, {
              traderOffers: state.meta?.traderOffers,
              taskIndex,
              statusMaps,
              traderStatusById: state.traderStatusById,
              inventoryStacks: state.inventoryStacks,
              cashBalances: state.cashBalances,
              localeCode: locale,
            })
          : [];
      const offerSignature = `${req.foundInRaid ? "1" : "0"}|${[...req.targetItemTpls]
        .map((tpl) => tpl.trim().toLowerCase())
        .filter(Boolean)
        .sort()
        .join(",")}`;
      let traderOffers = rawTraderOffers;
      if (rawTraderOffers.length > 0) {
        if (renderedOfferSignatures.has(offerSignature)) {
          traderOffers = [];
        } else {
          renderedOfferSignatures.add(offerSignature);
        }
      }
      return {
        req,
        rIdx,
        labels,
        largeItemList,
        itemIconUrl,
        craftSuggestions,
        acceptedEntries,
        acceptedCount,
        label,
        traderOffers,
      };
    });

    const singleInlineItem =
      evaluatedRequiredItems.length === 1 &&
      !evaluatedRequiredItems[0].largeItemList &&
      evaluatedRequiredItems[0].labels.length <= 2 &&
      evaluatedRequiredItems[0].label.length <= 48 &&
      evaluatedRequiredItems[0].craftSuggestions.length === 0 &&
      evaluatedRequiredItems[0].traderOffers.length === 0
        ? evaluatedRequiredItems[0]
        : null;

    return (
      <div
        key={obj.objectiveId || `${obj.conditionId}-${idx}`}
        class={`nrc-obj-card ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}
      >
        <div class="nrc-obj-top">
          <span
            class={`nrc-obj-glyph ${isComplete ? "is-complete" : isInProgress ? "is-active" : ""}`}
          >
            {isComplete ? "✓" : isInProgress ? "◐" : "·"}
          </span>
          <div class="nrc-obj-body">
            <div class="nrc-obj-text">
              <span class="nrc-text-muted nrc-mono">{idx + 1}.</span>{" "}
              <span>{obj.conditionText?.trim() || t("detail.completeObjective")}</span>
            </div>
            <div class="nrc-obj-tags">
              {obj.taskType && (
                <span class="nrc-obj-meta-type">
                  {formatObjectiveTypeLabel(obj.taskType, locale)}
                </span>
              )}
              {obj.taskType && (visibleMapIds.length > 0 || showMapLabel) && (
                <span class="nrc-meta-sep" aria-hidden="true">
                  ·
                </span>
              )}
              {visibleMapIds.length >= 3 ? (
                <span class="nrc-map-chip nrc-has-hover-popover">
                  <button type="button" class="nrc-hover-popover-trigger">
                    {tr(t, "detail.multipleMapsCount", "Multiple Maps ({count})", {
                      count: formatNumber(visibleMapIds.length, locale),
                    })}
                  </button>
                  <span class="nrc-hover-popover-card nrc-multi-map-popover" role="tooltip">
                    <span class="nrc-hover-popover-list">
                      {visibleMapIds.map((mid) => (
                        <button
                          key={mid}
                          type="button"
                          class="nrc-map-chip"
                          onClick={() =>
                            isNonRaidMapId(mid)
                              ? appStore.navigate({
                                  view: "tasks",
                                  mode: "map",
                                  map: mid,
                                  task: null,
                                })
                              : appStore.openRaidPrepForMap(mid, {
                                  pinnedOnly:
                                    state.raidPrepPinnedOnly &&
                                    state.pinnedTaskIds.has(task.taskId),
                                  includeAvailable: isTaskAvailableStatus(status)
                                    ? true
                                    : undefined,
                                })
                          }
                        >
                          {taskIndex.mapById.get(mid)?.name ?? mid}
                        </button>
                      ))}
                    </span>
                  </span>
                </span>
              ) : visibleMapIds.length > 0 ? (
                visibleMapIds.map((mid) => (
                  <button
                    key={mid}
                    type="button"
                    class="nrc-map-chip"
                    onClick={() =>
                      isNonRaidMapId(mid)
                        ? appStore.navigate({ view: "tasks", mode: "map", map: mid, task: null })
                        : appStore.openRaidPrepForMap(mid, {
                            pinnedOnly:
                              state.raidPrepPinnedOnly && state.pinnedTaskIds.has(task.taskId),
                            includeAvailable: isTaskAvailableStatus(status) ? true : undefined,
                          })
                    }
                    title={isNonRaidMapId(mid) ? undefined : t("detail.openInMapTitle")}
                  >
                    {taskIndex.mapById.get(mid)?.name ?? mid}
                  </button>
                ))
              ) : showMapLabel ? (
                <span class="nrc-obj-meta-label">{mapLabel}</span>
              ) : null}
              {singleInlineItem && (
                <>
                  {(obj.taskType || visibleMapIds.length > 0 || showMapLabel) && (
                    <span class="nrc-meta-sep" aria-hidden="true">
                      ·
                    </span>
                  )}
                  <span class="nrc-item-pill is-inline">
                    <HandbookItemIcon iconUrl={singleInlineItem.itemIconUrl} />
                    <strong class="nrc-mono">
                      {formatNumber(singleInlineItem.req.quantity, locale)}×
                    </strong>{" "}
                    {singleInlineItem.label}
                    {singleInlineItem.req.foundInRaid && <FirBadge />}
                    {singleInlineItem.req.dogtagLevel ? (
                      <span class="nrc-mono">
                        {t("common.levelPlus", { level: singleInlineItem.req.dogtagLevel })}
                      </span>
                    ) : null}
                    {singleInlineItem.req.isEncoded ? (
                      <span class="nrc-mono">{t("common.encoded")}</span>
                    ) : null}
                  </span>
                </>
              )}
              <RaidConstraintsPills constraints={obj.raidConstraints} />
              {handInObjectiveIds.has(obj.objectiveId) && (
                <span class="nrc-tag nrc-tag-handin is-compact">{t("handIn.readyInStash")}</span>
              )}
            </div>
          </div>
          {required > 0 && (
            <div class="nrc-obj-count nrc-mono">
              {isComplete
                ? `${formatNumber(required, locale)}/${formatNumber(required, locale)}`
                : `${formatNumber(current, locale)}/${formatNumber(required, locale)}`}
            </div>
          )}
        </div>

        {required > 1 && (
          <div class="nrc-progress-track">
            <div
              class={`nrc-progress-fill ${isComplete ? "is-complete" : ""}`}
              style={{ width: `${percent}%` }}
            />
          </div>
        )}

        {evaluatedRequiredItems.length > 0 && !singleInlineItem && (
          <div class="nrc-obj-items">
            {evaluatedRequiredItems.map(
              ({
                req,
                rIdx,
                labels,
                largeItemList,
                itemIconUrl,
                craftSuggestions,
                acceptedEntries,
                acceptedCount,
                label,
                traderOffers,
              }) => {
                return (
                  <div
                    key={rIdx}
                    class={`nrc-obj-item-entry ${traderOffers.length > 0 ? "has-offers" : ""}`}
                  >
                    <span class="nrc-item-pill">
                      <HandbookItemIcon iconUrl={itemIconUrl} />
                      <strong class="nrc-mono">{formatNumber(req.quantity, locale)}×</strong>{" "}
                      {label}
                      {req.foundInRaid && <FirBadge />}
                      {req.dogtagLevel ? (
                        <span class="nrc-mono">
                          {t("common.levelPlus", { level: req.dogtagLevel })}
                        </span>
                      ) : null}
                      {req.isEncoded ? <span class="nrc-mono">{t("common.encoded")}</span> : null}
                    </span>
                    {largeItemList && acceptedEntries.length > 0 && (
                      <details
                        class="nrc-text-xs nrc-accepted-items-details"
                        style={{ flexBasis: "100%" }}
                      >
                        <summary style={{ cursor: "pointer" }}>
                          {tr(t, "detail.showAcceptedItems", "Show accepted items ({count})", {
                            count: acceptedCount,
                          })}
                        </summary>
                        <ul class="nrc-accepted-items-list">
                          {acceptedEntries.map((entry) => {
                            const craft = entry.craft;
                            const craftLocked = craft ? isCraftSuggestionLocked(craft) : false;
                            const craftTooltip = craft
                              ? craftLocked
                                ? !craft.taskUnlocked && craft.missingTaskTitles.length > 0
                                  ? tr(t, "detail.craftLockedTask", "Locked — requires {task}", {
                                      task: craft.missingTaskTitles[0],
                                    })
                                  : !craft.stationReady
                                    ? tr(
                                        t,
                                        "detail.craftLockedStation",
                                        "Locked — requires {station} Lv.{level}",
                                        {
                                          station: craft.areaName,
                                          level: craft.requiredAreaLevel,
                                        }
                                      )
                                    : t("overview.craftQuestLocked")
                                : `${craft.areaName} Lv.${craft.requiredAreaLevel}`
                              : undefined;
                            return (
                              <li key={entry.tpl} class="nrc-accepted-item-row">
                                <span>{entry.name}</span>
                                {craft && (
                                  <span
                                    class={`nrc-accepted-craft-badge ${craftLocked ? "is-locked" : "is-ready"}`}
                                    title={craftTooltip}
                                  >
                                    {craftLocked && <IconLock size={10} />}
                                    <span>
                                      {craft.areaName} Lv.{craft.requiredAreaLevel}
                                    </span>
                                  </span>
                                )}
                              </li>
                            );
                          })}
                        </ul>
                      </details>
                    )}
                    {!largeItemList && craftSuggestions.length > 0 && (
                      <CraftSuggestionsBadge suggestions={craftSuggestions} compact />
                    )}
                    {traderOffers.length > 0 && (
                      <div class="nrc-obj-item-offers">
                        {req.targetItemTpls.length > 1 ? (
                          <RequiredItemOffers
                            offers={traderOffers}
                            itemLabelsByTpl={
                              new Map(
                                req.targetItemTpls.map((tpl, index) => [
                                  tpl.trim().toLowerCase(),
                                  labels[index]?.trim() || "",
                                ])
                              )
                            }
                            cashBalances={state.cashBalances}
                            requiresFir={req.foundInRaid}
                            traderPurchasesAreFir={traderPurchasesAreFir}
                            t={t}
                          />
                        ) : (
                          <TraderOffersBadge
                            offers={traderOffers}
                            cashBalances={state.cashBalances}
                            requiresFir={req.foundInRaid}
                            compact
                          />
                        )}
                      </div>
                    )}
                  </div>
                );
              }
            )}
          </div>
        )}

        {obj.weaponAssembly && (
          <WeaponAssemblyCard
            spec={obj.weaponAssembly}
            readiness={assemblyReadiness}
            t={t}
            locale={locale}
            cashBalances={state.cashBalances}
            resolveOffers={
              !isComplete
                ? (tpls) =>
                    evaluateTraderOffersForTpls(tpls, {
                      traderOffers: state.meta?.traderOffers,
                      taskIndex,
                      statusMaps,
                      traderStatusById: state.traderStatusById,
                      inventoryStacks: state.inventoryStacks,
                      cashBalances: state.cashBalances,
                      localeCode: locale,
                    })
                : undefined
            }
          />
        )}
      </div>
    );
  };

  return (
    <div class="nrc-detail-content">
      <div class="nrc-detail-hero">
        <div class="nrc-detail-trader-row">
          <TraderAvatar
            traderId={task.traderId}
            name={trader?.name ?? task.traderId}
            avatarUrl={trader?.avatarUrl}
            color={traderColor}
            size={34}
          />
          <div class="nrc-detail-title-wrap">
            <h2 class="nrc-detail-title" tabIndex={-1}>
              {title}
            </h2>
            <div class="nrc-detail-meta">
              <span style={{ color: traderColor, fontWeight: 600 }}>
                {trader?.name ?? task.traderId}
              </span>
              {task.minLevel !== null && (
                <>
                  <span class="nrc-meta-sep" aria-hidden="true">
                    ·
                  </span>
                  <span class="nrc-mono nrc-text-secondary">
                    {t("common.levelPlus", { level: task.minLevel })}
                  </span>
                </>
              )}
              {(() => {
                const reqSide = (task.requiredSide ?? "").trim().toLowerCase();
                return reqSide === "usec" || reqSide === "bear" ? (
                  <>
                    <span class="nrc-meta-sep" aria-hidden="true">
                      ·
                    </span>
                    <span class="nrc-mono nrc-text-secondary">{reqSide.toUpperCase()}</span>
                  </>
                ) : null;
              })()}
              {task.chainName?.trim() && (
                <>
                  <span class="nrc-meta-sep" aria-hidden="true">
                    ·
                  </span>
                  <span
                    class="nrc-detail-meta-chain"
                    title={t("detail.chainBadgeTitle", { chain: task.chainName.trim() })}
                    data-testid="task-detail-chain-badge"
                  >
                    {t("detail.chainBadge", { chain: task.chainName.trim() })}
                  </span>
                </>
              )}
              {task.isModded && (
                <>
                  <span class="nrc-meta-sep" aria-hidden="true">
                    ·
                  </span>
                  <span class="nrc-text-muted">{t("common.modded")}</span>
                </>
              )}
              {Boolean((state as { showInternalIds?: boolean }).showInternalIds) && (
                <>
                  <span class="nrc-meta-sep" aria-hidden="true">
                    ·
                  </span>
                  <span class="nrc-mono nrc-text-muted">{task.taskId}</span>
                </>
              )}
            </div>
          </div>
        </div>

        <div class="nrc-detail-badges">
          <TaskStatusBadge status={status} />
          {taskHandInAlerts.length > 0 && (
            <span class="nrc-tag nrc-tag-handin">{t("handIn.readyInStash")}</span>
          )}
          <UnlockDelayBadge unlockUnix={unlockUnix} />
          <DerankRiskBadge risks={derankRisks} />
          <StoryImpactBadge impacts={task.storyImpacts} />
          {isCollector ? (
            <span class="nrc-tag nrc-tag-kappa">{t("common.collector")}</span>
          ) : isKappa ? (
            <span class="nrc-tag nrc-tag-kappa">{t("common.kappa")}</span>
          ) : null}
          <EventCategoryBadge event={task.event} />
          {bossSpawns.size >= 3
            ? (() => {
                const byMap = new Map<string, string[]>();
                for (const [, { spawn, mapName }] of bossSpawns) {
                  const entry = `${spawn.displayName} ${formatNumber(spawn.spawnChance, locale)}%${spawn.isNightOnly ? " (night)" : ""}`;
                  const list = byMap.get(mapName) ?? [];
                  list.push(entry);
                  byMap.set(mapName, list);
                }
                return (
                  <span class="nrc-tag nrc-tag-delay nrc-has-hover-popover">
                    <button type="button" class="nrc-hover-popover-trigger">
                      {tr(t, "detail.bossSpawnsCount", "Boss Spawns ({count})", {
                        count: formatNumber(bossSpawns.size, locale),
                      })}
                    </button>
                    <span class="nrc-hover-popover-card nrc-boss-spawns-popover" role="tooltip">
                      {Array.from(byMap, ([mapName, entries]) => (
                        <div key={mapName} class="nrc-boss-popover-row">
                          <strong>{mapName}:</strong> <span>{entries.join(" · ")}</span>
                        </div>
                      ))}
                    </span>
                  </span>
                );
              })()
            : Array.from(bossSpawns, ([key, { spawn, mapName }]) => (
                <span
                  key={key}
                  class="nrc-tag nrc-tag-delay"
                  title={spawn.isNightOnly ? "Night-only spawn" : undefined}
                >
                  {spawn.displayName}: {formatNumber(spawn.spawnChance, locale)}% on {mapName}
                  {spawn.isNightOnly && " (night)"}
                </span>
              ))}
          {acceptDelay && (
            <span
              class="nrc-tag nrc-tag-delay"
              title={tr(
                t,
                "detail.unlockWaitTooltip",
                "Real-time wait of {duration} after completing the prerequisite before this task unlocks",
                { duration: acceptDelay }
              )}
            >
              <IconClock size={11} />{" "}
              {tr(t, "detail.unlockWait", "{duration} unlock wait", { duration: acceptDelay })}
            </span>
          )}
        </div>

        <div class="nrc-detail-actions">
          <PinTaskButton taskId={task.taskId} pinned={isPinned} showLabel />
          {state.route.view !== "tree" && (
            <button
              type="button"
              class="nrc-btn nrc-btn-secondary"
              onClick={() => appStore.showTaskInTraderTree(task.taskId)}
            >
              <IconTree size={14} />
              <span>{t("detail.showInTree")}</span>
            </button>
          )}
          <button
            type="button"
            class="nrc-btn nrc-btn-primary"
            onClick={() => appStore.focusTaskPath(task.taskId)}
          >
            <IconCrosshair size={14} />
            <span>{t("detail.focusPath")}</span>
          </button>
          {wikiUrl && (
            <a
              href={wikiUrl}
              target="_blank"
              rel="noopener noreferrer"
              class="nrc-btn nrc-btn-xs nrc-wiki-link"
              title={tr(
                t,
                "detail.wikiTooltip",
                "Open on Escape from Tarkov Wiki (note: live wiki may differ slightly from SPT 5.0 or mod overrides)"
              )}
            >
              {tr(t, "detail.wikiLink", "Wiki ↗")}
            </a>
          )}
        </div>
      </div>

      {/* Objectives immediately below compact hero */}
      <section class="nrc-detail-section">
        <h3 class="nrc-section-heading">
          {t("detail.objectivesHeading", { count: trackable.length })}
        </h3>
        {trackable.length === 0 ? (
          <p class="nrc-text-muted nrc-text-sm">{t("detail.noObjectives")}</p>
        ) : (
          <div class="nrc-obj-list">
            {trackable.map((obj, idx) => renderObjectiveItem(obj, idx))}
          </div>
        )}
      </section>

      {task.requiredKeys && task.requiredKeys.length > 0 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">
            {t("keys.detailHeading", { count: task.requiredKeys.length })}
          </h3>
          <div class="nrc-detail-keys-list">
            {task.requiredKeys.map((keyReq, idx) => {
              const owned = ownedKeyByTpl.get(keyReq.templateId.toLowerCase());
              const inPouchCount = Math.max(0, owned?.inPouchCount ?? 0);
              const carriedCount = Math.max(0, owned?.carriedCount ?? 0);
              const inStashCount = Math.max(0, owned?.inStashCount ?? 0);
              const exhaustedCount = Math.max(0, owned?.exhaustedCount ?? 0);
              const totalOwned = inPouchCount + carriedCount + inStashCount;
              const totalIncludingExhausted = totalOwned + exhaustedCount;

              const maxUses =
                totalIncludingExhausted > 0 && owned?.maxUses != null && owned.maxUses > 0
                  ? owned.maxUses
                  : null;
              const normalizeUses = (raw: number | null | undefined): number | null => {
                if (raw == null || !Number.isFinite(raw)) return null;
                if (owned?.maxUses != null && owned.maxUses <= 0) return null;
                return Math.max(0, raw);
              };
              const rawRemainingUses =
                totalIncludingExhausted > 0 ? normalizeUses(owned?.remainingUses) : null;
              const pouchRemainingUses =
                inPouchCount > 0 ? normalizeUses(owned?.pouchRemainingUses) : null;
              const carriedRemainingUses =
                carriedCount > 0 ? normalizeUses(owned?.carriedRemainingUses) : null;
              const stashRemainingUses =
                inStashCount > 0 ? normalizeUses(owned?.stashRemainingUses) : null;

              const pouchEffectiveUses = pouchRemainingUses ?? rawRemainingUses;
              const carriedEffectiveUses = carriedRemainingUses ?? rawRemainingUses;
              const stashEffectiveUses = stashRemainingUses ?? rawRemainingUses;

              const usableInPouch = inPouchCount > 0 && (pouchEffectiveUses ?? 1) > 0;
              const usableCarried = carriedCount > 0 && (carriedEffectiveUses ?? 1) > 0;
              const usableInStash = inStashCount > 0 && (stashEffectiveUses ?? 1) > 0;
              const hasUsableCopy = usableInPouch || usableCarried || usableInStash;
              const isExhausted =
                !hasUsableCopy &&
                (exhaustedCount > 0 ||
                  (totalIncludingExhausted > 0 &&
                    rawRemainingUses !== null &&
                    rawRemainingUses <= 0));

              const effectiveRemainingUses = usableInPouch
                ? pouchEffectiveUses
                : usableCarried
                  ? carriedEffectiveUses
                  : usableInStash
                    ? stashEffectiveUses
                    : isExhausted
                      ? 0
                      : null;

              const statusPill = usableInPouch
                ? { className: "is-pouch", text: translate(locale, "keys.statusInPouch") }
                : usableCarried
                  ? {
                      className: "is-carried is-pouch",
                      text: translate(locale, "keys.statusCarried"),
                    }
                  : usableInStash
                    ? {
                        className: "is-stash",
                        text: translate(locale, "keys.statusInStash", {
                          count: formatNumber(inStashCount, locale),
                        }),
                      }
                    : isExhausted
                      ? {
                          className: "is-missing is-exhausted",
                          text:
                            maxUses !== null
                              ? tr(t, "keys.statusExhausted", "Exhausted (0/{maxUses})", {
                                  maxUses: formatNumber(maxUses, locale),
                                })
                              : tr(t, "keys.statusExhaustedSimple", "Exhausted (0 uses)"),
                        }
                      : { className: "is-missing", text: translate(locale, "keys.statusMissing") };
              const keyOffers = !hasUsableCopy
                ? evaluateTraderOffersForTpls([keyReq.templateId], {
                    traderOffers: state.meta?.traderOffers,
                    taskIndex,
                    statusMaps,
                    traderStatusById: state.traderStatusById,
                    inventoryStacks: state.inventoryStacks,
                    cashBalances: state.cashBalances,
                    localeCode: locale,
                  })
                : [];
              const mapLabel =
                (keyReq.mapId ? taskIndex.mapById.get(keyReq.mapId)?.name : null) ?? keyReq.mapId;

              return (
                <div key={`${keyReq.templateId}-${idx}`} class="nrc-detail-key-row">
                  <div class="nrc-detail-key-main">
                    <div class="nrc-tag-row">
                      <strong>{keyReq.label}</strong>
                      {keyReq.room && (
                        <span class="nrc-text-xs nrc-text-secondary">{keyReq.room}</span>
                      )}
                      {mapLabel && <span class="nrc-tag">{mapLabel}</span>}
                      {keyReq.optional && <span class="nrc-tag">{t("keys.optional")}</span>}
                    </div>
                    <div class="nrc-tag-row">
                      {!isExhausted && effectiveRemainingUses !== null && maxUses !== null && (
                        <span class="nrc-mono nrc-text-xs nrc-text-muted">
                          {t("keys.usesRemaining", {
                            remaining: formatNumber(effectiveRemainingUses, locale),
                            max: formatNumber(maxUses, locale),
                          })}
                        </span>
                      )}
                      <span class={`nrc-tag nrc-key-status-badge ${statusPill.className}`}>
                        {statusPill.text}
                      </span>
                    </div>
                  </div>
                  {keyOffers.length > 0 && (
                    <TraderOffersBadge
                      offers={keyOffers}
                      cashBalances={state.cashBalances}
                      compact
                    />
                  )}
                </div>
              );
            })}
          </div>
        </section>
      )}

      {/* Critical Warnings: Story Impact, LL Drop Risk, Choice Fork, Fail Rules */}
      <StoryImpactBanner impacts={task.storyImpacts} />

      {derankRisks.length > 0 && (
        <section class="nrc-detail-section nrc-derank-panel">
          <h3 class="nrc-section-heading nrc-derank-title">
            <IconAlert size={13} /> {t("derank.panelTitle")}
          </h3>
          <div class="nrc-derank-list">
            {derankRisks.map((risk) => (
              <div key={`${risk.source}-${risk.traderId}`} class="nrc-derank-item">
                <div class="nrc-derank-item-head">
                  <span class="nrc-fail-badge">
                    {risk.source === "reward" ? t("derank.sourceReward") : t("derank.sourceFail")}
                  </span>
                  <span class="nrc-mono">
                    {t("derank.shiftDetail", {
                      trader: risk.traderName,
                      fromRep: risk.currentStanding.toFixed(2),
                      toRep: risk.projectedStanding.toFixed(2),
                      delta: risk.standingDelta.toFixed(2),
                      fromLl: risk.currentLoyaltyLevel,
                      toLl: risk.projectedLoyaltyLevel,
                      minRep: risk.requiredMinStanding.toFixed(2),
                    })}
                  </span>
                </div>
                {risk.recoveryTaskIds.length > 0 && (
                  <div class="nrc-derank-recovery">
                    <span class="nrc-text-muted nrc-text-xs">{t("derank.recoveryLabel")}</span>
                    {risk.recoveryTaskIds.map((rid) => {
                      const rq = taskIndex.taskById.get(rid);
                      return (
                        <button
                          key={rid}
                          type="button"
                          class="nrc-link-chip"
                          onClick={() => onSelectTask(rid)}
                        >
                          {rq ? getTaskDisplayTitle(rq) : rid}
                        </button>
                      );
                    })}
                  </div>
                )}
              </div>
            ))}
          </div>
        </section>
      )}

      {choiceFork && choiceFork.options.length > 1 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("fork.heading")}</h3>
          <div class="nrc-fork-grid">
            {choiceFork.options.map((opt) => {
              const isCurrent = opt.taskId === task.taskId;
              return (
                <button
                  key={opt.taskId}
                  type="button"
                  class={`nrc-fork-card ${isCurrent ? "is-current" : ""}`}
                  style={{ borderTopColor: opt.traderColor }}
                  onClick={() => onSelectTask(opt.taskId)}
                >
                  <div class="nrc-fork-card-head">
                    <strong class="nrc-fork-title">{opt.title}</strong>
                    {isCurrent && <span class="nrc-tag nrc-tag-kappa">{t("fork.current")}</span>}
                  </div>
                  <div class="nrc-fork-card-meta">
                    <span style={{ color: opt.traderColor }}>{opt.traderName}</span>
                    <TaskStatusBadge status={opt.status} compact />
                    <DerankRiskBadge risks={opt.derankRisks} compact />
                  </div>
                  {opt.standingDeltas.length > 0 && (
                    <div class="nrc-fork-deltas nrc-mono">
                      {opt.standingDeltas.map((sd) => (
                        <span
                          key={sd.traderId}
                          class={sd.delta < 0 ? "nrc-warn-text" : "nrc-ok-text"}
                        >
                          {sd.traderName}{" "}
                          {sd.delta > 0 ? `+${sd.delta.toFixed(2)}` : sd.delta.toFixed(2)}
                        </span>
                      ))}
                    </div>
                  )}
                  <div class="nrc-fork-foot nrc-mono nrc-text-muted">
                    <span>{t("fork.rewardsCount", { count: opt.rewards.length })}</span>
                    <span>
                      {opt.unlocksTaskIds.length > 0
                        ? t("fork.downstreamUnlocks", { count: opt.unlocksTaskIds.length })
                        : t("fork.noDownstream")}
                    </span>
                  </div>
                </button>
              );
            })}
          </div>
        </section>
      )}

      {(() => {
        const seenFailKeys = new Set<string>();
        const formattedFailRules = task.failRules
          .map((rule, idx) => ({
            key: `${rule.rootConditionId}-${idx}`,
            formatted: formatFailRuleLine(rule, taskIndex, t),
          }))
          .filter(
            (
              entry
            ): entry is {
              key: string;
              formatted: NonNullable<ReturnType<typeof formatFailRuleLine>>;
            } => {
              if (entry.formatted === null) return false;
              const dedupeKey = `${entry.formatted.badge.toLowerCase()}|${entry.formatted.text.toLowerCase()}`;
              if (seenFailKeys.has(dedupeKey)) return false;
              seenFailKeys.add(dedupeKey);
              return true;
            }
          );
        const showFallbackConditions =
          task.failRules.length === 0 && task.failConditions.length > 0;
        if (formattedFailRules.length === 0 && !showFallbackConditions) {
          return null;
        }
        return (
          <section class="nrc-detail-section">
            <h3 class="nrc-section-heading">{t("detail.failRulesHeading")}</h3>
            <ul class="nrc-fail-list">
              {formattedFailRules.map(({ key, formatted }) => {
                const targetTaskId = formatted.targetTaskId;
                return (
                  <li key={key} class="nrc-fail-item">
                    <span class="nrc-fail-badge">{formatted.badge}</span>
                    {targetTaskId ? (
                      <button
                        type="button"
                        class="nrc-link-btn"
                        onClick={() => onSelectTask(targetTaskId)}
                      >
                        {formatted.text}
                      </button>
                    ) : (
                      <span>{formatted.text}</span>
                    )}
                  </li>
                );
              })}
              {showFallbackConditions &&
                task.failConditions.map((fc, idx) => (
                  <li key={idx} class="nrc-fail-item">
                    <span class="nrc-fail-badge">{t("detail.failBadgeDefault")}</span>
                    <span>{fc.conditionText || t("detail.failConditionFallback")}</span>
                  </li>
                ))}
            </ul>
          </section>
        );
      })()}

      {/* Unlock Path & Requirements */}
      {pathCost && (
        <section class="nrc-detail-section nrc-path-cost-strip">
          <h3 class="nrc-section-heading">{t("pathCost.heading")}</h3>
          <div class="nrc-chip-wrap nrc-mono">
            <span class="nrc-tag">
              {tr(t, "pathCost.summaryNoDelay", "{count} remaining · Lv {level}", {
                count: pathCost.remainingTaskCount,
                level: pathCost.maxMinLevel || playerLevel,
              })}
              {pathCost.criticalPathDelaySeconds > 0
                ? ` · ${tr(t, "pathCost.totalWaitSuffix", "~{duration} total wait", {
                    duration: formatDurationSeconds(pathCost.criticalPathDelaySeconds),
                  })}`
                : ""}
            </span>
            {pathCost.levelDelta > 0 && (
              <span class="nrc-tag nrc-tag-delay">
                {t("pathCost.levelDelta", { delta: pathCost.levelDelta })}
              </span>
            )}
            {pathCost.unmetTraderRequirements.map((req) => (
              <span key={`${req.traderId}-${req.kind}`} class="nrc-tag nrc-tag-derank">
                {req.kind === "loyalty"
                  ? t("pathCost.unmetTraderLl", {
                      trader: req.traderName,
                      current: req.currentValue,
                      required: req.requiredValue,
                    })
                  : t("pathCost.unmetTraderRep", {
                      trader: req.traderName,
                      current: req.currentValue.toFixed(2),
                      required: req.requiredValue.toFixed(2),
                    })}
              </span>
            ))}
          </div>
        </section>
      )}

      <div class={`nrc-detail-links-grid${followUpLinks.length === 0 ? " is-single-col" : ""}`}>
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">
            {tr(t, "detail.requirementsHeading", "Requirements ({count})", {
              count: nonTaskStartReqs.length + prereqLinks.length,
            })}
          </h3>
          {nonTaskStartReqs.length === 0 && prereqLinks.length === 0 ? (
            <p class="nrc-text-muted nrc-text-sm">{t("detail.noPrerequisites")}</p>
          ) : (
            <div class="nrc-task-link-list">
              {nonTaskStartReqs.length > 0 && (
                <div class="nrc-req-chips-grid">
                  {nonTaskStartReqs.map((req, idx) => {
                    const trimmedLabel = req.label?.trim() ?? "";
                    const reqDelay =
                      req.kind === "UnlockRequirement"
                        ? formatDurationSeconds(
                            req.availableAfterSecondsMin ?? req.availableAfterSecondsMax
                          )
                        : null;
                    const isPoolReq =
                      req.kind === "GlobalVariableValue" &&
                      Boolean(req.traderId) &&
                      req.value != null &&
                      Boolean(task.questPool) &&
                      task.questPool?.poolId.toLowerCase() === (req.targetId ?? "").toLowerCase();
                    const label =
                      req.kind === "Level"
                        ? t("detail.playerLevelReq", {
                            op: req.compareMethod ?? ">=",
                            value: req.value ?? "",
                          })
                        : req.kind === "TraderLoyalty"
                          ? t("detail.traderLlReq", {
                              trader:
                                taskIndex.traderById.get(req.traderId ?? "")?.name ??
                                req.traderId ??
                                "",
                              op: req.compareMethod ?? ">=",
                              value: req.value ?? "",
                            })
                          : req.kind === "TraderStanding"
                            ? t("detail.traderRepReq", {
                                trader:
                                  taskIndex.traderById.get(req.traderId ?? "")?.name ??
                                  req.traderId ??
                                  "",
                                op: req.compareMethod ?? ">=",
                                value: req.value ?? "",
                              })
                            : isPoolReq
                              ? `${taskIndex.traderById.get(req.traderId ?? "")?.name ?? req.traderId} ${tr(
                                  t,
                                  "tree.tierPoolHeading",
                                  "LL{level}",
                                  { level: task.questPool?.loyaltyLevel ?? 1 }
                                )} · ${tr(t, "tree.waveThreshold", "{count} done", {
                                  count: req.value ?? 0,
                                })}`
                              : trimmedLabel
                                ? reqDelay
                                  ? `${trimmedLabel} · ${tr(t, "detail.unlockWait", "{duration} unlock wait", { duration: reqDelay })}`
                                  : trimmedLabel
                                : req.kind === "UnlockRequirement"
                                  ? reqDelay
                                    ? t("tree.availableAfter", { duration: reqDelay })
                                    : t("status.locked")
                                  : `${req.kind} ${req.value ?? ""}`.trim();

                    const compareNum = (cur: number, target: number, op: string): boolean => {
                      switch (op.trim()) {
                        case ">":
                          return cur > target;
                        case "<=":
                          return cur <= target;
                        case "<":
                          return cur < target;
                        case "==":
                        case "=":
                          return cur === target;
                        default:
                          return cur >= target;
                      }
                    };

                    let isMet: boolean | null = null;
                    if (req.kind === "Level" && req.value != null && state.activeProfile) {
                      isMet = compareNum(playerLevel, req.value, req.compareMethod ?? ">=");
                    } else if (
                      req.kind === "TraderLoyalty" &&
                      req.traderId &&
                      req.value != null &&
                      state.traderStatusById.size > 0
                    ) {
                      const tInfo = state.traderStatusById.get(req.traderId);
                      if (tInfo) {
                        isMet = compareNum(
                          tInfo.loyaltyLevel,
                          req.value,
                          req.compareMethod ?? ">="
                        );
                      }
                    } else if (
                      req.kind === "TraderStanding" &&
                      req.traderId &&
                      req.value != null &&
                      state.traderStatusById.size > 0
                    ) {
                      const tInfo = state.traderStatusById.get(req.traderId);
                      if (tInfo) {
                        isMet = compareNum(tInfo.standing, req.value, req.compareMethod ?? ">=");
                      }
                    } else if (isPoolReq && task.questPool && req.value != null) {
                      const poolIdLower = task.questPool.poolId.toLowerCase();
                      let poolDone = 0;
                      for (const candidate of taskIndex.allTasks) {
                        if (
                          candidate.questPool?.poolId.toLowerCase() === poolIdLower &&
                          getTaskStatus(candidate.taskId, statusMaps) === TaskStatus.Success
                        ) {
                          poolDone++;
                        }
                      }
                      isMet = poolDone >= req.value;
                    } else if (status !== TaskStatus.Locked) {
                      isMet = true;
                    }

                    // Resolve task IDs referenced by UnlockRequirement (e.g. "Complete A or B" or "Do not fail A")
                    const linkedReqTaskIds: string[] = [];
                    if (req.kind === "UnlockRequirement") {
                      if (req.taskId && taskIndex.taskById.has(req.taskId)) {
                        linkedReqTaskIds.push(req.taskId);
                      }
                      if (req.targetId) {
                        for (const rawId of req.targetId.split(",")) {
                          const id = rawId.trim();
                          if (id && taskIndex.taskById.has(id) && !linkedReqTaskIds.includes(id)) {
                            linkedReqTaskIds.push(id);
                          }
                        }
                      }
                      if (linkedReqTaskIds.length === 0 && trimmedLabel) {
                        const stripped = trimmedLabel
                          .replace(/^(?:Complete|Do not fail|Start|Accept|Fail)\s+/i, "")
                          .trim();
                        const parts = stripped
                          .split(/\s+or\s+/i)
                          .map((p) => p.trim().toLowerCase());
                        for (const part of parts) {
                          if (!part) continue;
                          const matched = taskIndex.allTasks.find(
                            (cand) =>
                              getTaskDisplayTitle(cand).trim().toLowerCase() === part ||
                              cand.taskName.trim().toLowerCase() === part
                          );
                          if (matched && !linkedReqTaskIds.includes(matched.taskId)) {
                            linkedReqTaskIds.push(matched.taskId);
                          }
                        }
                      }
                    }

                    if (linkedReqTaskIds.length > 0) {
                      const isNotFail = /^do not fail\b/i.test(trimmedLabel);
                      const isOrChoice = linkedReqTaskIds.length > 1;
                      const linkedMet = isNotFail
                        ? linkedReqTaskIds.every((id) => {
                            const st = getTaskStatus(id, statusMaps);
                            return st !== TaskStatus.Fail && st !== TaskStatus.FailRestartable;
                          })
                        : linkedReqTaskIds.some(
                            (id) => getTaskStatus(id, statusMaps) === TaskStatus.Success
                          );
                      return (
                        <span
                          key={idx}
                          class={`nrc-req-chip nrc-req-chip-links ${linkedMet ? "is-met" : "is-unmet"}`}
                        >
                          <span
                            class={`nrc-req-check ${linkedMet ? "is-met" : "is-unmet"}`}
                            aria-hidden="true"
                          >
                            {linkedMet ? "✓" : "✗"}
                          </span>
                          {isNotFail && <span class="nrc-text-xs">Do not fail</span>}
                          {!isNotFail && <span class="nrc-text-xs">Complete</span>}
                          {linkedReqTaskIds.map((tid, tIdx) => {
                            const targetTask = taskIndex.taskById.get(tid);
                            return (
                              <span key={tid} class="nrc-req-inline-link-wrap">
                                {tIdx > 0 && (
                                  <span class="nrc-text-xs nrc-text-muted">
                                    {isOrChoice ? t("common.or") : "&"}
                                  </span>
                                )}
                                <button
                                  type="button"
                                  class="nrc-link-btn nrc-req-task-btn"
                                  onClick={() => onSelectTask(tid)}
                                >
                                  {targetTask ? getTaskDisplayTitle(targetTask) : tid}
                                </button>
                              </span>
                            );
                          })}
                        </span>
                      );
                    }

                    return (
                      <span
                        key={idx}
                        class={`nrc-req-chip ${isMet === true ? "is-met" : isMet === false ? "is-unmet" : ""}`}
                      >
                        {isMet !== null && (
                          <span
                            class={`nrc-req-check ${isMet ? "is-met" : "is-unmet"}`}
                            aria-hidden="true"
                          >
                            {isMet ? "✓" : "✗"}
                          </span>
                        )}
                        <span>{label}</span>
                      </span>
                    );
                  })}
                </div>
              )}
              {prereqLinks.map((link) => {
                const src = taskIndex.taskById.get(link.sourceTaskId);
                const srcTrader = src ? taskIndex.traderById.get(src.traderId) : null;
                const srcColor = src
                  ? (taskIndex.traderColorById.get(src.traderId) ?? "#64748b")
                  : "#64748b";
                const srcStatus = getTaskStatus(link.sourceTaskId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                const showPrereqDelay = Boolean(
                  delay && !(prereqLinks.length === 1 && acceptDelay && delay === acceptDelay)
                );
                const prereqTriggerLabel = formatTriggerLabel(link.trigger, locale);
                const showPrereqTrigger =
                  Boolean(prereqTriggerLabel) && prereqTriggerLabel !== t("trigger.onComplete");
                const isPrereqMet =
                  link.targetStatuses && link.targetStatuses.length > 0
                    ? link.targetStatuses.includes(srcStatus)
                    : link.trigger === "OnAccept" || link.trigger === "OnAcceptOrComplete"
                      ? srcStatus === TaskStatus.Started ||
                        srcStatus === TaskStatus.AvailableForFinish ||
                        srcStatus === TaskStatus.Success
                      : srcStatus === TaskStatus.Success;
                return (
                  <button
                    key={`${link.sourceTaskId}-${link.trigger}`}
                    type="button"
                    class="nrc-task-link-card"
                    onClick={() => onSelectTask(link.sourceTaskId)}
                  >
                    <span
                      class={`nrc-req-check ${isPrereqMet ? "is-met" : "is-unmet"}`}
                      aria-hidden="true"
                    >
                      {isPrereqMet ? "✓" : "✗"}
                    </span>
                    <span class="nrc-trader-dot" style={{ backgroundColor: srcColor }} />
                    <span class="nrc-task-link-title">
                      {src ? getTaskDisplayTitle(src) : link.sourceTaskId}
                    </span>
                    <span class="nrc-text-muted nrc-text-xs">{srcTrader?.name}</span>
                    {showPrereqTrigger && (
                      <span class="nrc-trigger-pill">{prereqTriggerLabel}</span>
                    )}
                    {showPrereqDelay && delay && (
                      <span class="nrc-delay-pill">
                        {tr(t, "detail.waitShort", "{duration} wait", { duration: delay })}
                      </span>
                    )}
                    <TaskStatusBadge status={srcStatus} compact />
                  </button>
                );
              })}
            </div>
          )}
        </section>

        {followUpLinks.length > 0 && (
          <section class="nrc-detail-section">
            <h3 class="nrc-section-heading">
              {tr(t, "detail.unlocksHeading", "Unlocks ({count})", {
                count: followUpLinks.length,
              }).replace("Unlocks / Follow-ups", "Unlocks")}
            </h3>
            <div class="nrc-task-link-list">
              {followUpLinks.map((link) => {
                const dst = taskIndex.taskById.get(link.targetTaskId);
                const dstTrader = dst ? taskIndex.traderById.get(dst.traderId) : null;
                const dstColor = dst
                  ? (taskIndex.traderColorById.get(dst.traderId) ?? "#64748b")
                  : "#64748b";
                const dstStatus = getTaskStatus(link.targetTaskId, statusMaps);
                const delay = formatDurationSeconds(link.availableAfterSeconds);
                const trigger = formatTriggerLabel(link.trigger, locale, link.targetStatuses);
                let triggerLabel = trigger;
                if (trigger === t("trigger.onComplete")) triggerLabel = "";
                else if (trigger === formatTriggerLabel("OnAcceptCompleteOrFail", locale)) {
                  triggerLabel = t("trigger.onAccept");
                } else if (trigger === t("trigger.onCompleteOrFail")) {
                  triggerLabel = tr(t, "trigger.onFinish", "On Finish");
                }
                return (
                  <button
                    key={`${link.targetTaskId}-${link.trigger}`}
                    type="button"
                    class="nrc-link-row nrc-unlock-row nrc-task-link-card"
                    onClick={() => onSelectTask(link.targetTaskId)}
                  >
                    <span class="nrc-tag-row">
                      <span class="nrc-trader-dot" style={{ backgroundColor: dstColor }} />
                      <span class="nrc-task-link-title">
                        {dst ? getTaskDisplayTitle(dst) : link.targetTaskId}
                      </span>
                      <span class="nrc-text-muted nrc-text-xs">{dstTrader?.name}</span>
                    </span>
                    <span
                      class="nrc-tag-row"
                      style={{ marginInlineStart: "auto", justifyContent: "flex-end" }}
                    >
                      {triggerLabel && <span class="nrc-trigger-pill">{triggerLabel}</span>}
                      {delay && (
                        <span class="nrc-delay-pill">
                          {tr(t, "detail.waitShort", "{duration} wait", { duration: delay })}
                        </span>
                      )}
                      <TaskStatusBadge status={dstStatus} compact />
                    </span>
                  </button>
                );
              })}
            </div>
          </section>
        )}
      </div>

      {task.startingItems.length > 0 && (
        <section class="nrc-detail-section">
          <h3 class="nrc-section-heading">{t("detail.startingEquipment")}</h3>
          <RewardList
            rewards={task.startingItems}
            taskIndex={taskIndex}
            handbookByTpl={handbookByTpl}
            locale={locale}
            t={t}
            onSelectTask={onSelectTask}
          />
        </section>
      )}

      <section class="nrc-detail-section">
        <h3 class="nrc-section-heading">{t("detail.rewards")}</h3>
        <RewardList
          rewards={task.rewards}
          taskIndex={taskIndex}
          handbookByTpl={handbookByTpl}
          locale={locale}
          t={t}
          onSelectTask={onSelectTask}
          achievements={state.achievementsProgress?.achievements}
        />
      </section>

      {/* Personal Note (independent from Trader Briefing) */}
      <section class="nrc-detail-section nrc-note-panel">
        <div class="nrc-detail-key-main">
          {showNote ? (
            <h3 class="nrc-section-heading">{t("notes.heading")}</h3>
          ) : (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              onClick={() => setIsNoteExpanded(true)}
            >
              {t("notes.addPrompt")}
            </button>
          )}
          <div class="nrc-tag-row">
            {noteStatus && (
              <span
                class={`nrc-text-xs ${noteStatus.kind === "saved" ? "nrc-ok-text" : "nrc-warn-text"}`}
                role={noteStatus.kind === "error" ? "alert" : "status"}
              >
                {noteStatus.message}
              </span>
            )}
            {showNote && (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => setIsNoteExpanded(false)}
              >
                {tr(t, "story.collapseStep", "Hide")}
              </button>
            )}
          </div>
        </div>
        {showNote && (
          <>
            <textarea
              class="nrc-note-textarea"
              maxLength={1000}
              rows={3}
              placeholder={t("notes.placeholder")}
              value={noteDraft}
              onInput={(e) => {
                setNoteDraft(e.currentTarget.value);
                setNoteStatus(null);
              }}
            />
            <div class="nrc-note-footer">
              <span class="nrc-mono nrc-text-xs nrc-text-muted">
                {t("notes.charCount", {
                  count: formatNumber(noteDraft.length, locale),
                  max: formatNumber(1000, locale),
                })}
              </span>
              <div class="nrc-tag-row">
                {(savedNote || noteDraft.trim()) && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => {
                      const saveContext = `${state.selectedProfileId}::${task.taskId}`;
                      savingNoteRef.current = true;
                      setNoteStatus(null);
                      void (async () => {
                        const res = await appStore.setTaskNote(task.taskId, "");
                        if (latestContextKeyRef.current !== saveContext) {
                          return;
                        }
                        savingNoteRef.current = false;
                        if (res.ok) {
                          setNoteDraft("");
                          setIsNoteExpanded(false);
                          setNoteStatus(null);
                        } else {
                          setNoteStatus({
                            kind: "error",
                            message:
                              res.error === "note_limit_reached"
                                ? translate(locale, "notes.limitReached")
                                : translate(locale, "notes.saveFailed"),
                          });
                        }
                      })();
                    }}
                  >
                    {t("notes.clear")}
                  </button>
                )}
                <button
                  type="button"
                  class="nrc-btn nrc-btn-primary nrc-btn-xs"
                  disabled={noteStatus?.kind !== "error" && noteDraft.trim() === savedNote.trim()}
                  onClick={() => {
                    const trimmed = noteDraft.trim();
                    const saveContext = `${state.selectedProfileId}::${task.taskId}`;
                    savingNoteRef.current = true;
                    setNoteDraft(trimmed);
                    setNoteStatus(null);
                    void (async () => {
                      const res = await appStore.setTaskNote(task.taskId, trimmed);
                      if (latestContextKeyRef.current !== saveContext) {
                        return;
                      }
                      savingNoteRef.current = false;
                      if (res.ok) {
                        if (!trimmed) {
                          setIsNoteExpanded(false);
                          setNoteStatus(null);
                        } else {
                          setNoteStatus({
                            kind: "saved",
                            message: translate(locale, "notes.saved"),
                          });
                        }
                      } else {
                        setIsNoteExpanded(true);
                        setNoteStatus({
                          kind: "error",
                          message:
                            res.error === "note_limit_reached"
                              ? translate(locale, "notes.limitReached")
                              : translate(locale, "notes.saveFailed"),
                        });
                      }
                    })();
                  }}
                >
                  {t("notes.save")}
                </button>
              </div>
            </div>
          </>
        )}
      </section>

      {/* Collapsible Trader Briefing (photo + dialogue) */}
      {(briefing || !imgFailed) && (
        <section class="nrc-detail-section nrc-task-briefing-section">
          <div class="nrc-detail-toggle-row">
            <button
              type="button"
              class="nrc-btn nrc-btn-xs"
              aria-expanded={briefingExpanded}
              onClick={() => setBriefingExpanded((v) => !v)}
            >
              {briefingExpanded ? t("raidPrep.briefingHide") : t("raidPrep.briefingShow")}
            </button>
          </div>
          {briefingExpanded && (
            <>
              {!imgFailed && (
                <div class="nrc-task-banner-wrap nrc-task-briefing-photo-wrap">
                  <img
                    src={`/raidboard/assets/tasks/${encodeURIComponent(task.taskId)}`}
                    alt={title}
                    class="nrc-task-banner nrc-task-briefing-photo"
                    loading="lazy"
                    onError={() => setImgFailed(true)}
                  />
                </div>
              )}
              {briefing && (
                <p class="nrc-task-briefing-text nrc-text-secondary nrc-text-sm">{briefing}</p>
              )}
            </>
          )}
        </section>
      )}
    </div>
  );
}
