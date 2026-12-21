import type { TaskEventMetadataDto, TaskRewardDto } from "../types/api";
import { t } from "./index";
import type { TranslationKey } from "./types";

export type CanonicalEventCategory = "christmas" | "halloween" | "mortarStrikes" | "event";

export interface EventBadgeDisplay {
  primaryCategory: CanonicalEventCategory;
  cssClass: string;
  label: string;
  categories: CanonicalEventCategory[];
}

function normalizeEventCategory(raw: string | null | undefined): CanonicalEventCategory {
  const token = (raw ?? "")
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9]/g, "");
  if (token === "christmas" || token === "xmas") return "christmas";
  if (token === "halloween") return "halloween";
  if (token === "mortar" || token === "mortarstrike" || token === "mortarstrikes") {
    return "mortarStrikes";
  }
  return "event";
}

function getEventCategoryCssClass(category: CanonicalEventCategory): string {
  switch (category) {
    case "christmas":
      return "is-christmas";
    case "halloween":
      return "is-halloween";
    case "mortarStrikes":
      return "is-mortar";
    default:
      return "is-event";
  }
}

function getEventCategoryLabel(
  category: CanonicalEventCategory,
  localeCode?: string | null
): string {
  switch (category) {
    case "christmas":
      return t(localeCode, "event.christmas");
    case "halloween":
      return t(localeCode, "event.halloween");
    case "mortarStrikes":
      return t(localeCode, "event.mortarStrikes");
    default:
      return t(localeCode, "event.event");
  }
}

function getTaskEventCategories(
  event: TaskEventMetadataDto | null | undefined
): CanonicalEventCategory[] {
  if (!event) return [];
  const raw = event.categories ?? [];
  const normalized: CanonicalEventCategory[] = [];
  const seen = new Set<CanonicalEventCategory>();
  for (const entry of raw) {
    const cat = normalizeEventCategory(entry);
    if (!seen.has(cat)) {
      seen.add(cat);
      normalized.push(cat);
    }
  }
  // Drop generic "event" if more specific seasonal/event categories exist
  if (normalized.length > 1 && seen.has("event")) {
    return normalized.filter((c) => c !== "event");
  }
  return normalized.length > 0 ? normalized : ["event"];
}

export function getEventBadgeDisplay(
  event: TaskEventMetadataDto | null | undefined,
  localeCode?: string | null
): EventBadgeDisplay | null {
  if (!event) return null;
  const categories = getTaskEventCategories(event);
  const primaryCategory = categories[0] ?? "event";
  const label = categories.map((cat) => getEventCategoryLabel(cat, localeCode)).join(" · ");

  return {
    primaryCategory,
    cssClass: getEventCategoryCssClass(primaryCategory),
    label,
    categories,
  };
}

const REWARD_TYPE_KEYS: Record<string, TranslationKey> = {
  experience: "reward.experience",
  item: "reward.item",
  assortmentunlock: "reward.assortmentUnlock",
  productionscheme: "reward.productionScheme",
  traderserviceunlock: "reward.serviceUnlock",
  serviceunlock: "reward.serviceUnlock",
  traderstanding: "reward.traderStanding",
  traderstandingrestore: "reward.traderStandingRestore",
  traderstandingreset: "reward.traderStandingReset",
  traderunlock: "reward.traderUnlock",
  locationunlock: "reward.locationUnlock",
  traderdialogueunlock: "reward.traderDialogueUnlock",
  customizationunlock: "reward.customizationUnlock",
  customizationdirect: "objectiveType.hideout",
  pockets: "reward.pockets",
  achievement: "reward.achievement",
  skill: "reward.skill",
  questunlock: "reward.questUnlock",
  taskunlock: "reward.questUnlock",
  task: "reward.questUnlock",
  webpromocode: "reward.webPromoCode",
  notificationpopup: "reward.notificationPopup",
};

