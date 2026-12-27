import { describe, expect, it } from "vitest";
import {
  buildSquadFirNeedsByTpl,
  buildSquadKeyCoverage,
  buildSquadMapSummary,
  getEffectiveSquadIds,
  MAX_SQUAD_MEMBERS,
} from "../domain/squadIntel";
import { type SquadProgressResponseDto, TaskStatus } from "../types/api";

function makeSquadFixture(): SquadProgressResponseDto {
  return {
    apiVersion: "1.0.0",
    squadVersion: "sv-1",
    generatedAtUtc: "2026-06-15T12:00:00Z",
    members: [
      {
        profileId: "p-alex",
        nickname: "Alex",
        side: "Usec",
        level: 25,
        fikaPresence: "in_menu",
        inRaidLocation: null,
        activeTasks: [
          {
            taskId: "q-shared",
            title: "Checking",
            traderId: "prapor",
            status: TaskStatus.Started,
            mapIds: ["bigmap"],
            remainingObjectives: [
              {
                conditionId: "c1",
                objectiveText: "Grab watch",
                mapIds: ["bigmap"],
                currentProgress: 0,
                requiredCount: 1,
                isComplete: false,
              },
            ],
            requiredKeyTpls: ["key-machinery"],
            neededFirItems: [{ templateId: "tpl-salewa", label: "Salewa", remainingCount: 2 }],
          },
          {
            taskId: "q-mate-only",
            title: "Delivery from the Past",
            traderId: "prapor",
            status: TaskStatus.Started,
            mapIds: ["bigmap"],
            remainingObjectives: [
              {
                conditionId: "c2",
                objectiveText: "Grab folder in Tarcone Director's office",
                mapIds: ["bigmap"],
                currentProgress: 0,
                requiredCount: 1,
                isComplete: false,
              },
            ],
            requiredKeyTpls: ["key-tarcone"],
            neededFirItems: [],
          },
          {
            taskId: "q-avail-only",
            title: "Debut",
            traderId: "prapor",
            status: TaskStatus.AvailableForStart,
            mapIds: ["bigmap"],
            remainingObjectives: [
              {
                conditionId: "c3",
                objectiveText: "Kill 5 Scavs",
                mapIds: ["bigmap"],
                currentProgress: 0,
                requiredCount: 5,
                isComplete: false,
              },
            ],
            requiredKeyTpls: [],
            neededFirItems: [
              { templateId: "tpl-ignorable", label: "Ignorable", remainingCount: 1 },
            ],
          },
        ],
        ownedKeys: [
          { templateId: "key-machinery", inPouchCount: 1, inStashCount: 0, carriedCount: 1 },
          { templateId: "key-tarcone", inPouchCount: 0, inStashCount: 1, carriedCount: 0 },
        ],
      },
      {
        profileId: "p-bob",
        nickname: "Bob",
        side: "Bear",
        level: 21,
        activeTasks: [
          {
            taskId: "q-mate-only",
            title: "Delivery from the Past",
            traderId: "prapor",
            status: TaskStatus.Started,
            mapIds: ["bigmap"],
            remainingObjectives: [
              {
                conditionId: "c2",
                objectiveText: "Grab folder in Tarcone Director's office",
                mapIds: ["bigmap"],
                currentProgress: 0,
                requiredCount: 1,
                isComplete: false,
              },
            ],
            requiredKeyTpls: ["key-tarcone"],
            neededFirItems: [],
          },
        ],
        ownedKeys: [],
      },
    ],
  };
}

describe("squadIntel", () => {
  it("merges Fika raid teammates and manual squad selection, excludes self, and caps at 5", () => {
    const merged = getEffectiveSquadIds("p-self", ["p-self", "p-3", "p-4", "p-5", "p-6", "p-7"], {
      isHeadless: false,
      matchStatus: "in_game",
      squadmates: [
        { profileId: "p-1", nickname: "One" },
        { profileId: "p-2", nickname: "Two" },
      ],
    });

    expect(merged).toHaveLength(MAX_SQUAD_MEMBERS);
    expect(merged).toEqual(["p-1", "p-2", "p-3", "p-4", "p-5"]);
  });

  it("computes map overlap metrics, shared task chips, and deduplicated teammate-only tasks", () => {
    const squad = makeSquadFixture();
    const myTasksOnCustoms = new Set(["q-shared"]);
    const summary = buildSquadMapSummary(squad, myTasksOnCustoms, "bigmap", { activeOnly: true });

    const customs = summary.byMapId.get("bigmap");
    expect(customs).toBeDefined();
    expect(customs?.memberCount).toBe(2);
    expect(customs?.uniqueTaskCount).toBe(2); // q-shared + q-mate-only (q-avail-only excluded by activeOnly)

    const shared = summary.sharedByTaskId.get("q-shared");
    expect(shared).toHaveLength(1);
    expect(shared?.[0].nickname).toBe("Alex");
    expect(shared?.[0].remainingCount).toBe(1);

    // q-mate-only appears ONCE deduplicated with both Alex and Bob; q-shared is excluded because player has it
    const uniqueCustoms = summary.uniqueTasksByMapId.get("bigmap") ?? [];
    expect(uniqueCustoms).toHaveLength(1);
    expect(uniqueCustoms[0].taskId).toBe("q-mate-only");
    expect(uniqueCustoms[0].members.map((m) => m.nickname)).toEqual(["Alex", "Bob"]);
  });

  it("identifies pouch vs stash key coverage and teammate-only keys on the map", () => {
    const squad = makeSquadFixture();
    const myKeys = new Set(["key-machinery"]);
    const coverage = buildSquadKeyCoverage(squad, "bigmap", myKeys, { activeOnly: true });

    expect(coverage.byTplLower.get("key-machinery")?.coveredInPouchBy).toEqual(["Alex"]);
    expect(coverage.byTplLower.get("key-tarcone")?.inStashBy).toEqual(["Alex"]);

    const mateOnly = coverage.teammateOnlyKeysForMap;
    expect(mateOnly).toHaveLength(1);
    expect(mateOnly[0].templateId).toBe("key-tarcone");
    expect(mateOnly[0].neededBy).toEqual(["Alex", "Bob"]);
    expect(mateOnly[0].inStashBy).toEqual(["Alex"]);
  });

  it("surfaces FiR loot needs strictly for active tasks", () => {
    const squad = makeSquadFixture();
    const firNeeds = buildSquadFirNeedsByTpl(squad);

    const salewa = firNeeds.get("tpl-salewa");
    expect(salewa).toHaveLength(1);
    expect(salewa?.[0].nickname).toBe("Alex");
    expect(salewa?.[0].remaining).toBe(2);
    // Unaccepted AvailableForStart task FiR item is ignored
    expect(firNeeds.has("tpl-ignorable")).toBe(false);
  });
});
