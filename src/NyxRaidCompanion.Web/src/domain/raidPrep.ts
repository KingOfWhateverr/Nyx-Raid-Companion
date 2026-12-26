import { formatNumber } from "../i18n";
import type {
  CashBalancesDto,
  LoadoutItemRefDto,
  MapExfilDto,
  MapExfilRequirementDto,
  MapRefDto,
  OwnedKeyStatusDto,
  PmcLoadoutSnapshotDto,
  RepeatableTaskDto,
  RequiredItemInventoryStackDto,
  StoryActiveHazardDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  StoryStepLiveStatusDto,
  TaskBranchDto,
  TaskConditionNodeDto,
  TaskItemRequirementDto,
  TaskKeyRequirementDto,
  TaskRaidConstraintsDto,
  TaskWeaponAssemblyRequirementDto,
} from "../types/api";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import { DOLLARS_TPL, EUROS_TPL, ROUBLES_TPL } from "./eftIds";
import { buildLowercaseRecordMap } from "./lookup";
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
  type LiveStatusMaps,
  normalizeMapBucketId,
} from "./taskIndex";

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
  sourceTaskIds?: string[];
  sourceTaskTitles?: string[];
  tasks: Array<{
    taskId: string;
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
  targetMapId?: string | null;
  targetMapName?: string | null;
  taskIds: string[];
  taskTitles: string[];
  objectiveSummaries: string[];
}

export interface RaidPrepExtractItem {
  key: string;
  label: string;
  totalNeeded: number;
  tasks: Array<{
    taskId: string;
    title: string;
    traderName: string;
    objectiveText: string;
  }>;
}

export interface RaidPrepObjectiveAction {
  objectiveId: string;
  conditionId: string;
  taskType: string;
  text: string;
  state: ObjectiveProgressState;
  current: number;
  required: number;
  percent: number;
  daytimeFrom?: number | null;
  daytimeTo?: number | null;
  raidConstraints?: TaskRaidConstraintsDto | null;
  killTargets?: string[] | null;
}

export interface RaidPrepTaskActionGroup {
  taskId: string;
  title: string;
  traderId: string;
  traderName: string;
  traderColor: string;
  status: TaskStatus;
  objectives: RaidPrepObjectiveAction[];
  isRepeatable?: boolean;
  repeatableCategory?: string;
  endTimeUnix?: number | null;
  isPinned?: boolean;
}

export type RaidPrepConstraintKind = "Weapon" | "Key" | "Special Item" | "Equipment";

export interface RaidPrepConstraint {
  kind: RaidPrepConstraintKind;
  summary: string;
  tasks: Array<{ taskId: string; title: string }>;
}

export interface RaidPrepDaytimeWindow {
  from: number;
  to: number;
  tasks: Array<{ taskId: string; title: string }>;
}

export interface MapSynergyCluster {
  id: string;
  kind: "kills" | "night" | "zone";
  summary: string;
  taskIds: string[];
  taskTitles: string[];
}

export interface MapLoadoutConflict {
  kind: "weapon_conflict" | "time_conflict";
  summary: string;
  taskIds: string[];
}

export interface MapSynergyAnalysis {
  clusters: MapSynergyCluster[];
  conflicts: MapLoadoutConflict[];
}

export type RaidPrepKeyStatus = "ready_in_pouch" | "ready_carried" | "in_stash" | "missing";

export type RaidPrepKeyStatusKind = "in_pouch" | "carried" | "in_stash" | "exhausted" | "missing";

export interface RaidPrepKeyRequirement {
  templateId: string;
  label: string;
  room: string;
  optional: boolean;
  status: RaidPrepKeyStatus;
  statusDetail?: string | null;
  statusKind?: RaidPrepKeyStatusKind;
  statusParams?: Record<string, string | number>;
  inPouchCount: number;
  inStashCount: number;
  carriedCount: number;
  remainingUses: number | null;
  maxUses: number | null;
  pouchRemainingUses: number | null;
  carriedRemainingUses: number | null;
  stashRemainingUses: number | null;
  exhaustedCount: number;
  isExhaustedOnly: boolean;
  tasks: Array<{
    taskId: string;
    title: string;
    traderName: string;
  }>;
}

export type RaidPrepExfilReadinessStatus = "ready" | "in_stash" | "missing" | "blocked" | "info";

export type ExfilReadinessGuidanceKind =
  | "carrying_item"
  | "pack_from_stash"
  | "in_stash_loadout_unknown"
  | "requires_item_loadout_unknown"
  | "missing_item"
  | "not_carried_in_stash"
  | "equipped_in_slot"
  | "not_equipped_in_stash"
  | "missing_in_slot"
  | "slot_empty_loadout_unknown"
  | "slot_blocked"
  | "slot_empty_ready"
  | "info";

export interface RaidPrepExfilReadinessCheck {
  passageRequirement: string;
  label: string;
  status: RaidPrepExfilReadinessStatus;
  requiredItemTpl: string | null;
  requiredSlot: string | null;
  inStashCount: number;
  detail: string;
  guidanceKind?: ExfilReadinessGuidanceKind;
  guidanceParams?: Record<string, string | number>;
}

export interface RaidPrepExfilReadinessItem {
  exitName: string;
  displayName: string;
  status: RaidPrepExfilReadinessStatus;
  checks: RaidPrepExfilReadinessCheck[];
  requirementTips: string[];
}

export interface RaidPrepSummary {
  mapId: string;
  mapName: string;
  taskCount: number;
  repeatableTaskCount: number;
  bringIntoRaid: RaidPrepBringItem[];
  requiredKeys: RaidPrepKeyRequirement[];
  taskItemsToExtract: RaidPrepExtractItem[];
  actionChecklist: RaidPrepTaskActionGroup[];
  loadoutRequirements: RaidPrepConstraint[];
  daytimeWindows: RaidPrepDaytimeWindow[];
  hasTimeWindowConflict: boolean;
  synergyClusters: MapSynergyCluster[];
  loadoutConflicts: MapLoadoutConflict[];
  exfilRequirements: RaidPrepExfilRequirement[];
  exfilReadiness: RaidPrepExfilReadinessItem[];
}

export interface RaidPrepOptions {
  includeAvailable?: boolean;
  pinnedOnly?: boolean;
  pinnedTaskIds?: ReadonlySet<string>;
  repeatableTasks?: readonly RepeatableTaskDto[];
  mapExfils?: readonly MapExfilDto[] | null;
  ownedKeys?: readonly OwnedKeyStatusDto[];
  loadout?: PmcLoadoutSnapshotDto | null;
  cashBalances?: CashBalancesDto | null;
  nowUnix?: number;
  localeCode?: string | null;
}

export interface RecommendedMapScore {
  mapId: string;
  mapName: string;
  bannerUrl: string | null;
  score: number;
  activeTaskCount: number;
  activeObjectiveCount: number;
  availableTaskCount: number;
  kappaTaskCount: number;
  pinnedTaskCount: number;
  repeatableTaskCount: number;
  synergyCount: number;
  storyStepCount?: number;
  storyHazardCount?: number;
  storyCount?: number;
  hasConflict: boolean;
  reasons: string[];
}

const BRING_OR_PLANT_TYPES = new Set([
  "placebeacon",
  "leaveitematlocation",
  "leaveitematlocationcondition",
  "placeitem",
  "plant",
  "launchflare",
]);

export function isBringIntoRaidObjectiveType(
  conditionType: string | null | undefined,
  foundInRaid?: boolean
): boolean {
  const normalized = (conditionType ?? "").trim().toLowerCase();
  if (!normalized) {
    return false;
  }
  if (BRING_OR_PLANT_TYPES.has(normalized)) {
    return true;
  }
  if (normalized === "useitem") {
    return foundInRaid !== true;
  }
  return false;
}

export function isOperationalTaskExpired(
  rep: Pick<RepeatableTaskDto, "status" | "endTimeUnix">,
  nowUnix: number = Math.floor(Date.now() / 1000)
): boolean {
  if (rep.status === TaskStatus.Expired) {
    return true;
  }
  const endTime = rep.endTimeUnix;
  return (
    typeof endTime === "number" && Number.isFinite(endTime) && endTime > 0 && endTime <= nowUnix
  );
}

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

function resolveItemLabel(req: TaskItemRequirementDto): string {
  const labels = Array.from(
    new Set((req.targetItemLabels ?? []).map((l) => l.trim()).filter(Boolean))
  );
  if (labels.length > 0) {
    return summarizeConstraintGroups(
      labels.map((l) => [l]),
      3
    );
  }
  const tpls = Array.from(new Set((req.targetItemTpls ?? []).map((t) => t.trim()).filter(Boolean)));
  if (tpls.length > 0) {
    return summarizeConstraintGroups(
      tpls.map((t) => [t]),
      3
    );
  }
  return "";
}

function mentionsKeyOrKeycard(text: string | null | undefined): boolean {
  if (!text) return false;
  return /\b(keys?|keycards?)\b/i.test(text);
}

