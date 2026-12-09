/** Computes a rounded percentage clamped to [0, 100], returning emptyFallback when total <= 0. */
export function clampPercent(value: number, total: number, emptyFallback = 0): number {
  if (total <= 0) return emptyFallback;
  return Math.max(0, Math.min(100, Math.round((value / total) * 100)));
}
