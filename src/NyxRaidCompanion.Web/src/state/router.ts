export type AppView = "raid-prep" | "tasks" | "tree" | "stash" | "dossier" | "settings";

export type StashTab = "items" | "hideout" | "gunsmith";
export type DossierTab = "overview" | "skills" | "achievements" | "kappa";
export type DashboardTab = StashTab | DossierTab;

export type TasksMode = "trader" | "map" | "unlocks";

export interface RouteState {
  view: AppView;
  trader: string | null;
  map: string | null;
  task: string | null;
  focus: string | null;
  tab: DashboardTab;
  mode: TasksMode;
}

const VALID_STASH_TABS = new Set<StashTab>(["items", "hideout", "gunsmith"]);
const VALID_DOSSIER_TABS = new Set<DossierTab>(["overview", "skills", "achievements", "kappa"]);
const VALID_TABS = new Set<DashboardTab>([...VALID_STASH_TABS, ...VALID_DOSSIER_TABS]);

const VALID_MODES = new Set<TasksMode>(["trader", "map", "unlocks"]);

export function getViewForDashboardTab(tab: DashboardTab): "stash" | "dossier" {
  return VALID_STASH_TABS.has(tab as StashTab) ? "stash" : "dossier";
}

export function getDefaultTabForView(view: AppView): DashboardTab {
  if (view === "stash") return "items";
  return "overview";
}

function normalizeTab(raw: string | null, view?: AppView): DashboardTab {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_TABS.has(value as DashboardTab)) {
    return value as DashboardTab;
  }
  if (value === "quests" || value === "tasks") {
    return view === "stash" ? "items" : "overview";
  }
  return view === "stash" ? "items" : "overview";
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

export function parseRouteFromLocation(search?: string): RouteState {
  const rawSearch = search !== undefined ? search : window.location.search;
  const params = new URLSearchParams(rawSearch);
  const rawView = (params.get("view") ?? "").trim().toLowerCase();
  const rawTab = params.get("tab") ?? params.get("progress");
  const trader = params.get("trader")?.trim() || null;
  const map = params.get("map")?.trim() || null;
  const task = params.get("task")?.trim() || params.get("quest")?.trim() || null;
  const focus = params.get("focus")?.trim() || null;

  let view: AppView = "raid-prep";
  let tab: DashboardTab = "overview";
  let mode: TasksMode = "trader";

  switch (rawView) {
    case "":
    case "raid-prep":
    case "raidprep":
    case "maps":
    case "map":
      view = "raid-prep";
      tab = "overview";
      break;
    case "stash":
      view = "stash";
      tab = normalizeTab(rawTab, "stash");
      if (!VALID_STASH_TABS.has(tab as StashTab)) {
        tab = "items";
      }
      break;
    case "dossier":
      view = "dossier";
      tab = normalizeTab(rawTab, "dossier");
      if (!VALID_DOSSIER_TABS.has(tab as DossierTab)) {
        tab = "overview";
      }
      break;
    case "dashboard":
    case "progress": {
      const normalized = rawTab ? normalizeTab(rawTab) : null;
      if (normalized && VALID_STASH_TABS.has(normalized as StashTab)) {
        view = "stash";
        tab = normalized;
      } else if (
        normalized &&
        VALID_DOSSIER_TABS.has(normalized as DossierTab) &&
        normalized !== "overview"
      ) {
        view = "dossier";
        tab = normalized;
      } else if (rawTab && (rawTab.trim().toLowerCase() === "overview" || rawView === "progress")) {
        view = "dossier";
        tab = "overview";
      } else {
        view = "raid-prep";
        tab = "overview";
      }
      break;
    }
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
      view = "raid-prep";
      tab = "overview";
      mode = "trader";
      break;
  }

  const parsed: RouteState = {
    view,
    trader,
    map,
    task,
    focus,
    tab,
    mode,
  };

  // Normalize legacy ?quest= query param to canonical ?task= in-place when reading window.location
  if (search === undefined && typeof window !== "undefined" && params.has("quest")) {
    pushRoute(parsed, { replace: true });
  }

  return parsed;
}

export function buildSearchFromRoute(route: RouteState): string {
  const params = new URLSearchParams();
  params.set("view", route.view);

  const emitTrader = (route.view === "tasks" && route.mode === "trader") || route.view === "tree";
  const emitMap = route.view === "raid-prep" || (route.view === "tasks" && route.mode === "map");
  const emitFocus = route.view === "tree";

  if (emitTrader && route.trader) {
    params.set("trader", route.trader);
  }
  if (emitMap && route.map) {
    params.set("map", route.map);
  }
  if (emitFocus && route.focus) {
    params.set("focus", route.focus);
  }
  if (route.task) {
    params.set("task", route.task);
  }
  if (route.view === "stash" && route.tab !== "items") {
    params.set("tab", route.tab);
  }
  if (route.view === "dossier" && route.tab !== "overview") {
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
