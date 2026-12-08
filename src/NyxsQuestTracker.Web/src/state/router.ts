export type AppView =
  | "tree"
  | "traders"
  | "maps"
  | "catalog"
  | "progress"
  | "settings";

export type ProgressTab =
  | "overview"
  | "items"
  | "gunsmith"
  | "hideout"
  | "skills";

export interface RouteState {
  view: AppView;
  trader: string | null;
  map: string | null;
  quest: string | null;
  focus: string | null;
  tab: ProgressTab;
}

const VALID_VIEWS = new Set<AppView>([
  "tree",
  "traders",
  "maps",
  "catalog",
  "progress",
  "settings",
]);

const VALID_TABS = new Set<ProgressTab>([
  "overview",
  "items",
  "gunsmith",
  "hideout",
  "skills",
]);

function normalizeView(raw: string | null): AppView {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_VIEWS.has(value as AppView)) {
    return value as AppView;
  }
  switch (value) {
    case "graph":
      return "tree";
    case "trader":
      return "traders";
    case "map":
      return "maps";
    case "name":
      return "catalog";
    default:
      return "tree";
  }
}

function normalizeTab(raw: string | null): ProgressTab {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_TABS.has(value as ProgressTab)) {
    return value as ProgressTab;
  }
  if (value === "quests" || value === "kappa") {
    return "overview";
  }
  return "overview";
}

export function parseRouteFromLocation(search: string = window.location.search): RouteState {
  const params = new URLSearchParams(search);
  const view = normalizeView(params.get("view"));
  const tab = normalizeTab(params.get("tab") ?? params.get("progress"));
  const trader = params.get("trader")?.trim() || null;
  const map = params.get("map")?.trim() || null;
  const quest = params.get("quest")?.trim() || null;
  const focus = params.get("focus")?.trim() || null;

  return {
    view,
    trader,
    map,
    quest,
    focus,
    tab,
  };
}

export function buildSearchFromRoute(route: RouteState): string {
  const params = new URLSearchParams();
  params.set("view", route.view);

  if (route.trader) {
    params.set("trader", route.trader);
  }
  if (route.map) {
    params.set("map", route.map);
  }
  if (route.focus) {
    params.set("focus", route.focus);
  }
  if (route.quest) {
    params.set("quest", route.quest);
  }
  if (route.view === "progress" || route.tab !== "overview") {
    params.set("tab", route.tab);
  }

  const qs = params.toString();
  return qs ? `?${qs}` : "";
}

export function pushRoute(
  next: RouteState,
  options: { replace?: boolean } = {}
): void {
  const targetSearch = buildSearchFromRoute(next);
  if (window.location.search === targetSearch) {
    return;
  }
  const nextUrl = `${window.location.pathname}${targetSearch}${window.location.hash}`;
  if (options.replace) {
    window.history.replaceState(null, "", nextUrl);
  } else {
    window.history.pushState(null, "", nextUrl);
  }
}
