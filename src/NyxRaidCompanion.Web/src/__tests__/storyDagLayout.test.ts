import { describe, expect, it } from "vitest";
import { ARMORED_CASE_KEPT_VAR_ID, ARMORED_CASE_STEP_ID } from "../domain/eftIds";
import { buildStoryFlowchartLayout, isDecisionOptionTaken } from "../domain/storyDagLayout";
import type { StoryArmoredCaseChoice, StoryDecisionForkDto } from "../types/api";
import { TaskStatus } from "../types/api";
import { makeRichStoryFixture, makeStoryFixture, TEST_TRADER_IDS } from "./helpers/fixtures";

function makeArmoredStatus(
  variables: Record<string, number>,
  armoredCaseChoice: StoryArmoredCaseChoice
) {
  return makeStoryFixture({
    storyStatus: { variables, armoredCaseChoice },
  }).storyStatus;
}

describe("storyDagLayout.buildStoryFlowchartLayout", () => {
  it("lays out all 4 endings and marks PMC taken path, active fork, and locked-out branches", () => {
    const { storyIndex, storyStatus } = makeRichStoryFixture();
    const layout = buildStoryFlowchartLayout(storyIndex, storyStatus);

    const endingNodes = layout.nodes.filter((n) => n.kind === "ending");
    expect(endingNodes).toHaveLength(4);
    expect(endingNodes.map((n) => n.endingId)).toEqual(["savior", "survivor", "debtor", "fallen"]);

    const armoredFork = layout.nodeById.get("fork:fork-armored-case");
    expect(armoredFork?.state).toBe("taken");
    expect(armoredFork?.isPointOfNoReturn).toBe(true);

    const kermanFork = layout.nodeById.get("fork:fork-kerman-offer");
    expect(kermanFork?.state).toBe("active");

    const takenEdges = layout.edges.filter((e) => e.optionId === "opt-keep-case");
    expect(takenEdges.length).toBeGreaterThan(0);
    expect(takenEdges.every((e) => e.state === "taken")).toBe(true);

    const rivalEdges = layout.edges.filter((e) => e.optionId === "opt-give-prapor");
    expect(rivalEdges.length).toBeGreaterThan(0);
    expect(rivalEdges.every((e) => e.state === "locked-out")).toBe(true);

    const fallenNode = layout.nodeById.get("ending:fallen");
    expect(fallenNode?.state).toBe("locked-out");

    for (const edge of layout.edges) {
      expect(edge.pathD.startsWith("M ")).toBe(true);
    }
  });

  it("keeps all nodes and edge labels inside canvas bounds with zero node-label or label-label overlaps", () => {
    const { storyIndex, storyStatus } = makeRichStoryFixture();
    const layout = buildStoryFlowchartLayout(storyIndex, storyStatus);

    for (const node of layout.nodes) {
      expect(node.x).toBeGreaterThanOrEqual(0);
      expect(node.y).toBeGreaterThanOrEqual(0);
      expect(node.x + node.width).toBeLessThanOrEqual(layout.width);
      expect(node.y + node.height).toBeLessThanOrEqual(layout.height);
    }

    for (const edge of layout.edges) {
      const left = edge.labelPoint.x - edge.labelWidth / 2;
      const right = edge.labelPoint.x + edge.labelWidth / 2;
      const top = edge.labelPoint.y - edge.labelHeight / 2;
      const bottom = edge.labelPoint.y + edge.labelHeight / 2;

      expect(left).toBeGreaterThanOrEqual(0);
      expect(top).toBeGreaterThanOrEqual(0);
      expect(right).toBeLessThanOrEqual(layout.width);
      expect(bottom).toBeLessThanOrEqual(layout.height);

      for (const node of layout.nodes) {
        const overlapsX = right > node.x && left < node.x + node.width;
        const overlapsY = bottom > node.y && top < node.y + node.height;
        expect(overlapsX && overlapsY).toBe(false);
      }
    }

    for (let i = 0; i < layout.edges.length; i++) {
      for (let j = i + 1; j < layout.edges.length; j++) {
        const a = layout.edges[i];
        const b = layout.edges[j];
        const overlapsX =
          a.labelPoint.x + a.labelWidth / 2 > b.labelPoint.x - b.labelWidth / 2 &&
          a.labelPoint.x - a.labelWidth / 2 < b.labelPoint.x + b.labelWidth / 2;
        const overlapsY =
          a.labelPoint.y + a.labelHeight / 2 > b.labelPoint.y - b.labelHeight / 2 &&
          a.labelPoint.y - a.labelHeight / 2 < b.labelPoint.y + b.labelHeight / 2;
        expect(overlapsX && overlapsY).toBe(false);
      }
    }
  });

  it("matches fork.stepId against stepStatuses case-insensitively", () => {
    const { storyIndex, storyStatus } = makeStoryFixture({
      storyIndex: {
        decisionForks: [
          {
            forkId: "fork-batya",
            chapterId: "tour",
            stepId: "STEP-TOUR-1",
            traderId: TEST_TRADER_IDS.PRAPOR,
            traderName: "Prapor",
            title: "Batya Choice",
            isPointOfNoReturn: true,
            options: [
              {
                optionId: "opt-keep",
                label: "Keep Intel",
                confirmationText: null,
                outcomeSummary: "Keeps Savior open",
                variableId: "var-keep",
                variableValue: 1,
                leadsToEndingIds: ["savior"],
                locksOutEndingIds: [],
              },
            ],
          },
        ],
      },
      storyStatus: {
        stepStatuses: {
          "step-tour-1": {
            stepId: "step-tour-1",
            status: TaskStatus.Started,
            completedConditionIds: [],
            conditionProgress: {},
          },
        },
      },
    });

    const dag = buildStoryFlowchartLayout(storyIndex, storyStatus);
    const forkNode = dag.nodes.find((n) => n.forkId === "fork-batya");
    expect(forkNode?.state).toBe("active");
  });
});

