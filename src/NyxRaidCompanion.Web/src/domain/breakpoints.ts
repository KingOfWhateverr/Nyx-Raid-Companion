/**
 * Shared JS viewport breakpoints matching `src/styles/responsive.css`.
 * Keep these numbers in sync with the CSS `@media` queries.
 */

/** Max width (inclusive) where split list/detail views stack vertically into a single column. */
export const STACKED_SPLIT_MAX_WIDTH = 820;

/** Min width (inclusive) where Task Tree docks the Task Detail inspector beside the graph. */
export const DOCKED_TREE_INSPECTOR_MIN_WIDTH = 1280;

export function isStackedSplitViewport(): boolean {
  return typeof window !== "undefined" && window.innerWidth <= STACKED_SPLIT_MAX_WIDTH;
}
