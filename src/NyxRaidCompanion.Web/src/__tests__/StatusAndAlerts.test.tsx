// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { formatTaskInventoryActionLabel, LiveAlertsBar } from "../components/LiveAlertsBar";
import {
  BootScreen,
  ChoiceForkBadge,
  DerankRiskBadge,
  EventCategoryBadge,
  formatHourPad,
  RaidConstraintsPills,
  RepeatableCategoryBadge,
  UnlockDelayBadge,
} from "../components/StatusViews";
import { buildLiveStatusMaps } from "../domain/taskIndex";
import { createTranslator } from "../i18n";
import { appStore } from "../state/store";
import { ObjectiveProgressState, TaskStatus } from "../types/api";
import {
  makeHandoverObjective,
  makeLiveLoadout,
  makeMeta,
  makeObjective,
  makeRepeatableTask,
  makeTask,
  makeTestIndex,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { cleanupMountedComponents, findButtonByText, mountComponent } from "./helpers/render";

describe("StatusViews and LiveAlertsBar", () => {
  beforeEach(() => {
    appStore.resetForTest({ meta: makeMeta() });
  });

  afterEach(() => {
    cleanupMountedComponents();
    vi.restoreAllMocks();
  });

  describe("BootScreen", () => {
    it("renders connecting, loading_index, loading_live, warming, and error states with retry button", () => {
      const bootstrapSpy = vi.spyOn(appStore, "bootstrap").mockResolvedValue(undefined);

      // connecting state: no retry button yet
      appStore.applyTestState({ bootStage: "connecting" });
      const mounted = mountComponent(<BootScreen state={appStore.getState()} />);
      expect(mounted.container.querySelector(".nrc-boot-steps")).not.toBeNull();
      expect(mounted.container.querySelector(".nrc-boot-actions")).toBeNull();

      // loading_index & loading_live advance step indicators
      appStore.applyTestState({ bootStage: "loading_index" });
      mounted.rerender(<BootScreen state={appStore.getState()} />);
      expect(mounted.container.querySelectorAll(".nrc-boot-step.is-done")).toHaveLength(1);

      appStore.applyTestState({ bootStage: "loading_live" });
      mounted.rerender(<BootScreen state={appStore.getState()} />);
      expect(mounted.container.querySelectorAll(".nrc-boot-step.is-done")).toHaveLength(2);

      // warming state shows warmingState details and Retry Now button
      appStore.applyTestState({
        bootStage: "warming",
        warmingState: {
          state: "Building",
          startedUtc: "2026-01-01T12:00:00Z",
          completedUtc: null,
          lastError: null,
        },
      });
      mounted.rerender(<BootScreen state={appStore.getState()} />);
      expect(mounted.container.textContent).toContain("Building");
      expect(mounted.container.querySelector(".nrc-boot-actions")).not.toBeNull();

      // error state hides steps, renders bootError detail, and clicking retry calls bootstrap
      appStore.applyTestState({
        bootStage: "error",
        bootError: "HTTP 500 server down",
        warmingState: null,
      });
      mounted.rerender(<BootScreen state={appStore.getState()} />);
      expect(mounted.container.querySelector(".nrc-boot-steps")).toBeNull();
      expect(mounted.container.querySelector(".nrc-boot-error-detail")?.textContent).toBe(
        "HTTP 500 server down"
      );

      const retryBtn = findButtonByText(mounted.container, /retry/i);
      act(() => {
        retryBtn.click();
      });
      expect(bootstrapSpy).toHaveBeenCalledTimes(1);
    });
  });

  describe("DerankRiskBadge, EventCategoryBadge, and companion status badges", () => {
    it("renders DerankRiskBadge with standing/LL drop details and returns null when empty", () => {
      const mounted = mountComponent(<DerankRiskBadge risks={[]} />);
      expect(mounted.container.innerHTML).toBe("");

      mounted.rerender(
        <DerankRiskBadge
          compact
          risks={[
            {
              traderId: TEST_TRADER_IDS.PRAPOR,
              traderName: "Prapor",
              currentStanding: 0.35,
              projectedStanding: 0.15,
              standingDelta: -0.2,
              currentLoyaltyLevel: 2,
              projectedLoyaltyLevel: 1,
              requiredMinStanding: 0.2,
              source: "reward",
              recoveryTaskIds: [],
            },
          ]}
        />
      );
      const badge = mounted.container.querySelector<HTMLSpanElement>(".nrc-tag-derank");
      expect(badge).not.toBeNull();
      expect(badge?.classList.contains("is-compact")).toBe(true);
      expect(badge?.getAttribute("title")).toContain("Prapor: 0.35");
      expect(badge?.getAttribute("title")).toContain("LL2 → LL1");
    });

    it("renders EventCategoryBadge for seasonal/event tasks and returns null for non-events", () => {
      const mounted = mountComponent(<EventCategoryBadge event={null} />);
      expect(mounted.container.innerHTML).toBe("");

      mounted.rerender(
        <EventCategoryBadge
          event={{
            isOfferGate: false,
            gateTaskIds: [],
            categories: ["halloween"],
          }}
          compact
        />
      );
      const badge = mounted.container.querySelector(".nrc-tag-event");
      expect(badge).not.toBeNull();
      expect(badge?.classList.contains("is-compact")).toBe(true);
      expect(badge?.classList.contains("is-halloween")).toBe(true);
      expect(badge?.textContent).toContain("Halloween");
    });

    it("renders RepeatableCategoryBadge, UnlockDelayBadge, ChoiceForkBadge, and RaidConstraintsPills", () => {
      vi.useFakeTimers();
      vi.setSystemTime(new Date("2026-06-01T12:00:00Z"));
      try {
        const onOpenTask = vi.fn();
        const nowSec = Math.floor(Date.now() / 1000);

        const mounted = mountComponent(
          <div>
            <RepeatableCategoryBadge category="daily" />
            <RepeatableCategoryBadge category="weekly" />
            <RepeatableCategoryBadge category="scav" />
            <RepeatableCategoryBadge category="unknown" />
            <UnlockDelayBadge unlockUnix={nowSec + 3600} />
            <UnlockDelayBadge unlockUnix={nowSec - 60} />
            <ChoiceForkBadge
              taskId="fork-a"
              fork={{
                forkId: "fork-group-1",
                taskIds: ["fork-a", "fork-b"],
                options: [
                  {
                    taskId: "fork-a",
                    title: "Chemical Pt 4 (Skier)",
                    traderId: TEST_TRADER_IDS.SKIER,
                    traderName: "Skier",
                    traderColor: "#4f8df5",
                    status: TaskStatus.Started,
                    rewards: [],
                    standingDeltas: [],
                    unlocksTaskIds: [],
                    derankRisks: [],
                  },
                  {
                    taskId: "fork-b",
                    title: "Out of Curiosity",
                    traderId: TEST_TRADER_IDS.THERAPIST,
                    traderName: "Therapist",
                    traderColor: "#49c98d",
                    status: TaskStatus.Started,
                    rewards: [],
                    standingDeltas: [],
                    unlocksTaskIds: [],
                    derankRisks: [],
                  },
                ],
              }}
              onOpenTask={onOpenTask}
            />
            <RaidConstraintsPills
              constraints={{
                daytimeFrom: 22,
                daytimeTo: 5,
                weaponLabels: ["M4A1"],
                weaponModGroupLabels: [["Silencer"]],
                weaponModExclusiveGroupLabels: [["Thermal"]],
                equipmentGroupLabels: [["PACA"]],
                equipmentExclusiveGroupLabels: [["Backpack"]],
                distance: { compareMethod: ">=", value: 100 },
              }}
            />
          </div>
        );

        expect(mounted.container.querySelector(".nrc-tag-repeatable.is-daily")).not.toBeNull();
        expect(mounted.container.querySelector(".nrc-tag-repeatable.is-weekly")).not.toBeNull();
        expect(mounted.container.querySelector(".nrc-tag-repeatable.is-scav")).not.toBeNull();
        expect(mounted.container.querySelector(".nrc-tag-repeatable.is-other")).not.toBeNull();
        expect(mounted.container.querySelectorAll(".nrc-tag-delay")).toHaveLength(2);
        expect(mounted.container.querySelector(".nrc-tag-delay.is-ready")).not.toBeNull();
        expect(mounted.container.querySelectorAll(".nrc-tag-constraint")).toHaveLength(7);
        expect(formatHourPad(25)).toBe("01:00");

        const forkBtn =
          mounted.container.querySelector<HTMLButtonElement>(".nrc-choice-fork-pill")!;
        act(() => {
          forkBtn.click();
        });
        expect(onOpenTask).toHaveBeenCalledWith("fork-a");
      } finally {
        vi.useRealTimers();
      }
    });

    it("caps oversized mod group tooltips at 25 entries for expanded weapon/mod mods", () => {
      const modGroups = Array.from({ length: 40 }, (_, idx) => [`Suppressor ${idx + 1}`]);
      const mounted = mountComponent(
        <RaidConstraintsPills
          constraints={{
            weaponModGroupLabels: modGroups,
          }}
        />
      );
      const pill = mounted.container.querySelector(".nrc-tag-constraint");
      const title = pill?.getAttribute("title") ?? "";
      expect(title).toContain("• Suppressor 1");
      expect(title).toContain("• Suppressor 25");
      expect(title).not.toContain("• Suppressor 26");
      expect(title).toContain("… (+15)");
    });
  });

  describe("LiveAlertsBar", () => {
    it("formats task inventory action labels for turn-in, plant, and keep-safe states", () => {
      const tr = createTranslator("en");
      expect(formatTaskInventoryActionLabel("turn_in_now", null, tr, true)).toMatch(/turn in/i);
      expect(
        formatTaskInventoryActionLabel(
          "plant_on_map",
          {
            taskId: "q-1",
            taskTitle: "Delivery",
            traderId: TEST_TRADER_IDS.PRAPOR,
            traderName: "Prapor",
            taskStatus: TaskStatus.Started,
            objectiveId: "o-1",
            objectiveType: "PlaceItem",
            objectiveText: "Plant docs",
            mapId: "factory4_day",
            mapName: "Factory",
            action: "plant_on_map",
            isRepeatable: false,
          },
          tr,
          true
        )
      ).toContain("Factory");
      expect(formatTaskInventoryActionLabel("plant_on_map", null, tr, true)).toMatch(/plant/i);
      expect(formatTaskInventoryActionLabel("keep_safe", null, tr, true)).toMatch(/stash/i);
      expect(formatTaskInventoryActionLabel("keep_safe", null, tr, false)).toMatch(/safe/i);
    });

    it("renders at-risk task-raid item alert banner, opens tasks, and persists dismiss-signature across polls", () => {
      const turnInTask = makeTask({
        taskId: "q-pouch-turnin",
        title: "Delivery From the Past",
        traderId: TEST_TRADER_IDS.PRAPOR,
        objectives: [
          makeHandoverObjective(
            "q-pouch-turnin",
            0,
            ["tpl-docs-case"],
            ["Secure Folder 0022"],
            1,
            false
          ),
        ],
      });
      const plantTask = makeTask({
        taskId: "q-pouch-plant",
        title: "Golden Swag",
        traderId: TEST_TRADER_IDS.SKIER,
        objectives: [
          makeObjective({
            objectiveId: "obj-plant-1",
            conditionId: "cond-plant-1",
            taskId: "q-pouch-plant",
            taskType: "PlaceItem",
            map: { id: "bigmap", name: "Customs", source: "LocationId" },
            requiredItems: [
              {
                targetItemTpls: ["tpl-lighter"],
                targetItemLabels: ["Golden Zibbo"],
                quantity: 1,
                foundInRaid: false,
                targetMatch: "Exact",
              },
            ],
          }),
        ],
      });

      const opTask = makeRepeatableTask({
        taskId: "op-daily-1",
        title: "Daily Intel Grab",
        traderId: TEST_TRADER_IDS.THERAPIST,
        traderName: "Therapist",
        status: TaskStatus.Started,
        endTimeUnix: Math.floor(Date.now() / 1000) + 7200,
        objectives: [
          {
            objectiveId: "op-obj-1",
            conditionId: "op-cond-1",
            conditionType: "HandoverItem",
            text: "Hand over folder",
            currentCount: 0,
            requiredCount: 1,
            state: ObjectiveProgressState.InProgress,
            map: null,
            requiredItems: [
              {
                targetItemTpls: ["tpl-op-folder"],
                targetItemLabels: ["Daily Folder"],
                quantity: 1,
                foundInRaid: false,
                targetMatch: "Exact",
              },
            ],
          },
        ],
      });

      const { built } = makeTestIndex([turnInTask, plantTask]);
      const statusMaps = buildLiveStatusMaps([
        {
          taskId: "q-pouch-turnin",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          taskId: "q-pouch-plant",
          status: TaskStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
      ]);

      const initialLoadout = makeLiveLoadout({
        taskRaidItems: [
          {
            itemId: "item-1",
            templateId: "tpl-docs-case",
            label: "Secure Folder 0022",
          },
          {
            itemId: "item-2",
            templateId: "tpl-lighter",
            label: "Golden Zibbo",
          },
          {
            itemId: "item-3",
            templateId: "tpl-op-folder",
            label: "Daily Folder",
          },
        ],
      });

      appStore.applyTestState({
        taskIndex: built,
        statusMaps,
        loadout: initialLoadout,
        repeatableTasks: [opTask],
      });

      const openDrawerSpy = vi.spyOn(appStore, "openTaskDrawer");
      const openOpSpy = vi.spyOn(appStore, "openOperationalTask");

      const mounted = mountComponent(<LiveAlertsBar state={appStore.getState()} />);
      const alertBar = mounted.container.querySelector('[role="alert"]');
      expect(alertBar).not.toBeNull();
      expect(mounted.container.querySelectorAll(".nrc-live-alert-item")).toHaveLength(3);
      expect(mounted.container.textContent).toContain("Secure Folder 0022");
      expect(mounted.container.textContent).toContain("Golden Zibbo");
      expect(mounted.container.textContent).toContain("Customs");

      // Clicking a standard task link opens TaskDrawer
      const taskBtns = Array.from(
        mounted.container.querySelectorAll<HTMLButtonElement>(".nrc-live-alert-task-btn")
      );
      const turnInBtn = taskBtns.find((b) => b.textContent?.includes("Delivery From the Past"))!;
      act(() => {
        turnInBtn.click();
      });
      expect(openDrawerSpy).toHaveBeenCalledWith("q-pouch-turnin");

      // Clicking a repeatable operational task link calls openOperationalTask
      const opBtn = taskBtns.find((b) => b.textContent?.includes("Daily Intel Grab"))!;
      act(() => {
        opBtn.click();
      });
      expect(openOpSpy).toHaveBeenCalledWith(TEST_TRADER_IDS.THERAPIST, "op-daily-1");

      // Dismissing records riskSignature and hides the banner
      const dismissBtn =
        mounted.container.querySelector<HTMLButtonElement>(".nrc-live-alert-dismiss")!;
      act(() => {
        dismissBtn.click();
      });
      const dismissedSig = appStore.getState().dismissedTaskRaidSignature;
      expect(dismissedSig).toBeTruthy();

      // Re-rendering with a fresh polled loadout containing the exact same items stays dismissed
      appStore.applyTestState({
        loadout: makeLiveLoadout({
          taskRaidItems: [...initialLoadout.taskRaidItems],
        }),
      });
      mounted.rerender(<LiveAlertsBar state={appStore.getState()} />);
      expect(mounted.container.querySelector('[role="alert"]')).toBeNull();

      // When a new at-risk quest item enters the raid pouch, the riskSignature changes and alert reappears
      appStore.applyTestState({
        loadout: makeLiveLoadout({
          taskRaidItems: [
            ...initialLoadout.taskRaidItems,
            {
              itemId: "item-4",
              templateId: "tpl-unlinked-doc",
              label: "Unknown Letter",
            },
          ],
        }),
      });
      mounted.rerender(<LiveAlertsBar state={appStore.getState()} />);
      expect(mounted.container.querySelector('[role="alert"]')).not.toBeNull();
      expect(mounted.container.textContent).toContain("Unknown Letter");
    });
  });
});
