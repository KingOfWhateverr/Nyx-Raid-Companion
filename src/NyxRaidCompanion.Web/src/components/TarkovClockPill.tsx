import { useEffect, useState } from "preact/hooks";
import { translateWithFallback as tr } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import type { RaidBoardMetaDto } from "../types/api";

export function computeTarkovTimes(nowUtcMs: number, acceleration = 7) {
  const day = 86_400_000;
  const ms = (((nowUtcMs * acceleration + 3 * 3600_000) % day) + day) % day;
  const left = { hours: Math.floor(ms / 3600_000), minutes: Math.floor(ms / 60_000) % 60 };
  return { left, right: { hours: (left.hours + 12) % 24, minutes: left.minutes } };
}

export function isHourInWindow(hour: number, startHour: number, endHour: number) {
  return (
    startHour === endHour ||
    (startHour < endHour
      ? hour >= startHour && hour < endHour
      : hour >= startHour || hour < endHour)
  );
}

export function formatTarkovClock(hours: number, minutes: number) {
  return [hours, minutes].map((n) => String(n).padStart(2, "0")).join(":");
}

// Both pills must share the same origin even if Raid Prep opens later.
const offsets = new WeakMap<RaidBoardMetaDto, number>();
function serverNow(meta?: RaidBoardMetaDto | null) {
  const now = Date.now();
  if (!meta || meta.serverTimeUtcMs == null) return now;
  const offset = offsets.get(meta) ?? meta.serverTimeUtcMs - now;
  offsets.set(meta, offset);
  return now + offset;
}

export function TarkovClockPill({
  meta,
  selectedMapId,
  windows = [],
}: {
  meta?: RaidBoardMetaDto | null;
  selectedMapId?: string | null;
  windows?: readonly { from: number; to: number }[];
}) {
  const { t } = useTranslation();
  const fixed = /^factory4_(day|night)$/i.test(selectedMapId ?? "");
  const [now, setNow] = useState(() => serverNow(meta));
  useEffect(() => {
    setNow(serverNow(meta));
    if (fixed) return;
    const timer = setInterval(() => setNow(serverNow(meta)), 1000);
    return () => clearInterval(timer);
  }, [meta, fixed]);
  const { left, right } = fixed
    ? { left: { hours: 15, minutes: 28 }, right: { hours: 3, minutes: 28 } }
    : computeTarkovTimes(now, meta?.tarkovTimeAcceleration);
  const cues = new Set<string>();
  const leftLabel = tr(t, "clock.slotLeft", "Left");
  const rightLabel = tr(t, "clock.slotRight", "Right");
  for (const { from, to } of windows) {
    for (const [slot, time] of [
      [leftLabel, left],
      [rightLabel, right],
    ] as const) {
      if (isHourInWindow(time.hours + time.minutes / 60, from, to)) {
        const isNight = from > to || from >= 20 || to <= 6;
        cues.add(
          isNight
            ? tr(t, "clock.nightWindowActive", "Night window active on {slot} slot", { slot })
            : tr(t, "clock.dayWindowActive", "Day window active on {slot} slot", { slot })
        );
      }
    }
  }
  return (
    <>
      <span
        class="nrc-tag nrc-mono nrc-tarkov-clock"
        title={tr(t, "clock.title", "Tarkov time · Left / Right")}
        style={{ whiteSpace: "nowrap" }}
      >
        {formatTarkovClock(left.hours, left.minutes)} /{" "}
        {formatTarkovClock(right.hours, right.minutes)}
      </span>
      {windows.length > 0 && (
        <span class={cues.size ? "nrc-ok-text nrc-text-xs" : "nrc-text-muted nrc-text-xs"}>
          {[...cues].join(" · ") || tr(t, "clock.outsideTaskWindows", "Outside task windows")}
        </span>
      )}
    </>
  );
}