function isObjectiveComplete(
  taskId: string,
  obj: TaskConditionNodeDto,
  statusMaps: LiveStatusMaps | null | undefined
): boolean {
  const live = statusMaps?.objectiveById.get(obj.objectiveId);
  if (live?.state === ObjectiveProgressState.Complete) {
    return true;
  }
  const completedSet = statusMaps?.completedConditionIdsByTaskId.get(taskId);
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

function isTaskIncludedForRaidPrep(
  task: TaskBranchDto,
  status: TaskStatus,
  includeAvailable: boolean,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  pinnedTaskIds?: ReadonlySet<string>
): boolean {
  // Collapse unresolved BTR variant families & inactive mutually-exclusive BTR fork siblings
  if (isInactiveBtrChoiceTask(task, index, statusMaps, pinnedTaskIds)) {
    return false;
  }

  if (isTaskActiveStatus(status)) {
    return true;
  }
  if (includeAvailable && isTaskAvailableStatus(status)) {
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
  rc: TaskRaidConstraintsDto | null | undefined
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

export interface EliminationTargetTag {
  key: string;
  label: string;
}

const BOSS_TOKEN_DISPLAY: Record<string, EliminationTargetTag> = {
  bully: { key: "boss:reshala", label: "Reshala / Guard eliminations" },
  killa: { key: "boss:killa", label: "Killa eliminations" },
  tagilla: { key: "boss:tagilla", label: "Tagilla eliminations" },
  sanitar: { key: "boss:sanitar", label: "Sanitar / Guard eliminations" },
  kojaniy: { key: "boss:shturman", label: "Shturman / Guard eliminations" },
  gluhar: { key: "boss:glukhar", label: "Glukhar / Guard eliminations" },
  boar: { key: "boss:kaban", label: "Kaban / Guard eliminations" },
  kolontay: { key: "boss:kollontay", label: "Kollontay / Guard eliminations" },
  knight: { key: "boss:goons", label: "Goons eliminations" },
  bigpipe: { key: "boss:goons", label: "Goons eliminations" },
  birdeye: { key: "boss:goons", label: "Goons eliminations" },
  zryachiy: { key: "boss:zryachiy", label: "Zryachiy / Guard eliminations" },
  partisan: { key: "boss:partisan", label: "Partisan eliminations" },
};

function mapKillTargetToken(rawToken: string): EliminationTargetTag | null {
  const token = rawToken.trim().toLowerCase();
  if (!token || token === "any" || token === "anytarget") {
    return null;
  }
  if (
    token === "savage" ||
    token === "assault" ||
    token === "marksman" ||
    token === "cursedassault" ||
    token === "assaultgroup" ||
    token === "crazyassaultevent"
  ) {
    return { key: "scav", label: "Scav eliminations" };
  }
  if (
    token === "anypmc" ||
    token === "pmc" ||
    token === "usec" ||
    token === "bear" ||
    token === "pmcbear" ||
    token === "pmcusec"
  ) {
    return { key: "pmc", label: "PMC eliminations" };
  }
  if (token === "pmcbot") {
    return { key: "raider", label: "Raider eliminations" };
  }
  if (token === "exusec") {
    return { key: "rogue", label: "Rogue eliminations" };
  }
  if (token.startsWith("sectant") || token === "cultist") {
    return { key: "cultist", label: "Cultist eliminations" };
  }
  if (token.startsWith("boss") || token.startsWith("follower")) {
    const stem = token.replace(/^(?:boss|follower)/, "");
    for (const [prefix, info] of Object.entries(BOSS_TOKEN_DISPLAY)) {
      if (stem.startsWith(prefix)) {
        return info;
      }
    }
    return { key: "boss", label: "Boss eliminations" };
  }
  return null;
}

export function inferEliminationTargets(
  killTargets: readonly string[] | null | undefined,
  text?: string | null
): EliminationTargetTag[] {
  const results: EliminationTargetTag[] = [];
  const seen = new Set<string>();
  const add = (tag: EliminationTargetTag | null) => {
    if (!tag || seen.has(tag.key)) return;
    seen.add(tag.key);
    results.push(tag);
  };

  if (killTargets && killTargets.length > 0) {
    for (const token of killTargets) {
      add(mapKillTargetToken(token));
    }
    return results;
  }

  const cleanText = (text ?? "").trim();
  if (!cleanText) {
    return [];
  }

  if (
    /\b(reshala|killa|tagilla|sanitar|shturman|glukhar|kaban|kollontay|knight|big pipe|birdeye|zryachiy|partisan|boss(?:es)?)\b/i.test(
      cleanText
    )
  ) {
    add({ key: "boss", label: "Boss eliminations" });
  }
  if (/\braiders?\b/i.test(cleanText)) {
    add({ key: "raider", label: "Raider eliminations" });
  }
  if (/\brogues?\b/i.test(cleanText)) {
    add({ key: "rogue", label: "Rogue eliminations" });
  }
  if (/\bcultists?\b/i.test(cleanText)) {
    add({ key: "cultist", label: "Cultist eliminations" });
  }
  if (/\b(pmcs?|usec|bear|operatives)\b/i.test(cleanText)) {
    add({ key: "pmc", label: "PMC eliminations" });
  }
  if (/\bscavs?\b/i.test(cleanText)) {
    add({ key: "scav", label: "Scav eliminations" });
  }

  return results;
}

export function summarizeConstraintGroups(
  groups: readonly (readonly string[])[],
  maxOptions = 3
): string {
  if (groups.length === 0) {
    return "";
  }

  const normalizedGroups: string[][] = [];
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
    const outerKey = innerItems.join(" + ").toLowerCase();
    if (seenOuter.has(outerKey)) continue;
    seenOuter.add(outerKey);
    normalizedGroups.push(innerItems);
  }

  if (normalizedGroups.length === 0) {
    return "";
  }

  const limit = Number.isFinite(maxOptions) ? Math.max(1, Math.floor(maxOptions)) : 3;

  // Factor common required items shared by every option (e.g. "Scav Vest" across 9 Ushanka variants)
  // so multi-variant DNF constraints read "Scav Vest + Hat A / Hat B (+7)" instead of repeating the prefix.
  if (normalizedGroups.length >= 2 && normalizedGroups.every((g) => g.length >= 2)) {
    const sharedKeys = new Set(normalizedGroups[0].map((item) => item.toLowerCase()));
    for (let i = 1; i < normalizedGroups.length && sharedKeys.size > 0; i++) {
      const nextKeys = new Set(normalizedGroups[i].map((item) => item.toLowerCase()));
      for (const k of Array.from(sharedKeys)) {
        if (!nextKeys.has(k)) sharedKeys.delete(k);
      }
    }

    if (sharedKeys.size > 0) {
      const sharedItems = normalizedGroups[0].filter((item) => sharedKeys.has(item.toLowerCase()));
      const variantOptions: string[] = [];
      const seenVariants = new Set<string>();
      for (const g of normalizedGroups) {
        const rest = g.filter((item) => !sharedKeys.has(item.toLowerCase()));
        if (rest.length === 0) continue;
        const label = rest.join(" + ");
        const key = label.toLowerCase();
        if (seenVariants.has(key)) continue;
        seenVariants.add(key);
        variantOptions.push(label);
      }

      if (variantOptions.length > 0) {
        const variantText =
          variantOptions.length <= limit
            ? variantOptions.join(" / ")
            : `${variantOptions.slice(0, limit).join(" / ")} (+${variantOptions.length - limit})`;
        return `${sharedItems.join(" + ")} + ${variantText}`;
      }
    }
  }

  const options = normalizedGroups.map((g) => g.join(" + "));
  if (options.length <= limit) {
    return options.join(" / ");
  }

  const remaining = options.length - limit;
  return `${options.slice(0, limit).join(" / ")} (+${remaining})`;
}

function getAllowedWeaponKeys(rc: TaskRaidConstraintsDto | null | undefined): {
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
  actionChecklist: readonly RaidPrepTaskActionGroup[],
  objectiveNodesById?: ReadonlyMap<string, TaskConditionNodeDto>
): MapSynergyAnalysis {
  const killBuckets = new Map<string, { label: string; tasks: Map<string, string> }>();
  const nightTasks = new Map<string, string>();
  const zoneBuckets = new Map<string, { label: string; tasks: Map<string, string> }>();

  const taskWindows = new Map<
    string,
    { title: string; windows: Array<{ from: number; to: number }> }
  >();
  const taskWeaponSets = new Map<
    string,
    { title: string; sets: Array<{ keys: Set<string>; label: string }> }
  >();

  for (const group of actionChecklist) {
    for (const obj of group.objectives) {
      const node = objectiveNodesById?.get(obj.objectiveId);
      const rc = obj.raidConstraints ?? node?.raidConstraints ?? null;
      const text = obj.text || node?.conditionText || "";
      const tType = obj.taskType.trim().toLowerCase();

      if (KILL_OBJECTIVE_TYPES.has(tType)) {
        const targets = inferEliminationTargets(obj.killTargets ?? node?.killTargets, text);
        for (const target of targets) {
          let bucket = killBuckets.get(target.key);
          if (!bucket) {
            bucket = { label: target.label, tasks: new Map() };
            killBuckets.set(target.key, bucket);
          }
          bucket.tasks.set(group.taskId, group.title);
        }

        const weaponSet = getAllowedWeaponKeys(rc);
        if (weaponSet) {
          let entry = taskWeaponSets.get(group.taskId);
          if (!entry) {
            entry = { title: group.title, sets: [] };
            taskWeaponSets.set(group.taskId, entry);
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
        let winEntry = taskWindows.get(group.taskId);
        if (!winEntry) {
          winEntry = { title: group.title, windows: [] };
          taskWindows.set(group.taskId, winEntry);
        }
        winEntry.windows.push(daytime);
      }

      if (
        (daytime && isNightWindow(daytime.from, daytime.to)) ||
        /\b(at night|nighttime|night\s+raid|22:00|23:00)\b/i.test(text)
      ) {
        nightTasks.set(group.taskId, group.title);
      }

      for (const zone of ZONE_PATTERNS) {
        if (zone.pattern.test(text)) {
          let bucket = zoneBuckets.get(zone.id);
          if (!bucket) {
            bucket = { label: zone.label, tasks: new Map() };
            zoneBuckets.set(zone.id, bucket);
          }
          bucket.tasks.set(group.taskId, group.title);
        }
      }
    }
  }

  const clusters: MapSynergyCluster[] = [];

  for (const [key, bucket] of killBuckets.entries()) {
    if (bucket.tasks.size < 2) continue;
    const taskIds = Array.from(bucket.tasks.keys());
    const taskTitles = Array.from(bucket.tasks.values());
    clusters.push({
      id: `kills:${key}`,
      kind: "kills",
      summary: `${bucket.label} (${taskIds.length} tasks)`,
      taskIds,
      taskTitles,
    });
  }

  if (nightTasks.size >= 2) {
    const taskIds = Array.from(nightTasks.keys());
    const taskTitles = Array.from(nightTasks.values());
    clusters.push({
      id: "night:window",
      kind: "night",
      summary: `Night raid window (${taskIds.length} tasks)`,
      taskIds,
      taskTitles,
    });
  }

  for (const [zoneId, bucket] of zoneBuckets.entries()) {
    if (bucket.tasks.size < 2) continue;
    const taskIds = Array.from(bucket.tasks.keys());
    const taskTitles = Array.from(bucket.tasks.values());
    clusters.push({
      id: `zone:${zoneId}`,
      kind: "zone",
      summary: `${bucket.label} (${taskIds.length} tasks)`,
      taskIds,
      taskTitles,
    });
  }

  const conflicts: MapLoadoutConflict[] = [];

  // Time window conflict check across distinct tasks
  const windowEntries = Array.from(taskWindows.entries());
  const timeConflictTaskIds = new Set<string>();
  const timeWindowSummaries = new Set<string>();
  for (let i = 0; i < windowEntries.length; i++) {
    for (let j = i + 1; j < windowEntries.length; j++) {
      const [tidA, entryA] = windowEntries[i];
      const [tidB, entryB] = windowEntries[j];
      for (const wA of entryA.windows) {
        for (const wB of entryB.windows) {
          if (!daytimeWindowsOverlap(wA.from, wA.to, wB.from, wB.to)) {
            timeConflictTaskIds.add(tidA);
            timeConflictTaskIds.add(tidB);
            timeWindowSummaries.add(formatHourRange(wA.from, wA.to));
            timeWindowSummaries.add(formatHourRange(wB.from, wB.to));
          }
        }
      }
    }
  }
  if (timeConflictTaskIds.size >= 2) {
    conflicts.push({
      kind: "time_conflict",
      summary: `Incompatible raid time windows (${Array.from(timeWindowSummaries).join(" vs ")})`,
      taskIds: Array.from(timeConflictTaskIds),
    });
  }

  // Mutually exclusive weapon requirement conflict check across distinct tasks
  const weaponEntries = Array.from(taskWeaponSets.entries());
  const weaponConflictTaskIds = new Set<string>();
  const weaponConflictLabels = new Set<string>();
  for (let i = 0; i < weaponEntries.length; i++) {
    for (let j = i + 1; j < weaponEntries.length; j++) {
      const [tidA, entryA] = weaponEntries[i];
      const [tidB, entryB] = weaponEntries[j];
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
            weaponConflictTaskIds.add(tidA);
            weaponConflictTaskIds.add(tidB);
            weaponConflictLabels.add(sA.label);
            weaponConflictLabels.add(sB.label);
          }
        }
      }
    }
  }
  if (weaponConflictTaskIds.size >= 2) {
    conflicts.push({
      kind: "weapon_conflict",
      summary: `Mutually exclusive weapons (${Array.from(weaponConflictLabels).slice(0, 4).join(" vs ")})`,
      taskIds: Array.from(weaponConflictTaskIds),
    });
  }

  return { clusters, conflicts };
}

interface NormalizedPrepObjective {
  objectiveId: string;
  conditionId: string;
  taskType: string;
  conditionText: string;
  exitName?: string | null;
  killTargets?: string[] | null;
  requiredCount: number | null;
  requiredItems: TaskItemRequirementDto[] | null;
  weaponAssembly: TaskWeaponAssemblyRequirementDto | null;
  raidConstraints: TaskRaidConstraintsDto | null;
  currentCount: number;
  requiredProgressCount: number;
  percent: number;
  state: ObjectiveProgressState;
  remainingQuantity: number | null;
}

function isCashCurrencyTpl(tpl: string | null | undefined): boolean {
  const norm = tpl?.trim().toLowerCase();
  return norm === ROUBLES_TPL || norm === DOLLARS_TPL || norm === EUROS_TPL;
}

function getCashBalanceForCurrencyTpl(
  tplLower: string,
  cashBalances: CashBalancesDto | null | undefined
): number {
  if (!cashBalances) return 0;
  if (tplLower === ROUBLES_TPL) return Math.max(0, cashBalances.rub ?? 0);
  if (tplLower === DOLLARS_TPL) return Math.max(0, cashBalances.usd ?? 0);
  if (tplLower === EUROS_TPL) return Math.max(0, cashBalances.eur ?? 0);
  return 0;
}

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
  targetMapId?: string | null;
  targetMapName?: string | null;
  taskIds: string[];
  taskIdSet: Set<string>;
  taskTitles: string[];
  objectiveSummaries: string[];
  objectiveSummarySet: Set<string>;
}

