import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import {
  BTR_DRIVER_TRADER_ID,
  type BuiltTaskIndex,
  type TraderAccessInfo,
} from "../domain/taskIndex";
import { type Translator, translateWithFallback as tr } from "../i18n";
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

  useEffect(() => {
    setImgFailed(false);
  }, [avatarUrl]);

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
  isTasksLocked: boolean;
  isLockedByLevelOnly: boolean;
  badgeText: string;
  detailText: string;
}

export function describeTraderAccess(
  traderId: string,
  access: TraderAccessInfo,
  taskIndex: BuiltTaskIndex,
  t: Translator
): TraderAccessDisplay {
  const isHardLocked = access.kind === "trader_locked";
  const isTasksLocked = access.kind === "tasks_locked";
  const unlockTask = access.unlockTaskId ? taskIndex.taskById.get(access.unlockTaskId) : null;
  const isLockedByLevelOnly =
    isTasksLocked &&
    access.unlockLevel !== null &&
    (!access.unlockTaskId || unlockTask?.traderId === traderId);

  if (isHardLocked) {
    const isBtrDriver = traderId.trim().toLowerCase() === BTR_DRIVER_TRADER_ID;
    return {
      kind: access.kind,
      isHardLocked: true,
      isTasksLocked: false,
      isLockedByLevelOnly: false,
      badgeText: t("status.locked"),
      detailText:
        !access.unlockTaskId && access.storyUnlock
          ? t("story.traderUnlockViaStory", {
              chapter: access.storyUnlock.chapterName,
              step: access.storyUnlock.stepTitle,
            })
          : access.unlockTaskTitle
            ? t("traders.unlockViaQuest", { quest: access.unlockTaskTitle })
            : access.unlockLevel !== null
              ? t("common.levelPlus", { level: access.unlockLevel })
              : isBtrDriver
                ? tr(t, "traders.unlockBtrInRaid", "Meet BTR Driver in raid")
                : t("status.locked"),
    };
  }

  if (isTasksLocked) {
    const badgeText = isLockedByLevelOnly
      ? t("traders.tasksLevelBadge", { level: access.unlockLevel ?? 1 })
      : t("traders.tasksLockedBadge");
    const detailText = isLockedByLevelOnly
      ? access.unlockTaskTitle
        ? t("traders.tasksLevelHint", {
            level: access.unlockLevel ?? 1,
            quest: access.unlockTaskTitle,
          })
        : badgeText
      : access.unlockTaskTitle
        ? t("traders.unlockViaQuest", { quest: access.unlockTaskTitle })
        : access.unlockLevel !== null
          ? t("traders.tasksLevelBadge", { level: access.unlockLevel })
          : badgeText;

    return {
      kind: access.kind,
      isHardLocked: false,
      isTasksLocked: true,
      isLockedByLevelOnly,
      badgeText,
      detailText,
    };
  }

  return {
    kind: access.kind,
    isHardLocked: false,
    isTasksLocked: false,
    isLockedByLevelOnly: false,
    badgeText: "",
    detailText: "",
  };
}
