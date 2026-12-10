export type AppView = "dashboard" | "tasks" | "tree" | "settings";

export type DashboardTab =
  | "overview"
  | "items"
  | "hideout"
  | "gunsmith"
  | "skills"
  | "achievements"
  | "kappa";

export type ProgressTab = DashboardTab;

export type TasksMode = "trader" | "map" | "unlocks";

export interface RouteState {
  view: AppView;
  trader: string | null;
  map: string | null;
  quest: string | null;
  focus: string | null;
  tab: DashboardTab;
  mode: TasksMode;
}

const VALID_TABS = new Set<DashboardTab>([
  "overview",
  "items",
  "hideout",
  "gunsmith",
  "skills",
  "achievements",
  "kappa",
]);

const VALID_MODES = new Set<TasksMode>(["trader", "map", "unlocks"]);

function normalizeTab(raw: string | null): DashboardTab {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_TABS.has(value as DashboardTab)) {
    return value as DashboardTab;
  }
  if (value === "quests") {
    return "overview";
  }
  return "overview";
}

function normalizeMode(raw: string | null): TasksMode {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_MODES.has(value as TasksMode)) {
    return value as TasksMode;
  }
  switch (value) {
    case "traders":
      return "trader";
    case "maps":
      return "map";
    case "catalog":
    case "name":
      return "unlocks";
    default:
      return "trader";
  }
}

export function parseRouteFromLocation(search: string = window.location.search): RouteState {
  const params = new URLSearchParams(search);
  const rawView = (params.get("view") ?? "").trim().toLowerCase();
  const trader = params.get("trader")?.trim() || null;
  const map = params.get("map")?.trim() || null;
  const quest = params.get("quest")?.trim() || null;
  const focus = params.get("focus")?.trim() || null;

  let view: AppView = "dashboard";
  let tab: DashboardTab = "overview";
  let mode: TasksMode = "trader";

  switch (rawView) {
    case "dashboard":
    case "progress":
      view = "dashboard";
      tab = normalizeTab(params.get("tab") ?? params.get("progress"));
      break;
    case "maps":
    case "map":
      view = "dashboard";
      tab = "overview";
      break;
    case "tasks":
      view = "tasks";
      mode = normalizeMode(params.get("mode"));
      break;
    case "traders":
    case "trader":
      view = "tasks";
      mode = "trader";
      break;
    case "catalog":
    case "name":
      view = "tasks";
      mode = "unlocks";
      break;
    case "tree":
    case "graph":
      view = "tree";
      break;
    case "settings":
      view = "settings";
      break;
    default:
      view = "dashboard";
      tab = "overview";
      mode = "trader";
      break;
  }

  return {
    view,
    trader,
    map,
    quest,
    focus,
    tab,
    mode,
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
  if (route.view === "dashboard" && route.tab !== "overview") {
    params.set("tab", route.tab);
  }
  if (route.view === "tasks" && route.mode !== "trader") {
    params.set("mode", route.mode);
  }

  const qs = params.toString();
  return qs ? `?${qs}` : "";
}

export function pushRoute(next: RouteState, options: { replace?: boolean } = {}): void {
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