describe("storyDagLayout.isDecisionOptionTaken", () => {
  it("resolves Armored Case choice identically on non-English labels without inverting options", () => {
    const ruFork: StoryDecisionForkDto = {
      forkId: "PopUpWarningconsequences_Sky_05",
      chapterId: "falling-skies",
      stepId: ARMORED_CASE_STEP_ID,
      traderId: TEST_TRADER_IDS.PRAPOR,
      traderName: "Прапор",
      title: "Бронированный кейс",
      isPointOfNoReturn: true,
      options: [
        {
          optionId: "68a100000000000000000001",
          label: "Оставить кейс себе",
          confirmationText: null,
          variableId: ARMORED_CASE_KEPT_VAR_ID,
          variableValue: 1,
          outcomeSummary: "",
          leadsToEndingIds: [],
          locksOutEndingIds: [],
        },
        {
          optionId: "68a100000000000000000002",
          label: "Отдать Прапору",
          confirmationText: null,
          variableId: null,
          variableValue: null,
          outcomeSummary: "",
          leadsToEndingIds: [],
          locksOutEndingIds: [],
        },
      ],
    };

    const gaveStatus = makeArmoredStatus({}, "GaveToPrapor");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, gaveStatus)).toBe(false);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, gaveStatus)).toBe(true);

    const keptStatus = makeArmoredStatus({}, "KeptForSelf");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, keptStatus)).toBe(true);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, keptStatus)).toBe(false);

    const undecidedStatus = makeArmoredStatus({}, "Undecided");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, undecidedStatus)).toBe(false);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, undecidedStatus)).toBe(false);
  });

  it("never misclassifies Option 0 as GaveToPrapor when options use non-standard variableIds", () => {
    const customVarArmoredFork: StoryDecisionForkDto = {
      forkId: "custom_Sky_05",
      chapterId: "falling-skies",
      stepId: ARMORED_CASE_STEP_ID,
      traderId: TEST_TRADER_IDS.PRAPOR,
      traderName: "Prapor",
      title: "装甲ケースの選択",
      isPointOfNoReturn: true,
      options: [
        {
          optionId: "opt-a",
          label: "自分で保管する",
          confirmationText: null,
          variableId: "custom_non_standard_var",
          variableValue: 2,
          outcomeSummary: "",
          leadsToEndingIds: ["savior", "survivor"],
          locksOutEndingIds: [],
        },
        {
          optionId: "opt-b",
          label: "Praporに渡す",
          confirmationText: null,
          variableId: "custom_non_standard_var",
          variableValue: 1,
          outcomeSummary: "",
          leadsToEndingIds: ["survivor"],
          locksOutEndingIds: ["savior"],
        },
      ],
    };

    const gaveStatus = makeArmoredStatus({}, "GaveToPrapor");
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[0], customVarArmoredFork, gaveStatus)
    ).toBe(false);
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[1], customVarArmoredFork, gaveStatus)
    ).toBe(true);

    const keptStatus = makeArmoredStatus({}, "KeptForSelf");
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[0], customVarArmoredFork, keptStatus)
    ).toBe(true);
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[1], customVarArmoredFork, keptStatus)
    ).toBe(false);
  });

  it("never applies armoredCaseChoice fallback to unrelated forks while still honoring exact variable matches", () => {
    const unrelatedFork: StoryDecisionForkDto = {
      forkId: "PopUpWarningconsequences_Open_case_03",
      chapterId: "ticket",
      stepId: "68dc255a8d8c1b4d15d35d83",
      traderId: TEST_TRADER_IDS.MECHANIC,
      traderName: "Mr. Kerman",
      title: "Open the Armored Case with Kerman",
      isPointOfNoReturn: true,
      options: [
        {
          optionId: "opt-accept-kerman",
          label: "Accept Kerman",
          confirmationText: null,
          variableId: "690e6ae5b52cfb6764b616eb",
          variableValue: 1,
          outcomeSummary: "",
          leadsToEndingIds: ["savior"],
          locksOutEndingIds: ["survivor"],
        },
        {
          optionId: "opt-refuse-kerman",
          label: "Refuse Kerman",
          confirmationText: null,
          variableId: "690e6ae5b52cfb6764b616eb",
          variableValue: 2,
          outcomeSummary: "",
          leadsToEndingIds: ["survivor"],
          locksOutEndingIds: ["savior"],
        },
      ],
    };

    const gaveStatus = makeArmoredStatus({}, "GaveToPrapor");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, gaveStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, gaveStatus)).toBe(false);

    const keptStatus = makeArmoredStatus({}, "KeptForSelf");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, keptStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, keptStatus)).toBe(false);

    const exactStatus = makeArmoredStatus({ "690e6ae5b52cfb6764b616eb": 2 }, "GaveToPrapor");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, exactStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, exactStatus)).toBe(true);
  });
});
