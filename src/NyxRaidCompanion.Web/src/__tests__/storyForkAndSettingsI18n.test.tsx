// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it } from "vitest";
import { ARMORED_CASE_KEPT_VAR_ID, ARMORED_CASE_STEP_ID } from "../domain/eftIds";
import { isDecisionOptionTaken } from "../domain/storyDagLayout";
import { appStore } from "../state/store";
import type {
  StoryArmoredCaseChoice,
  StoryDecisionForkDto,
  StoryStatusResponseDto,
} from "../types/api";
import { SettingsView } from "../views/SettingsView";

function makeStoryStatus(
  variables: Record<string, number>,
  armoredCaseChoice: StoryArmoredCaseChoice
): StoryStatusResponseDto {
  return {
    apiVersion: "2.0.0",
    storyIndexVersion: "story-1",
    storyStatusVersion: "st-1",
    profileId: "pmc-1",
    unchanged: false,
    chapters: [],
    stepStatuses: {},
    variables,
    completableItems: {},
    unlockedNoteIds: [],
    unlockedLocations: [],
    endingStates: [],
    evidenceStates: {},
    tapeStates: {},
    activeHazards: [],
    majorEvidenceDelivered: 0,
    majorEvidenceLost: 0,
    majorEvidenceRequired: 8,
    minorEvidenceDelivered: 0,
    armoredCaseChoice,
    intelCenterLevel: 1,
    fenceStanding: 0,
    btrStanding: 0,
  };
}

describe("storyDagLayout.isDecisionOptionTaken", () => {
  it("resolves Armored Case choice identically on non-English labels without inverting options", () => {
    const ruFork: StoryDecisionForkDto = {
      forkId: "PopUpWarningconsequences_Sky_05",
      chapterId: "falling-skies",
      stepId: ARMORED_CASE_STEP_ID,
      traderId: "54cb50c76803fa8b248b4571",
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

    const gaveStatus = makeStoryStatus({}, "GaveToPrapor");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, gaveStatus)).toBe(false);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, gaveStatus)).toBe(true);

    const keptStatus = makeStoryStatus({}, "KeptForSelf");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, keptStatus)).toBe(true);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, keptStatus)).toBe(false);

    const undecidedStatus = makeStoryStatus({}, "Undecided");
    expect(isDecisionOptionTaken(ruFork.options[0], ruFork, undecidedStatus)).toBe(false);
    expect(isDecisionOptionTaken(ruFork.options[1], ruFork, undecidedStatus)).toBe(false);
  });

  it("never misclassifies Option 0 as GaveToPrapor when options use non-standard variableIds", () => {
    const customVarArmoredFork: StoryDecisionForkDto = {
      forkId: "custom_Sky_05",
      chapterId: "falling-skies",
      stepId: ARMORED_CASE_STEP_ID,
      traderId: "54cb50c76803fa8b248b4571",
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

    const gaveStatus = makeStoryStatus({}, "GaveToPrapor");
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[0], customVarArmoredFork, gaveStatus)
    ).toBe(false);
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[1], customVarArmoredFork, gaveStatus)
    ).toBe(true);

    const keptStatus = makeStoryStatus({}, "KeptForSelf");
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[0], customVarArmoredFork, keptStatus)
    ).toBe(true);
    expect(
      isDecisionOptionTaken(customVarArmoredFork.options[1], customVarArmoredFork, keptStatus)
    ).toBe(false);
  });

  it("never applies armoredCaseChoice fallback to unrelated forks", () => {
    const unrelatedFork: StoryDecisionForkDto = {
      forkId: "PopUpWarningconsequences_Open_case_03",
      chapterId: "ticket",
      stepId: "68dc255a8d8c1b4d15d35d83",
      traderId: "5a7c2eca46aef81a7ca2145d",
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

    const gaveStatus = makeStoryStatus({}, "GaveToPrapor");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, gaveStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, gaveStatus)).toBe(false);

    const keptStatus = makeStoryStatus({}, "KeptForSelf");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, keptStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, keptStatus)).toBe(false);

    // Exact storyStatus.variables match still works on unrelated forks
    const exactStatus = makeStoryStatus({ "690e6ae5b52cfb6764b616eb": 2 }, "GaveToPrapor");
    expect(isDecisionOptionTaken(unrelatedFork.options[0], unrelatedFork, exactStatus)).toBe(false);
    expect(isDecisionOptionTaken(unrelatedFork.options[1], unrelatedFork, exactStatus)).toBe(true);
  });
});

describe("SettingsView i18n coverage", () => {
  let mountEl: HTMLDivElement;

  beforeEach(() => {
    window.localStorage.clear();
    mountEl = document.createElement("div");
    document.body.appendChild(mountEl);
  });

  afterEach(() => {
    render(null, mountEl);
    mountEl.remove();
    appStore.destroy();
  });

  it("renders all SettingsView section headings, theme controls, checkboxes, and buttons via i18n in non-English locales", async () => {
    const state = {
      ...appStore.getState(),
      localeSettings: {
        ok: true,
        currentLocaleCode: "ru",
        availableLocaleCodes: ["en", "ru"],
        enabledLocaleCodes: ["en", "ru"],
      },
    };
    // Hydrate store locale so useTranslation() reads "ru"
    (appStore as unknown as { state: typeof state }).state = state;

    await act(async () => {
      render(<SettingsView state={state} />, mountEl);
    });

    const text = mountEl.textContent ?? "";
    expect(text).toContain("Внешний вид и общие");
    expect(text).toContain("Тема");
    expect(text).toContain("Тёмная");
    expect(text).toContain("Светлая");
    expect(text).toContain("Системная");
    expect(text).toContain("Показывать внутренние ID");
    expect(text).toContain("Автопереход к карте текущего рейда");
    expect(text).toContain("Фильтры видимости заданий");
    expect(text).toContain("Резервная копия и закрепления");
    expect(text).toContain("Показать горячие клавиши (?)");
    expect(text).toContain("Дополнительно и диагностика");

    for (const leakedEnglish of [
      "Appearance & General",
      "Show internal IDs",
      "Auto-switch to active raid map",
      "Task Visibility",
      "Backup & Pins",
      "View Keyboard Shortcuts (?)",
      "Advanced & Diagnostics",
    ]) {
      expect(text).not.toContain(leakedEnglish);
    }
  });
});
