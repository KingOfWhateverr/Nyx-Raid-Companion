import { afterEach, describe, expect, it, vi } from "vitest";
import { buildSearchFromRoute, parseRouteFromLocation, type RouteState } from "../state/router";

describe("router", () => {
  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("parses empty search string to default raid-prep route", () => {
    expect(parseRouteFromLocation("")).toEqual({
      view: "raid-prep",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });
  });

  it("parses all 7 top-level workspace routes", () => {
    expect(parseRouteFromLocation("?view=raid-prep&map=bigmap")).toEqual({
      view: "raid-prep",
      trader: null,
      map: "bigmap",
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=story&storyTab=chapters&chapter=tour")).toEqual({
      view: "story",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: "tour",
    });

    expect(parseRouteFromLocation("?view=stash&tab=hideout")).toEqual({
      view: "stash",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "hideout",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=dossier&tab=achievements")).toEqual({
      view: "dossier",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "achievements",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=dossier&tab=kappa")).toEqual({
      view: "dossier",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "kappa",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=tasks&mode=trader&trader=prapor")).toEqual({
      view: "tasks",
      trader: "prapor",
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=tasks&mode=unlocks")).toEqual({
      view: "tasks",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "unlocks",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=tree&trader=skier&focus=q1&task=q2")).toEqual({
      view: "tree",
      trader: "skier",
      map: null,
      task: "q2",
      focus: "q1",
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=settings")).toMatchObject({
      view: "settings",
    });
  });

  it("redirects legacy dashboard/progress/maps/catalog URLs cleanly", () => {
    expect(parseRouteFromLocation("?view=dashboard")).toMatchObject({
      view: "raid-prep",
    });

    expect(parseRouteFromLocation("?view=dashboard&tab=achievements")).toEqual({
      view: "dossier",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "achievements",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=dashboard&tab=hideout")).toEqual({
      view: "stash",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "hideout",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=progress&tab=hideout")).toEqual({
      view: "stash",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "hideout",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=progress&progress=skills")).toMatchObject({
      view: "dossier",
      tab: "skills",
    });

    expect(parseRouteFromLocation("?view=maps&map=bigmap")).toEqual({
      view: "raid-prep",
      trader: null,
      map: "bigmap",
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=traders&trader=54cb50c76803fa8b248b4571")).toEqual({
      view: "tasks",
      trader: "54cb50c76803fa8b248b4571",
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=catalog")).toEqual({
      view: "tasks",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "unlocks",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=graph")).toEqual({
      view: "tree",
      trader: null,
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });
  });

  it("ignores legacy ?quest= query param and reads ?task= only", () => {
    expect(parseRouteFromLocation("?view=tree&trader=skier&quest=q-legacy")).toEqual({
      view: "tree",
      trader: "skier",
      map: null,
      task: null,
      focus: null,
      tab: "overview",
      mode: "trader",
      storyTab: "chapters",
      chapter: null,
    });

    expect(parseRouteFromLocation("?view=tree&task=q-canonical&quest=q-legacy")).toMatchObject({
      task: "q-canonical",
    });

    const replaceState = vi.fn();
    vi.stubGlobal("window", {
      location: {
        pathname: "/raidboard",
        search: "?view=tasks&trader=prapor&quest=q-legacy",
        hash: "",
      },
      history: {
        replaceState,
        pushState: vi.fn(),
      },
    });

    const parsed = parseRouteFromLocation();
    expect(parsed.task).toBeNull();
    expect(replaceState).not.toHaveBeenCalled();
  });

  it("builds clean search strings and round-trips through parseRouteFromLocation", () => {
    const routes: RouteState[] = [
      {
        view: "raid-prep",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "overview",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "story",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "overview",
        mode: "trader",
        storyTab: "endings",
        chapter: "batya",
      },
      {
        view: "stash",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "hideout",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "dossier",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "achievements",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "dossier",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "kappa",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "tasks",
        trader: "54cb50c76803fa8b248b4571",
        map: null,
        task: "q-debut",
        focus: null,
        tab: "overview",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "tasks",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "overview",
        mode: "unlocks",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "tree",
        trader: "54cb57776803fa99248b456e",
        map: null,
        task: "q-shortage",
        focus: "q-collector",
        tab: "overview",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
      {
        view: "settings",
        trader: null,
        map: null,
        task: null,
        focus: null,
        tab: "overview",
        mode: "trader",
        storyTab: "chapters",
        chapter: null,
      },
    ];

    expect(buildSearchFromRoute(routes[0])).toBe("?view=raid-prep");
    expect(buildSearchFromRoute(routes[1])).toBe("?view=story&storyTab=endings&chapter=batya");
    expect(buildSearchFromRoute(routes[5])).toBe(
      "?view=tasks&trader=54cb50c76803fa8b248b4571&task=q-debut"
    );

    for (const route of routes) {
      const search = buildSearchFromRoute(route);
      expect(parseRouteFromLocation(search)).toEqual(route);
    }
  });

  it("parses and preserves optional ?profile= query parameter across routes", () => {
    const parsed = parseRouteFromLocation("?view=raid-prep&map=bigmap&profile=pmc-friend-1");
    expect(parsed.profile).toBe("pmc-friend-1");
    expect(buildSearchFromRoute(parsed)).toBe("?view=raid-prep&map=bigmap&profile=pmc-friend-1");
  });
});
