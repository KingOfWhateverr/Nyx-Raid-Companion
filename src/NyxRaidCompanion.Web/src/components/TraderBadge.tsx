import type { JSX } from "preact";
import { useState } from "preact/hooks";
import type { BuiltQuestIndex, TraderAccessInfo } from "../domain/questIndex";
import type { Translator } from "../i18n";
import { IconLock } from "./Icons";

interface TraderAvatarProps {
  traderId: string;
  name: string;
  avatarUrl?: string | null;
  color: string;
  size?: number;
  locked?: boolean;
}

function getInitials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  if (parts.length === 0) return "?";
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase();
  return `${parts[0][0]}${parts[parts.length - 1][0]}`.toUpperCase();
}

export function TraderAvatar({
  name,
  avatarUrl,
  color,
  size = 24,
  locked = false,
}: TraderAvatarProps): JSX.Element {
  const [imgFailed, setImgFailed] = useState(false);

  const avatar =
    avatarUrl && !imgFailed ? (
      <img
        src={avatarUrl}
        alt={name}
        width={size}
        height={size}
        class="nrc-trader-avatar"
        style={{ borderColor: color, width: `${size}px`, height: `${size}px` }}
        loading="lazy"
        onError={() => setImgFailed(true)}
      />
    ) : (
      <span
        class="nrc-trader-avatar-fallback"
        style={{
          borderColor: color,
          color,
          width: `${size}px`,
          height: `${size}px`,
          fontSize: `${Math.max(9, Math.floor(size * 0.4))}px`,
        }}
        aria-hidden="true"
      >
        {getInitials(name)}
      </span>
    );

  if (!locked) {
    return avatar;
  }

  return (
    <span class="nrc-trader-avatar-wrap is-locked">
      {avatar}
      <span class="nrc-trader-lock-badge" aria-hidden="true">
        <IconLock size={Math.max(8, Math.round(size * 0.36))} />
      </span>
    </span>
  );
}

export interface TraderAccessDisplay {
  kind: TraderAccessInfo["kind"];
  isHardLocked: boolean;
  isQuestsLocked: boolean;
  isPureLevelGate: boolean;
  badgeText: string;
  detailText: string;
}

export function describeTraderAccess(
  traderId: string,
  access: TraderAccessInfo,
  questIndex: BuiltQuestIndex,
  t: Translator
): TraderAccessDisplay {
  const isHardLocked = access.kind === "trader_locked";
  const isQuestsLocked = access.kind === "quests_locked";
  const unlockQuest = access.unlockQuestId ? questIndex.questById.get(access.unlockQuestId) : null;
  const isPureLevelGate =
    isQuestsLocked &&
    access.unlockLevel !== null &&
    (!access.unlockQuestId || unlockQuest?.traderId === traderId);

  if (isHardLocked) {
    return {
      kind: access.kind,
      isHardLocked: true,
      isQuestsLocked: false,
      isPureLevelGate: false,
      badgeText: t("status.locked"),
      detailText: access.unlockQuestTitle
        ? t("traders.unlockViaQuest", { quest: access.unlockQuestTitle })
        : access.unlockLevel !== null
          ? t("common.levelPlus", { level: access.unlockLevel })
          : t("status.locked"),
    };
  }

  if (isQuestsLocked) {
    const badgeText = isPureLevelGate
      ? t("traders.tasksLevelBadge", { level: access.unlockLevel ?? 1 })
      : t("traders.tasksLockedBadge");
    const detailText = isPureLevelGate
      ? access.unlockQuestTitle
        ? t("traders.tasksLevelHint", {
            level: access.unlockLevel ?? 1,
            quest: access.unlockQuestTitle,
          })
        : badgeText
      : access.unlockQuestTitle
        ? t("traders.unlockViaQuest", { quest: access.unlockQuestTitle })
        : access.unlockLevel !== null
          ? t("traders.tasksLevelBadge", { level: access.unlockLevel })
          : badgeText;

    return {
      kind: access.kind,
      isHardLocked: false,
      isQuestsLocked: true,
      isPureLevelGate,
      badgeText,
      detailText,
    };
  }

  return {
    kind: access.kind,
    isHardLocked: false,
    isQuestsLocked: false,
    isPureLevelGate: false,
    badgeText: "",
    detailText: "",
  };
}