function mergeExfilEntry(
  accMap: Map<string, ExfilAccumulator>,
  entry: Omit<
    ExfilAccumulator,
    "taskIds" | "taskIdSet" | "taskTitles" | "objectiveSummaries" | "objectiveSummarySet"
  >,
  taskId: string,
  taskTitle: string,
  objectiveSummary: string
): void {
  let acc = accMap.get(entry.key);
  if (!acc) {
    acc = {
      ...entry,
      taskIds: [],
      taskIdSet: new Set(),
      taskTitles: [],
      objectiveSummaries: [],
      objectiveSummarySet: new Set(),
    };
    accMap.set(entry.key, acc);
  }
  if (taskId && !acc.taskIdSet.has(taskId)) {
    acc.taskIdSet.add(taskId);
    acc.taskIds.push(taskId);
    acc.taskTitles.push(taskTitle);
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
  "taskIds" | "taskIdSet" | "taskTitles" | "objectiveSummaries" | "objectiveSummarySet"
> {
  const exitName = exfil.exitName.trim();
  const targetMapId = exfil.targetMapId?.trim() || null;
  const targetMapName = exfil.targetMapName?.trim() || null;
  const isTransitFlag = exfil.isTransit === true;
  const displayName =
    exfil.displayName?.trim() ||
    (isTransitFlag && targetMapName ? `Transit to ${targetMapName}` : exitName);
  const passageRequirement =
    exfil.passageRequirement?.trim() || (isTransitFlag || isTransitHint ? "Transit" : "None");
  const requiredItemTpl = exfil.requiredItemTpl?.trim() || null;
  const requiredItemCount = Math.max(0, exfil.requiredItemCount ?? 0);
  const requiredItemLabel = resolveExfilItemLabel(requiredItemTpl, exfil.requiredItemLabel);
  const passageLower = passageRequirement.toLowerCase();
  const isCurrencyTransfer =
    passageLower === "transferitem" && isCashCurrencyTpl(requiredItemTpl) && requiredItemCount > 0;
  const hasVehicleName = isVexExitName(exitName, displayName);
  const isPaidVex =
    isCurrencyTransfer ||
    (hasVehicleName && (!requiredItemTpl || isCashCurrencyTpl(requiredItemTpl)));
  const isTransit = isTransitFlag || passageLower === "transit" || isTransitHint;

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
    ...(targetMapId ? { targetMapId } : {}),
    ...(targetMapName ? { targetMapName } : {}),
  };
}

function findMatchingStructuredTransit(
  mapExfils: readonly MapExfilDto[],
  targetLabel: string | undefined,
  text: string
): MapExfilDto | null {
  const transitExfils = mapExfils.filter((e) => e.isTransit === true && e.eligibleForPmc !== false);
  if (transitExfils.length === 0) {
    return null;
  }

  const targetLower = targetLabel?.trim().toLowerCase() ?? "";
  const targetBucket = targetLabel ? (normalizeMapBucketId(targetLabel)?.toLowerCase() ?? "") : "";
  const textLower = text.toLowerCase();

  if (targetLower) {
    const exactMatch = transitExfils.find((e) => {
      const tmName = e.targetMapName?.trim().toLowerCase() ?? "";
      const tmId = e.targetMapId?.trim().toLowerCase() ?? "";
      const tmBucket = tmId ? (normalizeMapBucketId(tmId)?.toLowerCase() ?? tmId) : "";
      const dName = e.displayName?.trim().toLowerCase() ?? "";
      const eName = e.exitName?.trim().toLowerCase() ?? "";
      return (
        (tmName &&
          (tmName === targetLower ||
            tmName.includes(targetLower) ||
            targetLower.includes(tmName))) ||
        (tmId && (tmId === targetLower || (targetBucket && tmBucket === targetBucket))) ||
        dName === targetLower ||
        eName === targetLower
      );
    });
    if (exactMatch) {
      return exactMatch;
    }
  }

  const textMatched = transitExfils.find((e) => {
    const tmName = e.targetMapName?.trim().toLowerCase() ?? "";
    const dName = e.displayName?.trim().toLowerCase() ?? "";
    return (
      (tmName.length > 0 && textLower.includes(tmName)) ||
      (dName.length > 0 && textLower.includes(dName))
    );
  });
  if (textMatched) {
    return textMatched;
  }

  if (!targetLower && transitExfils.length === 1) {
    return transitExfils[0];
  }

  return null;
}

function accumulateObjectiveExfilRequirements(
  obj: {
    taskType: string;
    conditionText: string;
    exitName?: string | null;
  },
  taskId: string,
  taskTitle: string,
  mapExfils: readonly MapExfilDto[],
  accMap: Map<string, ExfilAccumulator>
): void {
  const rawExitName = obj.exitName?.trim() ?? "";
  const tType = obj.taskType.trim().toLowerCase();
  const text = obj.conditionText.trim();
  const isTransit = tType === "transit" || /\btransit to\b|\buse the transit\b/i.test(text);

  // 1. Direct exitName match against mapExfils (or fallback synthesis)
  if (rawExitName) {
    const exitLower = rawExitName.toLowerCase();
    const matched =
      mapExfils.find((e) => e.exitName.trim().toLowerCase() === exitLower) ??
      mapExfils.find((e) => e.displayName?.trim().toLowerCase() === exitLower);

    if (matched) {
      mergeExfilEntry(accMap, buildEntryFromMapExfil(matched, isTransit), taskId, taskTitle, text);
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
        taskId,
        taskTitle,
        text
      );
    }
    return;
  }

  // 2. Heuristic for vehicle extraction objectives when exitName is absent or null.
  // Never fire on exploration/combat/item objectives that merely mention a V-Ex landmark
  // (e.g. Pathfinder's "Visit the Power Station V-Ex exit on Interchange").
  const isExplicitExtractType =
    tType === "extract" ||
    tType === "exitstatus" ||
    tType === "exitname" ||
    tType === "pmcextraction";
  const isNonExtractType =
    tType === "visitplace" ||
    tType === "visit" ||
    tType === "explore" ||
    tType === "findlocation" ||
    tType === "kills" ||
    tType === "shots" ||
    tType === "handoveritem" ||
    tType === "finditem" ||
    tType === "collectitem" ||
    tType === "leaveitematlocation" ||
    tType === "placebeacon" ||
    tType === "mark" ||
    tType === "plant" ||
    tType === "pickup" ||
    tType === "weaponassembly" ||
    tType === "quest" ||
    tType === "level" ||
    tType === "skill" ||
    tType === "traderloyalty" ||
    tType === "traderstanding" ||
    tType === "hideoutarea";
  const isExtractLike =
    isExplicitExtractType ||
    (!isNonExtractType &&
      /\b(extract|exfil|leave\s+the\s+location|use\s+the\s+(paid\s+)?vehicle|take\s+the\s+(paid\s+)?vehicle)\b/i.test(
        text
      ));
  const mentionsVehicle = /vehicle|v-?ex|paid vehicle|taxi/i.test(text);

  if (isExtractLike && mentionsVehicle) {
    const matchedVex = mapExfils.filter(
      (e) =>
        e.eligibleForPmc !== false &&
        ((e.passageRequirement?.trim().toLowerCase() === "transferitem" &&
          isCashCurrencyTpl(e.requiredItemTpl)) ||
          /v-?ex|pp\s*exfil|e7_car/i.test(e.exitName) ||
          /v-?ex/i.test(e.displayName ?? ""))
    );
    for (const exfil of matchedVex) {
      mergeExfilEntry(accMap, buildEntryFromMapExfil(exfil, false), taskId, taskTitle, text);
    }
    if (matchedVex.length > 0) {
      return;
    }
  }

  // 3. Transit objectives without exitName — prefer structured mapExfils transits, fall back to text parsing
  if (isTransit) {
    const targetMatch =
      /\btransit(?:\s+from\s+.+?)?\s+to\s+([A-Za-z0-9][A-Za-z0-9\s'-]{1,40}?)(?:[.,;]|$)/i.exec(
        text
      );
    const targetLabel = targetMatch?.[1]?.trim();
    const structuredTransit = findMatchingStructuredTransit(mapExfils, targetLabel, text);
    if (structuredTransit) {
      mergeExfilEntry(
        accMap,
        buildEntryFromMapExfil(structuredTransit, true),
        taskId,
        taskTitle,
        text
      );
      return;
    }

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
      taskId,
      taskTitle,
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
      ...(acc.targetMapId !== undefined ? { targetMapId: acc.targetMapId } : {}),
      ...(acc.targetMapName !== undefined ? { targetMapName: acc.targetMapName } : {}),
      taskIds: acc.taskIds,
      taskTitles: acc.taskTitles,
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
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepExfilRequirement[] {
  const normalizedMap = normalizeMapBucketId(mapId);
  if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
    return [];
  }

  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedTaskIds = options.pinnedTaskIds;
  const mapMeta = index.mapById.get(normalizedMap);
  const mapExfils = options.mapExfils ?? mapMeta?.exfils ?? [];
  const accMap = new Map<string, ExfilAccumulator>();

  for (const task of index.allTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (
      !isTaskIncludedForRaidPrep(task, status, includeAvailable, index, statusMaps, pinnedTaskIds)
    ) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }

    const title = getTaskDisplayTitle(task);
    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    for (const { node: obj, isLeaf } of flat) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) continue;
      if (isObjectiveComplete(task.taskId, obj, statusMaps)) continue;
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.exitName) {
        continue;
      }
      accumulateObjectiveExfilRequirements(
        {
          taskType: obj.taskType ?? "",
          conditionText: obj.conditionText ?? "",
          exitName: obj.exitName ?? null,
        },
        task.taskId,
        title,
        mapExfils,
        accMap
      );
    }
  }

  const nowSec = options.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of options.repeatableTasks ?? []) {
    if (isOperationalTaskExpired(rq, nowSec)) continue;
    const isIncludedStatus =
      isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
    if (!isIncludedStatus) continue;
    if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) continue;

    for (const obj of rq.objectives) {
      if (!objectiveMatchesMap(obj.map, normalizedMap)) continue;
      if (obj.state === ObjectiveProgressState.Complete) continue;
      accumulateObjectiveExfilRequirements(
        {
          taskType: obj.conditionType ?? "",
          conditionText: obj.text ?? "",
          exitName: null,
        },
        rq.taskId,
        rq.title,
        mapExfils,
        accMap
      );
    }
  }

  return finalizeExfilRequirements(accMap);
}

/**
 * Single-pass collector for `"all"` maps: scans all tasks and repeatables once,
 * bucketing exfil requirements by mapId instead of rescanning all tasks M times.
 */
export function collectAllMapExfilRequirements(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepExfilRequirement[] {
  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedTaskIds = options.pinnedTaskIds;

  const mapBuckets: Array<{
    mapLower: string;
    mapExfils: readonly MapExfilDto[];
    accMap: Map<string, ExfilAccumulator>;
  }> = [];
  const bucketByLower = new Map<string, (typeof mapBuckets)[number]>();

  for (const m of index.maps) {
    if (m.isSynthetic || isNonRaidMapId(m.mapId)) continue;
    const normalizedMap = normalizeMapBucketId(m.mapId);
    if (!normalizedMap || isNonRaidMapId(normalizedMap)) continue;
    const mapLower = normalizedMap.toLowerCase();
    if (bucketByLower.has(mapLower)) continue;
    const mapMeta = index.mapById.get(normalizedMap);
    const bucket = {
      mapLower,
      mapExfils: options.mapExfils ?? mapMeta?.exfils ?? [],
      accMap: new Map<string, ExfilAccumulator>(),
    };
    bucketByLower.set(mapLower, bucket);
    mapBuckets.push(bucket);
  }

  if (mapBuckets.length === 0) {
    return [];
  }

  for (const task of index.allTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (
      !isTaskIncludedForRaidPrep(task, status, includeAvailable, index, statusMaps, pinnedTaskIds)
    ) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }

    const title = getTaskDisplayTitle(task);
    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);

    for (const { node: obj, isLeaf } of flat) {
      if (isObjectiveComplete(task.taskId, obj, statusMaps)) continue;
      if (!isLeaf && !obj.requiredItems?.length && !obj.weaponAssembly && !obj.exitName) {
        continue;
      }
      const objMapIds = extractMapIdsFromRef(obj.map);
      if (objMapIds.length === 0) continue;

      const seenMaps = new Set<string>();
      for (const mid of objMapIds) {
        const lower = mid.toLowerCase();
        if (seenMaps.has(lower)) continue;
        seenMaps.add(lower);
        const bucket = bucketByLower.get(lower);
        if (!bucket) continue;
        accumulateObjectiveExfilRequirements(
          {
            taskType: obj.taskType ?? "",
            conditionText: obj.conditionText ?? "",
            exitName: obj.exitName ?? null,
          },
          task.taskId,
          title,
          bucket.mapExfils,
          bucket.accMap
        );
      }
    }
  }

  const nowSec = options.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of options.repeatableTasks ?? []) {
    if (isOperationalTaskExpired(rq, nowSec)) continue;
    const isIncludedStatus =
      isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
    if (!isIncludedStatus) continue;
    if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) continue;

    for (const obj of rq.objectives) {
      if (obj.state === ObjectiveProgressState.Complete) continue;
      const objMapIds = extractMapIdsFromRef(obj.map);
      if (objMapIds.length === 0) continue;

      const seenMaps = new Set<string>();
      for (const mid of objMapIds) {
        const lower = mid.toLowerCase();
        if (seenMaps.has(lower)) continue;
        seenMaps.add(lower);
        const bucket = bucketByLower.get(lower);
        if (!bucket) continue;
        accumulateObjectiveExfilRequirements(
          {
            taskType: obj.conditionType ?? "",
            conditionText: obj.text ?? "",
            exitName: null,
          },
          rq.taskId,
          rq.title,
          bucket.mapExfils,
          bucket.accMap
        );
      }
    }
  }

  const seenKeys = new Set<string>();
  const allExfils: RaidPrepExfilRequirement[] = [];
  for (const bucket of mapBuckets) {
    if (bucket.accMap.size === 0) continue;
    for (const ex of finalizeExfilRequirements(bucket.accMap)) {
      if (!seenKeys.has(ex.key)) {
        seenKeys.add(ex.key);
        allExfils.push(ex);
      }
    }
  }

  return allExfils;
}

