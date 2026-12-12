// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { QuestDetailContent } from "../components/QuestDetailContent";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { buildLiveStatusMaps, buildQuestIndex } from "../domain/questIndex";
import { buildRaidPrepSummary } from "../domain/raidPrep";
import { buildSettingsBackupPayload, parseSettingsBackupJson } from "../domain/settingsBackup";
import { appStore, useAppStore } from "../state/store";
import type {
  OwnedKeyStatusDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestStatusQuestDto,
  QuestTreeIndexResponseDto,
} from "../types/api";
import { QuestStatus } from "../types/api";
import { ByTraderView } from "../views/ByTraderView";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const MACHINERY_KEY_TPL = "5937ee6486f77408994ba448";
const DORM_206_KEY_TPL = "5938603e86f77435642354f4";
const UNKNOWN_KEY_TPL = "593962ca86f774068014d9af";
const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";

function makeBranch(
  questId: string,
  title: string,
  opts?: Partial<QuestBranchDto>
): QuestBranchDto {
  return {
    questId,
    questName: title,
    title,
    traderId: PRAPOR_ID,
    minLevel: 2,
    requiredSide: "Pmc",
    prerequisiteQuestIds: [],
    startRequirements: [],
    rewards: [],
    startingItems: [],
    failRewards: [],
    completionState: "Unknown",
    acceptDelaySecondsMin: null,
    acceptDelaySecondsMax: null,
    leadsTo: [],
    unlockedBy: [],
    linkedOtherTraderQuests: [],
    objectives: [
      {
        objectiveId: `${questId}-obj`,
        conditionId: `${questId}-c`,
        rootConditionId: `${questId}-c`,
        questId,
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        questType: "Explore",
        targetQuestId: null,
        conditionText: `Complete ${title}`,
        requiredCount: 1,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
    failConditions: [],
    failRules: [],
    ...opts,
  };
}

function makeFixture(quests: QuestBranchDto[], ownedKeys: OwnedKeyStatusDto[]) {
  const meta: QuestBoardMetaDto = {
    modVersion: "0.1.0",
    indexVersion: "p3-idx-1",
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorQuestId: "collector",
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0, avatarUrl: null },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1, avatarUrl: null },
    ],
    maps: [
      {
        mapId: "bigmap",
        name: "Customs",
        order: 101,
        bannerUrl: null,
        isSynthetic: false,
        exfils: [],
      },
    ],
    specialItemTpls: [],
    traderOffers: {
      [UNKNOWN_KEY_TPL]: [
        {
          assortId: "offer-unk",
          itemTpl: UNKNOWN_KEY_TPL,
          traderId: THERAPIST_ID,
          traderName: "Therapist",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [
            {
              templateId: ROUBLES_TPL,
              label: "Roubles",
              count: 2500,
              isCurrency: true,
            },
          ],
        },
      ],
    },
  };

  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion: "p3-idx-1",
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: {
      traderCount: 1,
      questCount: quests.length,
      leafCount: quests.length,
      unresolvedLeafCount: 0,
    },
    traders: [{ traderId: PRAPOR_ID, name: "Prapor", quests }],
  };

  const statuses: QuestStatusQuestDto[] = quests.map((q) => ({
    questId: q.questId,
    status: QuestStatus.Started,
    completedConditionIds: [],
    objectives: [],
  }));

  return { meta, tree, statuses, ownedKeys };
}

