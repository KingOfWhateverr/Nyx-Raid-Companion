import { readFileSync } from "node:fs";
import { resolve } from "node:path";
import { afterEach, describe, expect, it, vi } from "vitest";
import { buildItemAllocations } from "../domain/itemAllocation";
import { rankRecommendedRaidMaps } from "../domain/raidPrep";
import { buildStoryFlowchartLayout } from "../domain/storyDagLayout";
import { buildLiveStatusMaps, buildTaskIndex } from "../domain/taskIndex";
import { createAppStore } from "../state/store";
import type {
  AchievementProgressResponseDto,
  HideoutProgressResponseDto,
  IndexBuildStateSnapshotDto,
  PinnedTasksResponseDto,
  RaidBoardMetaDto,
  RaidBoardVersionsResponseDto,
  RequiredItemInventoryResponseDto,
  SkillProgressResponseDto,
  StoryIndexResponseDto,
  StoryStatusResponseDto,
  TaskStatusResponseDto,
  TaskTreeIndexResponseDto,
  TaskVisibilitySettingsDto,
  TaskVisibilityUpdateResponseDto,
} from "../types/api";
import { installMockRaidBoardApi } from "./helpers/mockApi";

interface GoldenApiContractSnapshot {
  meta: RaidBoardMetaDto;
  versions: RaidBoardVersionsResponseDto;
  index: TaskTreeIndexResponseDto;
  status: TaskStatusResponseDto;
  items: RequiredItemInventoryResponseDto;
  hideout: HideoutProgressResponseDto;
  skills: SkillProgressResponseDto;
  achievements: AchievementProgressResponseDto;
  storyIndex: StoryIndexResponseDto;
  storyStatus: StoryStatusResponseDto;
  pinsGet: PinnedTasksResponseDto;
  pinsPost: PinnedTasksResponseDto;
  taskVisibilityGet: TaskVisibilitySettingsDto;
  taskVisibilityPost: TaskVisibilityUpdateResponseDto;
  rebuildStates: IndexBuildStateSnapshotDto[];
}

const SNAPSHOT_PATH = resolve(__dirname, "../../../../tests/fixtures/api-contract.snapshot.json");
const snapshot = JSON.parse(readFileSync(SNAPSHOT_PATH, "utf8")) as GoldenApiContractSnapshot;

afterEach(() => {
  vi.restoreAllMocks();
});