function isConditionalPassageRequirement(req: MapExfilRequirementDto): boolean {
  const passage = req.passageRequirement?.trim() ?? "";
  if (passage.toLowerCase() === "none") {
    return false;
  }
  if (passage) {
    return true;
  }
  return Boolean(req.requiredSlot?.trim() || req.requiredItemTpl?.trim());
}

export function evaluateMapExfilReadiness(
  mapExfils: readonly MapExfilDto[],
  stashByTpl: ReadonlyMap<string, { total: number; fir: number }>,
  loadout: PmcLoadoutSnapshotDto | null | undefined,
  cashBalances: CashBalancesDto | null | undefined,
  localeCode?: string | null
): RaidPrepExfilReadinessItem[] {
  const fmt = (value: number): string =>
    localeCode ? formatNumber(value, localeCode) : String(value);
  const carriedByTpl = new Map<string, number>();
  const equippedBySlot = new Map<string, LoadoutItemRefDto[]>();
  const equippedByTpl = new Map<string, LoadoutItemRefDto[]>();

  if (loadout) {
    for (const item of loadout.carriedItems ?? []) {
      const tpl = item.templateId?.trim().toLowerCase();
      if (tpl && item.count > 0) {
        carriedByTpl.set(tpl, (carriedByTpl.get(tpl) ?? 0) + item.count);
      }
    }

    const indexEquippedItem = (ref: LoadoutItemRefDto, includeSlot: boolean) => {
      if (includeSlot) {
        const slot = ref.slotId?.trim().toLowerCase();
        if (slot) {
          const list = equippedBySlot.get(slot) ?? [];
          list.push(ref);
          equippedBySlot.set(slot, list);
        }
      }
      const tpl = ref.templateId?.trim().toLowerCase();
      if (tpl) {
        const list = equippedByTpl.get(tpl) ?? [];
        list.push(ref);
        equippedByTpl.set(tpl, list);
      }
    };

    for (const gear of loadout.equippedGear ?? []) {
      indexEquippedItem(gear, true);
    }

    // Index equippedWeapons (Scabbard / FirstPrimaryWeapon / SecondPrimaryWeapon / Holster)
    // and attached weapon mods so melee weapons like Red Rebel in Scabbard evaluate accurately.
    for (const weapon of loadout.equippedWeapons ?? []) {
      indexEquippedItem(
        {
          templateId: weapon.templateId,
          label: weapon.label,
          slotId: weapon.slotId,
        },
        true
      );
      for (const mod of weapon.attachedMods ?? []) {
        indexEquippedItem(mod, false);
      }
    }
  }

  const results: RaidPrepExfilReadinessItem[] = [];

  for (const exfil of mapExfils) {
    if (exfil.eligibleForPmc === false) {
      continue;
    }

    const rawReqs: MapExfilRequirementDto[] =
      exfil.requirements && exfil.requirements.length > 0
        ? exfil.requirements
        : [
            {
              passageRequirement: exfil.passageRequirement ?? null,
              requiredItemTpl: exfil.requiredItemTpl ?? null,
              requiredItemLabel: exfil.requiredItemLabel ?? null,
              requiredItemCount: exfil.requiredItemCount ?? null,
              requiredSlot: exfil.requiredSlot ?? null,
              requirementTip: exfil.requirementTip ?? null,
            },
          ];

    const conditionalReqs = rawReqs.filter(isConditionalPassageRequirement);
    if (conditionalReqs.length === 0) {
      continue;
    }

    const tips: string[] = [];
    const seenTips = new Set<string>();
    const addTip = (rawTip: string | null | undefined) => {
      const clean = rawTip?.trim();
      if (clean && !seenTips.has(clean.toLowerCase())) {
        seenTips.add(clean.toLowerCase());
        tips.push(clean);
      }
    };
    addTip(exfil.requirementTip);

    const checks: RaidPrepExfilReadinessCheck[] = [];

    for (const req of conditionalReqs) {
      addTip(req.requirementTip);
      const passageRequirement = req.passageRequirement?.trim() || "None";
      const passageLower = passageRequirement.toLowerCase();
      const rawItemTpl = req.requiredItemTpl?.trim() || null;
      const tplLower = rawItemTpl?.toLowerCase() ?? null;
      const requiredSlot = req.requiredSlot?.trim() || null;
      const slotLower = requiredSlot?.toLowerCase() ?? null;
      const requiredCount = Math.max(1, req.requiredItemCount ?? 1);

      const stashEntry = tplLower ? stashByTpl.get(tplLower) : undefined;
      const inStashCount =
        tplLower && isCashCurrencyTpl(tplLower)
          ? Math.max(stashEntry?.total ?? 0, getCashBalanceForCurrencyTpl(tplLower, cashBalances))
          : (stashEntry?.total ?? 0);

      if (passageLower === "transferitem" || passageLower === "secrettransferitem") {
        const label = resolveExfilItemLabel(tplLower, req.requiredItemLabel) ?? "Required item";
        if (!tplLower) {
          checks.push({
            passageRequirement,
            label,
            status: "info",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount: 0,
            detail: req.requirementTip?.trim() || passageRequirement,
            guidanceKind: "info",
            guidanceParams: { text: req.requirementTip?.trim() || passageRequirement },
          });
          continue;
        }

        if (isCashCurrencyTpl(tplLower)) {
          const carriedCount = loadout ? (carriedByTpl.get(tplLower) ?? 0) : 0;
          const cashCoverAmount = getCashBalanceForCurrencyTpl(tplLower, cashBalances);
          const availableTotal = Math.max(inStashCount, cashCoverAmount);

          if (loadout && carriedCount >= requiredCount) {
            checks.push({
              passageRequirement,
              label,
              status: "ready",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount: availableTotal,
              detail: `Carrying ${fmt(carriedCount)} / ${fmt(requiredCount)} ${label}`,
              guidanceKind: "carrying_item",
              guidanceParams: { carried: carriedCount, required: requiredCount, item: label },
            });
          } else if (loadout && availableTotal >= requiredCount) {
            const toPack = Math.max(1, requiredCount - carriedCount);
            checks.push({
              passageRequirement,
              label,
              status: "in_stash",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount: availableTotal,
              detail: `Pack ${fmt(toPack)} ${label} from stash (${fmt(availableTotal)} in stash)`,
              guidanceKind: "pack_from_stash",
              guidanceParams: { toPack, item: label, stash: availableTotal },
            });
          } else if (!loadout && cashBalances == null) {
            checks.push({
              passageRequirement,
              label,
              status: "info",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount: availableTotal,
              detail:
                availableTotal >= requiredCount
                  ? `${fmt(requiredCount)} ${label} in stash (loadout unknown)`
                  : `Requires ${fmt(requiredCount)} ${label} (loadout unknown)`,
              guidanceKind:
                availableTotal >= requiredCount
                  ? "in_stash_loadout_unknown"
                  : "requires_item_loadout_unknown",
              guidanceParams: { required: requiredCount, item: label, stash: availableTotal },
            });
          } else if (!loadout && availableTotal >= requiredCount) {
            checks.push({
              passageRequirement,
              label,
              status: "in_stash",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount: availableTotal,
              detail: `${fmt(requiredCount)} ${label} available in stash (loadout unknown)`,
              guidanceKind: "in_stash_loadout_unknown",
              guidanceParams: { required: requiredCount, item: label, stash: availableTotal },
            });
          } else {
            checks.push({
              passageRequirement,
              label,
              status: "missing",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount: availableTotal,
              detail: `Missing ${fmt(requiredCount)} ${label}`,
              guidanceKind: "missing_item",
              guidanceParams: { required: requiredCount, item: label },
            });
          }
          continue;
        }

        // Non-currency TransferItem / SecretTransferItem (Paracord, flares, secret codes, etc.)
        if (!loadout) {
          checks.push({
            passageRequirement,
            label,
            status: "info",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount,
            detail:
              inStashCount >= requiredCount
                ? `${label} in stash (loadout unknown)`
                : `Requires ${fmt(requiredCount)}x ${label} (loadout unknown)`,
            guidanceKind:
              inStashCount >= requiredCount
                ? "in_stash_loadout_unknown"
                : "requires_item_loadout_unknown",
            guidanceParams: { required: requiredCount, item: label, stash: inStashCount },
          });
          continue;
        }

        const carriedCount = carriedByTpl.get(tplLower) ?? 0;
        if (carriedCount >= requiredCount) {
          checks.push({
            passageRequirement,
            label,
            status: "ready",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount,
            detail: `Carrying ${fmt(carriedCount)} / ${fmt(requiredCount)} ${label}`,
            guidanceKind: "carrying_item",
            guidanceParams: { carried: carriedCount, required: requiredCount, item: label },
          });
        } else {
          checks.push({
            passageRequirement,
            label,
            status: "missing",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount,
            detail:
              inStashCount >= requiredCount
                ? `Not carried (${fmt(inStashCount)} in stash)`
                : `Missing ${fmt(requiredCount)}x ${label}`,
            guidanceKind: inStashCount >= requiredCount ? "not_carried_in_stash" : "missing_item",
            guidanceParams:
              inStashCount >= requiredCount
                ? { stash: inStashCount, item: label }
                : { required: requiredCount, item: label },
          });
        }
        continue;
      }

      if (passageLower === "hasitem" || passageLower === "wearsitem") {
        const label =
          resolveExfilItemLabel(tplLower, req.requiredItemLabel) ??
          (requiredSlot ? `${requiredSlot} item` : "Required item");
        if (!loadout) {
          checks.push({
            passageRequirement,
            label,
            status: "info",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount,
            detail: `Requires ${label} (loadout unknown)`,
            guidanceKind: "requires_item_loadout_unknown",
            guidanceParams: { required: requiredCount, item: label, stash: inStashCount },
          });
          continue;
        }

        if (slotLower && slotLower !== "none") {
          const matchedGear = tplLower
            ? (equippedByTpl.get(tplLower) ?? []).find(
                (g) => !g.slotId || g.slotId.trim().toLowerCase() === slotLower
              )
            : (equippedBySlot.get(slotLower) ?? [])[0];
          if (matchedGear) {
            checks.push({
              passageRequirement,
              label,
              status: "ready",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount,
              detail: `Equipped in ${requiredSlot}`,
              guidanceKind: "equipped_in_slot",
              guidanceParams: { slot: requiredSlot ?? "", item: label },
            });
          } else {
            checks.push({
              passageRequirement,
              label,
              status: "missing",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount,
              detail:
                inStashCount > 0
                  ? `Not equipped in ${requiredSlot} (${fmt(inStashCount)} in stash)`
                  : `Missing ${label} in ${requiredSlot}`,
              guidanceKind: inStashCount > 0 ? "not_equipped_in_stash" : "missing_in_slot",
              guidanceParams: {
                slot: requiredSlot ?? "",
                item: label,
                ...(inStashCount > 0 ? { stash: inStashCount } : {}),
              },
            });
          }
        } else if (tplLower) {
          const carriedCount = carriedByTpl.get(tplLower) ?? 0;
          const equippedMatches = (equippedByTpl.get(tplLower) ?? []).length;
          const totalOnPmc = carriedCount + equippedMatches;
          if (totalOnPmc >= requiredCount) {
            checks.push({
              passageRequirement,
              label,
              status: "ready",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount,
              detail: `Carrying ${fmt(totalOnPmc)} / ${fmt(requiredCount)} ${label}`,
              guidanceKind: "carrying_item",
              guidanceParams: { carried: totalOnPmc, required: requiredCount, item: label },
            });
          } else {
            checks.push({
              passageRequirement,
              label,
              status: "missing",
              requiredItemTpl: rawItemTpl,
              requiredSlot,
              inStashCount,
              detail:
                inStashCount >= requiredCount
                  ? `Not carried (${fmt(inStashCount)} in stash)`
                  : `Missing ${fmt(requiredCount)}x ${label}`,
              guidanceKind: inStashCount >= requiredCount ? "not_carried_in_stash" : "missing_item",
              guidanceParams:
                inStashCount >= requiredCount
                  ? { stash: inStashCount, item: label }
                  : { required: requiredCount, item: label },
            });
          }
        } else {
          checks.push({
            passageRequirement,
            label,
            status: "info",
            requiredItemTpl: rawItemTpl,
            requiredSlot,
            inStashCount,
            detail: req.requirementTip?.trim() || passageRequirement,
            guidanceKind: "info",
            guidanceParams: { text: req.requirementTip?.trim() || passageRequirement },
          });
        }
        continue;
      }

      if (passageLower === "empty") {
        const label = requiredSlot ? `No ${requiredSlot}` : "Empty slot";
        if (!loadout || !slotLower) {
          checks.push({
            passageRequirement,
            label,
            status: "info",
            requiredItemTpl: null,
            requiredSlot,
            inStashCount: 0,
            detail: requiredSlot
              ? `${requiredSlot} must be empty (loadout unknown)`
              : req.requirementTip?.trim() || passageRequirement,
            guidanceKind: requiredSlot ? "slot_empty_loadout_unknown" : "info",
            guidanceParams: requiredSlot
              ? { slot: requiredSlot }
              : { text: req.requirementTip?.trim() || passageRequirement },
          });
          continue;
        }

        const occupying = equippedBySlot.get(slotLower) ?? [];
        if (occupying.length > 0) {
          const occupiedName = occupying[0].label?.trim() || requiredSlot;
          checks.push({
            passageRequirement,
            label,
            status: "blocked",
            requiredItemTpl: null,
            requiredSlot,
            inStashCount: 0,
            detail: `Blocked by ${occupiedName} in ${requiredSlot}`,
            guidanceKind: "slot_blocked",
            guidanceParams: { item: occupiedName ?? "", slot: requiredSlot ?? "" },
          });
        } else {
          checks.push({
            passageRequirement,
            label,
            status: "ready",
            requiredItemTpl: null,
            requiredSlot,
            inStashCount: 0,
            detail: `${requiredSlot} slot is empty`,
            guidanceKind: "slot_empty_ready",
            guidanceParams: { slot: requiredSlot ?? "" },
          });
        }
        continue;
      }

      checks.push({
        passageRequirement,
        label: req.requirementTip?.trim() || passageRequirement,
        status: "info",
        requiredItemTpl: rawItemTpl,
        requiredSlot,
        inStashCount,
        detail: req.requirementTip?.trim() || passageRequirement,
        guidanceKind: "info",
        guidanceParams: { text: req.requirementTip?.trim() || passageRequirement },
      });
    }

    let status: RaidPrepExfilReadinessStatus = "info";
    if (checks.some((c) => c.status === "blocked")) {
      status = "blocked";
    } else if (checks.some((c) => c.status === "missing")) {
      status = "missing";
    } else if (checks.some((c) => c.status === "in_stash")) {
      status = "in_stash";
    } else if (checks.length > 0 && checks.every((c) => c.status === "ready")) {
      status = "ready";
    }

    results.push({
      exitName: exfil.exitName.trim(),
      displayName: exfil.displayName?.trim() || exfil.exitName.trim(),
      status,
      checks,
      requirementTips: tips,
    });
  }

  const STATUS_RANK: Record<RaidPrepExfilReadinessStatus, number> = {
    blocked: 0,
    missing: 1,
    in_stash: 2,
    ready: 3,
    info: 4,
  };

  return results.sort(
    (a, b) =>
      STATUS_RANK[a.status] - STATUS_RANK[b.status] || a.displayName.localeCompare(b.displayName)
  );
}

