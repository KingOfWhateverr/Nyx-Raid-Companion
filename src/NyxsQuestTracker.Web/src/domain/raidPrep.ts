import type {
  MapExfilDto,
  MapRefDto,
  OwnedKeyStatusDto,
  QuestBranchDto,
  QuestConditionNodeDto,
  QuestItemRequirementDto,
  QuestKeyRequirementDto,
  QuestRaidConstraintsDto,
  QuestWeaponAssemblyRequirementDto,
  RepeatableQuestDto,
  RequiredItemInventoryStackDto,
} from "../types/api";
import { ObjectiveProgressState, type QuestStatus } from "../types/api";
import {
  type BuiltQuestIndex,
  extractMapIdsFromRef,
  flattenObjectives,
  getQuestDisplayTitle,
  getQuestStatus,
  isNonRaidMapId,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
  normalizeMapBucketId,
  resolveBtrActiveFamilyMember,
} from "./questIndex";

export interface RaidPrepBringItem {
  key: string;
  tpl: string | null;
  label: string;
  totalNeeded: number;
  inStashCount: number;
  firInStashCount: number;
  isSpecialItem: boolean;
  isExfilFee?: boolean;
  note?: string | null;
  exfilNames?: string[];
  sourceQuestIds?: string[];
  sourceQuestTitles?: string[];
  quests: Array<{
    questId: string;
    title: string;
    traderName: string;
    count: number;
  }>;
}

export interface RaidPrepExfilRequirement {
  key: string;
  exitName: string;
  displayName: string;
  passageRequirement: string;
  requiredItemTpl: string | null;
  requiredItemLabel: string | null;
  requiredItemCount: number;
  requiredSlot: string | null;
  requirementTip: string | null;
  isPaidVex: boolean;
  isTransit: boolean;
  questIds: string[];
  questTitles: string[];
  objectiveSummaries: string[];
}

export interface RaidPrepExtractItem {
  key: string;
  label: string;
  totalNeeded: number;
  quests: Array<{
    questId: string;
    title: string;
    traderName: string;
    objectiveText: string;
  }>;
}

export interface RaidPrepObjectiveAction {
  objectiveId: string;
  conditionId: string;
  questType: string;
  text: string;
  state: ObjectiveProgressState;
  current: number;
  required: number;
  percent: number;
  daytimeFrom?: number | null;
  daytimeTo?: number | null;
  raidConstraints?: QuestRaidConstraintsDto | null;
}

export interface RaidPrepQuestActionGroup {
  questId: string;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: QuestStatus;
  objectives: RaidPrepObjectiveAction[];
  isRepeatable?: boolean;
  repeatableCategory?: string;
  endTimeUnix?: number | null;
  isPinned?: boolean;
}

export type RaidPrepLegacyConstraintKind = "Weapon" | "Key" | "Special Item";
export type RaidPrepConstraintKind = RaidPrepLegacyConstraintKind | "Equipment";

export interface RaidPrepConstraint {
  kind: RaidPrepConstraintKind;
  summary: string;
  quests: Array<{ questId: string; title: string }>;
}

export interface RaidPrepLegacyConstraint {
  kind: RaidPrepLegacyConstraintKind;
  summary: string;
  quests: Array<{ questId: string; title: string }>;
}

export interface RaidPrepDaytimeWindow {
  from: number;
  to: number;
  quests: Array<{ questId: string; title: string }>;
}

export interface MapSynergyCluster {
  id: string;
  kind: "kills" | "night" | "zone";
  summary: string;
  questIds: string[];
  questTitles: string[];
}

export interface MapLoadoutConflict {
  kind: "weapon_conflict" | "time_conflict";
  summary: string;
  questIds: string[];
}

export interface MapSynergyAnalysis {
  clusters: MapSynergyCluster[];
  conflicts: MapLoadoutConflict[];
}

export type RaidPrepKeyStatus = "ready_in_pouch" | "in_stash" | "missing";

export interface RaidPrepKeyRequirement {
  templateId: string;
  label: string;
  room: string;
  optional: boolean;
  status: RaidPrepKeyStatus;
  inPouchCount: number;
  inStashCount: number;
  carriedCount: number;
  remainingUses: number | null;
  maxUses: number | null;
  quests: Array<{
    questId: string;
    title: string;
    traderName: string;
  }>;
}

export interface RaidPrepSummary {
  mapId: string;
  mapName: string;
  questCount: number;
  repeatableQuestCount: number;
  bringIntoRaid: RaidPrepBringItem[];
  requiredKeys: RaidPrepKeyRequirement[];
  questItemsToExtract: RaidPrepExtractItem[];
  actionChecklist: RaidPrepQuestActionGroup[];
  specialConstraints: RaidPrepLegacyConstraint[];
  loadoutRequirements: RaidPrepConstraint[];
  daytimeWindows: RaidPrepDaytimeWindow[];
  hasTimeWindowConflict: boolean;
  synergyClusters: MapSynergyCluster[];
  loadoutConflicts: MapLoadoutConflict[];
  exfilRequirements: RaidPrepExfilRequirement[];
}

export interface RaidPrepOptions {
  includeAvailable?: boolean;
  pinnedOnly?: boolean;
  pinnedQuestIds?: ReadonlySet<string>;
  repeatableQuests?: readonly RepeatableQuestDto[];
  mapExfils?: readonly MapExfilDto[] | null;
  ownedKeys?: readonly OwnedKeyStatusDto[];
}

export interface RecommendedMapScore {
  mapId: string;
  mapName: string;
  bannerUrl: string | null;
  score: number;
  activeQuestCount: number;
  activeObjectiveCount: number;
  availableQuestCount: number;
  kappaQuestCount: number;
  pinnedQuestCount: number;
  repeatableQuestCount: number;
  synergyCount: number;
  hasConflict: boolean;
  reasons: string[];
}

const BRING_OR_PLANT_TYPES = new Set([
  "placebeacon",
  "leaveitematlocation",
  "placeitem",
  "launchflare",
]);

const FIND_OR_EXTRACT_TYPES = new Set([
  "finditem",
  "collectitem",
  "handoveritem",
  "itemhandover",
  "itemdelivery",
]);

const KILL_OBJECTIVE_TYPES = new Set(["kill", "kills", "elimination"]);

const ZONE_PATTERNS: Array<{ id: string; label: string; pattern: RegExp }> = [
  { id: "dorms", label: "Dorms", pattern: /\bdorms?\b/i },
  { id: "health-resort", label: "Health Resort", pattern: /\b(?:health\s+)?resort\b/i },
  { id: "sawmill", label: "Sawmill", pattern: /\b(?:sawmill|lumber\s*(?:mill|yard))\b/i },
  { id: "stronghold", label: "Stronghold", pattern: /\b(?:stronghold|fortress)\b/i },
  { id: "crackhouse", label: "Crackhouse", pattern: /\bcrack\s*house\b/i },
  { id: "new-gas", label: "New Gas Station", pattern: /\bnew\s+gas\b/i },
  { id: "old-gas", label: "Old Gas Station", pattern: /\bold\s+gas\b/i },
  { id: "big-red", label: "Big Red / Tarcone", pattern: /\b(?:big\s+red|tarcone)\b/i },
  { id: "ultra", label: "ULTRA Mall", pattern: /\bultra\b/i },
  { id: "oli", label: "OLI", pattern: /\boli\b/i },
  { id: "idea", label: "IDEA", pattern: /\bidea\b/i },
  { id: "goshan", label: "Goshan", pattern: /\bgoshan\b/i },
  { id: "kiba", label: "KIBA", pattern: /\bkiba\b/i },
  { id: "power-station", label: "Power Station", pattern: /\bpower\s+station\b/i },
  { id: "water-treatment", label: "Water Treatment", pattern: /\bwater\s+treatment\b/i },
  { id: "chalet", label: "Chalet", pattern: /\bchalets?\b/i },
  { id: "pier", label: "Pier", pattern: /\bpier\b/i },
  { id: "cottages", label: "Cottages", pattern: /\bcottages?\b/i },
  { id: "weather-station", label: "Weather Station", pattern: /\bweather\s+station\b/i },
  { id: "radar", label: "Radar / Dome", pattern: /\b(?:radar|dome)\b/i },
  { id: "bunker", label: "Command Bunker", pattern: /\bbunkers?\b/i },
  { id: "train-yard", label: "Train Yard", pattern: /\btrain\s*(?:yard|depot|station)\b/i },
  { id: "lexos", label: "LexOs", pattern: /\blex[ou]s\b/i },
  { id: "concordia", label: "Concordia", pattern: /\bconcordia\b/i },
  { id: "pinewood", label: "Pinewood", pattern: /\bpinewood\b/i },
  { id: "terragroup", label: "TerraGroup", pattern: /\bterragroup\b/i },
  { id: "office", label: "Office", pattern: /\boffice\b/i },
  { id: "lighthouse", label: "Lighthouse", pattern: /\blighthouse\b/i },
  { id: "usecs-camp", label: "USEC Camp", pattern: /\busec\s+camp\b/i },
  { id: "emercom", label: "EMERCOM", pattern: /\bemercom\b/i },
];

