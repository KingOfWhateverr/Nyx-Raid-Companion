import { PEACEKEEPER_TRADER_ID } from "../../domain/eftIds";
import type {
  AchievementEntryDto,
  AchievementProgressResponseDto,
  TaskStatusTraderInfoDto,
  TraderLoyaltyThresholdDto,
} from "../../types/api";

/** Computes a rounded percentage clamped to [0, 100], returning emptyFallback when total <= 0. */
export function clampPercent(value: number, total: number, emptyFallback = 0): number {
  if (total <= 0) return emptyFallback;
  return Math.max(0, Math.min(100, Math.round((value / total) * 100)));
}

/** Formats remaining seconds until a future Unix timestamp into a compact countdown string. */
export function formatCountdown(
  completeTimeUnix: number | null | undefined,
  nowUnix: number
): string {
  if (
    completeTimeUnix === null ||
    completeTimeUnix === undefined ||
    !Number.isFinite(completeTimeUnix) ||
    completeTimeUnix <= 0
  ) {
    return "";
  }
  const remaining = Math.max(0, Math.floor(completeTimeUnix) - nowUnix);
  if (remaining <= 0) {
    return "";
  }
  if (remaining >= 86400) {
    const days = Math.floor(remaining / 86400);
    const hours = Math.floor((remaining % 86400) / 3600);
    return hours > 0 ? `${days}d ${hours}h` : `${days}d`;
  }
  if (remaining >= 3600) {
    const hours = Math.floor(remaining / 3600);
    const mins = Math.floor((remaining % 3600) / 60);
    const secs = remaining % 60;
    return `${hours}h ${String(mins).padStart(2, "0")}m ${String(secs).padStart(2, "0")}s`;
  }
  if (remaining >= 60) {
    const mins = Math.floor(remaining / 60);
    const secs = remaining % 60;
    return `${mins}m ${String(secs).padStart(2, "0")}s`;
  }
  return `${remaining}s`;
}

export interface NextLoyaltyGap {
  currentLoyaltyLevel: number;
  nextLoyaltyLevel: number;
  isMaxLevel: boolean;
  requiredLevel: number;
  levelGap: number;
  levelMet: boolean;
  requiredSalesSum: number;
  salesGap: number;
  salesMet: boolean;
  requiredStanding: number;
  standingGap: number;
  standingMet: boolean;
  allMet: boolean;
}

/** Computes remaining level, sales, and reputation requirements to reach the next trader loyalty level. */
export function computeNextLoyaltyGap(
  info: Pick<TaskStatusTraderInfoDto, "loyaltyLevel" | "salesSum" | "standing"> | null | undefined,
  thresholds: readonly TraderLoyaltyThresholdDto[] | null | undefined,
  playerLevel: number
): NextLoyaltyGap | null {
  if (!info) return null;

  const sorted = [...(thresholds ?? [])]
    .filter((entry): entry is TraderLoyaltyThresholdDto => Boolean(entry))
    .sort((a, b) => a.loyaltyLevel - b.loyaltyLevel);

  const nextThreshold = sorted.find((entry) => entry.loyaltyLevel > info.loyaltyLevel);
  if (!nextThreshold) {
    if (sorted.length > 0 || info.loyaltyLevel >= 4) {
      return {
        currentLoyaltyLevel: info.loyaltyLevel,
        nextLoyaltyLevel: info.loyaltyLevel,
        isMaxLevel: true,
        requiredLevel: 0,
        levelGap: 0,
        levelMet: true,
        requiredSalesSum: 0,
        salesGap: 0,
        salesMet: true,
        requiredStanding: 0,
        standingGap: 0,
        standingMet: true,
        allMet: true,
      };
    }
    return null;
  }

  const requiredLevel = Math.max(0, nextThreshold.minLevel);
  const levelGap = Math.max(0, requiredLevel - Math.max(0, playerLevel));
  const levelMet = levelGap <= 0;

  const requiredSalesSum = Math.max(0, nextThreshold.minSalesSum);
  const salesGap = Math.max(0, Math.round(requiredSalesSum - info.salesSum));
  const salesMet = salesGap <= 0;

  const requiredStanding = nextThreshold.minStanding;
  const rawStandingGap = Math.max(
    0,
    Math.round((requiredStanding - info.standing) * 10000) / 10000
  );
  const standingGap = rawStandingGap <= 1e-6 ? 0 : rawStandingGap;
  const standingMet = standingGap === 0;

  return {
    currentLoyaltyLevel: info.loyaltyLevel,
    nextLoyaltyLevel: nextThreshold.loyaltyLevel,
    isMaxLevel: false,
    requiredLevel,
    levelGap,
    levelMet,
    requiredSalesSum,
    salesGap,
    salesMet,
    requiredStanding,
    standingGap,
    standingMet,
    allMet: levelMet && salesMet && standingMet,
  };
}

