// "dossier" is retained as a backward-compatible URL route key mapping to the Profile view.
export type AppView = "raid-prep" | "story" | "tasks" | "tree" | "stash" | "dossier" | "settings";

export type StoryTab = "chapters" | "evidence" | "tapes" | "watchlist" | "endings";
export type StashTab = "items" | "hideout" | "crafting" | "gunsmith";
export type DossierTab = "overview" | "achievements" | "kappa";
export type DashboardTab = StashTab | DossierTab | "skills"; // Legacy progress query only.

export type TasksMode = "trader" | "map" | "unlocks";

export interface RouteState {
  view: AppView;
  trader: string | null;
  map: string | null;
  task: string | null;
  focus: string | null;
  tab: DashboardTab;
  mode: TasksMode;
  storyTab: StoryTab;
  chapter: string | null;
  profile?: string | null;
}

const VALID_STORY_TABS = new Set<StoryTab>([
  "chapters",
  "evidence",
  "tapes",
  "watchlist",
  "endings",
]);
const VALID_STASH_TABS = new Set<StashTab>(["items", "hideout", "crafting", "gunsmith"]);
const VALID_DOSSIER_TABS = new Set<DossierTab>(["overview", "achievements", "kappa"]);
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
  return view === "stash" ? "items" : "overview";
}

function normalizeStoryTab(raw: string | null): StoryTab {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_STORY_TABS.has(value as StoryTab)) {
    return value as StoryTab;
  }
  return "chapters";
}

function normalizeMode(raw: string | null): TasksMode {
  const value = (raw ?? "").trim().toLowerCase();
  if (VALID_MODES.has(value as TasksMode)) {
    return value as TasksMode;
  }
  switch (value) {
    case "maps":
      return "map";
    case "catalog":
    case "name":
      return "unlocks";
    default:
      return "trader";
  }
}

const DOSSIER_HASH = /^#(profile|dossier)(?:\/([^/?#]*))?\/?$/i;

export function parseRouteFromLocation(search?: string): RouteState {
  const [query, fragment] = (search ?? window.location.search).split("#", 2);
  const hash = search === undefined ? window.location.hash : fragment && `#${fragment}`;
  const bookmark = hash?.match(DOSSIER_HASH);
  const params = new URLSearchParams(query);
  const rawView = (bookmark?.[1] ?? params.get("view") ?? "").trim().toLowerCase();
  const rawTab = bookmark ? (bookmark[2] ?? null) : (params.get("tab") ?? params.get("progress"));
  const trader = params.get("trader")?.trim() || null;
  const map = params.get("map")?.trim() || null;
  const task = params.get("task")?.trim() || null;
  const focus = params.get("focus")?.trim() || null;
  const rawStoryTab = params.get("storyTab");
  const chapter = params.get("chapter")?.trim() || null;
  const profile = params.get("profile")?.trim() || null;

  let view: AppView = "raid-prep";
  let tab: DashboardTab = "overview";
  let mode: TasksMode = "trader";
  let storyTab: StoryTab = "chapters";

  switch (rawView) {
    case "":
    case "raid-prep":
    case "raidprep":
    case "maps":
    case "map":
      view = "raid-prep";
      tab = "overview";
      break;
    case "story":
    case "storyline":
      view = "story";
      storyTab = normalizeStoryTab(rawStoryTab);
      break;
    case "stash":
      view = "stash";
      tab = normalizeTab(rawTab, "stash");
      if (!VALID_STASH_TABS.has(tab as StashTab)) {
        tab = "items";
      }
      break;
    case "profile":
    case "dossier":
      view = "dossier";
      tab = normalizeTab(rawTab, "dossier");
      if (!VALID_DOSSIER_TABS.has(tab as DossierTab)) {
        tab = "overview";
      }
      break;
    case "dashboard":
    case "progress": {
      if (rawTab?.trim().toLowerCase() === "skills") {
        view = "dossier";
        tab = rawView === "progress" && !params.has("tab") ? "skills" : "overview";
        break;
      }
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

  return {
    view,
    trader,
    map,
    task,
    focus,
    tab,
    mode,
    storyTab,
    chapter: view === "story" ? chapter : null,
    ...(profile ? { profile } : {}),
  };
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
  if (route.view === "story") {
    if (route.storyTab && route.storyTab !== "chapters") {
      params.set("storyTab", route.storyTab);
    }
    if (route.chapter) {
      params.set("chapter", route.chapter);
    }
  }
  if (route.view === "stash" && route.tab !== "items") {
    params.set("tab", route.tab);
  }
  if (route.view === "dossier" && route.tab !== "overview" && route.tab !== "skills") {
    params.set("tab", route.tab);
  }
  if (route.view === "tasks" && route.mode !== "trader") {
    params.set("mode", route.mode);
  }
  if (route.profile) {
    params.set("profile", route.profile);
  }

  const qs = params.toString();
  return qs ? `?${qs}` : "";
}

export function pushRoute(next: RouteState, options: { replace?: boolean } = {}): void {
  const targetSearch = buildSearchFromRoute(next);
  const hash = DOSSIER_HASH.test(window.location.hash) ? "" : window.location.hash;
  if (window.location.search === targetSearch && hash === window.location.hash) {
    return;
  }
  const nextUrl = `${window.location.pathname}${targetSearch}${hash}`;
  if (options.replace) {
    window.history.replaceState(null, "", nextUrl);
  } else {
    window.history.pushState(null, "", nextUrl);
  }
}