export function objectiveMatchesMap(
  map: MapRefDto | null | undefined,
  normalizedMapId: string
): boolean {
  const ids = extractMapIdsFromRef(map);
  for (const id of ids) {
    if (id.toLowerCase() === normalizedMapId.toLowerCase()) {
      return true;
    }
  }
  return false;
}

function resolveItemLabel(req: QuestItemRequirementDto): string {
  const labels = (req.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean);
  if (labels.length > 0) {
    return Array.from(new Set(labels)).join(" / ");
  }
  const tpls = (req.targetItemTpls ?? []).map((t) => t.trim()).filter(Boolean);
  if (tpls.length > 0) {
    return Array.from(new Set(tpls)).join(" / ");
  }
  return "";
}

function mentionsKeyOrKeycard(text: string | null | undefined): boolean {
  if (!text) return false;
  return /\b(keys?|keycards?)\b/i.test(text);
}

function isObjectiveComplete(
  questId: string,
  obj: QuestConditionNodeDto,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const live = statusMaps?.objectiveById.get(obj.objectiveId);
  if (live?.state === ObjectiveProgressState.Complete) {
    return true;
  }
  const completedSet = statusMaps?.completedConditionIdsByQuestId.get(questId);
  if (obj.conditionId && completedSet?.has(obj.conditionId)) {
    return true;
  }
  return false;
}

function buildStashLookup(
  stacks: readonly RequiredItemInventoryStackDto[] | null | undefined
): Map<string, { total: number; fir: number }> {
  const map = new Map<string, { total: number; fir: number }>();
  for (const stack of stacks ?? []) {
    const tpl = stack.templateId?.trim().toLowerCase();
    if (!tpl || stack.count <= 0) continue;
    const entry = map.get(tpl) ?? { total: 0, fir: 0 };
    entry.total += stack.count;
    if (stack.foundInRaid) {
      entry.fir += stack.count;
    }
    map.set(tpl, entry);
  }
  return map;
}

function isQuestIncludedForRaidPrep(
  quest: QuestBranchDto,
  status: QuestStatus,
  includeAvailable: boolean,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  // Collapse unresolved BTR variant families so identical routes aren't duplicated
  const btrFamily = index.btrFamilyByQuestId.get(quest.questId);
  if (btrFamily) {
    const activeMember = resolveBtrActiveFamilyMember(btrFamily, statusMaps);
    if (activeMember) {
      if (quest.questId !== activeMember) return false;
    } else if (quest.questId !== btrFamily.summaryQuestId) {
      return false;
    }
  }

  if (isQuestActiveStatus(status)) {
    return true;
  }
  if (includeAvailable && isQuestAvailableStatus(status)) {
    return true;
  }
  return false;
}

function normalizeHour(hour: number): number {
  const mod = hour % 24;
  return mod < 0 ? mod + 24 : mod;
}

function toDaytimeIntervals(from: number, to: number): Array<[number, number]> {
  const start = normalizeHour(from);
  const end = to === 24 ? 24 : normalizeHour(to);
  if (start === end) {
    return [[0, 24]];
  }
  if (start < end) {
    return [[start, end]];
  }
  const intervals: Array<[number, number]> = [[start, 24]];
  if (end > 0) {
    intervals.push([0, end]);
  }
  return intervals;
}

function daytimeWindowsOverlap(aFrom: number, aTo: number, bFrom: number, bTo: number): boolean {
  const aIntervals = toDaytimeIntervals(aFrom, aTo);
  const bIntervals = toDaytimeIntervals(bFrom, bTo);
  for (const [s1, e1] of aIntervals) {
    for (const [s2, e2] of bIntervals) {
      if (Math.min(e1, e2) > Math.max(s1, s2)) {
        return true;
      }
    }
  }
  return false;
}

function formatHourRange(from: number, to: number): string {
  const pad = (n: number) => `${String(normalizeHour(n)).padStart(2, "0")}:00`;
  return `${pad(from)}-${pad(to)}`;
}

function isNightWindow(from: number | null | undefined, to: number | null | undefined): boolean {
  if (from === null || from === undefined || to === null || to === undefined) {
    return false;
  }
  // Overlaps core Tarkov night hours [22:00..05:00] while excluding broad full-day windows
  const intervals = toDaytimeIntervals(from, to);
  const totalHours = intervals.reduce((sum, [s, e]) => sum + (e - s), 0);
  if (totalHours >= 18) {
    return false;
  }
  return daytimeWindowsOverlap(from, to, 22, 5);
}

function extractDaytimePair(
  rc: QuestRaidConstraintsDto | null | undefined
): { from: number; to: number } | null {
  if (!rc) return null;
  const hasFrom = typeof rc.daytimeFrom === "number" && Number.isFinite(rc.daytimeFrom);
  const hasTo = typeof rc.daytimeTo === "number" && Number.isFinite(rc.daytimeTo);
  if (!hasFrom && !hasTo) return null;
  const from = hasFrom ? (rc.daytimeFrom as number) : 0;
  const to = hasTo ? (rc.daytimeTo as number) : 0;
  if (from === 0 && to === 0) return null;
  return { from, to };
}

function classifyKillTarget(text: string): { key: string; label: string } {
  if (
    /\b(reshala|killa|tagilla|sanitar|shturman|glukhar|kaban|kollontay|knight|big pipe|birdeye|zryachiy|partisan|boss(?:es)?)\b/i.test(
      text
    )
  ) {
    return { key: "boss", label: "Boss eliminations" };
  }
  if (/\b(pmcs?|usec|bear|operatives)\b/i.test(text)) {
    return { key: "pmc", label: "PMC eliminations" };
  }
  if (/\bscavs?\b/i.test(text)) {
    return { key: "scav", label: "Scav eliminations" };
  }
  return { key: "any", label: "Any-target eliminations" };
}

export function summarizeConstraintGroups(
  groups: readonly (readonly string[])[],
  maxOptions = 3
): string {
  if (groups.length === 0) {
    return "";
  }

  const options: string[] = [];
  const seenOuter = new Set<string>();

  for (const group of groups) {
    const innerItems: string[] = [];
    const seenInner = new Set<string>();
    for (const rawItem of group) {
      const trimmed = rawItem.trim();
      if (!trimmed) continue;
      const innerKey = trimmed.toLowerCase();
      if (seenInner.has(innerKey)) continue;
      seenInner.add(innerKey);
      innerItems.push(trimmed);
    }

    if (innerItems.length === 0) continue;
    const combo = innerItems.join(" + ");
    const outerKey = combo.toLowerCase();
    if (seenOuter.has(outerKey)) continue;
    seenOuter.add(outerKey);
    options.push(combo);
  }

  if (options.length === 0) {
    return "";
  }

  const limit = Number.isFinite(maxOptions) ? Math.max(1, Math.floor(maxOptions)) : 3;
  if (options.length <= limit) {
    return options.join(" / ");
  }

  const remaining = options.length - limit;
  return `${options.slice(0, limit).join(" / ")} (+${remaining})`;
}