/** Formats trader sales/spend amounts compactly with the trader's currency symbol. */
export function formatTraderSalesCompact(amount: number, traderIdOrSlug?: string | null): string {
  const norm = (traderIdOrSlug ?? "").trim().toLowerCase();
  const isUsd = norm === "peacekeeper" || norm === PEACEKEEPER_TRADER_ID;
  const symbol = isUsd ? "$" : "₽";
  const safe = Math.max(0, amount);
  if (safe >= 1_000_000) {
    const millions = safe / 1_000_000;
    const text = Number.isInteger(millions) ? millions.toFixed(0) : millions.toFixed(1);
    return `${symbol}${text.replace(/\.0$/, "")}M`;
  }
  if (safe >= 1_000) {
    const thousands = safe / 1_000;
    const text =
      thousands >= 100 || Number.isInteger(thousands)
        ? Math.round(thousands).toString()
        : thousands.toFixed(1).replace(/\.0$/, "");
    return `${symbol}${text}k`;
  }
  return `${symbol}${Math.round(safe)}`;
}

type AchievementSummary = AchievementProgressResponseDto["summary"];

const EMPTY_ACHIEVEMENT_SUMMARY: AchievementSummary = {
  total: 0,
  unlocked: 0,
  commonTotal: 0,
  commonUnlocked: 0,
  rareTotal: 0,
  rareUnlocked: 0,
  legendaryTotal: 0,
  legendaryUnlocked: 0,
};

export interface ExtraRaritySummary {
  key: string;
  display: string;
  unlocked: number;
  total: number;
}

function computeExtraRaritySummaries(
  achievements: readonly AchievementEntryDto[]
): ExtraRaritySummary[] {
  const byKey = new Map<string, ExtraRaritySummary>();
  for (const ach of achievements) {
    const raw = (ach.rarity ?? "").trim();
    const norm = raw.toLowerCase();
    if (!norm || norm === "common" || norm === "rare" || norm === "legendary") {
      continue;
    }
    let entry = byKey.get(norm);
    if (!entry) {
      entry = {
        key: norm,
        display: raw.charAt(0).toUpperCase() + raw.slice(1),
        unlocked: 0,
        total: 0,
      };
      byKey.set(norm, entry);
    }
    entry.total++;
    if (ach.isUnlocked) entry.unlocked++;
  }
  return Array.from(byKey.values()).sort((a, b) => a.display.localeCompare(b.display));
}

/**
 * Filters archived/unobtainable achievements (unless unlocked or enabled in Settings)
 * and recomputes summary counts so Overview and Achievements stay in sync.
 */
export function filterVisibleAchievements(
  progress: AchievementProgressResponseDto | null | undefined,
  showArchived: boolean
): {
  achievements: AchievementEntryDto[];
  summary: AchievementSummary;
  extraRarities: ExtraRaritySummary[];
  archivedHiddenCount: number;
} {
  const all = progress?.achievements ?? [];
  if (all.length === 0) {
    return {
      achievements: [],
      summary: progress?.summary ?? EMPTY_ACHIEVEMENT_SUMMARY,
      extraRarities: [],
      archivedHiddenCount: 0,
    };
  }

  let archivedHiddenCount = 0;
  const visible: AchievementEntryDto[] = [];
  for (const ach of all) {
    if (!showArchived && ach.isUnobtainable && !ach.isUnlocked) {
      archivedHiddenCount++;
      continue;
    }
    visible.push(ach);
  }

  const extraRarities = computeExtraRaritySummaries(visible);

  if (archivedHiddenCount === 0 && progress?.summary) {
    return {
      achievements: visible,
      summary: progress.summary,
      extraRarities,
      archivedHiddenCount: 0,
    };
  }

  let unlocked = 0;
  let commonTotal = 0;
  let commonUnlocked = 0;
  let rareTotal = 0;
  let rareUnlocked = 0;
  let legendaryTotal = 0;
  let legendaryUnlocked = 0;
  for (const ach of visible) {
    if (ach.isUnlocked) unlocked++;
    const r = (ach.rarity ?? "").trim().toLowerCase();
    if (r === "legendary") {
      legendaryTotal++;
      if (ach.isUnlocked) legendaryUnlocked++;
    } else if (r === "rare") {
      rareTotal++;
      if (ach.isUnlocked) rareUnlocked++;
    } else if (r === "common" || !r) {
      commonTotal++;
      if (ach.isUnlocked) commonUnlocked++;
    }
  }

  return {
    achievements: visible,
    summary: {
      total: visible.length,
      unlocked,
      commonTotal,
      commonUnlocked,
      rareTotal,
      rareUnlocked,
      legendaryTotal,
      legendaryUnlocked,
    },
    extraRarities,
    archivedHiddenCount,
  };
}