describe("C# -> TypeScript Golden Wire-Contract Snapshot", () => {
  it("matches canonical C# wire invariants across meta, index, versions, visibility, and rebuild states", () => {
    expect(snapshot.versions.apiVersion).toBe("1.1.0");
    expect(snapshot.index.apiVersion).toBe("1.1.0");
    expect(snapshot.storyIndex.apiVersion).toBe("1.1.0");
    expect(snapshot.storyStatus.apiVersion).toBe("1.1.0");

    // /api/meta carries both FIR fields in lockstep from one C# boolean
    expect(snapshot.meta.traderPurchasesAreFoundInRaid).toBe(snapshot.meta.traderPurchasesAreFir);

    // Single-template item objectives emit "Exact" and multi-template emit "AnyOf"
    const firstTask = snapshot.index.traders[0]?.tasks[0];
    const objectives = firstTask?.objectives ?? [];
    const targetMatches = objectives.flatMap((objective) =>
      (objective.requiredItems ?? []).map((req) => req.targetMatch)
    );
    expect(targetMatches).toContain("Exact");
    expect(targetMatches).toContain("AnyOf");

    // 2.0.0 EFT 1.0 wire contracts: questPool, eligibleForScav exfils, pins (ending + achievements), rich story, achievements
    expect(firstTask?.questPool).toMatchObject({
      poolId: "pool-prapor-ll2",
      loyaltyLevel: 2,
      waveThreshold: 1,
      poolTaskCount: 8,
      isMember: true,
    });

    const customsExfils = snapshot.meta.maps.find((m) => m.mapId === "bigmap")?.exfils ?? [];
    expect(customsExfils.length).toBeGreaterThanOrEqual(4);
    expect(
      customsExfils.some((e) => e.eligibleForScav === false && e.eligibleForPmc === true)
    ).toBe(true);
    expect(
      customsExfils.some((e) => e.eligibleForScav === true && e.eligibleForPmc === false)
    ).toBe(true);
    expect(customsExfils.some((e) => e.isTransit === true && e.eligibleForScav === true)).toBe(
      true
    );

    expect(snapshot.pinsPost.pinnedEndingId).toBe("68a6e8f1a7455e5e23099ad8");
    expect(snapshot.pinsPost.pinnedAchievementIds).toEqual(["660000000000000000000ac1"]);
    expect(snapshot.pinsGet.initialized).toBe(true);
    expect(snapshot.pinsGet.pinnedEndingId).toBe("68a6e8f1a7455e5e23099ad8");
    expect(snapshot.pinsGet.pinnedAchievementIds).toEqual(["660000000000000000000ac1"]);

    expect(snapshot.storyIndex.chapters[0]?.steps[0]?.map?.id).toBe("bigmap");
    expect(snapshot.storyIndex.evidenceCatalog.minorItems.length).toBeGreaterThan(0);
    expect(snapshot.storyIndex.tapes[0]?.subtitles.length).toBeGreaterThan(0);
    expect(snapshot.storyIndex.traderUnlocks.length).toBeGreaterThan(0);
    expect(snapshot.storyIndex.locationUnlocks.length).toBeGreaterThan(0);

    expect(snapshot.achievements.achievements.length).toBeGreaterThan(0);
    expect(typeof snapshot.achievements.achievements[0]?.isUnobtainable).toBe("boolean");

    // POST /settings/task-visibility emits flat C# fields with no synthetic "settings" wrapper
    expect("settings" in snapshot.taskVisibilityPost).toBe(false);
    expect(snapshot.taskVisibilityPost.ok).toBe(true);
    expect(snapshot.taskVisibilityPost.showArenaTasks).toBe(false);

    // All 4 real C# BuildState enum strings are present
    expect(snapshot.rebuildStates.map((s) => s.state)).toEqual([
      "NotStarted",
      "Building",
      "Ready",
      "Failed",
    ]);
  });

  it("drives buildTaskIndex, buildItemAllocations, rankRecommendedRaidMaps, and buildStoryFlowchartLayout cleanly", () => {
    const built = buildTaskIndex(snapshot.index, snapshot.meta);
    expect(built.allTasks.length).toBeGreaterThan(0);

    const liveMaps = buildLiveStatusMaps(snapshot.status.tasks);
    const allocations = buildItemAllocations(
      built,
      liveMaps,
      snapshot.items.items,
      snapshot.hideout,
      {
        priorityMode: "tasks_first",
        storyIndex: snapshot.storyIndex,
        storyStatus: snapshot.storyStatus,
      }
    );
    expect(allocations.groups.length).toBeGreaterThan(0);
    for (const group of allocations.groups) {
      expect(group.allocatedTotal + group.shortageTotal).toBe(group.totalNeeded);
    }

    const rankings = rankRecommendedRaidMaps(built, liveMaps, {
      pinnedTaskIds: new Set(),
      storyIndex: snapshot.storyIndex,
      storyStatus: snapshot.storyStatus,
    });
    expect(Array.isArray(rankings)).toBe(true);

    const layout = buildStoryFlowchartLayout(snapshot.storyIndex, snapshot.storyStatus);
    expect(layout.nodes.length).toBeGreaterThan(0);
  });

  it("bootstraps AppStore and updates task visibility directly from C#-serialized payloads", async () => {
    const api = installMockRaidBoardApi({
      state: {
        profile: snapshot.status.profile,
        meta: snapshot.meta,
        index: snapshot.index,
        versions: snapshot.versions,
        status: snapshot.status,
        items: snapshot.items,
        hideout: snapshot.hideout,
        skills: snapshot.skills,
        achievements: snapshot.achievements,
        storyIndex: snapshot.storyIndex,
        storyStatus: snapshot.storyStatus,
        taskVisibility: snapshot.taskVisibilityGet,
      },
      routes: {
        "POST settings/task-visibility": () => {
          api.state.taskVisibility = {
            christmasMode: snapshot.taskVisibilityPost.christmasMode ?? "auto",
            halloweenMode: snapshot.taskVisibilityPost.halloweenMode ?? "auto",
            mortarStrikesMode: snapshot.taskVisibilityPost.mortarStrikesMode ?? "auto",
            otherEventsMode: snapshot.taskVisibilityPost.otherEventsMode ?? "auto",
            showArenaTasks: snapshot.taskVisibilityPost.showArenaTasks ?? true,
            effective: snapshot.taskVisibilityPost.effective,
            sptState: snapshot.taskVisibilityPost.sptState,
          };
          return snapshot.taskVisibilityPost;
        },
      },
    });

    try {
      const store = createAppStore();
      await store.bootstrap();

      const afterBootstrap = store.getState();
      expect(afterBootstrap.tree?.apiVersion).toBe("1.1.0");
      expect(afterBootstrap.meta?.indexVersion).toBe(snapshot.meta.indexVersion);
      expect(afterBootstrap.storyIndex?.chapters.length).toBe(snapshot.storyIndex.chapters.length);
      expect(afterBootstrap.storyStatus?.activeHazards[0]?.chapterId).toBeNull();
      expect(afterBootstrap.taskVisibility?.showArenaTasks).toBe(true);

      await store.saveTaskVisibility({
        christmasMode: "auto",
        halloweenMode: "auto",
        mortarStrikesMode: "auto",
        otherEventsMode: "auto",
        showArenaTasks: false,
      });

      expect(store.getState().taskVisibility?.showArenaTasks).toBe(false);
      expect(store.getState().taskVisibility?.effective?.arena).toBe(false);
    } finally {
      api.restore();
    }
  });
});