export const evaluateExfilReadiness = evaluateMapExfilReadiness;

export function buildRaidPrepSummary(
  mapId: string,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options: RaidPrepOptions = {}
): RaidPrepSummary | null {
  return buildRaidPrepSummaryCore(
    mapId,
    index,
    statusMaps,
    inventoryStacks,
    options,
    index.allTasks,
    options.repeatableTasks ?? []
  );
}

function buildRaidPrepSummaryCore(
  mapId: string,
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  inventoryStacks: readonly RequiredItemInventoryStackDto[] | null | undefined,
  options: RaidPrepOptions,
  candidateTasks: readonly TaskBranchDto[],
  candidateRepeatables: readonly RepeatableTaskDto[]
): RaidPrepSummary | null {
  const normalizedMap = normalizeMapBucketId(mapId);
  if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
    return null;
  }

  const includeAvailable = options.includeAvailable ?? false;
  const pinnedOnly = options.pinnedOnly ?? false;
  const pinnedTaskIds = options.pinnedTaskIds;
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
      tasks: Map<string, { taskId: string; title: string; traderName: string; count: number }>;
    }
  >();

  const extractMap = new Map<
    string,
    {
      key: string;
      label: string;
      totalNeeded: number;
      tasks: Map<
        string,
        { taskId: string; title: string; traderName: string; objectiveText: string }
      >;
    }
  >();

  const loadoutConstraintMap = new Map<
    string,
    {
      kind: RaidPrepConstraintKind;
      summary: string;
      tasks: Map<string, { taskId: string; title: string }>;
    }
  >();

  const daytimeWindowMap = new Map<
    string,
    {
      from: number;
      to: number;
      tasks: Map<string, { taskId: string; title: string }>;
    }
  >();

  const objectiveNodesById = new Map<string, TaskConditionNodeDto>();
  const actionChecklist: RaidPrepTaskActionGroup[] = [];
  const matchedTaskIds = new Set<string>();
  const taskKeyMatches: Array<{
    taskId: string;
    title: string;
    traderName: string;
    keyReq: TaskKeyRequirementDto;
  }> = [];
  let repeatableTaskCount = 0;

  const addLoadoutConstraint = (
    kind: RaidPrepConstraintKind,
    summary: string,
    taskId: string,
    title: string
  ) => {
    const key = `${kind}|${summary.toLowerCase()}`;
    let acc = loadoutConstraintMap.get(key);
    if (!acc) {
      acc = { kind, summary, tasks: new Map() };
      loadoutConstraintMap.set(key, acc);
    }
    acc.tasks.set(taskId, { taskId, title });
  };

  const processTaskObjectives = (
    taskId: string,
    title: string,
    traderId: string,
    traderName: string,
    traderColor: string,
    status: TaskStatus,
    objectives: readonly NormalizedPrepObjective[],
    extra?: {
      isRepeatable?: boolean;
      repeatableCategory?: string;
      endTimeUnix?: number | null;
    }
  ) => {
    const taskActions: RaidPrepObjectiveAction[] = [];

    for (const obj of objectives) {
      matchedTaskIds.add(taskId);
      accumulateObjectiveExfilRequirements(obj, taskId, title, mapExfils, exfilAccMap);
      const tType = obj.taskType.trim().toLowerCase();
      const isBringOrPlant = BRING_OR_PLANT_TYPES.has(tType);
      const isFindOrExtract = FIND_OR_EXTRACT_TYPES.has(tType);

      if (obj.requiredItems && obj.requiredItems.length > 0) {
        for (const req of obj.requiredItems) {
          const label = resolveItemLabel(req);
          if (!label) continue;

          const tpls = (req.targetItemTpls ?? [])
            .map((t) => t.trim().toLowerCase())
            .filter(Boolean);
          const isSpecial = tpls.some((t) => index.specialItemTplSet.has(t));
          const needed = obj.remainingQuantity ?? Math.max(1, req.quantity || 1);

          if (isBringIntoRaidObjectiveType(tType, req.foundInRaid)) {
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
                tasks: new Map(),
              };
              bringMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            const prevT = acc.tasks.get(taskId);
            acc.tasks.set(taskId, {
              taskId,
              title,
              traderName,
              count: (prevT?.count ?? 0) + needed,
            });
          } else if (isFindOrExtract && req.isTaskItem === true) {
            const key = label.toLowerCase();
            let acc = extractMap.get(key);
            if (!acc) {
              acc = {
                key,
                label,
                totalNeeded: 0,
                tasks: new Map(),
              };
              extractMap.set(key, acc);
            }
            acc.totalNeeded += needed;
            acc.tasks.set(taskId, {
              taskId,
              title,
              traderName,
              objectiveText: obj.conditionText.trim() || label,
            });
          }

          if (isSpecial) {
            addLoadoutConstraint("Special Item", label, taskId, title);
          }
        }
      } else if (isBringOrPlant) {
        const label =
          obj.conditionText.trim() ||
          (tType === "launchflare" ? "Signal flare" : "Marker / plant item");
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
            tasks: new Map(),
          };
          bringMap.set(key, acc);
        }
        acc.totalNeeded += needed;
        const prevT = acc.tasks.get(taskId);
        acc.tasks.set(taskId, {
          taskId,
          title,
          traderName,
          count: (prevT?.count ?? 0) + needed,
        });
      }

      if (obj.weaponAssembly) {
        addLoadoutConstraint(
          "Weapon",
          obj.conditionText.trim() || "Weapon assembly requirement",
          taskId,
          title
        );
      } else if (mentionsKeyOrKeycard(obj.conditionText) && obj.conditionText) {
        addLoadoutConstraint("Key", obj.conditionText.trim(), taskId, title);
      }

      const rc = obj.raidConstraints;
      const daytime = extractDaytimePair(rc);
      if (daytime) {
        const winKey = `${normalizeHour(daytime.from)}-${normalizeHour(daytime.to)}`;
        let winAcc = daytimeWindowMap.get(winKey);
        if (!winAcc) {
          winAcc = { from: daytime.from, to: daytime.to, tasks: new Map() };
          daytimeWindowMap.set(winKey, winAcc);
        }
        winAcc.tasks.set(taskId, { taskId, title });
      }

      if (rc) {
        const weaponLabels =
          rc.weaponLabels && rc.weaponLabels.length > 0 ? rc.weaponLabels : (rc.weaponTpls ?? []);
        const cleanWeapons = weaponLabels.map((w) => w.trim()).filter(Boolean);
        if (cleanWeapons.length > 0) {
          addLoadoutConstraint(
            "Weapon",
            (cleanWeapons.length >= 2 && rc.weaponCategoryLabel?.trim()) ||
              summarizeConstraintGroups(
                cleanWeapons.map((w) => [w]),
                2
              ),
            taskId,
            title
          );
        }

        const modGroups =
          rc.weaponModGroupLabels && rc.weaponModGroupLabels.length > 0
            ? rc.weaponModGroupLabels
            : (rc.weaponModGroups ?? []);
        const modSummary = summarizeConstraintGroups(modGroups);
        if (modSummary) {
          addLoadoutConstraint("Weapon", `Mod: ${modSummary}`, taskId, title);
        }

        const exModGroups =
          rc.weaponModExclusiveGroupLabels && rc.weaponModExclusiveGroupLabels.length > 0
            ? rc.weaponModExclusiveGroupLabels
            : (rc.weaponModExclusiveGroups ?? []);
        const exModSummary = summarizeConstraintGroups(exModGroups);
        if (exModSummary) {
          addLoadoutConstraint("Weapon", `Forbidden mods: ${exModSummary}`, taskId, title);
        }

        const eqGroups =
          rc.equipmentGroupLabels && rc.equipmentGroupLabels.length > 0
            ? rc.equipmentGroupLabels
            : (rc.equipmentGroups ?? []);
        const eqSummary = summarizeConstraintGroups(eqGroups);
        if (eqSummary) {
          addLoadoutConstraint("Equipment", eqSummary, taskId, title);
        }

        const exEqGroups =
          rc.equipmentExclusiveGroupLabels && rc.equipmentExclusiveGroupLabels.length > 0
            ? rc.equipmentExclusiveGroupLabels
            : (rc.equipmentExclusiveGroups ?? []);
        const exEqSummary = summarizeConstraintGroups(exEqGroups);
        if (exEqSummary) {
          addLoadoutConstraint("Equipment", `Forbidden gear: ${exEqSummary}`, taskId, title);
        }

        if (rc.distance && rc.distance.value > 0) {
          addLoadoutConstraint(
            "Weapon",
            `Distance ${rc.distance.compareMethod} ${rc.distance.value}m`,
            taskId,
            title
          );
        }
      }

      // Action checklist captures non-pure-handover raid actions (kills, visits, beacons, extracts, task items)
      const isPureHandover =
        tType === "handoveritem" || tType === "itemhandover" || tType === "itemdelivery";
      if (!isPureHandover) {
        taskActions.push({
          objectiveId: obj.objectiveId,
          conditionId: obj.conditionId,
          taskType: obj.taskType || "Objective",
          text: obj.conditionText.trim() || "Complete objective",
          state: obj.state,
          current: obj.currentCount,
          required: obj.requiredProgressCount,
          percent: obj.percent,
          daytimeFrom: daytime?.from ?? null,
          daytimeTo: daytime?.to ?? null,
          raidConstraints: rc,
          ...(obj.killTargets && obj.killTargets.length > 0
            ? { killTargets: obj.killTargets }
            : {}),
        });
      }
    }

    if (taskActions.length > 0) {
      actionChecklist.push({
        taskId,
        title,
        traderId,
        traderName,
        traderColor,
        status,
        objectives: taskActions,
        isPinned: Boolean(pinnedTaskIds?.has(taskId)),
        ...(extra ?? {}),
      });
    }
  };

  for (const task of candidateTasks) {
    const status = getTaskStatus(task.taskId, statusMaps);
    if (
      !isTaskIncludedForRaidPrep(task, status, includeAvailable, index, statusMaps, pinnedTaskIds)
    ) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) {
      continue;
    }

    const title = getTaskDisplayTitle(task);
    const traderMeta = index.traderById.get(task.traderId);
    const traderName = traderMeta?.name ?? task.traderId;
    const traderColor = index.traderColorById.get(task.traderId) ?? "#64748b";

    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
    const normalizedObjectives: NormalizedPrepObjective[] = [];
    let hasAnyIncompleteObjective = false;
    let hasMapResolvedIncompleteOnOtherMap = false;
    let hasCompletedObjectiveOnThisMap = false;

    for (const { node: obj, isLeaf } of flat) {
      const isTrackableNode =
        isLeaf ||
        Boolean(obj.requiredItems?.length || obj.weaponAssembly || obj.exitName || obj.objectiveId);
      const isComplete = isObjectiveComplete(task.taskId, obj, statusMaps);
      const matchesThisMap = objectiveMatchesMap(obj.map, normalizedMap);

      if (isTrackableNode) {
        if (isComplete) {
          if (matchesThisMap) {
            hasCompletedObjectiveOnThisMap = true;
          }
        } else {
          hasAnyIncompleteObjective = true;
          const concreteMapIds = extractMapIdsFromRef(obj.map).filter((id) => !isNonRaidMapId(id));
          if (concreteMapIds.length > 0 && !matchesThisMap) {
            hasMapResolvedIncompleteOnOtherMap = true;
          }
        }
      }

      if (!matchesThisMap || isComplete) {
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
        taskType: obj.taskType ?? "",
        conditionText: obj.conditionText ?? "",
        exitName: obj.exitName ?? null,
        killTargets: obj.killTargets ?? null,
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
      processTaskObjectives(
        task.taskId,
        title,
        task.traderId,
        traderName,
        traderColor,
        status,
        normalizedObjectives
      );
    }

    // Only match requiredKeys when the task actually has remaining incomplete work on normalizedMap
    // (or has zero map-resolved incomplete objectives across other maps and hasn't already completed
    // all its objectives on normalizedMap), preventing multi-map tasks from leaking completed-map keys.
    const canMatchUnresolvedMapKeys =
      normalizedObjectives.length > 0 ||
      (hasAnyIncompleteObjective &&
        !hasMapResolvedIncompleteOnOtherMap &&
        !hasCompletedObjectiveOnThisMap);

    if (canMatchUnresolvedMapKeys && task.requiredKeys && task.requiredKeys.length > 0) {
      for (const keyReq of task.requiredKeys) {
        const keyMapNorm = keyReq.mapId ? normalizeMapBucketId(keyReq.mapId) : "";
        const matchesThisMap = keyMapNorm
          ? keyMapNorm === normalizedMap
          : normalizedObjectives.length > 0;
        if (!matchesThisMap) continue;
        matchedTaskIds.add(task.taskId);
        taskKeyMatches.push({
          taskId: task.taskId,
          title,
          traderName,
          keyReq,
        });
      }
    }
  }

  const nowSec = options.nowUnix ?? Math.floor(Date.now() / 1000);
  for (const rq of candidateRepeatables) {
    if (isOperationalTaskExpired(rq, nowSec)) {
      continue;
    }
    const isIncludedStatus =
      isTaskActiveStatus(rq.status) || (includeAvailable && isTaskAvailableStatus(rq.status));
    if (!isIncludedStatus) {
      continue;
    }
    if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) {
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
        taskType: obj.conditionType ?? "",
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
      repeatableTaskCount++;
      const repTraderName =
        rq.traderName || (index.traderById.get(rq.traderId)?.name ?? rq.traderId);
      repeatableTraderById.set(rq.taskId, repTraderName);
      processTaskObjectives(
        rq.taskId,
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

    const isVehicleCashFee = exfil.isPaidVex && isCashCurrencyTpl(tplLower);
    const label = resolveExfilItemLabel(tplLower, exfil.requiredItemLabel) ?? tplLower;
    const stash = stashByTpl.get(tplLower);
    const inStashTotal = isCashCurrencyTpl(tplLower)
      ? Math.max(stash?.total ?? 0, getCashBalanceForCurrencyTpl(tplLower, options.cashBalances))
      : (stash?.total ?? 0);
    let acc = bringMap.get(tplLower);
    if (!acc) {
      acc = {
        key: tplLower,
        tpl: tplLower,
        label,
        totalNeeded: 0,
        inStashCount: inStashTotal,
        firInStashCount: stash?.fir ?? 0,
        isSpecialItem: index.specialItemTplSet.has(tplLower),
        isExfilFee: false,
        exfilNames: [],
        tasks: new Map(),
      };
      bringMap.set(tplLower, acc);
    }

    acc.totalNeeded += exfil.requiredItemCount;
    if (isVehicleCashFee) {
      acc.isExfilFee = true;
    }
    if (!acc.exfilNames.includes(exfil.displayName)) {
      acc.exfilNames.push(exfil.displayName);
    }

    for (let i = 0; i < exfil.taskIds.length; i++) {
      const tid = exfil.taskIds[i];
      const tTitle = exfil.taskTitles[i] ?? tid;
      const tMeta = index.taskById.get(tid);
      const traderName = tMeta
        ? (index.traderById.get(tMeta.traderId)?.name ?? tMeta.traderId)
        : (repeatableTraderById.get(tid) ?? "Exfil");
      const prevT = acc.tasks.get(tid);
      acc.tasks.set(tid, {
        taskId: tid,
        title: tTitle,
        traderName,
        count: (prevT?.count ?? 0) + exfil.requiredItemCount,
      });
    }
  }

  const bringIntoRaid: RaidPrepBringItem[] = Array.from(bringMap.values())
    .map((item) => {
      const tasksList = Array.from(item.tasks.values()).sort((a, b) =>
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
        sourceTaskIds: tasksList.map((q) => q.taskId),
        sourceTaskTitles: tasksList.map((q) => q.title),
        tasks: tasksList,
      };
    })
    .sort((a, b) => a.label.localeCompare(b.label));

  const taskItemsToExtract: RaidPrepExtractItem[] = Array.from(extractMap.values())
    .map((item) => ({
      ...item,
      tasks: Array.from(item.tasks.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.label.localeCompare(b.label));

  const loadoutRequirements: RaidPrepConstraint[] = Array.from(loadoutConstraintMap.values())
    .map((c) => ({
      kind: c.kind,
      summary: c.summary,
      tasks: Array.from(c.tasks.values()).sort((a, b) => a.title.localeCompare(b.title)),
    }))
    .sort((a, b) => a.kind.localeCompare(b.kind) || a.summary.localeCompare(b.summary));

  const daytimeWindows: RaidPrepDaytimeWindow[] = Array.from(daytimeWindowMap.values())
    .map((w) => ({
      from: w.from,
      to: w.to,
      tasks: Array.from(w.tasks.values()).sort((a, b) => a.title.localeCompare(b.title)),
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
      tasks: Map<string, { taskId: string; title: string; traderName: string }>;
    }
  >();

  for (const match of taskKeyMatches) {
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
        tasks: new Map(),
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
    acc.tasks.set(match.taskId, {
      taskId: match.taskId,
      title: match.title,
      traderName: match.traderName,
    });
  }

  const KEY_STATUS_RANK: Record<RaidPrepKeyStatus, number> = {
    missing: 0,
    in_stash: 1,
    ready_carried: 2,
    ready_in_pouch: 3,
  };

  const requiredKeys: RaidPrepKeyRequirement[] = Array.from(keyAccMap.values())
    .map((acc) => {
      const owned = ownedKeyByTpl.get(acc.templateId.toLowerCase());
      const inPouchCount = Math.max(0, owned?.inPouchCount ?? 0);
      const inStashCount = Math.max(0, owned?.inStashCount ?? 0);
      const carriedCount = Math.max(0, owned?.carriedCount ?? 0);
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
      const pouchRemainingUses = inPouchCount > 0 ? normalizeUses(owned?.pouchRemainingUses) : null;
      const carriedRemainingUses =
        carriedCount > 0 ? normalizeUses(owned?.carriedRemainingUses) : null;
      const stashRemainingUses = inStashCount > 0 ? normalizeUses(owned?.stashRemainingUses) : null;

      const pouchEffectiveUses = pouchRemainingUses ?? rawRemainingUses;
      const carriedEffectiveUses = carriedRemainingUses ?? rawRemainingUses;
      const stashEffectiveUses = stashRemainingUses ?? rawRemainingUses;

      const usableInPouch = inPouchCount > 0 && (pouchEffectiveUses ?? 1) > 0;
      const usableCarried = carriedCount > 0 && (carriedEffectiveUses ?? 1) > 0;
      const usableInStash = inStashCount > 0 && (stashEffectiveUses ?? 1) > 0;

      let status: RaidPrepKeyStatus;
      let statusDetail: string;
      let statusKind: RaidPrepKeyStatusKind;
      let statusParams: Record<string, string | number> | undefined;
      let remainingUses: number | null;
      let isExhaustedOnly = false;

      if (usableInPouch) {
        status = "ready_in_pouch";
        statusKind = "in_pouch";
        statusDetail = "In secure container";
        remainingUses = pouchEffectiveUses;
      } else if (usableCarried) {
        status = "ready_carried";
        statusKind = "carried";
        statusDetail = "Carried on PMC (outside secure container)";
        remainingUses = carriedEffectiveUses;
      } else if (usableInStash) {
        status = "in_stash";
        statusKind = "in_stash";
        statusDetail = "In stash — move to secure container";
        remainingUses = stashEffectiveUses;
      } else {
        status = "missing";
        isExhaustedOnly =
          exhaustedCount > 0 || (rawRemainingUses !== null && rawRemainingUses <= 0);
        remainingUses = isExhaustedOnly ? 0 : null;
        if (isExhaustedOnly) {
          statusKind = "exhausted";
          statusParams = maxUses !== null ? { maxUses } : undefined;
          statusDetail =
            maxUses !== null
              ? `Exhausted (0 / ${maxUses} uses remaining)`
              : "Exhausted (0 uses remaining)";
        } else {
          statusKind = "missing";
          statusDetail = "Missing key";
        }
      }

      return {
        templateId: acc.templateId,
        label: acc.label,
        room: acc.rooms.join(" / "),
        optional: acc.optional,
        status,
        statusDetail,
        statusKind,
        ...(statusParams ? { statusParams } : {}),
        inPouchCount,
        inStashCount,
        carriedCount,
        remainingUses,
        maxUses,
        pouchRemainingUses,
        carriedRemainingUses,
        stashRemainingUses,
        exhaustedCount,
        isExhaustedOnly,
        tasks: Array.from(acc.tasks.values()).sort((a, b) => a.title.localeCompare(b.title)),
      };
    })
    .sort(
      (a, b) =>
        Number(a.optional) - Number(b.optional) ||
        KEY_STATUS_RANK[a.status] - KEY_STATUS_RANK[b.status] ||
        a.label.localeCompare(b.label)
    );

  const exfilReadiness = evaluateMapExfilReadiness(
    mapExfils,
    stashByTpl,
    options.loadout,
    options.cashBalances,
    options.localeCode
  );

  return {
    mapId: normalizedMap,
    mapName,
    taskCount: matchedTaskIds.size,
    repeatableTaskCount,
    bringIntoRaid,
    requiredKeys,
    taskItemsToExtract,
    actionChecklist,
    loadoutRequirements,
    daytimeWindows,
    hasTimeWindowConflict: hasAnyTimeConflict,
    synergyClusters: synergies.clusters,
    loadoutConflicts: synergies.conflicts,
    exfilRequirements,
    exfilReadiness,
  };
}

const KEY_GROUP_STATUS_RANK: Record<RaidPrepKeyStatus, number> = {
  missing: 0,
  in_stash: 1,
  ready_carried: 2,
  ready_in_pouch: 3,
};

/**
 * Aggregates readiness across a group of AnyOf alternative keys by taking the highest
 * usable location readiness among its alternatives.
 */
export function evaluateKeyGroupReadiness(
  alternatives: readonly Pick<RaidPrepKeyRequirement, "status">[]
): RaidPrepKeyStatus {
  let best: RaidPrepKeyStatus = "missing";
  for (const alt of alternatives) {
    if (KEY_GROUP_STATUS_RANK[alt.status] > KEY_GROUP_STATUS_RANK[best]) {
      best = alt.status;
    }
  }
  return best;
}

const MAP_SCORE_WEIGHTS = {
  activeObjective: 10,
  activeTask: 15,
  kappaTask: 20,
  pinnedTask: 25,
  repeatableTask: 12,
  synergyCluster: 18,
  storyStep: 12,
  storyHazard: 6,
  availableIncluded: 6,
  availableExcluded: 2,
  conflictPenalty: 5,
} as const;

export function rankRecommendedRaidMaps(
  index: BuiltTaskIndex,
  statusMaps: LiveStatusMaps | null | undefined,
  options?: {
    pinnedTaskIds?: ReadonlySet<string>;
    repeatableTasks?: readonly RepeatableTaskDto[];
    includeAvailable?: boolean;
    pinnedOnly?: boolean;
    storyIndex?: StoryIndexResponseDto | null;
    storyStatus?: StoryStatusResponseDto | null;
    nowUnix?: number;
  }
): RecommendedMapScore[] {
  const includeAvailable = options?.includeAvailable ?? false;
  const pinnedOnly = options?.pinnedOnly ?? false;
  const pinnedTaskIds = options?.pinnedTaskIds;
  const repeatableTasks = options?.repeatableTasks ?? [];
  const nowSec = options?.nowUnix ?? Math.floor(Date.now() / 1000);

  // Single-pass pre-bucketing by mapId so ranking M maps never rescans all tasks or story chapters M times.
  const prepTasksByMapLower = new Map<string, TaskBranchDto[]>();
  const prepRepeatablesByMapLower = new Map<string, RepeatableTaskDto[]>();
  const availableTaskIdsByMapLower = new Map<string, Set<string>>();

  const addAvailableForMap = (mapLower: string, taskId: string) => {
    let set = availableTaskIdsByMapLower.get(mapLower);
    if (!set) {
      set = new Set<string>();
      availableTaskIdsByMapLower.set(mapLower, set);
    }
    set.add(taskId);
  };

  const addPrepTaskForMap = (mapLower: string, task: TaskBranchDto) => {
    let list = prepTasksByMapLower.get(mapLower);
    if (!list) {
      list = [];
      prepTasksByMapLower.set(mapLower, list);
    }
    list.push(task);
  };

  const addPrepRepeatableForMap = (mapLower: string, rq: RepeatableTaskDto) => {
    let list = prepRepeatablesByMapLower.get(mapLower);
    if (!list) {
      list = [];
      prepRepeatablesByMapLower.set(mapLower, list);
    }
    list.push(rq);
  };

  for (const task of index.allTasks) {
    if (pinnedOnly && !pinnedTaskIds?.has(task.taskId)) continue;
    const status = getTaskStatus(task.taskId, statusMaps);
    const isAvailable = isTaskAvailableStatus(status);
    const isIncluded = isTaskIncludedForRaidPrep(
      task,
      status,
      includeAvailable,
      index,
      statusMaps,
      pinnedTaskIds
    );
    if (!isAvailable && !isIncluded) continue;

    const flat =
      index.flattenedObjectivesByTaskId.get(task.taskId) ?? flattenObjectives(task.objectives);
    const touchedPrepMaps = isIncluded ? new Set<string>() : null;

    for (const { node, isLeaf } of flat) {
      if (isAvailable && (isLeaf || node.requiredItems?.length || node.weaponAssembly)) {
        for (const mid of extractMapIdsFromRef(node.map)) {
          addAvailableForMap(mid.toLowerCase(), task.taskId);
        }
      }
      if (
        touchedPrepMaps &&
        (isLeaf || node.requiredItems?.length || node.weaponAssembly || node.exitName) &&
        !isObjectiveComplete(task.taskId, node, statusMaps)
      ) {
        for (const mid of extractMapIdsFromRef(node.map)) {
          touchedPrepMaps.add(mid.toLowerCase());
        }
      }
    }

    if (touchedPrepMaps && task.requiredKeys && task.requiredKeys.length > 0) {
      for (const keyReq of task.requiredKeys) {
        const keyMapNorm = keyReq.mapId ? normalizeMapBucketId(keyReq.mapId) : null;
        if (keyMapNorm) {
          touchedPrepMaps.add(keyMapNorm.toLowerCase());
        }
      }
    }

    if (touchedPrepMaps) {
      for (const mapLower of touchedPrepMaps) {
        addPrepTaskForMap(mapLower, task);
      }
    }
  }

  for (const rq of repeatableTasks) {
    if (isOperationalTaskExpired(rq, nowSec)) continue;
    if (pinnedOnly && !pinnedTaskIds?.has(rq.taskId)) continue;
    const isAvailable = isTaskAvailableStatus(rq.status);
    const isIncluded = isTaskActiveStatus(rq.status) || (includeAvailable && isAvailable);
    if (!isAvailable && !isIncluded) continue;

    const touchedPrepMaps = isIncluded ? new Set<string>() : null;
    for (const obj of rq.objectives) {
      const objMapIds = extractMapIdsFromRef(obj.map);
      if (isAvailable) {
        for (const mid of objMapIds) {
          addAvailableForMap(mid.toLowerCase(), rq.taskId);
        }
      }
      if (touchedPrepMaps && obj.state !== ObjectiveProgressState.Complete) {
        for (const mid of objMapIds) {
          touchedPrepMaps.add(mid.toLowerCase());
        }
      }
    }
    if (touchedPrepMaps) {
      for (const mapLower of touchedPrepMaps) {
        addPrepRepeatableForMap(mapLower, rq);
      }
    }
  }

  const hasStoryInput = Boolean(options?.storyIndex && options?.storyStatus);
  const storyStepCountByMapLower = new Map<string, number>();
  const storyHazardCountByMapLower = new Map<string, number>();

  if (options?.storyIndex && options?.storyStatus && Array.isArray(options.storyIndex.chapters)) {
    const lowerStepStatusLookup = new Map<string, StoryStepLiveStatusDto>();
    if (options.storyStatus.stepStatuses && typeof options.storyStatus.stepStatuses === "object") {
      for (const [key, val] of Object.entries(options.storyStatus.stepStatuses)) {
        if (val) {
          lowerStepStatusLookup.set(key.trim().toLowerCase(), val);
        }
      }
    }

    for (const chapter of options.storyIndex.chapters) {
      for (const step of chapter.steps ?? []) {
        const live = resolveStoryStepStatus(
          step.stepId,
          options.storyStatus.stepStatuses,
          lowerStepStatusLookup
        );
        if (!live) continue;
        if (live.status !== TaskStatus.Started && live.status !== TaskStatus.AvailableForFinish) {
          continue;
        }

        const completedIds = new Set(
          (live.completedConditionIds ?? []).map((id) => id.trim().toLowerCase())
        );
        const touchedMaps = new Set<string>();
        for (const mid of extractMapIdsFromRef(step.map)) {
          touchedMaps.add(mid.toLowerCase());
        }
        for (const obj of step.objectives ?? []) {
          const condKey = obj.conditionId.trim().toLowerCase();
          if (condKey && completedIds.has(condKey)) continue;
          for (const mid of extractMapIdsFromRef(obj.map)) {
            touchedMaps.add(mid.toLowerCase());
          }
        }
        for (const mapLower of touchedMaps) {
          storyStepCountByMapLower.set(mapLower, (storyStepCountByMapLower.get(mapLower) ?? 0) + 1);
        }
      }
    }

    const activeHazards = Array.isArray(options.storyStatus.activeHazards)
      ? options.storyStatus.activeHazards
      : [];
    for (const hazard of activeHazards) {
      const normalizedHazardMap = normalizeMapBucketId(hazard.mapId);
      if (!normalizedHazardMap) continue;
      const lower = normalizedHazardMap.toLowerCase();
      storyHazardCountByMapLower.set(lower, (storyHazardCountByMapLower.get(lower) ?? 0) + 1);
    }
  }

  const results: RecommendedMapScore[] = [];

  for (const map of index.maps) {
    if (map.isSynthetic || isNonRaidMapId(map.mapId)) {
      continue;
    }

    const normalizedMap = normalizeMapBucketId(map.mapId);
    if (!normalizedMap || isNonRaidMapId(normalizedMap)) {
      continue;
    }
    const mapLower = normalizedMap.toLowerCase();

    const prep = buildRaidPrepSummaryCore(
      map.mapId,
      index,
      statusMaps,
      null,
      {
        includeAvailable,
        pinnedOnly,
        pinnedTaskIds,
        repeatableTasks,
        nowUnix: nowSec,
      },
      prepTasksByMapLower.get(mapLower) ?? [],
      prepRepeatablesByMapLower.get(mapLower) ?? []
    );
    if (!prep) continue;

    let activeTaskCount = 0;
    let activeObjectiveCount = 0;
    const kappaTaskIds = new Set<string>();
    const pinnedMatchedIds = new Set<string>();

    for (const group of prep.actionChecklist) {
      if (isTaskActiveStatus(group.status)) {
        activeTaskCount++;
        activeObjectiveCount += group.objectives.length;
      }
      if (!group.isRepeatable && index.kappaRequiredIds.has(group.taskId)) {
        kappaTaskIds.add(group.taskId);
      }
      if (pinnedTaskIds?.has(group.taskId)) {
        pinnedMatchedIds.add(group.taskId);
      }
    }

    // Also include bring/extract tasks not in actionChecklist (e.g., pure handover)
    for (const item of prep.bringIntoRaid) {
      for (const q of item.tasks) {
        if (index.kappaRequiredIds.has(q.taskId)) kappaTaskIds.add(q.taskId);
        if (pinnedTaskIds?.has(q.taskId)) pinnedMatchedIds.add(q.taskId);
      }
    }
    for (const item of prep.taskItemsToExtract) {
      for (const q of item.tasks) {
        if (index.kappaRequiredIds.has(q.taskId)) kappaTaskIds.add(q.taskId);
        if (pinnedTaskIds?.has(q.taskId)) pinnedMatchedIds.add(q.taskId);
      }
    }

    const availableTaskCount = availableTaskIdsByMapLower.get(map.mapId.toLowerCase())?.size ?? 0;
    const kappaTaskCount = kappaTaskIds.size;
    const pinnedTaskCount = pinnedMatchedIds.size;
    if (pinnedOnly && pinnedTaskCount === 0) {
      continue;
    }
    const repeatableCount = prep.repeatableTaskCount;
    const synergyCount = prep.synergyClusters.length;
    const hasConflict = prep.hasTimeWindowConflict || prep.loadoutConflicts.length > 0;
    const storyStepCount = hasStoryInput ? (storyStepCountByMapLower.get(mapLower) ?? 0) : 0;
    const storyHazardCount = hasStoryInput ? (storyHazardCountByMapLower.get(mapLower) ?? 0) : 0;
    const storyCount = storyStepCount + storyHazardCount;

    const rawScore =
      activeObjectiveCount * MAP_SCORE_WEIGHTS.activeObjective +
      activeTaskCount * MAP_SCORE_WEIGHTS.activeTask +
      kappaTaskCount * MAP_SCORE_WEIGHTS.kappaTask +
      pinnedTaskCount * MAP_SCORE_WEIGHTS.pinnedTask +
      repeatableCount * MAP_SCORE_WEIGHTS.repeatableTask +
      synergyCount * MAP_SCORE_WEIGHTS.synergyCluster +
      storyStepCount * MAP_SCORE_WEIGHTS.storyStep +
      storyHazardCount * MAP_SCORE_WEIGHTS.storyHazard +
      availableTaskCount *
        (includeAvailable
          ? MAP_SCORE_WEIGHTS.availableIncluded
          : MAP_SCORE_WEIGHTS.availableExcluded) -
      (hasConflict ? MAP_SCORE_WEIGHTS.conflictPenalty : 0);

    const score = Math.max(0, rawScore);
    const reasons: string[] = [];
    if (activeTaskCount > 0) {
      reasons.push(`${activeTaskCount} active (${activeObjectiveCount} obj)`);
    }
    if (kappaTaskCount > 0) reasons.push(`${kappaTaskCount} Kappa`);
    if (pinnedTaskCount > 0) reasons.push(`${pinnedTaskCount} pinned`);
    if (repeatableCount > 0) reasons.push(`${repeatableCount} repeatable`);
    if (synergyCount > 0) reasons.push(`${synergyCount} synergies`);
    if (storyStepCount > 0) reasons.push(`${storyStepCount} story`);
    if (storyHazardCount > 0) reasons.push(`${storyHazardCount} story hazard`);
    if (availableTaskCount > 0) reasons.push(`${availableTaskCount} available`);
    if (hasConflict) reasons.push("loadout/time conflict");

    results.push({
      mapId: map.mapId,
      mapName: map.name,
      bannerUrl: map.bannerUrl ?? null,
      score,
      activeTaskCount,
      activeObjectiveCount,
      availableTaskCount,
      kappaTaskCount,
      pinnedTaskCount,
      repeatableTaskCount: repeatableCount,
      synergyCount,
      ...(hasStoryInput ? { storyStepCount, storyHazardCount, storyCount } : {}),
      hasConflict,
      reasons,
    });
  }

  results.sort(
    (a, b) =>
      b.score - a.score ||
      b.pinnedTaskCount - a.pinnedTaskCount ||
      b.activeObjectiveCount - a.activeObjectiveCount ||
      a.mapName.localeCompare(b.mapName)
  );

  return results;
}

export interface RaidPrepStoryObjectiveItem {
  conditionId: string;
  conditionType: string;
  text: string;
  hintText: string | null;
  current: number;
  target: number;
  isCompletableItem: boolean;
  isTape: boolean;
  isOptional?: boolean;
  showCounter?: boolean;
}

export interface RaidPrepStoryStepItem {
  stepId: string;
  chapterId: string;
  chapterName: string;
  chapterOrder: number;
  stepOrder: number;
  stepTitle: string;
  traderId: string;
  traderName: string;
  status: TaskStatus;
  objectives: RaidPrepStoryObjectiveItem[];
}

export interface RaidPrepStoryMapItems {
  mapId: string;
  steps: RaidPrepStoryStepItem[];
  hazards: StoryActiveHazardDto[];
}

const STORY_HAZARD_SEVERITY_ORDER: Record<string, number> = {
  Critical: 0,
  Warning: 1,
  Tip: 2,
};

function resolveStoryStepStatus(
  stepId: string,
  stepStatuses: Record<string, StoryStepLiveStatusDto> | undefined,
  lowerLookup: ReadonlyMap<string, StoryStepLiveStatusDto>
): StoryStepLiveStatusDto | undefined {
  if (!stepStatuses) return undefined;
  return stepStatuses[stepId] ?? lowerLookup.get(stepId.trim().toLowerCase());
}

/**
 * Extracts active storyline steps (Started / AvailableForFinish) and active pre-raid hazards
 * relevant to the specified raid map.
 */
export function extractActiveStoryMapItems(
  storyIndex: StoryIndexResponseDto | null | undefined,
  storyStatus: StoryStatusResponseDto | null | undefined,
  mapId: string | null | undefined
): RaidPrepStoryMapItems {
  const normalizedTarget = normalizeMapBucketId(mapId);
  if (!normalizedTarget || !storyIndex || !storyStatus || !Array.isArray(storyIndex.chapters)) {
    return { mapId: normalizedTarget ?? "", steps: [], hazards: [] };
  }

  const targetLower = normalizedTarget.toLowerCase();
  const lowerStepStatusLookup = new Map<string, StoryStepLiveStatusDto>();
  if (storyStatus.stepStatuses && typeof storyStatus.stepStatuses === "object") {
    for (const [key, val] of Object.entries(storyStatus.stepStatuses)) {
      if (val) {
        lowerStepStatusLookup.set(key.trim().toLowerCase(), val);
      }
    }
  }

  const steps: RaidPrepStoryStepItem[] = [];
  const orderedChapters = [...storyIndex.chapters].sort((a, b) => a.order - b.order);

  for (const chapter of orderedChapters) {
    const orderedSteps = [...(chapter.steps ?? [])].sort((a, b) => a.order - b.order);
    for (const step of orderedSteps) {
      const live = resolveStoryStepStatus(
        step.stepId,
        storyStatus.stepStatuses,
        lowerStepStatusLookup
      );
      if (!live) continue;
      if (live.status !== TaskStatus.Started && live.status !== TaskStatus.AvailableForFinish) {
        continue;
      }

      const completedIds = new Set(
        (live.completedConditionIds ?? []).map((id) => id.trim().toLowerCase())
      );
      const conditionProgressByLower = buildLowercaseRecordMap(live.conditionProgress);
      const stepMatchesMap = objectiveMatchesMap(step.map, normalizedTarget);
      const matchedObjectives: RaidPrepStoryObjectiveItem[] = [];
      let hasDirectObjectiveMapMatch = false;

      for (const obj of step.objectives ?? []) {
        const condKey = obj.conditionId.trim().toLowerCase();
        if (condKey && completedIds.has(condKey)) {
          continue;
        }
        const visIds = obj.visibilityConditionIds ?? [];
        if (visIds.length > 0 && !visIds.every((id) => completedIds.has(id.trim().toLowerCase()))) {
          continue;
        }
        const objMapIds = extractMapIdsFromRef(obj.map);
        const objMatchesMap = objectiveMatchesMap(obj.map, normalizedTarget);
        if (objMatchesMap) {
          hasDirectObjectiveMapMatch = true;
        }
        if (objMatchesMap || (stepMatchesMap && objMapIds.length === 0)) {
          const prog = conditionProgressByLower.get(condKey);
          const target = prog?.target ?? obj.requiredCount ?? 1;
          const current = prog?.current ?? 0;
          matchedObjectives.push({
            conditionId: obj.conditionId,
            conditionType: obj.conditionType,
            text: obj.text,
            hintText: obj.hintText ?? null,
            current,
            target,
            isCompletableItem: obj.isCompletableItem,
            isTape: obj.isTape,
            isOptional: Boolean(obj.isOptional),
            showCounter: obj.showCounter !== false,
          });
        }
      }

      if (stepMatchesMap || hasDirectObjectiveMapMatch) {
        steps.push({
          stepId: step.stepId,
          chapterId: chapter.chapterId,
          chapterName: chapter.name,
          chapterOrder: chapter.order,
          stepOrder: step.order,
          stepTitle: step.title,
          traderId: step.traderId,
          traderName: step.traderName,
          status: live.status as TaskStatus,
          objectives: matchedObjectives,
        });
      }
    }
  }

  const hazards = (Array.isArray(storyStatus.activeHazards) ? storyStatus.activeHazards : [])
    .filter((hazard) => {
      const normalizedHazardMap = normalizeMapBucketId(hazard.mapId);
      return Boolean(normalizedHazardMap && normalizedHazardMap.toLowerCase() === targetLower);
    })
    .sort(
      (a, b) =>
        (STORY_HAZARD_SEVERITY_ORDER[a.severity] ?? 9) -
          (STORY_HAZARD_SEVERITY_ORDER[b.severity] ?? 9) || a.title.localeCompare(b.title)
    );

  return {
    mapId: normalizedTarget,
    steps,
    hazards,
  };
}

export interface MapLockInfo {
  mapId: string;
  sourceKind: string;
  chapterId: string | null;
  chapterName: string | null;
  sourceId: string;
  sourceTitle: string;
}

/**
 * Returns currently locked playable maps (keyed by canonical lowercase mapId) with
 * their Story/SideTask unlock source, based on live `storyStatus.unlockedLocations`
 * and `activeProfile.unlockedLocations`. Ground Zero (`sandbox`) is always unlocked.
 */
export function buildLockedMapUnlockMap(
  storyIndex: StoryIndexResponseDto | null | undefined,
  storyStatus: StoryStatusResponseDto | null | undefined,
  profileUnlockedLocations?: readonly string[] | null
): Map<string, MapLockInfo> {
  const locked = new Map<string, MapLockInfo>();
  const unlocks = storyIndex?.locationUnlocks ?? [];
  if (unlocks.length === 0) return locked;

  const rawUnlocked = [
    ...(storyStatus?.unlockedLocations ?? []),
    ...(profileUnlockedLocations ?? []),
  ];
  const storyStarted = Boolean(
    storyStatus?.chapters?.some(
      (ch) =>
        ch.activeSteps > 0 ||
        ch.completedSteps > 0 ||
        ch.status === TaskStatus.Started ||
        ch.status === TaskStatus.AvailableForFinish ||
        ch.status === TaskStatus.Success
    )
  );
  // Avoid locking every map when no live Story or profile unlock data has been populated.
  if (rawUnlocked.length === 0 && !storyStarted) {
    return locked;
  }

  const unlockedSet = new Set<string>(["sandbox"]);
  for (const raw of rawUnlocked) {
    const norm = normalizeMapBucketId(raw);
    if (norm) unlockedSet.add(norm);
  }

  const stepStatusByLower = buildLowercaseRecordMap(storyStatus?.stepStatuses);
  const chapterNameById = new Map<string, string>();
  for (const ch of storyIndex?.chapters ?? []) {
    if (ch.chapterId) {
      chapterNameById.set(ch.chapterId.trim().toLowerCase(), ch.name);
    }
    for (const step of ch.steps ?? []) {
      const st = stepStatusByLower.get(step.stepId.trim().toLowerCase())?.status;
      if (
        st === TaskStatus.AvailableForStart ||
        st === TaskStatus.Started ||
        st === TaskStatus.AvailableForFinish ||
        st === TaskStatus.Success
      ) {
        for (const mid of extractMapIdsFromRef(step.map)) {
          const normStepMap = normalizeMapBucketId(mid);
          if (normStepMap) unlockedSet.add(normStepMap);
        }
      }
    }
  }

  for (const unlock of unlocks) {
    const normId = normalizeMapBucketId(unlock.mapId);
    if (!normId || unlockedSet.has(normId)) continue;
    if (
      unlock.sourceId &&
      stepStatusByLower.get(unlock.sourceId.trim().toLowerCase())?.status === TaskStatus.Success
    ) {
      continue;
    }
    const existing = locked.get(normId);
    if (existing && existing.sourceKind === "StoryStep" && unlock.sourceKind !== "StoryStep") {
      continue;
    }
    const chapterId = unlock.chapterId ?? null;
    const chapterName = chapterId
      ? (chapterNameById.get(chapterId.trim().toLowerCase()) ?? null)
      : null;
    locked.set(normId, {
      mapId: normId,
      sourceKind: unlock.sourceKind,
      chapterId,
      chapterName,
      sourceId: unlock.sourceId,
      sourceTitle: unlock.sourceTitle,
    });
  }

  return locked;
}