function getAllowedWeaponKeys(rc: QuestRaidConstraintsDto | null | undefined): {
  keys: Set<string>;
  label: string;
} | null {
  if (!rc) return null;
  const tpls = (rc.weaponTpls ?? []).map((t) => t.trim().toLowerCase()).filter(Boolean);
  const labels = (rc.weaponLabels ?? []).map((l) => l.trim()).filter(Boolean);
  if (tpls.length > 0) {
    return {
      keys: new Set(tpls),
      label: labels.length > 0 ? labels.join(" / ") : tpls.join(" / "),
    };
  }
  if (labels.length > 0) {
    return {
      keys: new Set(labels.map((l) => l.toLowerCase())),
      label: labels.join(" / "),
    };
  }
  return null;
}

export function detectMapSynergies(
  actionChecklist: readonly RaidPrepQuestActionGroup[],
  objectiveNodesById?: ReadonlyMap<string, QuestConditionNodeDto>
): MapSynergyAnalysis {
  const killBuckets = new Map<string, { label: string; quests: Map<string, string> }>();
  const nightQuests = new Map<string, string>();
  const zoneBuckets = new Map<string, { label: string; quests: Map<string, string> }>();

  const questWindows = new Map<
    string,
    { title: string; windows: Array<{ from: number; to: number }> }
  >();
  const questWeaponSets = new Map<
    string,
    { title: string; sets: Array<{ keys: Set<string>; label: string }> }
  >();

  for (const group of actionChecklist) {
    for (const obj of group.objectives) {
      const node = objectiveNodesById?.get(obj.objectiveId);
      const rc = obj.raidConstraints ?? node?.raidConstraints ?? null;
      const text = obj.text || node?.conditionText || "";
      const qType = obj.questType.trim().toLowerCase();

      if (KILL_OBJECTIVE_TYPES.has(qType)) {
        const target = classifyKillTarget(text);
        let bucket = killBuckets.get(target.key);
        if (!bucket) {
          bucket = { label: target.label, quests: new Map() };
          killBuckets.set(target.key, bucket);
        }
        bucket.quests.set(group.questId, group.title);

        const weaponSet = getAllowedWeaponKeys(rc);
        if (weaponSet) {
          let entry = questWeaponSets.get(group.questId);
          if (!entry) {
            entry = { title: group.title, sets: [] };
            questWeaponSets.set(group.questId, entry);
          }
          entry.sets.push(weaponSet);
        }
      }

      const daytime =
        obj.daytimeFrom !== null &&
        obj.daytimeFrom !== undefined &&
        obj.daytimeTo !== null &&
        obj.daytimeTo !== undefined
          ? { from: obj.daytimeFrom, to: obj.daytimeTo }
          : extractDaytimePair(rc);

      if (daytime) {
        let winEntry = questWindows.get(group.questId);
        if (!winEntry) {
          winEntry = { title: group.title, windows: [] };
          questWindows.set(group.questId, winEntry);
        }
        winEntry.windows.push(daytime);
      }

      if (
        (daytime && isNightWindow(daytime.from, daytime.to)) ||
        /\b(at night|nighttime|night\s+raid|22:00|23:00)\b/i.test(text)
      ) {
        nightQuests.set(group.questId, group.title);
      }

      for (const zone of ZONE_PATTERNS) {
        if (zone.pattern.test(text)) {
          let bucket = zoneBuckets.get(zone.id);
          if (!bucket) {
            bucket = { label: zone.label, quests: new Map() };
            zoneBuckets.set(zone.id, bucket);
          }
          bucket.quests.set(group.questId, group.title);
        }
      }
    }
  }

  const clusters: MapSynergyCluster[] = [];

  for (const [key, bucket] of killBuckets.entries()) {
    if (bucket.quests.size < 2) continue;
    const questIds = Array.from(bucket.quests.keys());
    const questTitles = Array.from(bucket.quests.values());
    clusters.push({
      id: `kills:${key}`,
      kind: "kills",
      summary: `${bucket.label} (${questIds.length} quests)`,
      questIds,
      questTitles,
    });
  }

  if (nightQuests.size >= 2) {
    const questIds = Array.from(nightQuests.keys());
    const questTitles = Array.from(nightQuests.values());
    clusters.push({
      id: "night:window",
      kind: "night",
      summary: `Night raid window (${questIds.length} quests)`,
      questIds,
      questTitles,
    });
  }

  for (const [zoneId, bucket] of zoneBuckets.entries()) {
    if (bucket.quests.size < 2) continue;
    const questIds = Array.from(bucket.quests.keys());
    const questTitles = Array.from(bucket.quests.values());
    clusters.push({
      id: `zone:${zoneId}`,
      kind: "zone",
      summary: `${bucket.label} (${questIds.length} quests)`,
      questIds,
      questTitles,
    });
  }

  const conflicts: MapLoadoutConflict[] = [];

  // Time window conflict check across distinct quests
  const windowEntries = Array.from(questWindows.entries());
  const timeConflictQuestIds = new Set<string>();
  const timeWindowSummaries = new Set<string>();
  for (let i = 0; i < windowEntries.length; i++) {
    for (let j = i + 1; j < windowEntries.length; j++) {
      const [qidA, entryA] = windowEntries[i];
      const [qidB, entryB] = windowEntries[j];
      for (const wA of entryA.windows) {
        for (const wB of entryB.windows) {
          if (!daytimeWindowsOverlap(wA.from, wA.to, wB.from, wB.to)) {
            timeConflictQuestIds.add(qidA);
            timeConflictQuestIds.add(qidB);
            timeWindowSummaries.add(formatHourRange(wA.from, wA.to));
            timeWindowSummaries.add(formatHourRange(wB.from, wB.to));
          }
        }
      }
    }
  }
  if (timeConflictQuestIds.size >= 2) {
    conflicts.push({
      kind: "time_conflict",
      summary: `Incompatible raid time windows (${Array.from(timeWindowSummaries).join(" vs ")})`,
      questIds: Array.from(timeConflictQuestIds),
    });
  }

  // Mutually exclusive weapon requirement conflict check across distinct quests
  const weaponEntries = Array.from(questWeaponSets.entries());
  const weaponConflictQuestIds = new Set<string>();
  const weaponConflictLabels = new Set<string>();
  for (let i = 0; i < weaponEntries.length; i++) {
    for (let j = i + 1; j < weaponEntries.length; j++) {
      const [qidA, entryA] = weaponEntries[i];
      const [qidB, entryB] = weaponEntries[j];
      for (const sA of entryA.sets) {
        for (const sB of entryB.sets) {
          let intersects = false;
          for (const k of sA.keys) {
            if (sB.keys.has(k)) {
              intersects = true;
              break;
            }
          }
          if (!intersects) {
            weaponConflictQuestIds.add(qidA);
            weaponConflictQuestIds.add(qidB);
            weaponConflictLabels.add(sA.label);
            weaponConflictLabels.add(sB.label);
          }
        }
      }
    }
  }
  if (weaponConflictQuestIds.size >= 2) {
    conflicts.push({
      kind: "weapon_conflict",
      summary: `Mutually exclusive weapons (${Array.from(weaponConflictLabels).slice(0, 4).join(" vs ")})`,
      questIds: Array.from(weaponConflictQuestIds),
    });
  }

  return { clusters, conflicts };
}

interface NormalizedPrepObjective {
  objectiveId: string;
  conditionId: string;
  questType: string;
  conditionText: string;
  exitName?: string | null;
  requiredCount: number | null;
  requiredItems: QuestItemRequirementDto[] | null;
  weaponAssembly: QuestWeaponAssemblyRequirementDto | null;
  raidConstraints: QuestRaidConstraintsDto | null;
  currentCount: number;
  requiredProgressCount: number;
  percent: number;
  state: ObjectiveProgressState;
  remainingQuantity: number | null;
}

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const DOLLARS_TPL = "5696686a4bdc2da3298b456a";
const EUROS_TPL = "569668774bdc2da2298b4568";

