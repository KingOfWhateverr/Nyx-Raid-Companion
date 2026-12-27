import type { JSX } from "preact";
import { useMemo, useState } from "preact/hooks";
import { PLAYER_SELF_TRADER_ID, ROUBLES_TPL } from "../domain/eftIds";
import { buildUnlockedHideoutLootList } from "../domain/hideoutIntel";
import {
  isAcquisitionObjectiveType,
  isHandInObjectiveType,
  pairObjectiveItemsForTask,
  type RawObjectiveItemInput,
} from "../domain/itemAllocation";
import {
  buildItemLabelsByTpl,
  evaluateRaidLoadout,
  type LoadoutCheckStatus,
  type RaidLoadoutCheckItem,
  type RaidLoadoutEvaluation,
} from "../domain/liveLoadout";
import { buildLowercaseRecordMap } from "../domain/lookup";
import {
  buildChoiceForkMap,
  collectTaskDerankRisks,
  formatUnlockCountdown,
  getChoiceComparisonForTask,
} from "../domain/progressionIntel";
import {
  buildLockedMapUnlockMap,
  buildRaidPrepSummary,
  extractActiveStoryMapItems,
  objectiveMatchesMap,
  type RaidPrepConstraintKind,
  type RaidPrepExfilReadinessCheck,
  type RaidPrepExfilReadinessItem,
  type RaidPrepExfilRequirement,
  type RaidPrepKeyRequirement,
  type RaidPrepOptions,
} from "../domain/raidPrep";
import {
  buildSquadKeyCoverage,
  buildSquadMapSummary,
  filterSquadMembers,
} from "../domain/squadIntel";
import {
  type BuiltTaskIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getTaskDisplayTitle,
  getTaskStatus,
  isInactiveBtrChoiceTask,
  isNonRaidMapId,
  isTaskActiveStatus,
  isTaskAvailableStatus,
  isTaskFailedStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "../domain/taskIndex";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { formatNumber, type Translator, translateWithFallback as tr } from "../i18n";
import { formatObjectiveTypeLabel } from "../i18n/labels";
import { useTranslation } from "../i18n/useTranslation";
import { appStore, useAppStore } from "../state/store";
import type {
  CashBalancesDto,
  ItemHandbookEntryDto,
  PmcLoadoutSnapshotDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  getActiveTerminalEntryChecklist,
  getSeverityCssClass,
  getSeverityLabel,
} from "../views/story/storyHelpers";
import { IconAlert, IconLock } from "./Icons";
import { ScavRunPanel } from "./ScavRunPanel";
import {
  ChoiceForkBadge,
  DerankRiskBadge,
  FirBadge,
  formatHourPad,
  PinTaskButton,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
  TaskStatusBadge,
} from "./StatusViews";
import { TarkovClockPill } from "./TarkovClockPill";
import { TraderOffersBadge } from "./TraderOffersBadge";

export interface RaidPrepPanelProps {
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  inventoryStacks: readonly RequiredItemInventoryStackDto[];
  selectedMapId: string | null;
  includeAvailable: boolean;
  onIncludeAvailableChange: (includeAvailable: boolean) => void;
  pinnedOnly: boolean;
  onPinnedOnlyChange: (pinnedOnly: boolean) => void;
  hideMapStrip?: boolean;
  hasPinnedLoot?: boolean;
  pinnedGoalsCount?: number;
  pinnedRailCollapsed?: boolean;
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

const FIND_EXTRACT_TYPES = new Set([
  "finditem",
  "collectitem",
  "handoveritem",
  "itemhandover",
  "itemdelivery",
]);

function syncAcquisitionProgressIntoHandIns(rawItems: RawObjectiveItemInput[]): void {
  const maxAcqProgressByTplSig = new Map<string, number>();
  for (const item of rawItems) {
    if (!item.isHandIn && isAcquisitionObjectiveType(item.objectiveType)) {
      const sig = `${item.requirement.foundInRaid ? 1 : 0}|${(item.requirement.targetItemTpls ?? [])
        .map((t) => t.trim().toLowerCase())
        .filter(Boolean)
        .sort()
        .join(",")}`;
      const prev = maxAcqProgressByTplSig.get(sig) ?? 0;
      if (item.currentProgress > prev) {
        maxAcqProgressByTplSig.set(sig, item.currentProgress);
      }
    }
  }
  if (maxAcqProgressByTplSig.size === 0) {
    return;
  }
  for (const item of rawItems) {
    if (item.isHandIn) {
      const sig = `${item.requirement.foundInRaid ? 1 : 0}|${(item.requirement.targetItemTpls ?? [])
        .map((t) => t.trim().toLowerCase())
        .filter(Boolean)
        .sort()
        .join(",")}`;
      const acqProgress = maxAcqProgressByTplSig.get(sig) ?? 0;
      if (acqProgress > item.currentProgress) {
        item.currentProgress = acqProgress;
      }
    }
  }
}

const LOADOUT_CHECK_STATUS_ORDER: Record<LoadoutCheckStatus, number> = {
  forbidden_equipped: 0,
  missing: 1,
  partial: 2,
  pack_from_stash: 3,
  ready: 4,
};

function formatContainerSuffix(
  t: Translator,
  locale: string,
  secured: number,
  special: number
): string {
  if (secured > 0 && special > 0) {
    return tr(
      t,
      "loadout.guidanceContainerBoth",
      " ({secured} in secure container, {special} in special slot)",
      {
        secured: formatNumber(secured, locale),
        special: formatNumber(special, locale),
      }
    );
  }
  if (secured > 0) {
    return tr(t, "loadout.guidanceContainerSecured", " ({secured} in secure container)", {
      secured: formatNumber(secured, locale),
    });
  }
  if (special > 0) {
    return tr(t, "loadout.guidanceContainerSpecial", " ({special} in special slot)", {
      special: formatNumber(special, locale),
    });
  }
  return "";
}

function formatLoadoutCheckLabel(check: RaidLoadoutCheckItem, t: Translator): string {
  if (check.kind === "forbidden_mod" && check.offendingItems && check.offendingItems.length > 0) {
    return t("constraint.noMods", { value: check.offendingItems.join(", ") });
  }
  if (check.kind === "forbidden_gear" && check.offendingItems && check.offendingItems.length > 0) {
    return t("constraint.noGear", { value: check.offendingItems.join(", ") });
  }
  if (check.kind === "weapon_mod" && check.label.startsWith("Mod: ")) {
    return t("constraint.mods", { value: check.label.slice(5) });
  }
  return check.label;
}

function formatLoadoutCheckGuidance(
  check: RaidLoadoutCheckItem,
  t: Translator,
  locale: string
): string {
  if (!check.guidanceKind) return check.detail;
  const p = check.guidanceParams ?? {};
  const rawNum = (k: string, fallback = 0): number => {
    const val = p[k];
    if (typeof val === "number" && Number.isFinite(val)) return val;
    const parsed = Number(val ?? fallback);
    return Number.isFinite(parsed) ? parsed : fallback;
  };
  const num = (k: string, fallback = 0) => formatNumber(rawNum(k, fallback), locale);
  const str = (k: string) => String(p[k] ?? "");

  switch (check.guidanceKind) {
    case "bring_ready": {
      const container = formatContainerSuffix(t, locale, rawNum("secured"), rawNum("special"));
      return tr(t, "loadout.guidanceBringReady", "{packed}/{needed} packed on PMC{container}", {
        packed: num("packed"),
        needed: num("needed"),
        container,
      });
    }
    case "bring_pack_from_stash":
      return tr(
        t,
        "loadout.guidanceBringPackFromStash",
        "{packed}/{needed} packed · {stash} in stash — pack before raid",
        {
          packed: num("packed"),
          needed: num("needed"),
          stash: num("stash"),
        }
      );
    case "bring_partial":
      return tr(
        t,
        "loadout.guidanceBringPartial",
        "{owned}/{needed} owned ({packed} packed, {stash} in stash)",
        {
          owned: num("owned"),
          needed: num("needed"),
          packed: num("packed"),
          stash: num("stash"),
        }
      );
    case "bring_missing":
      return tr(t, "loadout.guidanceBringMissing", "0/{needed} owned", {
        needed: num("needed"),
      });
    case "task_item_ready":
      return tr(t, "loadout.guidanceTaskItemReady", "{packed}/{needed} in task raid inventory", {
        packed: num("packed"),
        needed: num("needed"),
      });
    case "task_item_transfer_from_stash":
      return tr(
        t,
        "loadout.guidanceTaskItemTransfer",
        "{packed}/{needed} on PMC · {taskStash} in Task Stash — transfer before raid",
        {
          packed: num("packed"),
          needed: num("needed"),
          taskStash: num("taskStash"),
        }
      );
    case "task_item_partial":
      return tr(
        t,
        "loadout.guidanceTaskItemPartial",
        "{packed}/{needed} on PMC · {taskStash} in Task Stash",
        {
          packed: num("packed"),
          needed: num("needed"),
          taskStash: num("taskStash"),
        }
      );
    case "task_item_missing":
      return tr(t, "loadout.guidanceTaskItemMissing", "0/{needed} in task inventory", {
        needed: num("needed"),
      });
    case "exfil_fee_ready": {
      const container = formatContainerSuffix(t, locale, rawNum("secured"), rawNum("special"));
      return tr(
        t,
        "loadout.guidanceExfilFeeReady",
        "{packed}/{needed} carried on PMC{container} for {exfil}",
        {
          packed: num("packed"),
          needed: num("needed"),
          container,
          exfil: str("exfil"),
        }
      );
    }
    case "exfil_fee_pack_from_stash":
      return tr(
        t,
        "loadout.guidanceExfilFeePack",
        "{packed}/{needed} carried · {stash} in stash — pack for {exfil}",
        {
          packed: num("packed"),
          needed: num("needed"),
          stash: num("stash"),
          exfil: str("exfil"),
        }
      );
    case "exfil_fee_missing":
      return tr(
        t,
        "loadout.guidanceExfilFeeMissing",
        "{owned}/{needed} owned — bring {item} for {exfil}",
        {
          owned: num("owned"),
          needed: num("needed"),
          item: str("item"),
          exfil: str("exfil"),
        }
      );
    case "weapon_equipped":
      return tr(t, "loadout.guidanceWeaponEquipped", "Equipped: {items}", {
        items: str("items"),
      });
    case "weapon_in_stash":
      return tr(
        t,
        "loadout.guidanceWeaponInStash",
        "Required weapon in stash — equip before raid",
        { item: str("item") }
      );
    case "weapon_missing":
      return tr(t, "loadout.guidanceWeaponMissing", "No matching weapon equipped or in stash", {
        item: str("item"),
      });
    case "weapon_mod_mounted":
      return tr(t, "loadout.guidanceWeaponModMounted", "Mounted on {weapon}: {mods}", {
        weapon: str("weapon"),
        mods: str("mods"),
      });
    case "weapon_mod_has_forbidden":
      return tr(
        t,
        "loadout.guidanceWeaponModHasForbidden",
        "Required mod(s) mounted on {weapon}, but weapon has forbidden mod(s)",
        { weapon: str("weapon") }
      );
    case "weapon_mod_in_stash":
      return tr(
        t,
        "loadout.guidanceWeaponModInStash",
        "Required mod(s) owned in stash ({items}) — attach before raid",
        { items: str("items") }
      );
    case "weapon_mod_partial":
      return tr(t, "loadout.guidanceWeaponModPartial", "Missing required mod(s): {items}", {
        items: str("items"),
      });
    case "weapon_mod_missing":
      return tr(
        t,
        "loadout.guidanceWeaponModMissing",
        "No matching weapon mod equipped or owned in stash"
      );
    case "forbidden_mod_remove":
      return tr(
        t,
        "loadout.guidanceForbiddenModRemove",
        "Remove forbidden mod(s) from equipped weapon: {items}",
        { items: str("items") }
      );
    case "equipment_equipped":
      return tr(t, "loadout.guidanceEquipmentEquipped", "Equipped: {items}", {
        items: str("items"),
      });
    case "equipment_partial_in_stash":
      return tr(
        t,
        "loadout.guidanceEquipmentPartialInStash",
        "Wearing {worn}; equip {missing} from stash",
        {
          worn: str("worn"),
          missing: str("missing"),
        }
      );
    case "equipment_in_stash":
      return tr(t, "loadout.guidanceEquipmentInStash", "Owned in stash — equip {missing}", {
        missing: str("missing"),
      });
    case "equipment_partial_worn":
      return tr(t, "loadout.guidanceEquipmentPartialWorn", "Wearing {worn}; missing {missing}", {
        worn: str("worn"),
        missing: str("missing"),
      });
    case "equipment_partial_stash":
      return tr(
        t,
        "loadout.guidanceEquipmentPartialStash",
        "Partially owned in stash; missing {missing}",
        { missing: str("missing") }
      );
    case "equipment_missing":
      return tr(t, "loadout.guidanceEquipmentMissing", "Missing required gear: {missing}", {
        missing: str("missing"),
      });
    case "forbidden_gear_remove":
      return tr(
        t,
        "loadout.guidanceForbiddenGearRemove",
        "Remove forbidden equipped item(s): {items}",
        { items: str("items") }
      );
    default:
      return check.detail;
  }
}

function formatKeyStatusPill(
  req: RaidPrepKeyRequirement,
  t: Translator,
  locale: string
): { className: string; text: string } {
  const kind =
    req.statusKind ??
    (req.status === "ready_in_pouch"
      ? "in_pouch"
      : req.status === "ready_carried"
        ? "carried"
        : req.status === "in_stash"
          ? "in_stash"
          : req.isExhaustedOnly
            ? "exhausted"
            : "missing");

  switch (kind) {
    case "in_pouch":
      return { className: "is-pouch", text: t("keys.statusInPouch") };
    case "carried":
      return { className: "is-carried is-pouch", text: t("keys.statusCarried") };
    case "in_stash":
      return {
        className: "is-stash",
        text: t("keys.statusInStash", { count: formatNumber(req.inStashCount, locale) }),
      };
    case "exhausted": {
      const maxVal =
        typeof req.statusParams?.maxUses === "number" ? req.statusParams.maxUses : req.maxUses;
      return {
        className: "is-missing is-exhausted",
        text:
          maxVal !== null && maxVal !== undefined
            ? tr(t, "keys.statusExhausted", "Exhausted (0/{maxUses})", {
                maxUses: formatNumber(maxVal, locale),
              })
            : tr(t, "keys.statusExhaustedSimple", "Exhausted (0 uses)"),
      };
    }
    default:
      return { className: "is-missing", text: t("keys.statusMissing") };
  }
}

function formatExfilCheckLabel(check: RaidPrepExfilReadinessCheck, t: Translator): string {
  if (check.passageRequirement.trim().toLowerCase() === "empty") {
    const slot = check.requiredSlot?.trim() ?? "";
    if (slot.toLowerCase() === "backpack") {
      return t("raidPrep.noBackpack");
    }
    if (slot) {
      return t("raidPrep.emptySlot", { slot });
    }
    return t("raidPrep.badgeEmptySlot");
  }
  return check.label;
}

function formatExfilCheckGuidance(
  check: RaidPrepExfilReadinessCheck,
  t: Translator,
  locale: string
): string {
  if (!check.guidanceKind) return check.detail;
  const p = check.guidanceParams ?? {};
  const rawNum = (k: string, fallback = 0): number => {
    const val = p[k];
    if (typeof val === "number" && Number.isFinite(val)) return val;
    const parsed = Number(val ?? fallback);
    return Number.isFinite(parsed) ? parsed : fallback;
  };
  const num = (k: string, fallback = 0) => formatNumber(rawNum(k, fallback), locale);
  const str = (k: string) => String(p[k] ?? "");

  switch (check.guidanceKind) {
    case "carrying_item":
      return tr(t, "raidPrep.exfilGuidanceCarrying", "Carrying {carried} / {required} {item}", {
        carried: num("carried"),
        required: num("required"),
        item: str("item"),
      });
    case "pack_from_stash":
      return tr(
        t,
        "raidPrep.exfilGuidancePackFromStash",
        "Pack {toPack} {item} from stash ({stash} in stash)",
        {
          toPack: num("toPack"),
          item: str("item"),
          stash: num("stash"),
        }
      );
    case "in_stash_loadout_unknown":
      return tr(
        t,
        "raidPrep.exfilGuidanceInStashUnknown",
        "{required} {item} in stash (loadout unknown)",
        {
          required: num("required", 1),
          item: str("item"),
          stash: num("stash"),
        }
      );
    case "requires_item_loadout_unknown":
      return tr(
        t,
        "raidPrep.exfilGuidanceRequiresUnknown",
        "Requires {required}× {item} (loadout unknown)",
        {
          required: num("required", 1),
          item: str("item"),
        }
      );
    case "missing_item":
      return tr(t, "raidPrep.exfilGuidanceMissingItem", "Missing {required}× {item}", {
        required: num("required", 1),
        item: str("item"),
      });
    case "not_carried_in_stash":
      return tr(t, "raidPrep.exfilGuidanceNotCarriedInStash", "Not carried ({stash} in stash)", {
        stash: num("stash"),
        item: str("item"),
      });
    case "equipped_in_slot":
      return tr(t, "raidPrep.exfilGuidanceEquippedInSlot", "Equipped in {slot}", {
        slot: str("slot"),
        item: str("item"),
      });
    case "not_equipped_in_stash":
      return tr(
        t,
        "raidPrep.exfilGuidanceNotEquippedInStash",
        "Not equipped in {slot} ({stash} in stash)",
        {
          slot: str("slot"),
          stash: num("stash"),
          item: str("item"),
        }
      );
    case "missing_in_slot":
      return tr(t, "raidPrep.exfilGuidanceMissingInSlot", "Missing {item} in {slot}", {
        item: str("item"),
        slot: str("slot"),
      });
    case "slot_empty_loadout_unknown":
      return tr(
        t,
        "raidPrep.exfilGuidanceSlotEmptyUnknown",
        "{slot} must be empty (loadout unknown)",
        { slot: str("slot") }
      );
    case "slot_blocked":
      return tr(t, "raidPrep.exfilGuidanceSlotBlocked", "Blocked by {item} in {slot}", {
        item: str("item"),
        slot: str("slot"),
      });
    case "slot_empty_ready":
      return tr(t, "raidPrep.exfilGuidanceSlotEmptyReady", "{slot} slot is empty", {
        slot: str("slot"),
      });
    case "info":
      return str("text") || check.detail;
    default:
      return check.detail;
  }
}

function EquippedWeaponChip({
  weapon,
  locale,
  t,
}: {
  weapon: {
    slotId?: string | null;
    templateId: string;
    label: string;
    attachedMods: ReadonlyArray<{ templateId: string; label: string }>;
  };
  locale: string;
  t: Translator;
}): JSX.Element {
  const [pinned, setPinned] = useState(false);
  const hasMods = weapon.attachedMods.length > 0;

  if (!hasMods) {
    return (
      <span class="nrc-tag nrc-loadout-weapon-chip">
        <span>{weapon.label}</span>
      </span>
    );
  }

  return (
    <span class={`nrc-loadout-weapon-wrap ${pinned ? "is-pinned" : ""}`}>
      <button
        type="button"
        class={`nrc-tag nrc-loadout-weapon-chip is-interactive ${pinned ? "is-open" : ""}`}
        aria-expanded={pinned}
        onClick={() => setPinned((prev) => !prev)}
        onBlur={(e) => {
          const nextTarget = e.relatedTarget as Node | null;
          if (!nextTarget || !e.currentTarget.parentElement?.contains(nextTarget)) {
            setPinned(false);
          }
        }}
      >
        <span>{weapon.label}</span>
        <span class="nrc-loadout-mod-count nrc-mono">
          {t("loadout.modCount", {
            count: formatNumber(weapon.attachedMods.length, locale),
          })}
        </span>
      </button>
      <div class="nrc-weapon-mods-popover" role="region" aria-label={weapon.label}>
        <div class="nrc-weapon-mods-head">
          <span>{weapon.label}</span>
          <span class="nrc-mono nrc-text-muted">
            {t("loadout.modCount", {
              count: formatNumber(weapon.attachedMods.length, locale),
            })}
          </span>
        </div>
        <ul class="nrc-weapon-mods-list">
          {weapon.attachedMods.map((mod, idx) => (
            <li key={`${mod.templateId}-${idx}`}>{mod.label}</li>
          ))}
        </ul>
      </div>
    </span>
  );
}

export function RaidPrepPanel({
  taskIndex,
  statusMaps,
  inventoryStacks,
  selectedMapId,
  includeAvailable,
  onIncludeAvailableChange,
  pinnedOnly,
  onPinnedOnlyChange,
  hideMapStrip = false,
  hasPinnedLoot = false,
  pinnedGoalsCount = 0,
  pinnedRailCollapsed = false,
}: RaidPrepPanelProps): JSX.Element | null {
  const { locale, t } = useTranslation();
  const state = useAppStore();
  const mode = state.raidPrepMode;
  const pinnedTaskIds = state.pinnedTaskIds;
  const repeatableTasks = state.repeatableTasks;
  const [showStory, setShowStory] = useState(true);
  const [squadMemberFilter, setSquadMemberFilter] = useState<string>("all");

  const handbookByLowerTpl = useMemo(
    () => buildLowercaseRecordMap(state.meta?.itemHandbook),
    [state.meta?.itemHandbook]
  );

  const repeatableById = useMemo(() => {
    const map = new Map<string, (typeof repeatableTasks)[number]>();
    for (const rq of repeatableTasks) {
      if (rq.taskId) map.set(rq.taskId, rq);
    }
    return map;
  }, [repeatableTasks]);

  const choiceForkMap = useMemo(
    () =>
      mode === "pmc"
        ? buildChoiceForkMap(taskIndex, statusMaps, state.traderStatusById)
        : new Map(),
    [mode, taskIndex, statusMaps, state.traderStatusById]
  );

  const raidMaps = useMemo(
    () => taskIndex.maps.filter((m) => !m.isSynthetic && !isNonRaidMapId(m.mapId)),
    [taskIndex.maps]
  );

  const rawNormalized = normalizeMapBucketId(selectedMapId);
  const activeRaidMap =
    (rawNormalized
      ? raidMaps.find((m) => m.mapId.toLowerCase() === rawNormalized.toLowerCase())
      : null) ??
    raidMaps[0] ??
    null;

  const normalizedSelected = activeRaidMap?.mapId ?? "";

  const storyMapItems = useMemo(
    () =>
      mode === "pmc"
        ? extractActiveStoryMapItems(state.storyIndex, state.storyStatus, normalizedSelected)
        : { mapId: normalizedSelected, steps: [], hazards: [] },
    [mode, state.storyIndex, state.storyStatus, normalizedSelected]
  );
  const hasStoryForMap = storyMapItems.steps.length > 0 || storyMapItems.hazards.length > 0;
  const activeStoryCount = showStory ? storyMapItems.steps.length : 0;
  const hasVisibleStoryForMap = showStory && hasStoryForMap;

  const mapObjectiveCounts = useMemo(() => {
    if (hideMapStrip) {
      return new Map<
        string,
        {
          activeObj: number;
          availableObj: number;
          pinnedTasks: Set<string>;
          repeatableTasks: Set<string>;
          storyCount: number;
        }
      >();
    }
    const counts = new Map<
      string,
      {
        activeObj: number;
        availableObj: number;
        pinnedTasks: Set<string>;
        repeatableTasks: Set<string>;
        storyCount: number;
      }
    >();
    const ensureBucket = (mid: string) => {
      let bucket = counts.get(mid);
      if (!bucket) {
        bucket = {
          activeObj: 0,
          availableObj: 0,
          pinnedTasks: new Set(),
          repeatableTasks: new Set(),
          storyCount: 0,
        };
        counts.set(mid, bucket);
      }
      return bucket;
    };

    for (const m of raidMaps) {
      const bucket = ensureBucket(m.mapId);
      if (state.storyIndex && state.storyStatus) {
        const storyForMap = extractActiveStoryMapItems(
          state.storyIndex,
          state.storyStatus,
          m.mapId
        );
        bucket.storyCount = storyForMap.steps.length + storyForMap.hazards.length;
      }
    }

    for (const task of taskIndex.allTasks) {
      const status = getTaskStatus(task.taskId, statusMaps);
      const isActive = isTaskActiveStatus(status);
      const isAvail = isTaskAvailableStatus(status);
      if (!isActive && !isAvail) continue;

      const isPinned = pinnedTaskIds.has(task.taskId);
      const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);

      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length) continue;
        const mapIds = extractMapIdsFromRef(node.map);
        if (mapIds.length === 0) continue;

        const live = statusMaps.objectiveById.get(node.objectiveId);
        const objIncomplete =
          status !== TaskStatus.Success &&
          live?.state !== ObjectiveProgressState.Complete &&
          !(node.conditionId && completedSet?.has(node.conditionId));
        if (!objIncomplete) continue;

        for (const mid of mapIds) {
          if (isNonRaidMapId(mid)) continue;
          const bucket = ensureBucket(mid);
          if (isActive) bucket.activeObj++;
          else if (isAvail) bucket.availableObj++;
          if (isPinned) {
            bucket.pinnedTasks.add(task.taskId);
          }
        }
      }
    }

    for (const rq of repeatableTasks) {
      if (!isTaskActiveStatus(rq.status) && !isTaskAvailableStatus(rq.status)) continue;
      const isPinned = pinnedTaskIds.has(rq.taskId);
      for (const obj of rq.objectives) {
        if (obj.state === ObjectiveProgressState.Complete) continue;
        for (const mid of extractMapIdsFromRef(obj.map)) {
          if (isNonRaidMapId(mid)) continue;
          const bucket = ensureBucket(mid);
          if (isTaskActiveStatus(rq.status)) {
            bucket.repeatableTasks.add(rq.taskId);
            bucket.activeObj++;
          } else {
            bucket.availableObj++;
          }
          if (isPinned) {
            bucket.pinnedTasks.add(rq.taskId);
          }
        }
      }
    }

    return counts;
  }, [
    hideMapStrip,
    raidMaps,
    taskIndex,
    statusMaps,
    pinnedTaskIds,
    repeatableTasks,
    state.storyIndex,
    state.storyStatus,
  ]);

  const { raidPrep, availableCount } = useMemo(() => {
    if (mode !== "pmc" || !normalizedSelected) return { raidPrep: null, availableCount: 0 };
    const options: RaidPrepOptions & {
      loadout?: PmcLoadoutSnapshotDto | null;
      cashBalances?: CashBalancesDto | null;
    } = {
      includeAvailable,
      pinnedOnly,
      pinnedTaskIds,
      repeatableTasks,
      ownedKeys: state.ownedKeys,
      loadout: state.loadout,
      cashBalances: state.cashBalances,
      localeCode: locale,
    };
    const raidPrep = buildRaidPrepSummary(
      normalizedSelected,
      taskIndex,
      statusMaps,
      inventoryStacks,
      options
    );
    const availableCount =
      !includeAvailable && !raidPrep?.taskCount
        ? (buildRaidPrepSummary(normalizedSelected, taskIndex, statusMaps, inventoryStacks, {
            ...options,
            includeAvailable: true,
          })?.taskCount ?? 0)
        : 0;
    return { raidPrep, availableCount };
  }, [
    mode,
    normalizedSelected,
    taskIndex,
    statusMaps,
    inventoryStacks,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
    state.ownedKeys,
    state.loadout,
    state.cashBalances,
    locale,
  ]);

  const loadoutEval: RaidLoadoutEvaluation | null = useMemo(() => {
    if (mode !== "pmc" || !normalizedSelected) return null;
    return evaluateRaidLoadout(
      normalizedSelected,
      taskIndex,
      statusMaps,
      inventoryStacks,
      state.loadout,
      {
        includeAvailable,
        pinnedOnly,
        pinnedTaskIds,
        repeatableTasks,
        cashBalances: state.cashBalances,
        plan: raidPrep,
      }
    );
  }, [
    mode,
    normalizedSelected,
    taskIndex,
    statusMaps,
    inventoryStacks,
    state.loadout,
    state.cashBalances,
    raidPrep,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
  ]);

  const sortedLoadoutChecks = useMemo(() => {
    if (!loadoutEval) return [];
    return loadoutEval.checks
      .filter((c) => c.kind !== "exfil_fee")
      .sort(
        (a, b) =>
          LOADOUT_CHECK_STATUS_ORDER[a.status] - LOADOUT_CHECK_STATUS_ORDER[b.status] ||
          a.taskTitle.localeCompare(b.taskTitle) ||
          a.label.localeCompare(b.label)
      );
  }, [loadoutEval]);

  const firLootItems = useMemo(() => {
    if (mode !== "pmc" || !normalizedSelected) return [];
    const mapItems = new Map<
      string,
      {
        key: string;
        label: string;
        totalNeeded: number;
        tasks: Array<{ taskId: string; title: string; isRepeatable?: boolean }>;
      }
    >();

    for (const task of taskIndex.allTasks) {
      const status = getTaskStatus(task.taskId, statusMaps);
      const included =
        isTaskActiveStatus(status) || (includeAvailable && isTaskAvailableStatus(status));
      if (!included || isTaskFailedStatus(status)) continue;
      if (isInactiveBtrChoiceTask(task, taskIndex, statusMaps, pinnedTaskIds)) continue;
      if (pinnedOnly && !pinnedTaskIds.has(task.taskId)) continue;

      const completedSet = statusMaps.completedConditionIdsByTaskId.get(task.taskId);
      const flat =
        taskIndex.flattenedObjectivesByTaskId.get(task.taskId) ??
        flattenObjectives(task.objectives);
      const rawItems: RawObjectiveItemInput[] = [];

      for (const { node } of flat) {
        if (!objectiveMatchesMap(node.map, normalizedSelected)) continue;
        const live = statusMaps.objectiveById.get(node.objectiveId);
        if (
          live?.state === ObjectiveProgressState.Complete ||
          (node.conditionId && completedSet?.has(node.conditionId))
        ) {
          continue;
        }
        const tType = (node.taskType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(tType)) continue;
        const currentProgress = live?.progress?.current ?? live?.quantity?.current ?? 0;

        for (const req of node.requiredItems ?? []) {
          if (!req.foundInRaid || req.isTaskItem === true) continue;
          rawItems.push({
            objectiveId: node.objectiveId,
            objectiveType: node.taskType ?? "",
            conditionText: node.conditionText ?? "",
            requirement: req,
            isHandIn: isHandInObjectiveType(node.taskType),
            isComplete: false,
            currentProgress,
            mapId: normalizedSelected,
          });
        }
      }

      if (rawItems.length === 0) continue;
      syncAcquisitionProgressIntoHandIns(rawItems);

      const taskTitle = getTaskDisplayTitle(task);
      const traderName = taskIndex.traderById.get(task.traderId)?.name ?? task.traderId;
      const pairedList = pairObjectiveItemsForTask(
        task.taskId,
        taskTitle,
        task.traderId,
        traderName,
        status,
        taskIndex.kappaRequiredIds.has(task.taskId),
        false,
        rawItems
      );

      for (const paired of pairedList) {
        if (!paired.foundInRaid || paired.remainingNeeded <= 0) continue;
        const req = paired.requirement;
        const label =
          req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
        if (!label) continue;
        const key = label.toLowerCase();
        const existing = mapItems.get(key) ?? {
          key,
          label,
          totalNeeded: 0,
          tasks: [],
        };
        existing.totalNeeded += paired.remainingNeeded;
        if (!existing.tasks.some((q) => q.taskId === task.taskId)) {
          existing.tasks.push({
            taskId: task.taskId,
            title: taskTitle,
          });
        }
        mapItems.set(key, existing);
      }
    }

    for (const rq of repeatableTasks) {
      const included =
        isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
      if (!included || isTaskFailedStatus(rq.status)) continue;
      if (pinnedOnly && !pinnedTaskIds.has(rq.taskId)) continue;

      const rawItems: RawObjectiveItemInput[] = [];
      for (const obj of rq.objectives) {
        if (!objectiveMatchesMap(obj.map, normalizedSelected)) continue;
        if (obj.state === ObjectiveProgressState.Complete) continue;
        const tType = (obj.conditionType ?? "").trim().toLowerCase();
        if (!FIND_EXTRACT_TYPES.has(tType)) continue;

        for (const req of obj.requiredItems ?? []) {
          if (!req.foundInRaid || req.isTaskItem === true) continue;
          rawItems.push({
            objectiveId: obj.objectiveId,
            objectiveType: obj.conditionType ?? "",
            conditionText: obj.text ?? "",
            requirement: req,
            isHandIn: isHandInObjectiveType(obj.conditionType),
            isComplete: false,
            currentProgress: obj.currentCount,
            mapId: normalizedSelected,
          });
        }
      }

      if (rawItems.length === 0) continue;
      syncAcquisitionProgressIntoHandIns(rawItems);

      const traderName =
        rq.traderName || (taskIndex.traderById.get(rq.traderId)?.name ?? rq.traderId);
      const pairedList = pairObjectiveItemsForTask(
        rq.taskId,
        rq.title,
        rq.traderId,
        traderName,
        rq.status,
        false,
        true,
        rawItems
      );

      for (const paired of pairedList) {
        if (!paired.foundInRaid || paired.remainingNeeded <= 0) continue;
        const req = paired.requirement;
        const label =
          req.targetItemLabels?.filter(Boolean).join(" / ") || req.targetItemTpls.join(" / ");
        if (!label) continue;
        const key = label.toLowerCase();
        const existing = mapItems.get(key) ?? {
          key,
          label,
          totalNeeded: 0,
          tasks: [],
        };
        existing.totalNeeded += paired.remainingNeeded;
        if (!existing.tasks.some((q) => q.taskId === rq.taskId)) {
          existing.tasks.push({
            taskId: rq.taskId,
            title: rq.title,
            isRepeatable: true,
          });
        }
        mapItems.set(key, existing);
      }
    }

    return Array.from(mapItems.values()).sort((a, b) => a.label.localeCompare(b.label));
  }, [
    mode,
    normalizedSelected,
    taskIndex,
    statusMaps,
    includeAvailable,
    pinnedOnly,
    pinnedTaskIds,
    repeatableTasks,
  ]);

  if (!activeRaidMap || !normalizedSelected) {
    return null;
  }

  const constraintKindLabel = (kind: RaidPrepConstraintKind) => {
    switch (kind) {
      case "Weapon":
        return t("maps.constraintWeapon");
      case "Key":
        return t("maps.constraintKey");
      case "Equipment":
        return t("maps.constraintEquipment");
      default:
        return t("maps.constraintSpecial");
    }
  };

  const effectiveReadinessCounts = (() => {
    if (loadoutEval?.hasLoadoutData) {
      return {
        missingMandatoryKeyCount: loadoutEval.missingMandatoryKeyCount,
        stashMandatoryKeyCount: loadoutEval.stashMandatoryKeyCount,
        blockedRequiredExfilCount: loadoutEval.blockedRequiredExfilCount,
        stashRequiredExfilCount: loadoutEval.stashRequiredExfilCount,
      };
    }
    let missingMandatoryKeyCount = 0;
    let stashMandatoryKeyCount = 0;
    for (const k of raidPrep?.requiredKeys ?? []) {
      if (k.optional) continue;
      if (k.status === "missing") missingMandatoryKeyCount++;
      else if (k.status === "in_stash") stashMandatoryKeyCount++;
    }
    let blockedRequiredExfilCount = 0;
    let stashRequiredExfilCount = 0;
    const reqExfils = raidPrep?.exfilRequirements ?? [];
    const exfilItems = raidPrep?.exfilReadiness ?? [];
    if (reqExfils.length > 0 && exfilItems.length > 0) {
      const reqExitNames = new Set(
        reqExfils.map((e) => e.exitName.trim().toLowerCase()).filter(Boolean)
      );
      const reqDisplayNames = new Set(
        reqExfils.map((e) => e.displayName.trim().toLowerCase()).filter(Boolean)
      );
      for (const item of exfilItems) {
        const exitLower = item.exitName.trim().toLowerCase();
        const displayLower = item.displayName.trim().toLowerCase();
        if (
          (exitLower && reqExitNames.has(exitLower)) ||
          (displayLower && reqDisplayNames.has(displayLower))
        ) {
          if (item.status === "blocked" || item.status === "missing") {
            blockedRequiredExfilCount++;
          } else if (item.status === "in_stash") {
            stashRequiredExfilCount++;
          }
        }
      }
    }
    return {
      missingMandatoryKeyCount,
      stashMandatoryKeyCount,
      blockedRequiredExfilCount,
      stashRequiredExfilCount,
    };
  })();

  const hasKeyOrExfilReadinessAlert =
    effectiveReadinessCounts.missingMandatoryKeyCount > 0 ||
    effectiveReadinessCounts.stashMandatoryKeyCount > 0 ||
    effectiveReadinessCounts.blockedRequiredExfilCount > 0 ||
    effectiveReadinessCounts.stashRequiredExfilCount > 0;

  const renderPrepTaskChip = (taskId: string, label: JSX.Element | string) => {
    if (taskIndex.taskById.has(taskId)) {
      return (
        <button
          key={taskId}
          type="button"
          class="nrc-link-chip"
          onClick={() => appStore.openTaskDrawer(taskId)}
        >
          {label}
        </button>
      );
    }
    const rep = repeatableById.get(taskId);
    if (rep?.traderId) {
      return (
        <button
          key={taskId}
          type="button"
          class="nrc-link-chip"
          onClick={() => appStore.openOperationalTask(rep.traderId, rep.taskId)}
        >
          {label}
        </button>
      );
    }
    return (
      <span key={taskId} class="nrc-tag">
        {label}
      </span>
    );
  };

  const overallLoadoutBadge = (
    evalResult: RaidLoadoutEvaluation
  ): { label: string; cssClass: string; coversAlert?: "missing_keys" | "blocked_exfils" } => {
    let effectiveStatus = evalResult.overallStatus;
    if (effectiveStatus === "unavailable") {
      if (
        effectiveReadinessCounts.missingMandatoryKeyCount > 0 ||
        effectiveReadinessCounts.blockedRequiredExfilCount > 0
      ) {
        effectiveStatus = "missing";
      } else if (
        effectiveReadinessCounts.stashMandatoryKeyCount > 0 ||
        effectiveReadinessCounts.stashRequiredExfilCount > 0
      ) {
        effectiveStatus = "attention";
      }
    }

    switch (effectiveStatus) {
      case "ready":
        return { label: tr(t, "raidPrep.readyToDeploy", "Ready to Deploy"), cssClass: "is-ready" };
      case "attention":
        return { label: t("loadout.overallPack"), cssClass: "is-pack" };
      case "missing":
        if (
          evalResult.missingCount === 0 &&
          effectiveReadinessCounts.missingMandatoryKeyCount > 0 &&
          effectiveReadinessCounts.blockedRequiredExfilCount === 0
        ) {
          return {
            label: tr(t, "loadout.overallMissingKeys", "Missing Keys ({count})", {
              count: formatNumber(effectiveReadinessCounts.missingMandatoryKeyCount, locale),
            }),
            cssClass: "is-missing",
            coversAlert: "missing_keys",
          };
        }
        if (
          evalResult.missingCount === 0 &&
          effectiveReadinessCounts.blockedRequiredExfilCount > 0 &&
          effectiveReadinessCounts.missingMandatoryKeyCount === 0
        ) {
          return {
            label: tr(t, "loadout.overallExfilBlocked", "Exfil Blocked ({count})", {
              count: formatNumber(effectiveReadinessCounts.blockedRequiredExfilCount, locale),
            }),
            cssClass: "is-missing",
            coversAlert: "blocked_exfils",
          };
        }
        return { label: t("loadout.overallMissing"), cssClass: "is-missing" };
      case "forbidden":
        return { label: t("loadout.overallForbidden"), cssClass: "is-forbidden" };
      case "unavailable":
        return { label: t("loadout.overallUnavailable"), cssClass: "is-unavailable" };
    }
  };

  const checkStatusBadge = (status: LoadoutCheckStatus) => {
    switch (status) {
      case "ready":
        return { label: t("dashboard.ready"), cssClass: "is-ready" };
      case "pack_from_stash":
        return { label: t("loadout.statusPackFromStash"), cssClass: "is-pack" };
      case "partial":
        return { label: t("loadout.statusPartial"), cssClass: "is-partial" };
      case "missing":
        return { label: t("loadout.statusMissing"), cssClass: "is-missing" };
      case "forbidden_equipped":
        return { label: t("loadout.statusForbidden"), cssClass: "is-forbidden" };
    }
  };

  const activeMapName = activeRaidMap.name ?? normalizedSelected;
  const raidPrepSquad = useMemo(() => {
    if (mode !== "pmc" || state.squadProfileIds.length === 0) return null;
    const selfLower = state.selectedProfileId.trim().toLowerCase();
    const validIds = state.squadProfileIds.filter((id) => id.trim().toLowerCase() !== selfLower);
    return filterSquadMembers(state.squadProgress, validIds);
  }, [mode, state.squadProgress, state.squadProfileIds, state.selectedProfileId]);
  const myTaskIdsOnMap = useMemo(
    () => new Set((raidPrep?.actionChecklist ?? []).map((g) => g.taskId)),
    [raidPrep?.actionChecklist]
  );
  const squadSummary = useMemo(
    () => buildSquadMapSummary(raidPrepSquad, myTaskIdsOnMap, normalizedSelected),
    [raidPrepSquad, myTaskIdsOnMap, normalizedSelected]
  );
  const squadKeyCoverage = useMemo(() => {
    const myKeyTpls = new Set((raidPrep?.requiredKeys ?? []).map((k) => k.templateId));
    return buildSquadKeyCoverage(raidPrepSquad, normalizedSelected, myKeyTpls, {
      taskIndex,
      localOwnedKeys: state.ownedKeys,
      localNickname: state.activeProfile?.nickname || "You",
    });
  }, [
    raidPrepSquad,
    normalizedSelected,
    raidPrep?.requiredKeys,
    taskIndex,
    state.ownedKeys,
    state.activeProfile?.nickname,
  ]);
  const squadItemLabels = useMemo(
    () =>
      squadKeyCoverage.teammateOnlyKeysForMap.length > 0
        ? buildItemLabelsByTpl(taskIndex, {
            repeatableTasks,
            loadout: state.loadout,
            hideoutProgress: state.hideoutProgress,
          })
        : new Map<string, string>(),
    [
      squadKeyCoverage.teammateOnlyKeysForMap.length,
      taskIndex,
      repeatableTasks,
      state.loadout,
      state.hideoutProgress,
    ]
  );
  const squadUniqueTasksForMap = useMemo(
    () =>
      normalizedSelected ? (squadSummary.uniqueTasksByMapId.get(normalizedSelected) ?? []) : [],
    [squadSummary, normalizedSelected]
  );
  const squadUniqueMembersForMap = useMemo(() => {
    const byId = new Map<string, { profileId: string; nickname: string; color: string }>();
    for (const entry of squadUniqueTasksForMap) {
      for (const m of entry.members) {
        if (!byId.has(m.profileId)) {
          byId.set(m.profileId, { profileId: m.profileId, nickname: m.nickname, color: m.color });
        }
      }
    }
    return Array.from(byId.values());
  }, [squadUniqueTasksForMap]);
  const effectiveSquadFilter =
    squadMemberFilter !== "all" &&
    squadUniqueMembersForMap.some((m) => m.profileId === squadMemberFilter)
      ? squadMemberFilter
      : "all";
  const filteredSquadUniqueTasks = useMemo(
    () =>
      effectiveSquadFilter === "all"
        ? squadUniqueTasksForMap
        : squadUniqueTasksForMap.filter((entry) =>
            entry.members.some((m) => m.profileId === effectiveSquadFilter)
          ),
    [squadUniqueTasksForMap, effectiveSquadFilter]
  );

  const renderSquadUniqueTasksCard = () => {
    if (mode !== "pmc" || squadUniqueTasksForMap.length === 0) return null;
    return (
      <details
        class="nrc-prep-card nrc-squad-tasks-card"
        open
        data-testid="squad-unique-tasks-card"
      >
        <summary class="nrc-prep-card-title nrc-squad-summary-title">
          <span>
            {tr(t, "squad.tasksOnMapHeading", "Squadmates' Tasks on {map} ({count})", {
              map: activeMapName,
              count: formatNumber(filteredSquadUniqueTasks.length, locale),
            })}
          </span>
        </summary>
        {squadUniqueMembersForMap.length >= 2 && (
          <div class="nrc-squad-filter-row" role="group">
            <button
              type="button"
              class={`nrc-squad-chip ${effectiveSquadFilter === "all" ? "is-selected" : ""}`}
              aria-pressed={effectiveSquadFilter === "all"}
              onClick={() => setSquadMemberFilter("all")}
            >
              {tr(t, "squad.filterAll", "All")}
            </button>
            {squadUniqueMembersForMap.map((mate) => (
              <button
                key={mate.profileId}
                type="button"
                class={`nrc-squad-chip ${effectiveSquadFilter === mate.profileId ? "is-selected" : ""}`}
                aria-pressed={effectiveSquadFilter === mate.profileId}
                onClick={() => setSquadMemberFilter(mate.profileId)}
              >
                <span class="nrc-squad-chip-dot" style={{ backgroundColor: mate.color }} />
                <span>{mate.nickname}</span>
              </button>
            ))}
          </div>
        )}
        <div class="nrc-checklist-groups" style={{ marginTop: "8px" }}>
          {filteredSquadUniqueTasks.map((entry) => {
            const traderName = taskIndex.traderById.get(entry.traderId)?.name ?? entry.traderId;
            const visibleMembers =
              effectiveSquadFilter === "all"
                ? entry.members
                : entry.members.filter((m) => m.profileId === effectiveSquadFilter);
            return (
              <div key={entry.taskId} class="nrc-checklist-task nrc-squad-task-card">
                <div class="nrc-checklist-task-head">
                  <div class="nrc-checklist-task-identity">
                    {taskIndex.taskById.has(entry.taskId) ? (
                      <button
                        type="button"
                        class="nrc-link-btn"
                        onClick={() => appStore.openTaskDrawer(entry.taskId)}
                      >
                        <strong>{entry.title}</strong>
                      </button>
                    ) : (
                      <strong>{entry.title}</strong>
                    )}
                    <span class="nrc-text-muted nrc-text-xs">{traderName}</span>
                    {visibleMembers.map((mate) => (
                      <span
                        key={mate.profileId}
                        class="nrc-squad-mate-chip"
                        style={{ borderColor: mate.color }}
                      >
                        <span class="nrc-squad-chip-dot" style={{ backgroundColor: mate.color }} />
                        {mate.nickname}
                      </span>
                    ))}
                  </div>
                </div>
                <ul class="nrc-checklist-objs">
                  {visibleMembers.flatMap((mate) =>
                    mate.remainingObjectives.map((obj) => (
                      <li key={`${mate.profileId}-${obj.conditionId}`} class="nrc-checklist-obj">
                        <div class="nrc-checklist-obj-body">
                          <span class="nrc-checklist-obj-text">
                            {visibleMembers.length > 1 ? `${mate.nickname}: ` : ""}
                            {obj.objectiveText}
                          </span>
                        </div>
                        {obj.requiredCount > 1 && (
                          <span class="nrc-mono nrc-text-muted">
                            {formatNumber(obj.currentProgress, locale)}/
                            {formatNumber(obj.requiredCount, locale)}
                          </span>
                        )}
                      </li>
                    ))
                  )}
                </ul>
              </div>
            );
          })}
        </div>
      </details>
    );
  };

  const renderTeammateOnlyKeysSection = () => {
    if (squadKeyCoverage.teammateOnlyKeysForMap.length === 0) return null;
    return (
      <div class="nrc-squad-keys-subrow" data-testid="squad-teammate-keys">
        <div class="nrc-text-xs nrc-text-muted" style={{ marginBottom: "6px" }}>
          {tr(t, "squad.teammateKeysHeading", "Teammate Keys Needed ({count})", {
            count: formatNumber(squadKeyCoverage.teammateOnlyKeysForMap.length, locale),
          })}
        </div>
        <ul class="nrc-prep-list nrc-keys-list">
          {squadKeyCoverage.teammateOnlyKeysForMap.map((k) => {
            const label =
              k.label || squadItemLabels.get(k.templateId.trim().toLowerCase()) || k.templateId;
            return (
              <li key={k.templateId} class="nrc-prep-item">
                <div class="nrc-prep-item-top">
                  <span class="nrc-prep-item-label">
                    <span>{label}</span>
                    <span class="nrc-text-muted nrc-text-xs"> · {k.neededBy.join(", ")}</span>
                  </span>
                  <div class="nrc-tag-row">
                    {k.coveredInPouchBy.length > 0 ? (
                      <span class="nrc-tag nrc-squad-key-covered">
                        {tr(t, "squad.keyCoveredPouch", "Covered · {names} (Pouch)", {
                          names: k.coveredInPouchBy.join(", "),
                        })}
                      </span>
                    ) : k.inStashBy.length > 0 ? (
                      <span class="nrc-tag nrc-squad-key-stash">
                        {tr(t, "squad.keyInStash", "{names} (Stash)", {
                          names: k.inStashBy.join(", "),
                        })}
                      </span>
                    ) : (
                      <span class="nrc-tag nrc-key-status-badge is-missing">
                        {t("keys.statusMissing")}
                      </span>
                    )}
                  </div>
                </div>
              </li>
            );
          })}
        </ul>
      </div>
    );
  };
  const activeMapLockInfo = useMemo(() => {
    if (!normalizedSelected) return null;
    const locked = buildLockedMapUnlockMap(
      state.storyIndex,
      state.storyStatus,
      state.activeProfile?.unlockedLocations
    );
    return locked.get(normalizedSelected) ?? null;
  }, [
    normalizedSelected,
    state.storyIndex,
    state.storyStatus,
    state.activeProfile?.unlockedLocations,
  ]);
  const unlockedHideoutLoot = useMemo(() => {
    if (mode !== "pmc" || pinnedOnly || (raidPrep?.taskCount ?? 0) > 0) {
      return [];
    }
    return buildUnlockedHideoutLootList(
      taskIndex,
      statusMaps,
      inventoryStacks,
      state.hideoutProgress
    );
  }, [
    mode,
    pinnedOnly,
    raidPrep?.taskCount,
    taskIndex,
    statusMaps,
    inventoryStacks,
    state.hideoutProgress,
  ]);
  const exfilReadiness: readonly RaidPrepExfilReadinessItem[] = raidPrep?.exfilReadiness ?? [];
  const totalLootCount = (raidPrep?.taskItemsToExtract.length ?? 0) + firLootItems.length;
  const hasSynergyOrConflict = Boolean(
    raidPrep &&
      (raidPrep.synergyClusters.length > 0 ||
        raidPrep.loadoutConflicts.length > 0 ||
        raidPrep.daytimeWindows.length > 0 ||
        raidPrep.hasTimeWindowConflict)
  );

  const exfilReadinessBadge = (entry: RaidPrepExfilReadinessItem) => {
    switch (entry.status) {
      case "ready":
        return {
          label: t("dashboard.ready"),
          cssClass: "is-ready is-pouch",
        };
      case "in_stash":
        return {
          label: t("loadout.statusPackFromStash"),
          cssClass: "is-in_stash is-pack is-stash",
        };
      case "missing":
        return {
          label: t("keys.statusMissing"),
          cssClass: "is-missing",
        };
      case "blocked":
        return {
          label: t("loadout.statusForbidden"),
          cssClass: "is-blocked is-forbidden",
        };
      default:
        return {
          label: t("event.special"),
          cssClass: "is-info",
        };
    }
  };
  const bosses = state.meta?.mapBossSpawns?.[normalizedSelected] ?? [];
  const bossStrip = (
    <div class="nrc-boss-strip nrc-tag-row nrc-prep-card-wide">
      <strong class="nrc-text-xs">{tr(t, "raidPrep.mapBosses", "Map Bosses")}</strong>
      {!bosses.length && <span>{tr(t, "raidPrep.noBossesListed", "No bosses listed")}</span>}
      {bosses.map((b) => (
        <span key={b.bossId} class="nrc-tag" style={{ opacity: b.spawnChance === 0 ? 0.5 : 1 }}>
          {b.displayName} {b.spawnChance}%{b.isNightOnly && tr(t, "raidPrep.nightTag", " (night)")}
        </span>
      ))}
    </div>
  );
  const activeIds = new Set(
    raidPrep?.actionChecklist.filter((g) => isTaskActiveStatus(g.status)).map((g) => g.taskId)
  );
  const windows = raidPrep?.daytimeWindows.filter((w) =>
    w.tasks.some((q) => activeIds.has(q.taskId))
  );
  const packItems = raidPrep?.bringIntoRaid.filter((item) => !item.isExfilFee) ?? [];
  const gearRules =
    raidPrep?.loadoutRequirements.filter(
      (req) => req.kind !== "Special Item" || !packItems.some((item) => item.label === req.summary)
    ) ?? [];
  const exitKey = (name: string) => name.trim().toLowerCase();
  // Map insertion order keeps task exits above optional map exits.
  type MapExit = {
    exitName: string;
    displayName: string;
    isTransit?: boolean;
    targetMapName?: string | null;
    required?: RaidPrepExfilRequirement;
    entry?: RaidPrepExfilReadinessItem;
  };
  const exits = new Map<string, MapExit>();
  for (const required of raidPrep?.exfilRequirements ?? []) {
    const key = exitKey(required.exitName || required.displayName);
    exits.set(key, { ...required, required });
  }
  for (const entry of exfilReadiness) {
    const key = exitKey(entry.exitName || entry.displayName);
    exits.set(key, { ...exits.get(key), ...entry, entry });
  }
  for (const exit of taskIndex.mapById.get(normalizedSelected)?.exfils ?? []) {
    const key = exitKey(exit.exitName || exit.displayName);
    if (exit.eligibleForPmc !== false && !exits.has(key)) exits.set(key, exit);
  }
  const worldEvent = tr(t, "raidPrep.worldEventFull", "Power Switch / World Event");
  const cleanTip = (text: string) => text.replace(/WorldEvent(?:\s*:\s*WorldEvent)?/gi, worldEvent);
  function checkText(check: RaidPrepExfilReadinessCheck) {
    if (check.passageRequirement.trim().toLowerCase() === "worldevent") return worldEvent;
    if (check.guidanceKind === "info" && check.label === check.passageRequirement) {
      switch (check.passageRequirement.toLowerCase()) {
        case "scavcooperation":
          return t("raidPrep.badgeScavCoop");
        case "train":
          return t("raidPrep.badgeTrain");
        case "timer":
          return t("raidPrep.badgeTimer");
      }
    }
    const p = check.guidanceParams;
    if (check.guidanceKind === "carrying_item" && check.requiredItemTpl === ROUBLES_TPL) {
      const secured = state.loadout?.carriedItems
        .filter((i) => i.templateId === check.requiredItemTpl)
        .reduce((sum, i) => sum + i.inSecuredContainerCount, 0);
      return `${formatNumber(Number(p?.carried), locale)}₽ ${secured && secured === p?.carried ? "in secure container" : "on PMC"} (need ${formatNumber(Number(p?.required), locale)}₽)`;
    }
    const label = formatExfilCheckLabel(check, t);
    const guidance = formatExfilCheckGuidance(check, t, locale);
    return cleanTip(
      check.requiredItemTpl || label === guidance ? guidance : `${label} · ${guidance}`
    );
  }
  function exitTitle({ exitName, displayName }: MapExit) {
    const name = displayName?.trim() || exitName;
    return !state.showInternalIds && exitName && name.endsWith(`(${exitName})`)
      ? name.slice(0, -exitName.length - 2).trim()
      : !state.showInternalIds && name === exitName
        ? name.replaceAll("_", " ")
        : name;
  }
  const displayedExits = new Map<string, MapExit>();
  for (const exit of exits.values()) {
    const key = exitKey(exitTitle(exit)).replaceAll("’", "'");
    const previous = displayedExits.get(key);
    if (!previous) displayedExits.set(key, exit);
    else {
      if (!previous.entry?.checks.length && exit.entry) previous.entry = exit.entry;
      if (previous.required && exit.required) {
        const tasks = new Map<string, string>();
        for (const req of [previous.required, exit.required])
          for (const [i, id] of req.taskIds.entries()) tasks.set(id, req.taskTitles[i] ?? id);
        previous.required = {
          ...previous.required,
          taskIds: [...tasks.keys()],
          taskTitles: [...tasks.values()],
        };
      }
    }
  }
  const extracts = (
    <div class="nrc-prep-card nrc-exfil-readiness-card">
      <h3 class="nrc-prep-card-title">{tr(t, "raidPrep.mapExtracts", "Map Extracts")}</h3>
      {!displayedExits.size && <p>{tr(t, "raidPrep.noExtractsListed", "No extracts listed")}</p>}
      <ul class="nrc-prep-list">
        {Array.from(
          displayedExits,
          ([key, { exitName, displayName, isTransit, required, entry }]) => {
            const badge = entry && exfilReadinessBadge(entry);
            const name = displayName?.trim() || exitName;
            const title = exitTitle({ exitName, displayName });
            const checks = entry?.checks ?? [];
            const tips = new Set(
              [required?.requirementTip, ...(entry?.requirementTips ?? [])]
                .filter((tip): tip is string => !!tip)
                .map(cleanTip)
            );
            for (const check of checks) {
              tips.delete(checkText(check));
              if (check.requiredItemTpl && check.guidanceKind !== "info") tips.delete(check.label);
            }
            if (
              required &&
              !checks.length &&
              required.passageRequirement &&
              !/^(none|transit|transferitem)$/i.test(required.passageRequirement)
            )
              tips.add(cleanTip(required.passageRequirement));
            if (required?.requiredItemLabel && required.requiredItemCount > 0 && !checks.length)
              tips.add(
                `${formatNumber(required.requiredItemCount, locale)}× ${required.requiredItemLabel}`
              );
            if (
              checks.some(
                (c) => c.requiredItemTpl === ROUBLES_TPL && Number(c.guidanceParams?.required) > 0
              ) ||
              (required?.requiredItemTpl === ROUBLES_TPL &&
                required.requiredItemCount > 0 &&
                !checks.length)
            ) {
              for (const tip of tips)
                if (/^bring roubles[.!]?$/i.test(tip.trim())) tips.delete(tip);
            }
            return (
              <li key={key} class={`nrc-prep-item is-${entry?.status ?? "info"}`}>
                <div class="nrc-prep-item-top">
                  <span class="nrc-prep-item-label nrc-exfil-item-label">
                    <strong>{title}</strong>
                    {state.showInternalIds && exitName && exitName !== name && (
                      <small class="nrc-mono nrc-text-muted">({exitName})</small>
                    )}
                  </span>
                  <span class="nrc-tag-row">
                    {required && <span class="nrc-tag nrc-tag-kappa">Task</span>}
                    {required?.isPaidVex && (
                      <span class="nrc-tag nrc-tag-vex">{t("raidPrep.badgePaidVex")}</span>
                    )}
                    {(required?.isTransit || isTransit) && (
                      <span class="nrc-tag nrc-tag-transit">{t("raidPrep.badgeTransit")}</span>
                    )}
                    {badge && entry?.status !== "info" && (
                      <span class={`nrc-tag nrc-exfil-status-badge ${badge.cssClass}`}>
                        {badge.label}
                      </span>
                    )}
                  </span>
                </div>
                {required && (
                  <div class="nrc-prep-item-tasks">
                    {required.taskIds.map((id, i) =>
                      renderPrepTaskChip(id, required.taskTitles[i] ?? id)
                    )}
                  </div>
                )}
                {checks.map((check, i) => (
                  <p
                    key={i}
                    class={`nrc-text-xs nrc-exfil-tip ${check.status === "in_stash" ? "nrc-gold-text" : check.status === "missing" || check.status === "blocked" ? "nrc-warn-text" : "nrc-text-muted"}`}
                  >
                    {checkText(check)}
                  </p>
                ))}
                {[...tips].map((tip) => (
                  <p key={tip} class="nrc-text-xs nrc-text-muted nrc-exfil-tip">
                    {tip}
                  </p>
                ))}
              </li>
            );
          }
        )}
      </ul>
    </div>
  );
  return (
    <section class="nrc-raidprep-panel">
      {/* Compact Raid Map Selector Strip */}
      {!hideMapStrip && (
        <div
          class="nrc-raidprep-map-strip"
          role="group"
          aria-label={t("dashboard.raidPrepMapStripAria")}
        >
          {raidMaps.map((m) => {
            const c = mapObjectiveCounts.get(m.mapId) ?? {
              activeObj: 0,
              availableObj: 0,
              pinnedTasks: new Set<string>(),
              repeatableTasks: new Set<string>(),
              storyCount: 0,
            };
            const isActive = m.mapId === normalizedSelected;
            const isDimmed = c.activeObj === 0 && c.availableObj === 0 && c.storyCount === 0;
            const pinnedCount = c.pinnedTasks.size;
            const repCount = c.repeatableTasks.size;

            return (
              <button
                key={m.mapId}
                type="button"
                class={`nrc-raidprep-map-pill ${isActive ? "is-active" : ""} ${isDimmed ? "is-dimmed" : ""}`}
                aria-pressed={isActive}
                onClick={() => appStore.selectMap(m.mapId)}
              >
                <span class="nrc-raidprep-map-name">{m.name}</span>
                <span class="nrc-raidprep-map-badges nrc-mono">
                  {c.activeObj > 0 && (
                    <span class="nrc-badge-active">
                      {t("maps.activeBadge", { count: c.activeObj })}
                    </span>
                  )}
                  {c.availableObj > 0 && (
                    <span class="nrc-badge-avail">
                      {t("maps.availBadge", { count: c.availableObj })}
                    </span>
                  )}
                  {pinnedCount > 0 && (
                    <span class="nrc-map-pin-pill">
                      {t("pin.countBadge", { count: pinnedCount })}
                    </span>
                  )}
                  {repCount > 0 && (
                    <span class="nrc-badge-rep">
                      {t("repeatable.countBadge", { count: repCount })}
                    </span>
                  )}
                  {c.storyCount > 0 && (
                    <span class="nrc-badge-story">
                      {t("dashboard.sourceStoryShort")} {formatNumber(c.storyCount, locale)}
                    </span>
                  )}
                </span>
              </button>
            );
          })}
        </div>
      )}

      {/* Raid Prep Header (always expanded) */}
      <div class="nrc-raidprep-head">
        <div class="nrc-raidprep-title">
          <strong>{activeMapName}</strong>

          <TarkovClockPill
            meta={state.meta}
            selectedMapId={normalizedSelected}
            windows={mode === "pmc" ? windows : undefined}
          />

          {bosses
            .filter((b) => b.spawnChance > 0)
            .slice(0, 3)
            .map((b) => (
              <span key={b.bossId} class="nrc-tag nrc-mono nrc-raidprep-boss-pill">
                {b.displayName} {b.spawnChance}%{b.isNightOnly ? " (night)" : ""}
              </span>
            ))}

          {mode === "pmc" && raidPrep && (
            <>
              {(raidPrep.taskCount > 0 || activeStoryCount === 0) && (
                <span class="nrc-tag nrc-mono nrc-text-muted">
                  {(includeAvailable
                    ? t("maps.raidPrepCountActiveAvail", { count: raidPrep.taskCount })
                    : t("maps.raidPrepCountActive", { count: raidPrep.taskCount })
                  ).replace(/\(1 (active(?:\s*\+\s*available)?)\s+tasks\)/i, "(1 $1 task)")}
                </span>
              )}
              {activeStoryCount > 0 && (
                <span class="nrc-tag nrc-story-source-badge nrc-mono">
                  {t("dashboard.sourceStoryShort")} ·{" "}
                  {t("maps.activeBadge", { count: activeStoryCount })}
                </span>
              )}
            </>
          )}
        </div>

        <div class="nrc-filter-toggles">
          <button
            type="button"
            class={`nrc-btn nrc-btn-xs ${state.inRaid ? "nrc-in-raid-badge" : "nrc-btn-secondary"}`}
            onClick={() => {
              if (normalizedSelected && state.route.map !== normalizedSelected) {
                appStore.selectMap(normalizedSelected);
              }
              appStore.setInRaidHudOpen(true);
            }}
          >
            {tr(t, "inRaid.enterBtn", "In-Raid View")}
          </button>
          {hasPinnedLoot && pinnedRailCollapsed && (
            <button
              type="button"
              class="nrc-btn nrc-btn-xs nrc-btn-primary"
              onClick={() => appStore.setPinnedRailCollapsed(false)}
            >
              {tr(t, "raidPrep.pinnedLootToggle", "Pinned Loot ({count})", {
                count: formatNumber(pinnedGoalsCount, locale),
              })}
            </button>
          )}
          <div class="nrc-segmented">
            {(["pmc", "scav"] as const).map((value) => (
              <button
                key={value}
                type="button"
                class={mode === value ? "nrc-seg-btn is-active" : "nrc-seg-btn"}
                aria-pressed={mode === value}
                onClick={() => appStore.setRaidPrepMode(value)}
              >
                {value === "pmc" ? t("inRaid.pmcBadge") : t("inRaid.scavBadge")}
              </button>
            ))}
          </div>
          {mode === "pmc" && (
            <>
              <label class="nrc-toggle-chip">
                <input
                  type="checkbox"
                  checked={pinnedOnly}
                  onChange={(e) => onPinnedOnlyChange(e.currentTarget.checked)}
                />
                <span>{t("pin.pinnedOnly")}</span>
              </label>
              {pinnedTaskIds.size > 0 && (
                <button
                  type="button"
                  class="nrc-btn nrc-btn-xs"
                  onClick={() => appStore.clearPinnedTasks()}
                >
                  {t("pin.clearPins", { count: pinnedTaskIds.size })}
                </button>
              )}
              {raidPrep?.taskCount ? (
                <label class="nrc-toggle-chip">
                  <input
                    type="checkbox"
                    checked={includeAvailable}
                    onChange={(e) => onIncludeAvailableChange(e.currentTarget.checked)}
                  />
                  <span>{t("maps.includeAvailable")}</span>
                </label>
              ) : null}
              {state.storyIndex && state.storyStatus && hasStoryForMap && (
                <label class="nrc-toggle-chip" data-testid="raidprep-story-toggle">
                  <input
                    type="checkbox"
                    checked={showStory}
                    onChange={(e) => setShowStory(e.currentTarget.checked)}
                  />
                  <span>{t("topbar.navStory")}</span>
                </label>
              )}
            </>
          )}
        </div>
      </div>

      <details key={normalizedSelected} class="nrc-map-info-dropdown">
        <summary>{tr(t, "raidPrep.mapInfo", "Map Info")}</summary>
        <div class="nrc-prep-card">
          {(bosses.length > 3 || bosses.some((b) => b.spawnChance <= 0)) && bossStrip}
          {extracts}
        </div>
      </details>
      <div class="nrc-raidprep-body">
        {activeMapLockInfo && (
          <div
            class="nrc-prep-card nrc-raidprep-locked-banner"
            role="note"
            data-testid="raidprep-map-locked-banner"
          >
            <div class="nrc-raidprep-locked-banner-main">
              <IconLock size={14} />
              <span>
                {tr(
                  t,
                  "raidPrep.mapLockedBanner",
                  "{map} is currently locked — unlock via {source}",
                  {
                    map: activeMapName,
                    source: activeMapLockInfo.chapterName
                      ? `${activeMapLockInfo.chapterName}: ${activeMapLockInfo.sourceTitle}`
                      : activeMapLockInfo.sourceTitle,
                  }
                )}
              </span>
            </div>
            {activeMapLockInfo.sourceKind === "StoryStep" ? (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() =>
                  activeMapLockInfo.chapterId
                    ? appStore.openStoryChapter(
                        activeMapLockInfo.chapterId,
                        "chapters",
                        activeMapLockInfo.sourceId
                      )
                    : appStore.setView("story")
                }
              >
                {t("story.openInStory")}
              </button>
            ) : taskIndex.taskById.has(activeMapLockInfo.sourceId) ? (
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => appStore.openTaskDrawer(activeMapLockInfo.sourceId)}
              >
                {activeMapLockInfo.sourceTitle}
              </button>
            ) : null}
          </div>
        )}
        {mode === "pmc" &&
          showStory &&
          (normalizedSelected === "shoreline" || normalizedSelected === "terminal") &&
          (() => {
            const activeTerminal = getActiveTerminalEntryChecklist(
              state.storyIndex,
              state.storyStatus,
              inventoryStacks
            );
            if (activeTerminal.length === 0) return null;
            return (
              <section
                class="nrc-prep-card nrc-story-terminal-entry-card"
                data-testid="raidprep-terminal-entry"
              >
                <div class="nrc-story-briefing-head">
                  <h3 class="nrc-prep-card-title">
                    {tr(
                      t,
                      "story.terminalEntryHeading",
                      "Terminal Entry Items — Bring to Shoreline"
                    )}
                  </h3>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() =>
                      appStore.openStoryChapter(activeTerminal[0].step.chapterId, "chapters")
                    }
                  >
                    {t("story.openInStory")}
                  </button>
                </div>
                <ul class="nrc-story-terminal-entry-list">
                  {activeTerminal.flatMap(({ step, items }) =>
                    items.map((item) => {
                      const statusLabel =
                        item.status === "packed"
                          ? tr(t, "story.terminalItemPacked", "Packed on PMC")
                          : item.status === "in_stash"
                            ? tr(t, "story.terminalItemStash", "In Stash — Pack")
                            : tr(t, "story.terminalItemMissing", "Missing");
                      const riskLabel =
                        item.risk === "irreplaceable"
                          ? tr(t, "story.terminalRiskIrreplaceable", "Irreplaceable — Do Not Lose")
                          : item.risk === "recraftable"
                            ? tr(t, "story.terminalRiskRecraftable", "Re-craftable")
                            : item.risk === "rebuyable"
                              ? tr(t, "story.terminalRiskRebuyable", "Re-buyable")
                              : tr(t, "story.terminalRiskKeyItem", "Key Item");
                      return (
                        <li
                          key={`${step.stepId}-${item.id}`}
                          class={`nrc-story-terminal-entry-row is-${item.status} ${item.risk === "irreplaceable" ? "is-irreplaceable" : ""}`}
                        >
                          <div class="nrc-story-terminal-entry-main">
                            <strong>{item.label}</strong>
                            <span class="nrc-tag-row">
                              <span
                                class={`nrc-tag is-compact ${item.risk === "irreplaceable" ? "is-danger" : ""}`}
                              >
                                {riskLabel}
                              </span>
                              <span
                                class={`nrc-tag is-compact nrc-terminal-status is-${item.status}`}
                              >
                                {statusLabel}
                              </span>
                            </span>
                          </div>
                          <p class="nrc-text-xs nrc-text-secondary">{item.note}</p>
                        </li>
                      );
                    })
                  )}
                </ul>
              </section>
            );
          })()}
        {mode === "pmc" && showStory && hasStoryForMap && (
          <section
            class="nrc-prep-card nrc-story-briefing-card"
            data-testid="raidprep-story-briefing"
          >
            <div class="nrc-story-briefing-head">
              <h3 class="nrc-prep-card-title">
                {t("raidPrep.storyBriefingHeading", {
                  count: formatNumber(
                    storyMapItems.steps.length + storyMapItems.hazards.length,
                    locale
                  ),
                })}
              </h3>
              <button
                type="button"
                class="nrc-btn nrc-btn-xs"
                onClick={() => appStore.setView("story")}
              >
                {t("story.openInStory")}
              </button>
            </div>

            {storyMapItems.hazards.length > 0 && (
              <div class="nrc-story-briefing-hazards">
                <div class="nrc-story-subhead">
                  {t("raidPrep.storyHazardsHeading", {
                    count: formatNumber(storyMapItems.hazards.length, locale),
                  })}
                </div>
                {storyMapItems.hazards.map((hazard) => {
                  const chapterId = hazard.chapterId;
                  return (
                    <div
                      key={hazard.hazardId}
                      class={`nrc-story-warning-banner ${getSeverityCssClass(hazard.severity)}`}
                      role={hazard.severity === "Critical" ? "alert" : "note"}
                      data-hazard-id={hazard.hazardId}
                    >
                      <div class="nrc-story-warning-head">
                        <IconAlert size={14} />
                        <strong>{hazard.title}</strong>
                        <span class="nrc-story-severity-pill is-compact">
                          {getSeverityLabel(hazard.severity, t)}
                        </span>
                        {chapterId && chapterId.toLowerCase() !== "general" && (
                          <button
                            type="button"
                            class="nrc-btn nrc-btn-xs"
                            onClick={() => appStore.openStoryChapter(chapterId, "chapters")}
                          >
                            {hazard.chapterName || t("story.jumpToChapter")}
                          </button>
                        )}
                      </div>
                      <p class="nrc-story-warning-body">{hazard.message}</p>
                    </div>
                  );
                })}
              </div>
            )}

            {storyMapItems.steps.length > 0 && (
              <div class="nrc-story-briefing-steps">
                <div class="nrc-story-subhead">
                  {t("raidPrep.storyStepsHeading", {
                    count: formatNumber(storyMapItems.steps.length, locale),
                  })}
                </div>
                <div class="nrc-checklist-groups">
                  {storyMapItems.steps.map((step) => {
                    const visibleTraderName =
                      step.traderName?.trim() &&
                      step.traderId !== PLAYER_SELF_TRADER_ID &&
                      step.traderName.trim().toLowerCase() !== "trader_player"
                        ? step.traderName.trim()
                        : "";
                    return (
                      <div
                        key={step.stepId}
                        class="nrc-checklist-task nrc-story-briefing-step"
                        data-story-step-id={step.stepId}
                      >
                        <div class="nrc-checklist-task-head">
                          <div class="nrc-checklist-task-identity">
                            <button
                              type="button"
                              class="nrc-link-btn"
                              onClick={() => appStore.openStoryChapter(step.chapterId, "chapters")}
                            >
                              <strong>{step.stepTitle}</strong>
                            </button>
                            <button
                              type="button"
                              class="nrc-tag nrc-story-source-badge is-interactive"
                              onClick={() => appStore.openStoryChapter(step.chapterId, "chapters")}
                            >
                              {step.chapterName}
                            </button>
                            {visibleTraderName && (
                              <span class="nrc-text-muted nrc-text-xs">{visibleTraderName}</span>
                            )}
                          </div>
                          <span class="nrc-checklist-task-actions">
                            <TaskStatusBadge status={step.status} compact />
                          </span>
                        </div>
                        {step.objectives.length > 0 && (
                          <ul class="nrc-checklist-objs">
                            {step.objectives.map((obj) => {
                              const hideConditionType =
                                /^(?:multi|countercreator|globalvariablevalue|quest)$/i.test(
                                  (obj.conditionType ?? "").trim()
                                );
                              return (
                                <li key={obj.conditionId} class="nrc-checklist-obj">
                                  {!hideConditionType && obj.conditionType && (
                                    <span class="nrc-tag">
                                      {formatObjectiveTypeLabel(obj.conditionType, locale)}
                                    </span>
                                  )}
                                  {obj.isOptional && (
                                    <span class="nrc-tag">{t("story.stepOptional")}</span>
                                  )}
                                  <div class="nrc-checklist-obj-body">
                                    <span class="nrc-checklist-obj-text">{obj.text}</span>
                                    {obj.hintText && (
                                      <div class="nrc-story-obj-hint">{obj.hintText}</div>
                                    )}
                                  </div>
                                  {obj.showCounter !== false && obj.target > 1 && (
                                    <span class="nrc-mono nrc-text-muted">
                                      {formatNumber(obj.current, locale)}/
                                      {formatNumber(obj.target, locale)}
                                    </span>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        )}
                      </div>
                    );
                  })}
                </div>
              </div>
            )}
          </section>
        )}
        {mode === "scav" ? (
          <ScavRunPanel
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            inventoryStacks={inventoryStacks}
          />
        ) : !raidPrep?.taskCount ? (
          <>
            {hasVisibleStoryForMap ? (
              availableCount > 0 ? (
                <div class="nrc-prep-card nrc-prep-available-hint">
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => onIncludeAvailableChange(true)}
                  >
                    {availableCount === 1
                      ? tr(t, "raidPrep.showAvailableTaskSingle", "Show {count} Available Task", {
                          count: availableCount,
                        })
                      : tr(t, "raidPrep.showAvailableTaskPlural", "Show {count} Available Tasks", {
                          count: availableCount,
                        })}
                  </button>
                </div>
              ) : null
            ) : (
              <div class="nrc-prep-card">
                <p class="nrc-text-muted">
                  {pinnedOnly
                    ? tr(t, "raidPrep.noPinnedTasksOnMap", "No pinned tasks on {map}", {
                        map: activeMapName,
                      })
                    : availableCount
                      ? tr(t, "raidPrep.noActiveTasksOnMap", "No active tasks on {map}", {
                          map: activeMapName,
                        })
                      : tr(
                          t,
                          "raidPrep.noActiveOrAvailableTasksOnMap",
                          "No active or available tasks on {map}",
                          { map: activeMapName }
                        )}
                </p>
                {availableCount > 0 && (
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => onIncludeAvailableChange(true)}
                  >
                    {availableCount === 1
                      ? tr(t, "raidPrep.showAvailableTaskSingle", "Show {count} Available Task", {
                          count: availableCount,
                        })
                      : tr(t, "raidPrep.showAvailableTaskPlural", "Show {count} Available Tasks", {
                          count: availableCount,
                        })}
                  </button>
                )}
              </div>
            )}
            {unlockedHideoutLoot.length > 0 && (
              <section
                class="nrc-prep-card nrc-unlocked-hideout-card"
                data-testid="raidprep-unlocked-hideout-loot"
              >
                <div class="nrc-story-briefing-head">
                  <div class="nrc-unlocked-hideout-heading">
                    <h3 class="nrc-prep-card-title">
                      {tr(
                        t,
                        "raidPrep.unlockedHideoutLootHeading",
                        "Unlocked Hideout Loot ({count})",
                        {
                          count: formatNumber(unlockedHideoutLoot.length, locale),
                        }
                      )}
                    </h3>
                    <span class="nrc-text-xs nrc-text-muted">
                      {tr(
                        t,
                        "raidPrep.unlockedHideoutLootHint",
                        "Items needed for your next unlocked Hideout upgrades"
                      )}
                    </span>
                  </div>
                  <button
                    type="button"
                    class="nrc-btn nrc-btn-xs"
                    onClick={() => appStore.setDashboardTab("hideout")}
                  >
                    {t("dashboard.tabHideout")}
                  </button>
                </div>
                <ul class="nrc-unlocked-hideout-grid">
                  {unlockedHideoutLoot.map((item) => {
                    const iconUrl = getHandbookIconUrl(handbookByLowerTpl, item.templateId);
                    const stationTag =
                      item.stationLabels.length > 1
                        ? `${item.stationLabels[0]} +${item.stationLabels.length - 1}`
                        : (item.stationLabels[0] ?? t("dashboard.sourceHideoutShort"));
                    return (
                      <li key={item.key} class="nrc-inraid-loot-row">
                        <div class="nrc-global-loot-item-cell">
                          {iconUrl && (
                            <img class="nrc-item-icon" src={iconUrl} alt="" loading="lazy" />
                          )}
                          <button
                            type="button"
                            class="nrc-link-btn nrc-global-loot-item-name"
                            onClick={() => appStore.openItemInStash(item.templateId)}
                          >
                            {item.label}
                          </button>
                          {item.fir && <FirBadge />}
                          <span class="nrc-tag" title={item.stationLabels.join(", ")}>
                            {stationTag}
                          </span>
                        </div>
                        <span class="nrc-shortage-badge nrc-mono">
                          {t("dashboard.needCount", { count: formatNumber(item.need, locale) })}
                        </span>
                      </li>
                    );
                  })}
                </ul>
              </section>
            )}
            {renderSquadUniqueTasksCard()}
            {squadKeyCoverage.teammateOnlyKeysForMap.length > 0 && (
              <div class="nrc-prep-card">{renderTeammateOnlyKeysSection()}</div>
            )}
          </>
        ) : (
          (() => {
            const hasRightPrepColumn =
              raidPrep.requiredKeys.length > 0 ||
              squadKeyCoverage.teammateOnlyKeysForMap.length > 0 ||
              packItems.length > 0 ||
              gearRules.length > 0;
            const isCompactLoadoutReady = Boolean(
              loadoutEval?.hasLoadoutData &&
                !hasKeyOrExfilReadinessAlert &&
                sortedLoadoutChecks.length > 0 &&
                sortedLoadoutChecks.every((c) => c.status === "ready")
            );
            return (
              <div
                class={`nrc-raidprep-grid nrc-prep-columns${hasRightPrepColumn ? "" : " is-single-col"}`}
              >
                {/* Pre-Raid Loadout Checker */}
                {loadoutEval &&
                  (isCompactLoadoutReady ? (
                    <details class="nrc-prep-card nrc-prep-card-wide nrc-loadout-checker is-compact-ready">
                      <summary class="nrc-loadout-ready-summary">
                        <span class="nrc-loadout-overall-pill is-ready">
                          {t("loadout.overallReady")}
                        </span>
                        <span class="nrc-text-xs nrc-text-secondary">
                          {tr(t, "raidPrep.loadoutReadySummary", "Loadout ready ({count})", {
                            count: formatNumber(sortedLoadoutChecks.length, locale),
                          })}
                        </span>
                      </summary>
                      <div class="nrc-loadout-checks">
                        {sortedLoadoutChecks.map((check) => (
                          <div key={check.id} class="nrc-loadout-check-row is-ready">
                            <span class="nrc-loadout-status-badge is-ready">
                              {check.kind === "bring_item" || check.kind === "task_item"
                                ? tr(t, "raidPrep.statusPacked", "Packed")
                                : tr(t, "raidPrep.statusEquipped", "Equipped")}
                            </span>
                            <div class="nrc-loadout-check-body">
                              <div class="nrc-loadout-check-top">
                                <strong>{check.taskTitle}</strong>
                                <span class="nrc-loadout-check-label">
                                  {formatLoadoutCheckLabel(check, t)}
                                </span>
                              </div>
                            </div>
                          </div>
                        ))}
                      </div>
                    </details>
                  ) : (
                    <div class="nrc-prep-card nrc-prep-card-wide nrc-loadout-checker">
                      {(() => {
                        const badge = overallLoadoutBadge(loadoutEval);
                        const showMissingKeysChip =
                          effectiveReadinessCounts.missingMandatoryKeyCount > 0 &&
                          badge.coversAlert !== "missing_keys";
                        const showStashKeysChip =
                          effectiveReadinessCounts.stashMandatoryKeyCount > 0;
                        const showBlockedExfilsChip =
                          effectiveReadinessCounts.blockedRequiredExfilCount > 0 &&
                          badge.coversAlert !== "blocked_exfils";
                        const showStashExfilsChip =
                          effectiveReadinessCounts.stashRequiredExfilCount > 0;
                        const hasDistinctAlerts =
                          showMissingKeysChip ||
                          showStashKeysChip ||
                          showBlockedExfilsChip ||
                          showStashExfilsChip;
                        return (
                          <div class="nrc-loadout-head">
                            <span class={`nrc-loadout-overall-pill ${badge.cssClass}`}>
                              {badge.label}
                            </span>
                            {hasKeyOrExfilReadinessAlert && hasDistinctAlerts && (
                              <div class="nrc-loadout-readiness-alerts nrc-tag-row">
                                {showMissingKeysChip && (
                                  <span class="nrc-tag nrc-key-status-badge is-missing">
                                    {tr(
                                      t,
                                      "loadout.alertMissingKeys",
                                      "Missing mandatory keys: {count}",
                                      {
                                        count: formatNumber(
                                          effectiveReadinessCounts.missingMandatoryKeyCount,
                                          locale
                                        ),
                                      }
                                    )}
                                  </span>
                                )}
                                {showStashKeysChip && (
                                  <span class="nrc-tag nrc-key-status-badge is-stash">
                                    {tr(
                                      t,
                                      "loadout.alertStashKeys",
                                      "Mandatory keys in stash: {count}",
                                      {
                                        count: formatNumber(
                                          effectiveReadinessCounts.stashMandatoryKeyCount,
                                          locale
                                        ),
                                      }
                                    )}
                                  </span>
                                )}
                                {showBlockedExfilsChip && (
                                  <span class="nrc-tag nrc-exfil-status-badge is-blocked is-forbidden">
                                    {tr(
                                      t,
                                      "loadout.alertBlockedExfils",
                                      "Blocked/missing required exfils: {count}",
                                      {
                                        count: formatNumber(
                                          effectiveReadinessCounts.blockedRequiredExfilCount,
                                          locale
                                        ),
                                      }
                                    )}
                                  </span>
                                )}
                                {showStashExfilsChip && (
                                  <span class="nrc-tag nrc-exfil-status-badge is-in_stash is-pack is-stash">
                                    {tr(
                                      t,
                                      "loadout.alertStashExfils",
                                      "Required exfil items in stash: {count}",
                                      {
                                        count: formatNumber(
                                          effectiveReadinessCounts.stashRequiredExfilCount,
                                          locale
                                        ),
                                      }
                                    )}
                                  </span>
                                )}
                              </div>
                            )}
                          </div>
                        );
                      })()}

                      {!loadoutEval.hasLoadoutData ? (
                        <p class="nrc-text-muted nrc-text-sm">{t("loadout.unavailableHint")}</p>
                      ) : (
                        <>
                          <details>
                            <summary class="nrc-text-xs" style={{ cursor: "pointer" }}>
                              {tr(t, "raidPrep.equippedPmcGear", "Equipped PMC gear")}
                            </summary>
                            <div class="nrc-loadout-equipped-strip">
                              <span class="nrc-loadout-strip-label">
                                {t("loadout.equippedTitle")}
                              </span>
                              {loadoutEval.equippedWeapons.length === 0 &&
                              loadoutEval.equippedGear.length === 0 ? (
                                <span class="nrc-text-muted nrc-text-xs">
                                  {t("loadout.noneEquipped")}
                                </span>
                              ) : (
                                <div class="nrc-tag-row">
                                  {loadoutEval.equippedWeapons.map((w) => (
                                    <EquippedWeaponChip
                                      key={w.slotId || w.templateId}
                                      weapon={w}
                                      locale={locale}
                                      t={t}
                                    />
                                  ))}
                                  {loadoutEval.equippedGear.map((g, idx) => (
                                    <span
                                      key={`${g.slotId ?? "gear"}-${g.templateId}-${idx}`}
                                      class="nrc-tag"
                                      title={g.slotId ?? undefined}
                                    >
                                      {g.label}
                                    </span>
                                  ))}
                                </div>
                              )}
                            </div>
                          </details>{" "}
                          {sortedLoadoutChecks.length > 0 && (
                            <details open={sortedLoadoutChecks.some((c) => c.status !== "ready")}>
                              <summary class="nrc-text-xs" style={{ cursor: "pointer" }}>
                                {tr(t, "raidPrep.loadoutChecksCount", "Loadout checks ({count})", {
                                  count: sortedLoadoutChecks.length,
                                })}
                              </summary>
                              <div class="nrc-loadout-checks">
                                {sortedLoadoutChecks.map((check) => {
                                  const badge = checkStatusBadge(check.status);
                                  const canOpenTask = taskIndex.taskById.has(check.taskId);
                                  const repTask = !canOpenTask
                                    ? repeatableById.get(check.taskId)
                                    : undefined;
                                  const isCountCheck =
                                    check.kind === "bring_item" || check.kind === "task_item";

                                  return (
                                    <div
                                      key={check.id}
                                      class={`nrc-loadout-check-row is-${check.status}`}
                                    >
                                      <span class={`nrc-loadout-status-badge ${badge.cssClass}`}>
                                        {check.status === "ready"
                                          ? isCountCheck
                                            ? "Packed"
                                            : "Equipped"
                                          : badge.label}
                                      </span>

                                      <div class="nrc-loadout-check-body">
                                        <div class="nrc-loadout-check-top">
                                          {canOpenTask ? (
                                            <button
                                              type="button"
                                              class="nrc-link-btn"
                                              onClick={() => appStore.openTaskDrawer(check.taskId)}
                                            >
                                              <strong>{check.taskTitle}</strong>
                                            </button>
                                          ) : repTask?.traderId ? (
                                            <button
                                              type="button"
                                              class="nrc-link-chip"
                                              onClick={() =>
                                                appStore.openOperationalTask(
                                                  repTask.traderId,
                                                  repTask.taskId
                                                )
                                              }
                                            >
                                              <strong>{check.taskTitle}</strong>
                                            </button>
                                          ) : (
                                            <strong>{check.taskTitle}</strong>
                                          )}
                                          <span class="nrc-text-muted nrc-text-xs">
                                            {check.traderName}
                                          </span>
                                          <span class="nrc-loadout-check-label">
                                            {formatLoadoutCheckLabel(check, t)}
                                          </span>
                                        </div>

                                        <div class="nrc-loadout-check-meta">
                                          <span class="nrc-text-secondary nrc-text-xs">
                                            {formatLoadoutCheckGuidance(check, t, locale)}
                                          </span>

                                          {isCountCheck &&
                                            typeof check.neededCount === "number" && (
                                              <div class="nrc-tag-row nrc-mono">
                                                <span class="nrc-tag">
                                                  {t("loadout.packedCount", {
                                                    packed: formatNumber(
                                                      check.packedCount ?? 0,
                                                      locale
                                                    ),
                                                    needed: formatNumber(check.neededCount, locale),
                                                  })}
                                                </span>
                                                {(check.inSecuredContainerCount ?? 0) > 0 && (
                                                  <span class="nrc-tag nrc-tag-synergy">
                                                    {t("loadout.securedCount", {
                                                      count: formatNumber(
                                                        check.inSecuredContainerCount ?? 0,
                                                        locale
                                                      ),
                                                    })}
                                                  </span>
                                                )}
                                                {(check.inStashCount ?? 0) > 0 && (
                                                  <span class="nrc-tag">
                                                    {t("loadout.inStashCount", {
                                                      count: formatNumber(
                                                        check.inStashCount ?? 0,
                                                        locale
                                                      ),
                                                    })}
                                                  </span>
                                                )}
                                                {(check.inTaskStashCount ?? 0) > 0 && (
                                                  <span class="nrc-tag">
                                                    {t("loadout.inQuestStashCount", {
                                                      count: formatNumber(
                                                        check.inTaskStashCount ?? 0,
                                                        locale
                                                      ),
                                                    })}
                                                  </span>
                                                )}
                                              </div>
                                            )}

                                          {(check.kind === "weapon_mod" ||
                                            check.kind === "equipment" ||
                                            check.kind === "weapon") && (
                                            <div class="nrc-tag-row">
                                              {check.matchedItems &&
                                                check.matchedItems.length > 0 && (
                                                  <span class="nrc-tag nrc-tag-synergy">
                                                    {t("loadout.matchedLabel", {
                                                      items: check.matchedItems.join(" + "),
                                                    })}
                                                  </span>
                                                )}
                                              {check.missingItems &&
                                                check.missingItems.length > 0 &&
                                                !(
                                                  check.kind === "weapon" &&
                                                  check.missingItems.length === 1 &&
                                                  check.missingItems[0] === check.label
                                                ) && (
                                                  <span class="nrc-tag nrc-tag-delay">
                                                    {t("loadout.missingLabel", {
                                                      items: check.missingItems.join(", "),
                                                    })}
                                                  </span>
                                                )}
                                            </div>
                                          )}

                                          {check.acceptedAlternatives &&
                                            check.acceptedAlternatives.length > 2 && (
                                              <details class="nrc-loadout-alts-details">
                                                <summary class="nrc-loadout-alts-summary nrc-text-xs nrc-text-muted">
                                                  {t("dashboard.acceptedShowAll", {
                                                    count: formatNumber(
                                                      check.acceptedAlternatives.length,
                                                      locale
                                                    ),
                                                  })}
                                                </summary>
                                                <ul class="nrc-loadout-alts-list">
                                                  {check.acceptedAlternatives.map((alt) => (
                                                    <li key={alt}>{alt}</li>
                                                  ))}
                                                </ul>
                                              </details>
                                            )}

                                          {(check.kind === "forbidden_mod" ||
                                            check.kind === "forbidden_gear") &&
                                            check.offendingItems &&
                                            check.offendingItems.length > 0 && (
                                              <div class="nrc-tag-row">
                                                <span class="nrc-tag nrc-tag-forbidden">
                                                  {t("loadout.unequipLabel", {
                                                    items: check.offendingItems.join(", "),
                                                  })}
                                                </span>
                                              </div>
                                            )}
                                        </div>
                                      </div>
                                    </div>
                                  );
                                })}
                              </div>
                            </details>
                          )}{" "}
                        </>
                      )}
                    </div>
                  ))}
                <div class="nrc-raidprep-col nrc-raidprep-col-left">
                  {/* Action Checklist (Active + optional Available + Active/Available Repeatables) */}
                  <div class="nrc-prep-card">
                    <h3 class="nrc-prep-card-title">
                      {t("maps.questsOnMap", {
                        map: activeMapName,
                        count: raidPrep.actionChecklist.length,
                      })}
                    </h3>
                    {raidPrep.actionChecklist.length === 0 ? (
                      <p class="nrc-text-muted nrc-text-sm">{t("maps.noActionObjs")}</p>
                    ) : (
                      <div class="nrc-checklist-groups">
                        {raidPrep.actionChecklist.map((group) => {
                          const expiry = group.isRepeatable
                            ? formatUnlockCountdown(group.endTimeUnix)
                            : "";
                          const taskObj = !group.isRepeatable
                            ? taskIndex.taskById.get(group.taskId)
                            : undefined;
                          const fork = taskObj
                            ? getChoiceComparisonForTask(taskObj.taskId, choiceForkMap)
                            : null;
                          const derankRisks = taskObj
                            ? collectTaskDerankRisks(
                                taskObj,
                                taskIndex,
                                state.traderStatusById,
                                fork
                              )
                            : [];
                          const hasWarnings = Boolean(fork || derankRisks.length > 0);
                          return (
                            <div
                              key={group.taskId}
                              class={`nrc-checklist-task ${group.isRepeatable ? "is-repeatable" : ""}`}
                            >
                              <div class="nrc-checklist-task-head">
                                <div class="nrc-checklist-task-identity">
                                  {group.isRepeatable ? (
                                    group.traderId ? (
                                      <button
                                        type="button"
                                        class="nrc-link-chip nrc-trader-inline"
                                        onClick={() =>
                                          appStore.openOperationalTask(group.traderId, group.taskId)
                                        }
                                      >
                                        <span
                                          class="nrc-trader-dot"
                                          style={{ backgroundColor: group.traderColor }}
                                        />
                                        <strong>{group.title}</strong>
                                      </button>
                                    ) : (
                                      <span class="nrc-trader-inline">
                                        <span
                                          class="nrc-trader-dot"
                                          style={{ backgroundColor: group.traderColor }}
                                        />
                                        <strong>{group.title}</strong>
                                      </span>
                                    )
                                  ) : (
                                    <button
                                      type="button"
                                      class="nrc-link-btn"
                                      onClick={() => appStore.openTaskDrawer(group.taskId)}
                                    >
                                      <span
                                        class="nrc-trader-dot"
                                        style={{ backgroundColor: group.traderColor }}
                                      />
                                      <strong>{group.title}</strong>
                                    </button>
                                  )}
                                  <span class="nrc-text-muted nrc-text-xs">{group.traderName}</span>
                                  {group.isRepeatable && (
                                    <RepeatableCategoryBadge
                                      category={group.repeatableCategory}
                                      compact
                                    />
                                  )}
                                  {expiry && (
                                    <span class="nrc-delay-pill">
                                      {t("repeatable.expiresIn", { duration: expiry })}
                                    </span>
                                  )}
                                  {(squadSummary.sharedByTaskId.get(group.taskId) ?? []).map(
                                    (mate) => (
                                      <span
                                        key={mate.profileId}
                                        class="nrc-squad-mate-chip"
                                        data-testid="squad-shared-task-chip"
                                        style={{ borderColor: mate.color }}
                                        title={
                                          mate.remainingObjectiveTexts.join(" · ") || undefined
                                        }
                                      >
                                        <span
                                          class="nrc-squad-chip-dot"
                                          style={{ backgroundColor: mate.color }}
                                        />
                                        {mate.isReadyToTurnIn
                                          ? tr(t, "squad.mateReady", "{name} Ready", {
                                              name: mate.nickname,
                                            })
                                          : tr(t, "squad.mateRemaining", "{name} · {count} left", {
                                              name: mate.nickname,
                                              count: formatNumber(mate.remainingCount, locale),
                                            })}
                                      </span>
                                    )
                                  )}
                                </div>
                                <span class="nrc-checklist-task-actions">
                                  <TaskStatusBadge status={group.status} compact />
                                  <span class="nrc-checklist-pin">
                                    <PinTaskButton
                                      taskId={group.taskId}
                                      pinned={pinnedTaskIds.has(group.taskId)}
                                      compact
                                    />
                                  </span>
                                </span>
                              </div>
                              {hasWarnings && (
                                <div class="nrc-task-warning-row">
                                  <ChoiceForkBadge taskId={group.taskId} fork={fork} compact />
                                  <DerankRiskBadge risks={derankRisks} compact />
                                </div>
                              )}
                              <ul class="nrc-checklist-objs">
                                {group.objectives.map((obj) => (
                                  <li key={obj.objectiveId} class="nrc-checklist-obj">
                                    <span class="nrc-tag">
                                      {formatObjectiveTypeLabel(obj.taskType, locale)}
                                    </span>
                                    <div class="nrc-checklist-obj-body">
                                      <span class="nrc-checklist-obj-text">{obj.text}</span>
                                      <div class="nrc-obj-tags">
                                        <RaidConstraintsPills
                                          constraints={obj.raidConstraints}
                                          daytimeFrom={obj.daytimeFrom}
                                          daytimeTo={obj.daytimeTo}
                                        />
                                      </div>
                                    </div>
                                    {obj.required > 1 && (
                                      <span class="nrc-mono nrc-text-muted">
                                        {formatNumber(obj.current, locale)}/
                                        {formatNumber(obj.required, locale)}
                                      </span>
                                    )}
                                  </li>
                                ))}
                              </ul>
                            </div>
                          );
                        })}
                      </div>
                    )}
                  </div>
                  {renderSquadUniqueTasksCard()}
                  {/* Loot / Acquire In Raid */}
                  {totalLootCount > 0 && (
                    <div class="nrc-prep-card">
                      <h3 class="nrc-prep-card-title">
                        {tr(t, "raidPrep.grabInRaid", "Grab In Raid ({count})", {
                          count: totalLootCount,
                        })}
                      </h3>
                      <ul class="nrc-prep-list">
                        {raidPrep.taskItemsToExtract.map((item) => (
                          <li key={`qi-${item.key}`} class="nrc-prep-item">
                            <div class="nrc-prep-item-top">
                              <span class="nrc-prep-item-label">
                                <strong class="nrc-mono">
                                  {formatNumber(item.totalNeeded, locale)}×
                                </strong>{" "}
                                {item.label}{" "}
                                <span class="nrc-tag nrc-tag-kappa">{t("maps.questItemTag")}</span>
                              </span>
                            </div>
                            <div class="nrc-prep-item-tasks">
                              {item.tasks.map((q) => renderPrepTaskChip(q.taskId, q.title))}
                            </div>
                          </li>
                        ))}
                        {firLootItems.map((item) => (
                          <li key={`fir-${item.key}`} class="nrc-prep-item">
                            <div class="nrc-prep-item-top">
                              <span class="nrc-prep-item-label">
                                <strong class="nrc-mono">
                                  {formatNumber(item.totalNeeded, locale)}×
                                </strong>{" "}
                                {item.label} <FirBadge />
                              </span>
                            </div>
                            <div class="nrc-prep-item-tasks">
                              {item.tasks.map((q) => renderPrepTaskChip(q.taskId, q.title))}
                            </div>
                          </li>
                        ))}
                      </ul>
                    </div>
                  )}
                  {hasSynergyOrConflict && (
                    <div class="nrc-prep-card nrc-synergy-card">
                      <h3 class="nrc-prep-card-title">{t("maps.synergiesTitle")}</h3>

                      {raidPrep.daytimeWindows.length > 0 && (
                        <div
                          class={`nrc-time-banner ${raidPrep.hasTimeWindowConflict ? "is-conflict" : ""}`}
                        >
                          <span>
                            {t("maps.timeWindowBanner", {
                              windows: raidPrep.daytimeWindows
                                .map((w) => `${formatHourPad(w.from)}–${formatHourPad(w.to)}`)
                                .join(" · "),
                            })}
                          </span>
                          {raidPrep.hasTimeWindowConflict && (
                            <span class="nrc-warn-text nrc-mono">
                              {t("maps.timeWindowConflictBanner")}
                            </span>
                          )}
                        </div>
                      )}

                      {raidPrep.loadoutConflicts.length > 0 && (
                        <div class="nrc-synergy-list">
                          {raidPrep.loadoutConflicts.map((conflict, idx) => (
                            <div key={`${conflict.kind}-${idx}`} class="nrc-conflict-row">
                              <span class="nrc-tag nrc-tag-derank">{t("maps.conflictBadge")}</span>
                              <span>{conflict.summary}</span>
                            </div>
                          ))}
                        </div>
                      )}

                      {raidPrep.synergyClusters.length > 0 && (
                        <div class="nrc-synergy-list">
                          {raidPrep.synergyClusters.map((cluster) => (
                            <div key={cluster.id} class="nrc-synergy-row">
                              <span class="nrc-tag nrc-tag-synergy">{t("maps.synergyBadge")}</span>
                              <strong>{cluster.summary}</strong>
                              <span class="nrc-text-muted nrc-text-xs">
                                {cluster.taskTitles.join(" · ")}
                              </span>
                            </div>
                          ))}
                        </div>
                      )}
                    </div>
                  )}
                </div>
                {hasRightPrepColumn && (
                  <div class="nrc-raidprep-col nrc-raidprep-col-right">
                    {/* Keys to Bring */}
                    {(raidPrep.requiredKeys.length > 0 ||
                      squadKeyCoverage.teammateOnlyKeysForMap.length > 0) && (
                      <div class="nrc-prep-card">
                        <h3 class="nrc-prep-card-title">
                          {t("keys.title", {
                            count:
                              raidPrep.requiredKeys.length +
                              squadKeyCoverage.teammateOnlyKeysForMap.length,
                          })}
                        </h3>
                        {raidPrep.requiredKeys.length > 0 && (
                          <ul class="nrc-prep-list nrc-keys-list">
                            {raidPrep.requiredKeys.map((req) => {
                              const keyIconUrl = getHandbookIconUrl(
                                handbookByLowerTpl,
                                req.templateId
                              );
                              const keyOffers =
                                req.status === "missing"
                                  ? evaluateTraderOffersForTpls([req.templateId], {
                                      traderOffers: state.meta?.traderOffers,
                                      taskIndex,
                                      statusMaps,
                                      traderStatusById: state.traderStatusById,
                                      inventoryStacks,
                                      cashBalances: state.cashBalances,
                                      localeCode: locale,
                                    })
                                  : [];
                              const statusPill = formatKeyStatusPill(req, t, locale);
                              const needsSquadCover =
                                req.status !== "ready_in_pouch" && req.status !== "ready_carried";
                              const keyCov = needsSquadCover
                                ? squadKeyCoverage.byTplLower.get(
                                    req.templateId.trim().toLowerCase()
                                  )
                                : undefined;

                              return (
                                <li key={req.templateId} class="nrc-prep-item">
                                  <div class="nrc-prep-item-top">
                                    <span class="nrc-prep-item-label">
                                      {keyIconUrl && (
                                        <img
                                          class="nrc-item-icon"
                                          src={keyIconUrl}
                                          alt=""
                                          loading="lazy"
                                          onError={(e) => {
                                            (e.currentTarget as HTMLImageElement).style.display =
                                              "none";
                                          }}
                                        />
                                      )}
                                      <span>{req.label}</span>
                                      {req.room && (
                                        <span class="nrc-text-muted nrc-text-xs">
                                          {" "}
                                          · {req.room}
                                        </span>
                                      )}
                                      {req.optional && (
                                        <span class="nrc-tag">{t("keys.optional")}</span>
                                      )}
                                    </span>
                                    <div class="nrc-tag-row">
                                      {!req.isExhaustedOnly &&
                                        req.remainingUses !== null &&
                                        req.maxUses !== null && (
                                          <span class="nrc-mono nrc-text-xs nrc-text-muted">
                                            {t("keys.usesRemaining", {
                                              remaining: formatNumber(req.remainingUses, locale),
                                              max: formatNumber(req.maxUses, locale),
                                            })}
                                          </span>
                                        )}
                                      <span
                                        class={`nrc-tag nrc-key-status-badge ${statusPill.className}`}
                                      >
                                        {statusPill.text}
                                      </span>
                                      {keyCov && keyCov.coveredInPouchBy.length > 0 && (
                                        <span
                                          class="nrc-tag nrc-squad-key-covered"
                                          data-testid="squad-key-covered-badge"
                                        >
                                          {tr(
                                            t,
                                            "squad.keyCoveredPouch",
                                            "Covered · {names} (Pouch)",
                                            { names: keyCov.coveredInPouchBy.join(", ") }
                                          )}
                                        </span>
                                      )}
                                      {keyCov &&
                                        keyCov.coveredInPouchBy.length === 0 &&
                                        keyCov.inStashBy.length > 0 && (
                                          <span
                                            class="nrc-tag nrc-squad-key-stash"
                                            data-testid="squad-key-stash-badge"
                                          >
                                            {tr(t, "squad.keyInStash", "{names} (Stash)", {
                                              names: keyCov.inStashBy.join(", "),
                                            })}
                                          </span>
                                        )}
                                    </div>
                                  </div>
                                  <div class="nrc-prep-item-tasks">
                                    {req.tasks.map((q) => renderPrepTaskChip(q.taskId, q.title))}
                                  </div>
                                  {keyOffers.length > 0 && (
                                    <div class="nrc-prep-item-offers">
                                      <TraderOffersBadge
                                        offers={keyOffers}
                                        cashBalances={state.cashBalances}
                                        compact
                                      />
                                    </div>
                                  )}
                                </li>
                              );
                            })}
                          </ul>
                        )}
                        {renderTeammateOnlyKeysSection()}
                      </div>
                    )}

                    {/* Bring Into Raid */}
                    {packItems.length > 0 && (
                      <div class="nrc-prep-card">
                        <h3 class="nrc-prep-card-title">
                          {tr(t, "raidPrep.packBeforeRaid", "Pack Before Raid ({count})", {
                            count: packItems.length,
                          })}
                        </h3>
                        <ul class="nrc-prep-list">
                          {packItems.map((item) => {
                            const itemIconUrl = getHandbookIconUrl(handbookByLowerTpl, item.tpl);
                            const itemOffers = item.tpl
                              ? evaluateTraderOffersForTpls([item.tpl], {
                                  traderOffers: state.meta?.traderOffers,
                                  taskIndex,
                                  statusMaps,
                                  traderStatusById: state.traderStatusById,
                                  inventoryStacks,
                                  cashBalances: state.cashBalances,
                                  localeCode: locale,
                                })
                              : [];
                            return (
                              <li key={item.key} class="nrc-prep-item">
                                <div class="nrc-prep-item-top">
                                  <span class="nrc-prep-item-label">
                                    {itemIconUrl && (
                                      <img
                                        class="nrc-item-icon"
                                        src={itemIconUrl}
                                        alt=""
                                        loading="lazy"
                                        onError={(e) => {
                                          (e.currentTarget as HTMLImageElement).style.display =
                                            "none";
                                        }}
                                      />
                                    )}
                                    <strong class="nrc-mono">
                                      {formatNumber(item.totalNeeded, locale)}×
                                    </strong>{" "}
                                    {item.label}
                                    {item.isSpecialItem && (
                                      <span class="nrc-tag nrc-tag-event is-event">
                                        {t("event.special")}
                                      </span>
                                    )}
                                  </span>
                                  {item.tpl && (
                                    <span
                                      class={`nrc-mono nrc-text-xs ${item.inStashCount >= item.totalNeeded ? "nrc-ok-text" : "nrc-warn-text"}`}
                                    >
                                      {t("maps.stashCount", {
                                        count: formatNumber(item.inStashCount, locale),
                                      })}
                                    </span>
                                  )}
                                </div>
                                <div class="nrc-prep-item-tasks">
                                  {item.tasks.map((q) =>
                                    renderPrepTaskChip(
                                      q.taskId,
                                      `${q.title} (${formatNumber(q.count, locale)}×)`
                                    )
                                  )}
                                </div>
                                {itemOffers.length > 0 && (
                                  <div class="nrc-prep-item-offers">
                                    <TraderOffersBadge
                                      offers={itemOffers}
                                      cashBalances={state.cashBalances}
                                      compact
                                    />
                                  </div>
                                )}
                              </li>
                            );
                          })}
                        </ul>
                      </div>
                    )}

                    {/* Required Gear & Weapons / Loadout Rules */}
                    {gearRules.length > 0 && (
                      <div class="nrc-prep-card">
                        <h3 class="nrc-prep-card-title">
                          {t("maps.requiredGear", { count: gearRules.length })}
                        </h3>
                        <ul class="nrc-prep-list">
                          {gearRules.map((req, idx) => (
                            <li key={`${req.kind}-${idx}`} class="nrc-prep-item">
                              <div class="nrc-prep-item-top">
                                <span class="nrc-prep-item-label">
                                  <span class="nrc-tag">{constraintKindLabel(req.kind)}</span>{" "}
                                  <span>{req.summary}</span>
                                </span>
                              </div>
                              <div class="nrc-prep-item-tasks">
                                {req.tasks.map((q) => renderPrepTaskChip(q.taskId, q.title))}
                              </div>
                            </li>
                          ))}
                        </ul>
                      </div>
                    )}
                  </div>
                )}
              </div>
            );
          })()
        )}
      </div>
    </section>
  );
}
