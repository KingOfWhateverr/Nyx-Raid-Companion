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