function resolveExfilItemLabel(
  tpl: string | null | undefined,
  explicitLabel: string | null | undefined
): string | null {
  const trimmed = explicitLabel?.trim();
  if (trimmed) return trimmed;
  const norm = tpl?.trim().toLowerCase();
  if (!norm) return null;
  if (norm === ROUBLES_TPL) return "Roubles";
  if (norm === DOLLARS_TPL) return "Dollars";
  if (norm === EUROS_TPL) return "Euros";
  return tpl?.trim() || null;
}

function isVexExitName(exitName: string, displayName: string): boolean {
  return /v-?ex|pp\s*exfil|e7_car|vehicle/i.test(`${exitName} ${displayName}`);
}

interface ExfilAccumulator {
  key: string;
  exitName: string;
  displayName: string;
  passageRequirement: string;
  requiredItemTpl: string | null;
  requiredItemLabel: string | null;
  requiredItemCount: number;
  requiredSlot: string | null;
  requirementTip: string | null;
  isPaidVex: boolean;
  isTransit: boolean;
  questIds: string[];
  questIdSet: Set<string>;
  questTitles: string[];
  objectiveSummaries: string[];
  objectiveSummarySet: Set<string>;
}

function mergeExfilEntry(
  accMap: Map<string, ExfilAccumulator>,
  entry: Omit<
    ExfilAccumulator,
    "questIds" | "questIdSet" | "questTitles" | "objectiveSummaries" | "objectiveSummarySet"
  >,
  questId: string,
  questTitle: string,
  objectiveSummary: string
): void {
  let acc = accMap.get(entry.key);
  if (!acc) {
    acc = {
      ...entry,
      questIds: [],
      questIdSet: new Set(),
      questTitles: [],
      objectiveSummaries: [],
      objectiveSummarySet: new Set(),
    };
    accMap.set(entry.key, acc);
  }
  if (questId && !acc.questIdSet.has(questId)) {
    acc.questIdSet.add(questId);
    acc.questIds.push(questId);
    acc.questTitles.push(questTitle);
  }
  const cleanSummary = objectiveSummary.trim();
  if (cleanSummary) {
    const summaryKey = cleanSummary.toLowerCase();
    if (!acc.objectiveSummarySet.has(summaryKey)) {
      acc.objectiveSummarySet.add(summaryKey);
      acc.objectiveSummaries.push(cleanSummary);
    }
  }
}

function buildEntryFromMapExfil(
  exfil: MapExfilDto,
  isTransitHint: boolean
): Omit<
  ExfilAccumulator,
  "questIds" | "questIdSet" | "questTitles" | "objectiveSummaries" | "objectiveSummarySet"
> {
  const exitName = exfil.exitName.trim();
  const displayName = exfil.displayName?.trim() || exitName;
  const passageRequirement =
    exfil.passageRequirement?.trim() || (isTransitHint ? "Transit" : "None");
  const requiredItemTpl = exfil.requiredItemTpl?.trim() || null;
  const requiredItemCount = Math.max(0, exfil.requiredItemCount ?? 0);
  const requiredItemLabel = resolveExfilItemLabel(requiredItemTpl, exfil.requiredItemLabel);
  const passageLower = passageRequirement.toLowerCase();
  const isPaidVex =
    (passageLower === "transferitem" && Boolean(requiredItemTpl) && requiredItemCount > 0) ||
    isVexExitName(exitName, displayName);
  const isTransit = passageLower === "transit" || isTransitHint;

  return {
    key: `exfil:${exitName.toLowerCase()}`,
    exitName,
    displayName,
    passageRequirement,
    requiredItemTpl,
    requiredItemLabel,
    requiredItemCount,
    requiredSlot: exfil.requiredSlot?.trim() || null,
    requirementTip: exfil.requirementTip?.trim() || null,
    isPaidVex,
    isTransit,
  };
}

function accumulateObjectiveExfilRequirements(
  obj: {
    questType: string;
    conditionText: string;
    exitName?: string | null;
  },
  questId: string,
  questTitle: string,
  mapExfils: readonly MapExfilDto[],
  accMap: Map<string, ExfilAccumulator>
): void {
  const rawExitName = obj.exitName?.trim() ?? "";
  const qType = obj.questType.trim().toLowerCase();
  const text = obj.conditionText.trim();
  const isTransit = qType === "transit" || /\btransit to\b|\buse the transit\b/i.test(text);

  // 1. Direct exitName match against mapExfils (or fallback synthesis)
  if (rawExitName) {
    const exitLower = rawExitName.toLowerCase();
    const matched =
      mapExfils.find((e) => e.exitName.trim().toLowerCase() === exitLower) ??
      mapExfils.find((e) => e.displayName?.trim().toLowerCase() === exitLower);

    if (matched) {
      mergeExfilEntry(
        accMap,
        buildEntryFromMapExfil(matched, isTransit),
        questId,
        questTitle,
        text
      );
    } else {
      mergeExfilEntry(
        accMap,
        {
          key: `${isTransit ? "transit" : "exit"}:${exitLower}`,
          exitName: rawExitName,
          displayName: rawExitName,
          passageRequirement: isTransit ? "Transit" : "None",
          requiredItemTpl: null,
          requiredItemLabel: null,
          requiredItemCount: 0,
          requiredSlot: null,
          requirementTip: null,
          isPaidVex: isVexExitName(rawExitName, ""),
          isTransit,
        },
        questId,
        questTitle,
        text
      );
    }
    return;
  }

  // 2. Heuristic for vehicle extraction objectives when exitName is absent or null
  const isExtractLike =
    qType === "extract" ||
    qType === "exitstatus" ||
    qType === "exitname" ||
    qType === "pmcextraction" ||
    /extract|vehicle|v-?ex|taxi/i.test(text);
  const mentionsVehicle = /vehicle|v-?ex|paid vehicle|taxi/i.test(text);

  if (isExtractLike && mentionsVehicle) {
    const matchedVex = mapExfils.filter(
      (e) =>
        e.eligibleForPmc !== false &&
        (e.passageRequirement?.trim().toLowerCase() === "transferitem" ||
          /v-?ex|pp\s*exfil|e7_car/i.test(e.exitName) ||
          /v-?ex/i.test(e.displayName ?? ""))
    );
    for (const exfil of matchedVex) {
      mergeExfilEntry(accMap, buildEntryFromMapExfil(exfil, false), questId, questTitle, text);
    }
    if (matchedVex.length > 0) {
      return;
    }
  }

  // 3. Transit objectives without exitName
  if (isTransit) {
    const targetMatch =
      /\btransit(?:\s+from\s+.+?)?\s+to\s+([A-Za-z0-9][A-Za-z0-9\s'-]{1,40}?)(?:[.,;]|$)/i.exec(
        text
      );
    const targetLabel = targetMatch?.[1]?.trim();
    const exitName = targetLabel || text || "Transit";
    const displayName = targetLabel ? `Transit to ${targetLabel}` : exitName;
    const key = `transit:${exitName.toLowerCase()}`;

    mergeExfilEntry(
      accMap,
      {
        key,
        exitName,
        displayName,
        passageRequirement: "Transit",
        requiredItemTpl: null,
        requiredItemLabel: null,
        requiredItemCount: 0,
        requiredSlot: null,
        requirementTip: null,
        isPaidVex: false,
        isTransit: true,
      },
      questId,
      questTitle,
      text
    );
  }
}

function finalizeExfilRequirements(
  accMap: Map<string, ExfilAccumulator>
): RaidPrepExfilRequirement[] {
  return Array.from(accMap.values())
    .map((acc) => ({
      key: acc.key,
      exitName: acc.exitName,
      displayName: acc.displayName,
      passageRequirement: acc.passageRequirement,
      requiredItemTpl: acc.requiredItemTpl,
      requiredItemLabel: acc.requiredItemLabel,
      requiredItemCount: acc.requiredItemCount,
      requiredSlot: acc.requiredSlot,
      requirementTip: acc.requirementTip,
      isPaidVex: acc.isPaidVex,
      isTransit: acc.isTransit,
      questIds: acc.questIds,
      questTitles: acc.questTitles,
      objectiveSummaries: acc.objectiveSummaries,
    }))
    .sort((a, b) => {
      if (a.isPaidVex !== b.isPaidVex) return a.isPaidVex ? -1 : 1;
      if (a.isTransit !== b.isTransit) return a.isTransit ? -1 : 1;
      return a.displayName.localeCompare(b.displayName);
    });
}

export function collectMapExfilRequirements(
  mapId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepExfilRequirement[] {
  const normalizedMap = normalizeMapBucketId(mapId);
  if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
    return [];
  }

  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedQuestIds = options.pinnedQuestIds;
  const mapMeta = index.mapById.get(normalizedMap);
  const mapExfils = options.mapExfils ?? mapMeta?.exfils ?? [];
  const accMap = new Map<string, ExfilAccumulator>();

  for (const quest of index.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestIncludedForRaidPrep(quest, status, includeAvailable, index, statusMaps)) {
      continue;
    }
    if (pinnedOnly && !pinnedQuestIds?.has(quest.questId)) {
      continue;
    }

    const title = getQuestDisplayTitle(quest);
    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);

    for (const { node: obj, isLeaf } of flat) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) continue;
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) continue;
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.exitName) {
        continue;
      }
      accumulateObjectiveExfilRequirements(
        {
          questType: obj.questType ?? "",
          conditionText: obj.conditionText ?? "",
          exitName: obj.exitName ?? null,
        },
        quest.questId,
        title,
        mapExfils,
        accMap
      );
    }
  }

  for (const rq of options.repeatableQuests ?? []) {
    const isIncludedStatus =
      isQuestActiveStatus(rq.status) || (includeAvailable && isQuestAvailableStatus(rq.status));
    if (!isIncludedStatus) continue;
    if (pinnedOnly && !pinnedQuestIds?.has(rq.questId)) continue;

    for (const obj of rq.objectives) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) continue;
      if (obj.state === ObjectiveProgressState.Complete) continue;
      accumulateObjectiveExfilRequirements(
        {
          questType: obj.conditionType ?? "",
          conditionText: obj.text ?? "",
          exitName: null,
        },
        rq.questId,
        rq.title,
        mapExfils,
        accMap
      );
    }
  }

  return finalizeExfilRequirements(accMap);
}