describe("Phase 3 Gameplay Features (Keys & Notes)", () => {
  let mountEl: HTMLDivElement | null = null;

  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    mountEl = document.createElement("div");
    document.body.appendChild(mountEl);
  });

  afterEach(() => {
    appStore.destroy();
    if (mountEl) {
      render(null, mountEl);
      mountEl.remove();
      mountEl = null;
    }
    vi.restoreAllMocks();
  });

  it("aggregates map-filtered key readiness in RaidPrepSummary", () => {
    const q1 = makeBranch("q-check", "Background Check", {
      requiredKeys: [
        {
          templateId: MACHINERY_KEY_TPL,
          label: "Machinery key",
          mapId: "bigmap",
          room: "Fuel tanker truck cab",
          optional: false,
        },
        {
          templateId: UNKNOWN_KEY_TPL,
          label: "Unknown key",
          mapId: "bigmap",
          room: "Rusted shack",
          optional: true,
        },
      ],
    });
    const q2 = makeBranch("q-aqua", "Operation Aquarius - Part 1", {
      requiredKeys: [
        {
          templateId: DORM_206_KEY_TPL,
          label: "Dorm room 206 key",
          mapId: "bigmap",
          room: "2-story Dorms room 206",
          optional: false,
        },
        {
          templateId: "other-map-key",
          label: "Resort 306 key",
          mapId: "shoreline",
          room: "West Wing 306",
          optional: false,
        },
      ],
    });

    const ownedKeys: OwnedKeyStatusDto[] = [
      {
        templateId: MACHINERY_KEY_TPL,
        inPouchCount: 1,
        inStashCount: 0,
        carriedCount: 0,
        remainingUses: 1,
        maxUses: 1,
      },
      {
        templateId: DORM_206_KEY_TPL,
        inPouchCount: 0,
        inStashCount: 2,
        carriedCount: 0,
        remainingUses: 38,
        maxUses: 40,
      },
    ];

    const fx = makeFixture([q1, q2], ownedKeys);
    const index = buildQuestIndex(fx.tree, fx.meta);
    const statusMaps = buildLiveStatusMaps(fx.statuses);

    const prep = buildRaidPrepSummary("bigmap", index, statusMaps, [], {
      ownedKeys,
    });
    expect(prep).not.toBeNull();
    if (!prep) throw new Error("Expected prep summary");
    expect(prep.requiredKeys).toHaveLength(3);

    // Required keys before optional; missing -> in_stash -> ready_in_pouch
    expect(prep.requiredKeys.map((k) => [k.templateId, k.status, k.optional])).toEqual([
      [DORM_206_KEY_TPL, "in_stash", false],
      [MACHINERY_KEY_TPL, "ready_in_pouch", false],
      [UNKNOWN_KEY_TPL, "missing", true],
    ]);
    expect(prep.requiredKeys[0].remainingUses).toBe(38);
    expect(prep.requiredKeys[0].maxUses).toBe(40);
    expect(prep.requiredKeys[0].quests[0].title).toBe("Operation Aquarius - Part 1");
  });

  it("supports settings backup round-trip with notes and preserves backwards compatibility", () => {
    const withNotes = buildSettingsBackupPayload({
      selectedProfileId: "pmc-1",
      pinnedQuestIds: ["q1"],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      allocationPriority: "quests_first",
      includeRepeatablesInItems: true,
      questNotes: {
        q1: "Bring Dorm 206 key  ",
        q2: "   ",
      },
    });
    expect(withNotes.notes).toEqual({ q1: "Bring Dorm 206 key" });

    const parsedWithNotes = parseSettingsBackupJson(JSON.stringify(withNotes));
    expect(parsedWithNotes.ok).toBe(true);
    if (parsedWithNotes.ok) {
      expect(parsedWithNotes.data.notes).toEqual({ q1: "Bring Dorm 206 key" });
    }

    // Legacy backup without notes field still parses cleanly with notes === undefined
    const legacy = { ...withNotes };
    delete legacy.notes;
    const parsedLegacy = parseSettingsBackupJson(JSON.stringify(legacy));
    expect(parsedLegacy.ok).toBe(true);
    if (parsedLegacy.ok) {
      expect(parsedLegacy.data.notes).toBeUndefined();
    }

    // Invalid notes map returns invalid_payload
    const bad = parseSettingsBackupJson(JSON.stringify({ ...withNotes, notes: { q1: 123 } }));
    expect(bad).toEqual({ ok: false, error: "invalid_payload" });
  });

  it("renders Keys to Bring, quest required keys, personal notes editor, and Has Note filter", async () => {
    const q1 = makeBranch("q-check", "Background Check", {
      isModded: true,
      requiredKeys: [
        {
          templateId: MACHINERY_KEY_TPL,
          label: "Machinery key",
          mapId: "bigmap",
          room: "Fuel tanker truck cab",
          optional: false,
        },
        {
          templateId: UNKNOWN_KEY_TPL,
          label: "Unknown key",
          mapId: "bigmap",
          room: "Rusted shack",
          optional: false,
        },
      ],
    });
    const q2 = makeBranch("q-other", "Other Quest");

    const fx = makeFixture(
      [q1, q2],
      [
        {
          templateId: MACHINERY_KEY_TPL,
          inPouchCount: 1,
          inStashCount: 0,
          carriedCount: 0,
          remainingUses: 1,
          maxUses: 1,
        },
      ]
    );

    let serverNotes: Record<string, string> = {};
    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = typeof input === "string" ? input : input.toString();
      const path = new URL(url, "https://localhost").pathname;
      const jsonResp = (data: unknown) =>
        new Response(JSON.stringify(data), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        });

      if (path === "/questboard/api/meta") return jsonResp(fx.meta);
      if (path === "/questboard/api/profiles") {
        return jsonResp({
          selectedProfileId: "pmc-1",
          profiles: [{ profileId: "pmc-1", nickname: "Tester", side: "Usec", level: 10 }],
        });
      }
      if (path === "/questboard/api/index") return jsonResp(fx.tree);
      if (path === "/questboard/api/status") {
        return jsonResp({
          apiVersion: "1.0.0",
          indexVersion: fx.tree.indexVersion,
          statusVersion: "st-1",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          stats: {
            questCount: fx.statuses.length,
            objectiveCount: 2,
            completeObjectiveCount: 0,
            inProgressObjectiveCount: 2,
            unknownObjectiveCount: 0,
          },
          profile: {
            profileId: "pmc-1",
            nickname: "Tester",
            side: "Usec",
            level: 10,
            experience: 1000,
          },
          traders: [
            { traderId: PRAPOR_ID, unlocked: true, salesSum: 0, standing: 0, loyaltyLevel: 1 },
          ],
          quests: fx.statuses,
          repeatableQuests: [],
        });
      }
      if (path === "/questboard/api/items") {
        return jsonResp({
          apiVersion: "1.0.0",
          indexVersion: fx.tree.indexVersion,
          itemsVersion: "it-1",
          generatedAtUtc: "2026-01-01T00:00:00Z",
          profile: {
            profileId: "pmc-1",
            nickname: "Tester",
            side: "Usec",
            level: 10,
            experience: 1000,
          },
          trackedTemplateCount: 0,
          items: [],
          ownedKeys: fx.ownedKeys,
        });
      }
      if (path === "/questboard/api/settings/pins") {
        return jsonResp({
          ok: true,
          profileId: "pmc-1",
          pinnedQuestIds: [],
          pinnedHideoutTargets: [],
          pinnedCraftIds: [],
        });
      }
      if (path === "/questboard/api/settings/notes") {
        if (init?.method === "POST" && typeof init.body === "string") {
          const parsed = JSON.parse(init.body) as {
            questId?: string;
            note?: string;
            notes?: Record<string, string>;
          };
          if (parsed.notes) {
            serverNotes = { ...parsed.notes };
          } else if (parsed.questId) {
            if (parsed.note?.trim()) serverNotes[parsed.questId] = parsed.note.trim();
            else delete serverNotes[parsed.questId];
          }
        }
        return jsonResp({ ok: true, profileId: "pmc-1", notes: serverNotes });
      }
      if (path === "/questboard/api/settings/locale") {
        return jsonResp({
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en"],
          enabledLocaleCodes: ["en"],
        });
      }
      return jsonResp({ ok: true });
    });

    vi.stubGlobal("fetch", fetchMock);
    await act(async () => {
      appStore.start();
      await new Promise((r) => setTimeout(r, 40));
    });

    const root = mountEl;
    if (!root) throw new Error("mountEl missing");
    function Harness() {
      const s = useAppStore();
      if (!s.questIndex) return null;
      return (
        <div>
          <RaidPrepPanel
            questIndex={s.questIndex}
            statusMaps={s.statusMaps}
            inventoryStacks={s.inventoryStacks}
            selectedMapId="bigmap"
            includeAvailable={false}
            onIncludeAvailableChange={() => {}}
            pinnedOnly={false}
            onPinnedOnlyChange={() => {}}
          />
          <QuestDetailContent
            quest={q1}
            questIndex={s.questIndex}
            statusMaps={s.statusMaps}
            onSelectQuest={() => {}}
          />
          <ByTraderView
            questIndex={s.questIndex}
            statusMaps={s.statusMaps}
            traderStatusById={s.traderStatusById}
            selectedTraderId={PRAPOR_ID}
          />
        </div>
      );
    }

    await act(async () => {
      render(<Harness />, root);
    });

    expect(root.textContent).toContain("Keys to Bring (2)");
    expect(root.textContent).toContain("Machinery key");
    expect(root.textContent).toContain("In Pouch");
    expect(root.textContent).toContain("Missing");
    expect(root.textContent).toContain("1/1 uses");
    expect(root.textContent).toContain("Required Keys (2)");
    expect(root.textContent).toContain("Therapist");

    // Expand note editor, save note, verify badge + Has Note filter
    const addBtn = Array.from(root.querySelectorAll("button")).find((b) =>
      b.textContent?.includes("Add Personal Note")
    );
    expect(addBtn).toBeDefined();
    await act(async () => {
      addBtn?.click();
    });

    const textarea = root.querySelector("textarea.nqt-note-textarea") as HTMLTextAreaElement;
    expect(textarea).not.toBeNull();
    await act(async () => {
      textarea.value = "Check Dorm 205 jacket";
      textarea.dispatchEvent(new Event("input", { bubbles: true }));
    });

    const saveBtn = Array.from(root.querySelectorAll("button")).find(
      (b) => b.textContent?.trim() === "Save"
    );
    expect(saveBtn).toBeDefined();
    await act(async () => {
      saveBtn?.click();
    });

    expect(appStore.getState().questNotes["q-check"]).toBe("Check Dorm 205 jacket");
    expect(root.querySelector(".nqt-tag-note")?.textContent?.trim()).toBe("Note");

    // Toggle Has Note filter in ByTraderView
    const hasNoteCheckbox = Array.from(root.querySelectorAll("label.nqt-toggle-chip"))
      .find((lbl) => lbl.textContent?.includes("Has Note"))
      ?.querySelector("input") as HTMLInputElement;
    expect(hasNoteCheckbox).toBeDefined();
    await act(async () => {
      hasNoteCheckbox.click();
    });

    const traderRows = root.querySelectorAll(".nqt-quest-row");
    expect(traderRows).toHaveLength(1);
    expect(traderRows[0].textContent).toContain("Background Check");
  });
});