export function formatRewardTypeLabel(
  rewardType: string | null | undefined,
  localeCode?: string | null
): string {
  const raw = (rewardType ?? "").trim();
  if (!raw) return t(localeCode, "reward.fallbackLabel");
  const key = REWARD_TYPE_KEYS[raw.toLowerCase()];
  return key ? t(localeCode, key) : raw;
}

const LEGACY_ON_ACCEPT_SUFFIX_RE = /\s*\(on accept\)\s*$/i;

export function formatRewardDisplay(
  reward: Pick<TaskRewardDto, "type" | "label" | "sourceItemTpl" | "stage">,
  localeCode?: string | null
): { typeLabel: string; label: string; isOnAccept: boolean } {
  const rawLabel = (reward.label ?? "").trim();
  const hasLegacySuffix = LEGACY_ON_ACCEPT_SUFFIX_RE.test(rawLabel);
  const cleanLabel = hasLegacySuffix
    ? rawLabel.replace(LEGACY_ON_ACCEPT_SUFFIX_RE, "").trim()
    : rawLabel;

  const isOnAccept = reward.stage?.trim().toLowerCase() === "started" || hasLegacySuffix;

  return {
    typeLabel: formatRewardTypeLabel(reward.type, localeCode),
    label: cleanLabel || reward.sourceItemTpl || t(localeCode, "reward.fallbackLabel"),
    isOnAccept,
  };
}

const OBJECTIVE_TYPE_KEYS: Record<string, TranslationKey> = {
  weaponassembly: "objectiveType.weaponAssembly",
  exploration: "objectiveType.exploration",
  visit: "objectiveType.exploration",
  visitplace: "objectiveType.exploration",
  completion: "objectiveType.completion",
  elimination: "objectiveType.elimination",
  kill: "objectiveType.elimination",
  handover: "objectiveType.handover",
  handoveritem: "objectiveType.handover",
  itemhandover: "objectiveType.handover",
  itemdelivery: "objectiveType.handover",
  placebeacon: "objectiveType.placeBeacon",
  leaveitematlocation: "objectiveType.placeBeacon",
  leaveitematlocationcondition: "objectiveType.placeBeacon",
  placeitem: "objectiveType.placeBeacon",
  plant: "objectiveType.placeBeacon",
  launchflare: "objectiveType.placeBeacon",
  discover: "objectiveType.discover",
  pickup: "objectiveType.discover",
  finditem: "objectiveType.discover",
  collectitem: "objectiveType.discover",
  multi: "objectiveType.multi",
  countercreator: "objectiveType.multi",
  loyalty: "objectiveType.loyalty",
  traderloyalty: "objectiveType.loyalty",
  standing: "objectiveType.standing",
  traderstanding: "objectiveType.standing",
  skill: "objectiveType.skill",
  merchant: "objectiveType.merchant",
  extract: "objectiveType.extract",
  exitstatus: "objectiveType.extract",
  exitname: "objectiveType.extract",
  survive: "objectiveType.survive",
  level: "objectiveType.level",
  quest: "objectiveType.quest",
  task: "objectiveType.quest",
  useitem: "objectiveType.useItem",
  health: "objectiveType.health",
  heal: "objectiveType.health",
  repair: "objectiveType.repair",
  shoot: "objectiveType.shots",
  shots: "objectiveType.shots",
  hideout: "objectiveType.hideout",
  hideoutarea: "objectiveType.hideout",
  completableitem: "objectiveType.completableItem",
  locationtrigger: "objectiveType.locationTrigger",
  hasitem: "objectiveType.hasItem",
  searchanddestroy: "objectiveType.searchAndDestroy",
  prestigelevel: "objectiveType.prestigeLevel",
  globalvariablevalue: "objectiveType.globalVariable",
};

export function formatObjectiveTypeLabel(
  taskType: string | null | undefined,
  localeCode?: string | null
): string {
  const raw = (taskType ?? "").trim();
  if (!raw) return t(localeCode, "objectiveType.completion");
  const key = OBJECTIVE_TYPE_KEYS[raw.toLowerCase()];
  return key ? t(localeCode, key) : raw;
}
