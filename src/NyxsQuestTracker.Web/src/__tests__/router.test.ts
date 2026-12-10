import { describe, expect, it } from "vitest";
import { buildSearchFromRoute, parseRouteFromLocation, type RouteState } from "../state/router";

describe("router", () => {
  it("parses empty search string to default dashboard overview route", () => {
    expect(parseRouteFromLocation("")).toEqual({
      view: "dashboard",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "trader",
    });
  });

  it("parses all current dashboard, tasks, tree, and settings routes", () => {
    expect(parseRouteFromLocation("?view=dashboard&tab=achievements")).toEqual({
      view: "dashboard",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "achievements",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=dashboard&tab=kappa")).toEqual({
      view: "dashboard",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "kappa",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=dashboard&tab=hideout")).toMatchObject({
      view: "dashboard",
      tab: "hideout",
    });

    expect(parseRouteFromLocation("?view=tasks&mode=trader&trader=prapor")).toEqual({
      view: "tasks",
      trader: "prapor",
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=tasks&mode=map&map=bigmap")).toEqual({
      view: "tasks",
      trader: null,
      map: "bigmap",
      quest: null,
      focus: null,
      tab: "overview",
      mode: "map",
    });

    expect(parseRouteFromLocation("?view=tasks&mode=unlocks")).toEqual({
      view: "tasks",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "unlocks",
    });

    expect(parseRouteFromLocation("?view=tree&trader=skier&focus=q1&quest=q2")).toEqual({
      view: "tree",
      trader: "skier",
      map: null,
      quest: "q2",
      focus: "q1",
      tab: "overview",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=settings")).toMatchObject({
      view: "settings",
    });
  });

  it("redirects legacy URLs to their canonical views, tabs, and modes", () => {
    expect(parseRouteFromLocation("?view=progress&tab=hideout")).toEqual({
      view: "dashboard",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "hideout",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=progress&progress=skills")).toMatchObject({
      view: "dashboard",
      tab: "skills",
    });

    expect(parseRouteFromLocation("?view=progress&tab=quests")).toMatchObject({
      view: "dashboard",
      tab: "overview",
    });

    expect(parseRouteFromLocation("?view=maps&map=bigmap")).toEqual({
      view: "dashboard",
      trader: null,
      map: "bigmap",
      quest: null,
      focus: null,
      tab: "overview",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=traders&trader=54cb50c76803fa8b248b4571")).toEqual({
      view: "tasks",
      trader: "54cb50c76803fa8b248b4571",
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "trader",
    });

    expect(parseRouteFromLocation("?view=catalog")).toEqual({
      view: "tasks",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "unlocks",
    });

    expect(parseRouteFromLocation("?view=graph")).toEqual({
      view: "tree",
      trader: null,
      map: null,
      quest: null,
      focus: null,
      tab: "overview",
      mode: "trader",
    });
  });

  it("builds clean search strings and round-trips through parseRouteFromLocation", () => {
    const routes: RouteState[] = [
      {
        view: "dashboard",
        trader: null,
        map: null,
        quest: null,
        focus: null,
        tab: "overview",
        mode: "trader",
      },
      {
        view: "dashboard",
        trader: null,
        map: "bigmap",
        quest: null,
        focus: null,
        tab: "achievements",
        mode: "trader",
      },
      {
        view: "dashboard",
        trader: null,
        map: null,
        quest: null,
        focus: null,
        tab: "kappa",
        mode: "trader",
      },
      {
        view: "tasks",
        trader: "54cb50c76803fa8b248b4571",
        map: null,
        quest: "q-debut",
        focus: null,
        tab: "overview",
        mode: "trader",
      },
      {
        view: "tasks",
        trader: null,
        map: "shoreline",
        quest: null,
        focus: null,
        tab: "overview",
        mode: "map",
      },
      {
        view: "tasks",
        trader: null,
        map: null,
        quest: null,
        focus: null,
        tab: "overview",
        mode: "unlocks",
      },
      {
        view: "tree",
        trader: "54cb57776803fa99248b456e",
        map: null,
        quest: "q-shortage",
        focus: "q-collector",
        tab: "overview",
        mode: "trader",
      },
      {
        view: "settings",
        trader: null,
        map: null,
        quest: null,
        focus: null,
        tab: "overview",
        mode: "trader",
      },
    ];

    expect(buildSearchFromRoute(routes[0])).toBe("?view=dashboard");
    expect(buildSearchFromRoute(routes[3])).toBe(
      "?view=tasks&trader=54cb50c76803fa8b248b4571&quest=q-debut"
    );

    for (const route of routes) {
      const search = buildSearchFromRoute(route);
      expect(parseRouteFromLocation(search)).toEqual(route);
    }
  });
});