export function buildRaidPrepSummary(
  mapId: string,
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepSummary | null {
  const normalizedMap = normalizeMapBucketId(mapId);
  if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
    return null;
  }

  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedQuestIds = options.pinnedQuestIds;
  const stashByTpl = buildStashLookup(inventoryStacks);
  const mapMeta = index.mapById.get(normalizedMap);
  const mapName = mapMeta?.name ?? normalizedMap;
  const mapExfils = options.mapExfils ?? mapMeta?.exfils ?? [];
  const exfilAccMap = new Map<string, ExfilAccumulator>();
  const repeatableTraderById = new Map<string, string>();

  const bringMap = new Map<
    string,
    {
      key: string;
      tpl: string | null;
      label: string;
      totalNeeded: number;
      inStashCount: number;
      firInStashCount: number;
      isSpecialItem: boolean;
      isExfilFee: boolean;
      exfilNames: string[];
      quests: Map<string, { questId: string; title: string; traderName: string; count: number }>;
    }
  >();

  const extractMap = new Map<
    string,
    {
      key: string;
      label: string;
      totalNeeded: number;
      quests: Map<
        string,
        { questId: string; title: string; traderName: string; objectiveText: string }
      >;
    }
  >();

  const legacyConstraintMap = new Map<
    string,
    {
      kind: RaidPrepLegacyConstraintKind;
      summary: string;
      quests: Map<string, { questId: string; title: string }>;
    }
  >();

  const loadoutConstraintMap = new Map<
    string,
    {
      kind: RaidPrepConstraintKind;
      summary: string;
      quests: Map<string, { questId: string; title: string }>;
    }
  >();

  const daytimeWindowMap = new Map<
    string,
    {
      from: number;
      to: number;
      quests: Map<string, { questId: string; title: string }>;
    }
  >();

  const objectiveNodesById = new Map<string, QuestConditionNodeDto>();
  const actionChecklist: RaidPrepQuestActionGroup[] = [];
  const matchedQuestIds = new Set<string>();
  const questKeyMatches: Array<{
    questId: string;
    title: string;
    traderName: string;
    keyReq: QuestKeyRequirementDto;
  }> = [];
  let repeatableQuestCount = 0;

  const addLegacyConstraint = (
    kind: RaidPrepLegacyConstraintKind,
    summary: string,
    questId: string,
    title: string
  ) => {
    const key = `${kind}|${summary.toLowerCase()}`;
    let acc = legacyConstraintMap.get(key);
    if (!acc) {
      acc = { kind, summary, quests: new Map() };
      legacyConstraintMap.set(key, acc);
    }
    acc.quests.set(questId, { questId, title });
  };

  const addLoadoutConstraint = (
    kind: RaidPrepConstraintKind,
    summary: string,
    questId: string,
    title: string
  ) => {
    const key = `${kind}|${summary.toLowerCase()}`;
    let acc = loadoutConstraintMap.get(key);
    if (!acc) {
      acc = { kind, summary, quests: new Map() };
      loadoutConstraintMap.set(key, acc);
    }
    acc.quests.set(questId, { questId, title });
  };

  const addConstraintBoth = (
    loadoutKind: RaidPrepConstraintKind,
    legacyKind: RaidPrepLegacyConstraintKind,
    summary: string,
    questId: string,
    title: string
  ) => {
    addLoadoutConstraint(loadoutKind, summary, questId, title);
    addLegacyConstraint(legacyKind, summary, questId, title);
  };

  const processQuestObjectives = (
    questId: string,
    title: string,
    traderId: string,
    traderName: string,
    traderColor: string,
    status: QuestStatus,
    objectives: readonly NormalizedPrepObjective[],
    extra?: {
      isRepeatable?: boolean;
      repeatableCategory?: string;
      endTimeUnix?: number | null;
    }
  ) => {
    const questActions: RaidPrepObjectiveAction[] = [];

    for (const obj of objectives) {
      matchedQuestIds.add(questId);
      accumulateObjectiveExfilRequirements(obj, questId, title, mapExfils, exfilAccMap);
      const qType = obj.questType.trim().toLowerCase();
      const isBringOrPlant = BRING_OR_PLANT_TYPES.has(qType);
      const isFindOrExtract = FIND_OR_EXTRACT_TYPES.has(qType);

      if (obj.requiredItems && obj.requiredItems.length > 0) {
        for (const req of obj.requiredItems) {
          const label = resolveItemLabel(req);
          if (!label) continue;

          const tpls = (req.targetItemTpls ?? [])
            .map((t) => t.trim().toLowerCase())
            .filter(Boolean);
          const isSpecial = tpls.some((t) => index.specialItemTplSet.has(t));
          const needed = obj.remainingQuantity ?? Math.max(1, req.quantity || 1);

          if (isBringOrPlant) {
            const primaryTpl = tpls[0] ?? null;
            const key = primaryTpl ?? label.toLowerCase();
            let inStash = 0;
            let firInStash = 0;
            for (const tpl of tpls) {
              const stash = stashByTpl.get(tpl);
              if (stash) {
                inStash += stash.total;
                firInStash += stash.fir;
              }
            }

            let acc = bringMap.get(key);
            if (!acc) {
              acc = {
                key,
                tpl: primaryTpl,
                label,
                totalNeeded: 0,
                inStashCount: inStash,
                firInStashCount: firInStash,
                isSpecialItem: isSpecial,
                isExfilFee: false,
                exfilNames: [],
                quests: new Map(),
              };
              bringMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            const prevQ = acc.quests.get(questId);
            acc.quests.set(questId, {
              questId,
              title,
              traderName,
              count: (prevQ?.count ?? 0) + needed,
            });
          } else if (isFindOrExtract && req.isQuestItem === true) {
            const key = label.toLowerCase();
            let acc = extractMap.get(key);
            if (!acc) {
              acc = {
                key,
                label,
                totalNeeded: 0,
                quests: new Map(),
              };
              extractMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            acc.quests.set(questId, {
              questId,
              title,
              traderName,
              objectiveText: obj.conditionText.trim() || label,
            });
          }

          if (isSpecial) {
            addConstraintBoth("Special Item", "Special Item", label, questId, title);
          }
        }
      } else if (isBringOrPlant) {
        const label =
          obj.conditionText.trim() ||
          (qType === "launchflare" ? "Signal flare" : "Marker / plant item");
        const needed = obj.remainingQuantity ?? Math.max(1, obj.requiredCount ?? 1);
        const key = label.toLowerCase();
        let acc = bringMap.get(key);
        if (!acc) {
          acc = {
            key,
            tpl: null,
            label,
            totalNeeded: 0,
            inStashCount: 0,
            firInStashCount: 0,
            isSpecialItem: false,
            isExfilFee: false,
            exfilNames: [],
            quests: new Map(),
          };
          bringMap.set(key, acc);
        }
        acc.totalNeeded += needed;
        const prevQ = acc.quests.get(questId);
        acc.quests.set(questId, {
          questId,
          title,
          traderName,
          count: (prevQ?.count ?? 0) + needed,
        });
      }

      if (obj.weaponAssembly) {
        addConstraintBoth(
          "Weapon",
          "Weapon",
          obj.conditionText.trim() || "Weapon assembly requirement",
          questId,
          title
        );
      } else if (mentionsKeyOrKeycard(obj.conditionText) && obj.conditionText) {
        addConstraintBoth("Key", "Key", obj.conditionText.trim(), questId, title);
      }

      const rc = obj.raidConstraints;
      const daytime = extractDaytimePair(rc);
      if (daytime) {
        const winKey = `${normalizeHour(daytime.from)}-${normalizeHour(daytime.to)}`;
        let winAcc = daytimeWindowMap.get(winKey);
        if (!winAcc) {
          winAcc = { from: daytime.from, to: daytime.to, quests: new Map() };
          daytimeWindowMap.set(winKey, winAcc);
        }
        winAcc.quests.set(questId, { questId, title });
      }

      if (rc) {
        const weaponLabels =
          rc.weaponLabels && rc.weaponLabels.length > 0 ? rc.weaponLabels : (rc.weaponTpls ?? []);
        const cleanWeapons = weaponLabels.map((w) => w.trim()).filter(Boolean);
        if (cleanWeapons.length > 0) {
          addConstraintBoth("Weapon", "Weapon", cleanWeapons.join(" / "), questId, title);
        }

        const modGroups =
          rc.weaponModGroupLabels && rc.weaponModGroupLabels.length > 0
            ? rc.weaponModGroupLabels
            : (rc.weaponModGroups ?? []);
        const modSummary = summarizeConstraintGroups(modGroups);
        if (modSummary) {
          addConstraintBoth("Weapon", "Weapon", `Mod: ${modSummary}`, questId, title);
        }

        const exModGroups =
          rc.weaponModExclusiveGroupLabels && rc.weaponModExclusiveGroupLabels.length > 0
            ? rc.weaponModExclusiveGroupLabels
            : (rc.weaponModExclusiveGroups ?? []);
        const exModSummary = summarizeConstraintGroups(exModGroups);
        if (exModSummary) {
          addConstraintBoth("Weapon", "Weapon", `Forbidden mods: ${exModSummary}`, questId, title);
        }

        const eqGroups =
          rc.equipmentGroupLabels && rc.equipmentGroupLabels.length > 0
            ? rc.equipmentGroupLabels
            : (rc.equipmentGroups ?? []);
        const eqSummary = summarizeConstraintGroups(eqGroups);
        if (eqSummary) {
          addConstraintBoth("Equipment", "Special Item", eqSummary, questId, title);
        }

        const exEqGroups =
          rc.equipmentExclusiveGroupLabels && rc.equipmentExclusiveGroupLabels.length > 0
            ? rc.equipmentExclusiveGroupLabels
            : (rc.equipmentExclusiveGroups ?? []);
        const exEqSummary = summarizeConstraintGroups(exEqGroups);
        if (exEqSummary) {
          addConstraintBoth(
            "Equipment",
            "Special Item",
            `Forbidden gear: ${exEqSummary}`,
            questId,
            title
          );
        }

        if (rc.distance && rc.distance.value > 0) {
          addConstraintBoth(
            "Weapon",
            "Weapon",
            `Distance ${rc.distance.compareMethod} ${rc.distance.value}m`,
            questId,
            title
          );
        }
      }

      // Action checklist captures non-pure-handover raid actions (kills, visits, beacons, extracts, quest items)
      const isPureHandover =
        qType === "handoveritem" || qType === "itemhandover" || qType === "itemdelivery";
      if (!isPureHandover) {
        questActions.push({
          objectiveId: obj.objectiveId,
          conditionId: obj.conditionId,
          questType: obj.questType || "Objective",
          text: obj.conditionText.trim() || "Complete objective",
          state: obj.state,
          current: obj.currentCount,
          required: obj.requiredProgressCount,
          percent: obj.percent,
          daytimeFrom: daytime?.from ?? null,
          daytimeTo: daytime?.to ?? null,
          raidConstraints: rc,
        });
      }
    }

    if (questActions.length > 0) {
      actionChecklist.push({
        questId,
        title,
        traderId,
        traderName,
        traderColor,
        status,
        objectives: questActions,
        isPinned: Boolean(pinnedQuestIds?.has(questId)),
        ...(extra ?? {}),
      });
    }
  };

  for (const quest of index.allQuests) {
    const status = getQuestStatus(quest.questId, statusMaps);
    if (!isQuestIncludedForRaidPrep(quest, status, includeAvailable, index, statusMaps)) {
      continue;
    }
    if (pinnedOnly && !pinnedQuestIds?.has(quest.questId)) {
      continue;
    }

    const title = getQuestDisplayTitle(quest);
    const traderMeta = index.traderById.get(quest.traderId);
    const traderName = traderMeta?.name ?? quest.traderId;
    const traderColor = index.traderColorById.get(quest.traderId) ?? "#64748b";

    const flat =
      index.flattenedObjectivesByQuestId.get(quest.questId) ?? flattenObjectives(quest.objectives);
    const normalizedObjectives: NormalizedPrepObjective[] = [];

    for (const { node: obj, isLeaf } of flat) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (isObjectiveComplete(quest.questId, obj, statusMaps)) {
        continue;
      }
      // If a parent container has children and no requiredItems of its own, only inspect leaves
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.exitName) {
        continue;
      }

      objectiveNodesById.set(obj.objectiveId, obj);
      const live = statusMaps?.objectiveById.get(obj.objectiveId);
      const remainingQuantity =
        live?.quantity && live.quantity.required > 0
          ? Math.max(1, live.quantity.required - live.quantity.current)
          : null;
      const current = live?.progress?.current ?? live?.quantity?.current ?? 0;
      const required =
        live?.progress?.required ?? live?.quantity?.required ?? obj.requiredCount ?? 1;
      const percent =
        live?.progress?.percent ??
        (required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0);

      normalizedObjectives.push({
        objectiveId: obj.objectiveId,
        conditionId: obj.conditionId,
        questType: obj.questType ?? "",
        conditionText: obj.conditionText ?? "",
        exitName: obj.exitName ?? null,
        requiredCount: obj.requiredCount,
        requiredItems: obj.requiredItems,
        weaponAssembly: obj.weaponAssembly ?? null,
        raidConstraints: obj.raidConstraints ?? null,
        currentCount: current,
        requiredProgressCount: required,
        percent,
        state: live?.state ?? ObjectiveProgressState.InProgress,
        remainingQuantity,
      });
    }

    if (normalizedObjectives.length > 0) {
      processQuestObjectives(
        quest.questId,
        title,
        quest.traderId,
        traderName,
        traderColor,
        status,
        normalizedObjectives
      );
    }

    if (quest.requiredKeys && quest.requiredKeys.length > 0) {
      for (const keyReq of quest.requiredKeys) {
        const keyMapNorm = keyReq.mapId ? normalizeMapBucketId(keyReq.mapId) : "";
        const matchesThisMap = keyMapNorm
          ? keyMapNorm === normalizedMap
          : normalizedObjectives.length > 0;
        if (!matchesThisMap) continue;
        matchedQuestIds.add(quest.questId);
        questKeyMatches.push({
          questId: quest.questId,
          title,
          traderName,
          keyReq,
        });
      }
    }
  }

  for (const rq of options.repeatableQuests ?? []) {
    const isIncludedStatus =
      isQuestActiveStatus(rq.status) || (includeAvailable && isQuestAvailableStatus(rq.status));
    if (!isIncludedStatus) {
      continue;
    }
    if (pinnedOnly && !pinnedQuestIds?.has(rq.questId)) {
      continue;
    }

    const traderColor = index.traderColorById.get(rq.traderId) ?? "#64748b";
    const normalizedObjectives: NormalizedPrepObjective[] = [];

    for (const obj of rq.objectives) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) {
        continue;
      }
      if (obj.state === ObjectiveProgressState.Complete) {
        continue;
      }

      const required = obj.requiredCount > 0 ? obj.requiredCount : 1;
      const current = Math.max(0, obj.currentCount);
      const remainingQuantity =
        obj.requiredCount > 0 ? Math.max(1, obj.requiredCount - current) : null;
      const percent = required > 0 ? Math.min(100, Math.round((current / required) * 100)) : 0;

      normalizedObjectives.push({
        objectiveId: obj.objectiveId,
        conditionId: obj.conditionId,
        questType: obj.conditionType ?? "",
        conditionText: obj.text ?? "",
        requiredCount: obj.requiredCount,
        requiredItems: obj.requiredItems ?? null,
        weaponAssembly: null,
        raidConstraints: obj.raidConstraints ?? null,
        currentCount: current,
        requiredProgressCount: required,
        percent,
        state: obj.state,
        remainingQuantity,
      });
    }

    if (normalizedObjectives.length > 0) {
      repeatableQuestCount++;
      const repTraderName =
        rq.traderName || (index.traderById.get(rq.traderId)?.name ?? rq.traderId);
      repeatableTraderById.set(rq.questId, repTraderName);
      processQuestObjectives(
        rq.questId,
        rq.title,
        rq.traderId,
        repTraderName,
        traderColor,
        rq.status,
        normalizedObjectives,
        {
          isRepeatable: true,
          repeatableCategory: rq.category,
          endTimeUnix: rq.endTimeUnix,
        }
      );
    }
  }

  const exfilRequirements = finalizeExfilRequirements(exfilAccMap);

  for (const exfil of exfilRequirements) {
    if (!exfil.requiredItemTpl || exfil.requiredItemCount <= 0) {
      continue;
    }
    if (!exfil.isPaidVex && exfil.passageRequirement.toLowerCase() !== "transferitem") {
      continue;
    }

    const tplLower = exfil.requiredItemTpl.trim().toLowerCase();
    if (!tplLower) continue;

    const label = resolveExfilItemLabel(tplLower, exfil.requiredItemLabel) ?? tplLower;
    const stash = stashByTpl.get(tplLower);
    let acc = bringMap.get(tplLower);
    if (!acc) {
      acc = {
        key: tplLower,
        tpl: tplLower,
        label,
        totalNeeded: 0,
        inStashCount: stash?.total ?? 0,
        firInStashCount: stash?.fir ?? 0,
        isSpecialItem: index.specialItemTplSet.has(tplLower),
        isExfilFee: false,
        exfilNames: [],
        quests: new Map(),
      };
      bringMap.set(tplLower, acc);
    }

    acc.totalNeeded += exfil.requiredItemCount;
    acc.isExfilFee = true;
    if (!acc.exfilNames.includes(exfil.displayName)) {
      acc.exfilNames.push(exfil.displayName);
    }

    for (let i = 0; i < exfil.questIds.length; i++) {
      const qid = exfil.questIds[i];
      const qTitle = exfil.questTitles[i] ?? qid;
      const qMeta = index.questById.get(qid);
      const traderName = qMeta
        ? (index.traderById.get(qMeta.traderId)?.name ?? qMeta.traderId)
        : (repeatableTraderById.get(qid) ?? "Exfil");
      const prevQ = acc.quests.get(qid);
      acc.quests.set(qid, {
        questId: qid,
        title: qTitle,
        traderName,
        count: (prevQ?.count ?? 0) + exfil.requiredItemCount,
      });
    }
  }

  const bringIntoRaid: RaidPrepBringItem[] = Array.from(bringMap.values())
    .map((item) => {
      const questsList = Array.from(item.quests.values()).sort((a, b) =>
        a.title.localeCompare(b.title)
      );
      const note =
        item.isExfilFee && item.exfilNames.length > 0
          ? `V-Ex fee: ${item.exfilNames.join(", ")}`
          : null;
      return {
        key: item.key,
        tpl: item.tpl,
        label: item.label,
        totalNeeded: item.totalNeeded,
        inStashCount: item.inStashCount,
        firInStashCount: item.firInStashCount,
        isSpecialItem: item.isSpecialItem,
        ...(item.isExfilFee ? { isExfilFee: true, exfilNames: item.exfilNames, note } : {}),
        sourceQuestIds: questsList.map((q) => q.questId),
        sourceQuestTitles: questsList.map((q) => q.title),
        quests: questsList,
      };
    })
    .sort((a, b) => a.label.localeCompare(b.label));

  const questItemsToExtract: RaidPrepExtractItem[] = Array.from(extractMap.values())
    .map((item) => ({
      ...item,
      quests: Array.from(item.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.label.localeCompare(b.label));

  const specialConstraints: RaidPrepLegacyConstraint[] = Array.from(legacyConstraintMap.values())
    .map((c) => ({
      kind: c.kind,
      summary: c.summary,
      quests: Array.from(c.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.kind.localeCompare(b.kind) || a.summary.localeCompare(b.summary));

  const loadoutRequirements: RaidPrepConstraint[] = Array.from(loadoutConstraintMap.values())
    .map((c) => ({
      kind: c.kind,
      summary: c.summary,
      quests: Array.from(c.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.kind.localeCompare(b.kind) || a.summary.localeCompare(b.summary));

  const daytimeWindows: RaidPrepDaytimeWindow[] = Array.from(daytimeWindowMap.values())
    .map((w) => ({
      from: w.from,
      to: w.to,
      quests: Array.from(w.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.from - b.from || a.to - b.to);

  let hasTimeWindowConflict = false;
  for (let i = 0; i < daytimeWindows.length && !hasTimeWindowConflict; i++) {
    for (let j = i + 1; j < daytimeWindows.length; j++) {
      if (
        !daytimeWindowsOverlap(
          daytimeWindows[i].from,
          daytimeWindows[i].to,
          daytimeWindows[j].from,
          daytimeWindows[j].to
        )
      ) {
        hasTimeWindowConflict = true;
        break;
      }
    }
  }

  actionChecklist.sort((a, b) => a.title.localeCompare(b.title));

  const synergies = detectMapSynergies(actionChecklist, objectiveNodesById);
  const hasAnyTimeConflict =
    hasTimeWindowConflict || synergies.conflicts.some((c) => c.kind === "time_conflict");

  const ownedKeyByTpl = new Map<string, OwnedKeyStatusDto>();
  for (const owned of options.ownedKeys ?? []) {
    const keyTpl = owned.templateId.trim().toLowerCase();
    if (keyTpl) {
      ownedKeyByTpl.set(keyTpl, owned);
    }
  }

  const keyAccMap = new Map<
    string,
    {
      templateId: string;
      label: string;
      rooms: string[];
      optional: boolean;
      quests: Map<string, { questId: string; title: string; traderName: string }>;
    }
  >();

  for (const match of questKeyMatches) {
    const tpl = match.keyReq.templateId.trim();
    if (!tpl) continue;
    const tplKey = tpl.toLowerCase();
    let acc = keyAccMap.get(tplKey);
    if (!acc) {
      acc = {
        templateId: tpl,
        label: match.keyReq.label?.trim() || tpl,
        rooms: [],
        optional: Boolean(match.keyReq.optional),
        quests: new Map(),
      };
      keyAccMap.set(tplKey, acc);
    }
    const room = match.keyReq.room?.trim() ?? "";
    if (room && !acc.rooms.includes(room)) {
      acc.rooms.push(room);
    }
    if (!match.keyReq.optional) {
      acc.optional = false;
    }
    acc.quests.set(match.questId, {
      questId: match.questId,
      title: match.title,
      traderName: match.traderName,
    });
  }

  const KEY_STATUS_RANK: Record<RaidPrepKeyStatus, number> = {
    missing: 0,
    in_stash: 1,
    ready_in_pouch: 2,
  };

  const requiredKeys: RaidPrepKeyRequirement[] = Array.from(keyAccMap.values())
    .map((acc) => {
      const owned = ownedKeyByTpl.get(acc.templateId.toLowerCase());
      const inPouchCount = owned?.inPouchCount ?? 0;
      const inStashCount = owned?.inStashCount ?? 0;
      const carriedCount = owned?.carriedCount ?? 0;
      const status: RaidPrepKeyStatus =
        inPouchCount > 0 || carriedCount > 0
          ? "ready_in_pouch"
          : inStashCount > 0
            ? "in_stash"
            : "missing";

      return {
        templateId: acc.templateId,
        label: acc.label,
        room: acc.rooms.join(" / "),
        optional: acc.optional,
        status,
        inPouchCount,
        inStashCount,
        carriedCount,
        remainingUses: owned?.remainingUses ?? null,
        maxUses: owned?.maxUses ?? null,
        quests: Array.from(acc.quests.values()).sort((a, b) => a.title.localeCompare(b.title)),
      };
    })
    .sort(
      (a, b) =>
        Number(a.optional) - Number(b.optional) ||
        KEY_STATUS_RANK[a.status] - KEY_STATUS_RANK[b.status] ||
        a.label.localeCompare(b.label)
    );

  return {
    mapId: normalizedMap,
    mapName,
    questCount: matchedQuestIds.size,
    repeatableQuestCount,
    bringIntoRaid,
    requiredKeys,
    questItemsToExtract,
    actionChecklist,
    specialConstraints,
    loadoutRequirements,
    daytimeWindows,
    hasTimeWindowConflict: hasAnyTimeConflict,
    synergyClusters: synergies.clusters,
    loadoutConflicts: synergies.conflicts,
    exfilRequirements,
  };
}

export function rankRecommendedRaidMaps(
  index: BuiltQuestIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options?: {
    pinnedQuestIds?: ReadonlySet<string>;
    repeatableQuests?: readonly RepeatableQuestDto[];
    includeAvailable?: boolean;
    pinnedOnly?: boolean;
  }
): RecommendedMapScore[] {
  const includeAvailable = options?.includeAvailable ?? false;
  const pinnedOnly = options?.pinnedOnly ?? false;
  const pinnedQuestIds = options?.pinnedQuestIds;
  const repeatableQuests = options?.repeatableQuests ?? [];
  const results: RecommendedMapScore[] = [];

  for (const map of index.maps) {
    if (map.isSynthetic || isNonRaidMapId(map.mapId)) {
      continue;
    }

    const prep = buildRaidPrepSummary(map.mapId, index, statusMaps, null, {
      includeAvailable,
      pinnedOnly,
      pinnedQuestIds,
      repeatableQuests,
    });
    if (!prep) continue;

    let activeQuestCount = 0;
    let activeObjectiveCount = 0;
    const kappaQuestIds = new Set<string>();
    const pinnedMatchedIds = new Set<string>();

    for (const group of prep.actionChecklist) {
      if (isQuestActiveStatus(group.status)) {
        activeQuestCount++;
        activeObjectiveCount += group.objectives.length;
      }
      if (!group.isRepeatable && index.kappaRequiredIds.has(group.questId)) {
        kappaQuestIds.add(group.questId);
      }
      if (pinnedQuestIds?.has(group.questId)) {
        pinnedMatchedIds.add(group.questId);
      }
    }

    // Also include bring/extract quests not in actionChecklist (e.g., pure handover)
    for (const item of prep.bringIntoRaid) {
      for (const q of item.quests) {
        if (index.kappaRequiredIds.has(q.questId)) kappaQuestIds.add(q.questId);
        if (pinnedQuestIds?.has(q.questId)) pinnedMatchedIds.add(q.questId);
      }
    }
    for (const item of prep.questItemsToExtract) {
      for (const q of item.quests) {
        if (index.kappaRequiredIds.has(q.questId)) kappaQuestIds.add(q.questId);
        if (pinnedQuestIds?.has(q.questId)) pinnedMatchedIds.add(q.questId);
      }
    }

    // Count available quests targeting this map even if includeAvailable is false
    const availableQuestSet = new Set<string>();
    for (const quest of index.allQuests) {
      if (pinnedOnly && !pinnedQuestIds?.has(quest.questId)) continue;
      const status = getQuestStatus(quest.questId, statusMaps);
      if (!isQuestAvailableStatus(status)) continue;
      const flat =
        index.flattenedObjectivesByQuestId.get(quest.questId) ??
        flattenObjectives(quest.objectives);
      for (const { node, isLeaf } of flat) {
        if (!isLeaf && !node.requiredItems?.length && !node.weaponAssembly) continue;
        if (objectiveMatchesMap(node.map, map.mapId)) {
          availableQuestSet.add(quest.questId);
          break;
        }
      }
    }
    for (const rq of repeatableQuests) {
      if (pinnedOnly && !pinnedQuestIds?.has(rq.questId)) continue;
      if (!isQuestAvailableStatus(rq.status)) continue;
      if (rq.objectives.some((o) => objectiveMatchesMap(o.map, map.mapId))) {
        availableQuestSet.add(rq.questId);
      }
    }

    const availableQuestCount = availableQuestSet.size;
    const kappaQuestCount = kappaQuestIds.size;
    const pinnedQuestCount = pinnedMatchedIds.size;
    if (pinnedOnly && pinnedQuestCount === 0) {
      continue;
    }
    const repeatableCount = prep.repeatableQuestCount;
    const synergyCount = prep.synergyClusters.length;
    const hasConflict = prep.hasTimeWindowConflict || prep.loadoutConflicts.length > 0;

    const rawScore =
      activeObjectiveCount * 10 +
      activeQuestCount * 15 +
      kappaQuestCount * 20 +
      pinnedQuestCount * 25 +
      repeatableCount * 12 +
      synergyCount * 18 +
      (includeAvailable ? availableQuestCount * 6 : availableQuestCount * 2) -
      (hasConflict ? 5 : 0);

    const score = Math.max(0, rawScore);
    const reasons: string[] = [];
    if (activeQuestCount > 0) {
      reasons.push(`${activeQuestCount} active (${activeObjectiveCount} obj)`);
    }
    if (kappaQuestCount > 0) reasons.push(`${kappaQuestCount} Kappa`);
    if (pinnedQuestCount > 0) reasons.push(`${pinnedQuestCount} pinned`);
    if (repeatableCount > 0) reasons.push(`${repeatableCount} repeatable`);
    if (synergyCount > 0) reasons.push(`${synergyCount} synergies`);
    if (availableQuestCount > 0) reasons.push(`${availableQuestCount} available`);
    if (hasConflict) reasons.push("loadout/time conflict");

    results.push({
      mapId: map.mapId,
      mapName: map.name,
      bannerUrl: map.bannerUrl ?? null,
      score,
      activeQuestCount,
      activeObjectiveCount,
      availableQuestCount,
      kappaQuestCount,
      pinnedQuestCount,
      repeatableQuestCount: repeatableCount,
      synergyCount,
      hasConflict,
      reasons,
    });
  }

  results.sort(
    (a, b) =>
      b.score - a.score ||
      b.pinnedQuestCount - a.pinnedQuestCount ||
      b.activeObjectiveCount - a.activeObjectiveCount ||
      a.mapName.localeCompare(b.mapName)
  );

  return results;
}
