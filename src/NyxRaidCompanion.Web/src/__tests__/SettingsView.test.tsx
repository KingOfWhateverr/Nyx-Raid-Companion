// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { buildSettingsBackupPayload } from "../domain/settingsBackup";
import { SPT_LOCALE_CODES } from "../i18n";
import { appStore, useAppStore } from "../state/store";
import { buildRedactedDiagnosticsReport, SettingsView } from "../views/SettingsView";
import { makeHideoutSnapshot, makeMeta } from "./helpers/fixtures";
import { installMockRaidBoardApi } from "./helpers/mockApi";
import {
  cleanupMountedComponents,
  findButtonByText,
  flushMicrotasks,
  LEAKED_I18N_KEY_RE,
  mountComponent,
  mustQuery,
  renderWithStore,
} from "./helpers/render";

describe("SettingsView", () => {
  beforeEach(() => {
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.resetForTest();
  });

  afterEach(() => {
    cleanupMountedComponents();
    appStore.destroy();
    vi.restoreAllMocks();
  });

  it("renders all section headings and controls via i18n across all 17 SPT locales with zero leaked keys or English drift in Russian", () => {
    // Detailed Russian translation check
    appStore.resetForTest({
      localeSettings: {
        ok: true,
        currentLocaleCode: "ru",
        availableLocaleCodes: ["en", "ru"],
        enabledLocaleCodes: ["en", "ru"],
      },
    });
    const ruMount = mountComponent(<SettingsView state={appStore.getState()} />);
    const ruText = ruMount.container.textContent ?? "";

    for (const expectedRu of [
      "Внешний вид и общие",
      "Тема",
      "Тёмная",
      "Светлая",
      "Системная",
      "Показывать внутренние ID",
      "Автопереход к карте текущего рейда",
      "Фильтры видимости",
      "Резервная копия и закрепления",
      "Показать горячие клавиши (?)",
      "Дополнительно и диагностика",
    ]) {
      expect(ruText).toContain(expectedRu);
    }
    for (const leakedEnglish of [
      "Appearance & General",
      "Show internal IDs",
      "Auto-switch to active raid map",
      "Visibility Filters",
      "Backup & Pins",
      "View Keyboard Shortcuts (?)",
      "Advanced & Diagnostics",
    ]) {
      expect(ruText).not.toContain(leakedEnglish);
    }
    ruMount.unmount();

    // Smoke-check all 17 SPT locales render with zero leaked i18n keys
    for (const code of SPT_LOCALE_CODES) {
      appStore.resetForTest({
        localeSettings: {
          ok: true,
          currentLocaleCode: code,
          availableLocaleCodes: [code],
          enabledLocaleCodes: [code],
        },
      });
      const mounted = mountComponent(<SettingsView state={appStore.getState()} />);
      const text = mounted.container.textContent ?? "";
      expect(text.trim().length).toBeGreaterThan(50);
      expect(text).not.toMatch(LEAKED_I18N_KEY_RE);
      mounted.unmount();
    }
  });

  it("provides 2-step inline Clear All Profile Pins (no window.confirm), enables Clear All for item-only pins, and imports valid/invalid JSON backups", async () => {
    const api = installMockRaidBoardApi({
      state: {
        pins: {
          ok: true,
          profileId: "pmc-test-1",
          initialized: true,
          pinnedTaskIds: ["q-customs-raid"],
          pinnedHideoutTargets: ["10:2"],
          pinnedCraftIds: ["craft-salewa"],
          pinnedItemTpls: [],
        },
      },
    });
    await appStore.bootstrap();

    const confirmSpy = vi.spyOn(window, "confirm").mockImplementation(() => true);

    function SettingsHarness() {
      const state = useAppStore();
      return <SettingsView state={state} />;
    }

    const { container } = mountComponent(<SettingsHarness />);
    expect(mustQuery(container, ".nrc-backup-pin-summary").textContent?.trim()).toBe(
      "1 Tasks · 1 Hideout · 1 Crafts · 0 Items · 0 Achievements · 0 Target Ending"
    );

    // Step 1: Inline confirmation opens without window.confirm, Cancel aborts cleanly
    act(() => findButtonByText(container, "Clear All Profile Pins").click());
    expect(confirmSpy).not.toHaveBeenCalled();
    expect(container.querySelector(".nrc-confirm-inline")).not.toBeNull();
    act(() => findButtonByText(container, "Cancel").click());
    expect(container.querySelector(".nrc-confirm-inline")).toBeNull();
    expect(appStore.getState().pinnedTaskIds.size).toBe(1);

    // Step 2: Confirm clears all pin sets atomically and persists via POST /api/settings/pins
    api.clearRequests();
    act(() => findButtonByText(container, "Clear All Profile Pins").click());
    await act(async () => {
      findButtonByText(container, "Confirm Clear All").click();
      await flushMicrotasks();
    });
    expect(confirmSpy).not.toHaveBeenCalled();
    expect(appStore.getState().pinnedTaskIds.size).toBe(0);
    expect(appStore.getState().pinnedHideoutTargets.size).toBe(0);
    expect(appStore.getState().pinnedCraftIds.size).toBe(0);
    expect(mustQuery(container, ".nrc-backup-pin-summary").textContent?.trim()).toBe(
      "0 Tasks · 0 Hideout · 0 Crafts · 0 Items · 0 Achievements · 0 Target Ending"
    );
    expect(mustQuery(container, ".nrc-backup-feedback.is-success").textContent?.trim()).toBe(
      "Cleared all profile pins."
    );
    const pinPost = api.requests.find((r) => r.method === "POST" && r.routeKey === "settings/pins");
    expect(pinPost?.body).toEqual({
      profileId: "pmc-test-1",
      pinnedTaskIds: [],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
      pinnedCraftUnlockIds: [],
      pinnedItemTpls: [],
      pinnedAchievementIds: [],
      pinnedEndingId: null,
    });

    // Clear All button is enabled and pin summary shows non-zero items when ONLY pinnedItemTpls is non-empty
    act(() => appStore.applyTestState({ pinnedItemTpls: new Set(["tpl-only-item"]) }));
    expect(findButtonByText(container, /Clear All/i).disabled).toBe(false);
    expect(mustQuery(container, ".nrc-backup-pin-summary").textContent?.trim()).toBe(
      "0 Tasks · 0 Hideout · 0 Crafts · 1 Items · 0 Achievements · 0 Target Ending"
    );

    // Import valid .json backup file
    const backupJson = JSON.stringify(
      buildSettingsBackupPayload({
        selectedProfileId: "pmc-test-1",
        activeProfile: { profileId: "pmc-test-1", nickname: "NyxTester" },
        pinnedTaskIds: ["q-customs-raid", "q-pinned-locked"],
        pinnedHideoutTargets: ["10:2"],
        pinnedCraftIds: ["craft-salewa"],
        allocationPriority: "hideout_first",
        includeRepeatablesInItems: false,
        taskVisibility: null,
      })
    );
    const fileInput = mustQuery<HTMLInputElement>(container, 'input[type="file"]');
    const validFile = { name: "nrc-backup.json", text: async () => backupJson } as unknown as File;
    Object.defineProperty(fileInput, "files", { configurable: true, value: [validFile] });

    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
      await flushMicrotasks(12);
    });

    expect(Array.from(appStore.getState().pinnedTaskIds)).toEqual([
      "q-customs-raid",
      "q-pinned-locked",
    ]);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["10:2"]);
    expect(Array.from(appStore.getState().pinnedCraftIds)).toEqual(["craft-salewa"]);
    expect(appStore.getState().allocationPriority).toBe("hideout_first");
    expect(appStore.getState().includeRepeatablesInItems).toBe(false);
    expect(mustQuery(container, ".nrc-backup-feedback.is-success").textContent?.trim()).toBe(
      "Imported 2 task pins, 1 hideout pins, 1 craft pins, and preferences."
    );

    // Invalid JSON shows parse error without wiping existing pins
    const badFile = { name: "broken.json", text: async () => "{bad json" } as unknown as File;
    Object.defineProperty(fileInput, "files", { configurable: true, value: [badFile] });
    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
      await flushMicrotasks(12);
    });
    expect(mustQuery(container, ".nrc-backup-feedback.is-error").textContent?.trim()).toBe(
      "Could not parse backup file — invalid JSON."
    );
    expect(appStore.getState().pinnedTaskIds.size).toBe(2);

    // Server save_failed surfaces error feedback
    vi.spyOn(appStore, "importSettingsBackup").mockResolvedValue({
      ok: false,
      error: "save_failed",
    });
    Object.defineProperty(fileInput, "files", { configurable: true, value: [validFile] });
    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
      await flushMicrotasks(12);
    });
    const saveErr = mustQuery(container, ".nrc-backup-feedback");
    expect(saveErr.classList.contains("is-error")).toBe(true);
    expect(saveErr.textContent).toContain("Failed to apply backup");
  });

  it("redacts nickname and profileId in diagnostics report and copies it to clipboard", async () => {
    const writeTextMock = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, "clipboard", {
      value: { writeText: writeTextMock },
      configurable: true,
    });

    renderWithStore(
      <div />,
      {
        meta: makeMeta({ modVersion: "2.0.0-test" }),
        selectedProfileId: "6b18secretprofileid",
        activeProfile: {
          profileId: "6b18secretprofileid",
          nickname: "SecretBetaTester",
          side: "Bear",
          level: 4,
          experience: 6500,
        },
        hideoutProgress: makeHideoutSnapshot({ hideoutFirPolicy: "mixed" }),
      },
      { reset: true }
    );

    const state = appStore.getState();
    const report = buildRedactedDiagnosticsReport(state);
    expect(report).toContain("Nyx Raid Companion: 2.0.0-test");
    expect(report).toContain("BEAR Lv.4");
    expect(report).toContain("Hideout FIR: mixed");
    expect(report).not.toContain("SecretBetaTester");
    expect(report).not.toContain("6b18secretprofileid");

    const { container } = mountComponent(<SettingsView state={state} />);
    await act(async () => {
      findButtonByText(container, "Copy Diagnostics").click();
      await flushMicrotasks();
    });
    expect(writeTextMock).toHaveBeenCalledWith(report);
    expect(container.textContent).toContain("Diagnostics copied to clipboard.");
  });

  it("wires locale selection, task visibility controls, and manual rebuild button in SettingsView", async () => {
    const api = installMockRaidBoardApi({
      state: {
        localeSettings: {
          ok: true,
          currentLocaleCode: "en",
          availableLocaleCodes: ["en", "de"],
          enabledLocaleCodes: ["en", "de"],
        },
      },
    });
    await appStore.bootstrap();

    function SettingsHarness() {
      const state = useAppStore();
      return <SettingsView state={state} />;
    }

    const { container } = mountComponent(<SettingsHarness />);
    const rebuildSpy = vi.spyOn(appStore, "triggerIndexRebuild").mockResolvedValue();

    const showIdsChk = container.querySelector<HTMLInputElement>('input[type="checkbox"]');
    expect(showIdsChk).not.toBeNull();
    act(() => showIdsChk?.click());

    const rebuildBtn = Array.from(container.querySelectorAll<HTMLButtonElement>("button")).find(
      (b) => /Rebuild/i.test(b.textContent ?? "")
    );
    expect(rebuildBtn).toBeDefined();
    await act(async () => {
      rebuildBtn?.click();
      await flushMicrotasks();
    });
    expect(rebuildSpy).toHaveBeenCalledTimes(1);
    expect(api.requests.length).toBeGreaterThan(0);
  });

  it("checks Japanese (jp) and Russian (ru) have zero English section headings", () => {
    const englishHeadings = [
      "Appearance & General",
      "Task Visibility",
      "Backup & Pins",
      "Advanced & Diagnostics",
    ];
    for (const code of ["ru", "jp"] as const) {
      appStore.resetForTest({
        localeSettings: {
          ok: true,
          currentLocaleCode: code,
          availableLocaleCodes: ["en", code],
          enabledLocaleCodes: ["en", code],
        },
      });
      const mounted = mountComponent(<SettingsView state={appStore.getState()} />);
      const headingTexts = Array.from(
        mounted.container.querySelectorAll(".nrc-settings-title"),
        (el) => el.textContent?.trim() ?? ""
      );
      expect(headingTexts.length).toBe(4);
      for (const eng of englishHeadings) {
        expect(headingTexts).not.toContain(eng);
      }
      expect(mounted.container.textContent ?? "").not.toMatch(LEAKED_I18N_KEY_RE);
      mounted.unmount();
    }
  });

  it("shows cross-profile backup warning modal with cancel and confirm flows", async () => {
    installMockRaidBoardApi();
    await appStore.bootstrap();

    function SettingsHarness() {
      const state = useAppStore();
      return <SettingsView state={state} />;
    }

    const { container } = mountComponent(<SettingsHarness />);
    const foreignBackupJson = JSON.stringify(
      buildSettingsBackupPayload({
        selectedProfileId: "pmc-other-profile",
        activeProfile: { profileId: "pmc-other-profile", nickname: "OtherPMC" },
        pinnedTaskIds: ["q-foreign-1"],
        pinnedHideoutTargets: [],
        pinnedCraftIds: [],
        taskNotes: { "q-foreign-1": "Foreign note" },
        allocationPriority: "tasks_first",
        includeRepeatablesInItems: true,
        taskVisibility: null,
      })
    );

    const fileInput = mustQuery<HTMLInputElement>(container, 'input[type="file"]');
    const foreignFile = {
      name: "foreign-backup.json",
      text: async () => foreignBackupJson,
    } as unknown as File;
    Object.defineProperty(fileInput, "files", { configurable: true, value: [foreignFile] });

    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
      await flushMicrotasks(12);
    });

    // Cross-profile warning alert appears and does NOT apply pins yet
    const warningAlert = mustQuery(container, '.nrc-backup-feedback.is-error[role="alert"]');
    expect(warningAlert.textContent).toContain("OtherPMC");
    expect(warningAlert.textContent).toContain("NyxTester");
    expect(appStore.getState().pinnedTaskIds.has("q-foreign-1")).toBe(false);

    // Cancel dismisses the warning without importing
    act(() => findButtonByText(warningAlert, "Cancel").click());
    expect(container.querySelector('.nrc-backup-feedback.is-error[role="alert"]')).toBeNull();
    expect(appStore.getState().pinnedTaskIds.has("q-foreign-1")).toBe(false);

    // Re-trigger and confirm imports the foreign backup into the active profile
    Object.defineProperty(fileInput, "files", { configurable: true, value: [foreignFile] });
    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
      await flushMicrotasks(12);
    });
    const confirmAlert = mustQuery(container, '.nrc-backup-feedback.is-error[role="alert"]');
    await act(async () => {
      findButtonByText(confirmAlert, "Import Backup").click();
      await flushMicrotasks(12);
    });

    expect(container.querySelector('.nrc-backup-feedback.is-error[role="alert"]')).toBeNull();
    expect(appStore.getState().pinnedTaskIds.has("q-foreign-1")).toBe(true);
    expect(appStore.getState().taskNotes["q-foreign-1"]).toBe("Foreign note");
    expect(mustQuery(container, ".nrc-backup-feedback.is-success").textContent).toContain(
      "1 notes"
    );
  });

  it("exports backup with sanitized filename, falls back to execCommand copy, and surfaces visibility errors", async () => {
    vi.useFakeTimers();
    try {
      appStore.resetForTest({
        selectedProfileId: "pmc-test-1",
        activeProfile: {
          profileId: "pmc-test-1",
          nickname: "Nyx / Test!* 01",
          side: "Usec",
          level: 20,
          experience: 300000,
        },
        pinnedTaskIds: new Set(["q-1"]),
      });

      const createObjectUrlSpy = vi
        .spyOn(URL, "createObjectURL")
        .mockReturnValue("blob:nrc-test-backup");
      const revokeObjectUrlSpy = vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
      const createdDownloads: string[] = [];
      const origCreateElement = document.createElement.bind(document);
      vi.spyOn(document, "createElement").mockImplementation(((tagName: string) => {
        const el = origCreateElement(tagName);
        if (tagName.toLowerCase() === "a") {
          vi.spyOn(el as HTMLAnchorElement, "click").mockImplementation(() => {
            createdDownloads.push((el as HTMLAnchorElement).download);
          });
        }
        return el;
      }) as typeof document.createElement);

      // Force Clipboard API failure so copyTextToClipboard falls back to document.execCommand("copy")
      Object.defineProperty(navigator, "clipboard", {
        value: { writeText: vi.fn().mockRejectedValue(new Error("Clipboard blocked")) },
        configurable: true,
      });
      const execCommandMock = vi.fn().mockReturnValue(true);
      Object.defineProperty(document, "execCommand", {
        value: execCommandMock,
        configurable: true,
      });

      vi.spyOn(appStore, "saveTaskVisibility").mockRejectedValue(
        new Error("visibility_save_denied")
      );

      const { container } = mountComponent(<SettingsView state={appStore.getState()} />);

      // 1. Export backup triggers download with sanitized filename
      act(() => findButtonByText(container, "Export Backup").click());
      expect(createObjectUrlSpy).toHaveBeenCalledTimes(1);
      expect(createdDownloads).toHaveLength(1);
      expect(createdDownloads[0]).toMatch(
        /^nyx-raid-companion-backup-Nyx-Test-01-\d{4}-\d{2}-\d{2}\.json$/
      );
      vi.advanceTimersByTime(1000);
      expect(revokeObjectUrlSpy).toHaveBeenCalledWith("blob:nrc-test-backup");

      // 2. Copy Diagnostics falls back to document.execCommand("copy")
      await act(async () => {
        findButtonByText(container, "Copy Diagnostics").click();
        await flushMicrotasks();
      });
      expect(execCommandMock).toHaveBeenCalledWith("copy");
      expect(container.textContent).toContain("Diagnostics copied to clipboard.");

      // 3. Task Visibility save failure shows error alert banner
      const arenaCheckbox = Array.from(container.querySelectorAll("label.nrc-checkbox-row"))
        .find((lbl) => lbl.textContent?.includes("Show Arena Tasks"))
        ?.querySelector<HTMLInputElement>("input");
      expect(arenaCheckbox).toBeDefined();
      await act(async () => {
        arenaCheckbox?.click();
        await flushMicrotasks();
      });
      const visAlert = mustQuery(container, '.nrc-backup-feedback.is-error[role="alert"]');
      expect(visAlert.textContent).toContain("visibility_save_denied");
    } finally {
      vi.useRealTimers();
    }
  });

  it("scrubs Windows, macOS, and Linux home directory paths from rebuild.lastError in diagnostics report", () => {
    appStore.resetForTest({
      meta: makeMeta({ modVersion: "2.0.0-test" }),
      rebuildState: {
        state: "Failed",
        startedUtc: "2026-01-01T00:00:00Z",
        completedUtc: "2026-01-01T00:00:05Z",
        lastError:
          "Failed reading C:\\Users\\Alice Smith\\Desktop\\SPT\\user\\mods, /Users/Bob Jones/Library/SPT/config.json, and /home/charlie/spt/db.json",
      },
    });

    const report = buildRedactedDiagnosticsReport(appStore.getState());
    expect(report).toContain("Last Error:");
    expect(report).not.toContain("Alice");
    expect(report).not.toContain("Smith");
    expect(report).not.toContain("Bob");
    expect(report).not.toContain("Jones");
    expect(report).not.toContain("charlie");
    expect(report).toContain("<redacted-path>\\Desktop\\SPT\\user\\mods");
    expect(report).toContain("<redacted-path>/Library/SPT/config.json");
    expect(report).toContain("<redacted-path>/spt/db.json");
  });

  it('localizes rebuild state "Failed" in non-English locales instead of rendering raw "Failed"', () => {
    appStore.resetForTest({
      localeSettings: {
        ok: true,
        currentLocaleCode: "ru",
        availableLocaleCodes: ["en", "ru"],
        enabledLocaleCodes: ["en", "ru"],
      },
      rebuildState: {
        state: "Failed",
        startedUtc: "2026-01-01T00:00:00Z",
        completedUtc: "2026-01-01T00:00:05Z",
        lastError: null,
      },
    });

    const { container } = mountComponent(<SettingsView state={appStore.getState()} />);
    const statusBadge = mustQuery(container, ".nrc-status-badge");
    expect(statusBadge.textContent?.trim()).toBe("Ошибка");
    expect(statusBadge.textContent?.trim()).not.toBe("Failed");
    expect(statusBadge.classList.contains("is-failed")).toBe(true);
  });

  it('localizes rebuild state "NotStarted" in non-English locales and uses neutral badge styling (not is-complete)', () => {
    appStore.resetForTest({
      localeSettings: {
        ok: true,
        currentLocaleCode: "ru",
        availableLocaleCodes: ["en", "ru"],
        enabledLocaleCodes: ["en", "ru"],
      },
      rebuildState: {
        state: "NotStarted",
        startedUtc: null,
        completedUtc: null,
        lastError: null,
      },
    });

    const { container } = mountComponent(<SettingsView state={appStore.getState()} />);
    const statusBadge = mustQuery(container, ".nrc-status-badge");
    expect(statusBadge.textContent?.trim()).toBe("Не запущено");
    expect(statusBadge.textContent?.trim()).not.toBe("NotStarted");
    expect(statusBadge.classList.contains("is-complete")).toBe(false);
    expect(statusBadge.classList.contains("is-active")).toBe(false);
    expect(statusBadge.classList.contains("is-failed")).toBe(false);
    expect(statusBadge.classList.contains("is-locked")).toBe(true);
  });

  it("displays non-zero watched item, achievement, and target ending counts in pin summary", () => {
    appStore.resetForTest({
      pinnedTaskIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
      pinnedItemTpls: new Set(["tpl-gpu", "tpl-ledx"]),
      pinnedAchievementIds: new Set(["ach-1"]),
      pinnedEndingId: "savior",
    });

    const { container } = mountComponent(<SettingsView state={appStore.getState()} />);
    const advancedDrawer = mustQuery(container, "details.nrc-settings-advanced");
    const summaryEl = mustQuery(advancedDrawer, ".nrc-backup-pin-summary");
    expect(summaryEl.textContent?.trim()).toBe(
      "0 Tasks · 0 Hideout · 0 Crafts · 2 Items · 1 Achievements · 1 Target Ending"
    );
    expect(findButtonByText(container, /Clear All/i).disabled).toBe(false);
    const fileInput = mustQuery<HTMLInputElement>(container, 'input[type="file"]');
    expect(fileInput.tabIndex).toBe(-1);
    expect(fileInput.getAttribute("aria-hidden")).toBe("true");
  });

  it("toggles autoInRaidHud preference from SettingsView", () => {
    appStore.resetForTest({ autoInRaidHud: false });
    function Harness() {
      const state = useAppStore();
      return <SettingsView state={state} />;
    }
    const { container } = mountComponent(<Harness />);
    const chk = Array.from(container.querySelectorAll("label.nrc-checkbox-row"))
      .find((lbl) => lbl.textContent?.includes("In-Raid View"))
      ?.querySelector<HTMLInputElement>("input");
    expect(chk).toBeDefined();
    expect(chk?.checked).toBe(false);
    act(() => chk?.click());
    expect(appStore.getState().autoInRaidHud).toBe(true);
    expect(chk?.checked).toBe(true);
  });

  it("defaults autoFocusRaidMap and autoInRaidHud to true and honors explicit false in localStorage", () => {
    window.localStorage.clear();
    appStore.resetForTest();
    expect(appStore.getState().autoFocusRaidMap).toBe(true);
    expect(appStore.getState().autoInRaidHud).toBe(true);

    appStore.setAutoFocusRaidMap(false);
    appStore.setAutoInRaidHud(false);
    appStore.resetForTest();
    expect(appStore.getState().autoFocusRaidMap).toBe(false);
    expect(appStore.getState().autoInRaidHud).toBe(false);
  });

  it("places Show internal IDs inside Advanced & Diagnostics and hides empty seasonal event controls while keeping Arena visible", () => {
    appStore.resetForTest();
    const { container } = mountComponent(<SettingsView state={appStore.getState()} />);

    const advancedCard = mustQuery(container, "details.nrc-settings-advanced");
    expect(advancedCard.textContent).toContain("Show internal IDs");

    const appearanceCard = mustQuery(container, "section.nrc-settings-card");
    expect(appearanceCard.textContent).not.toContain("Show internal IDs");

    // With 0 event tasks and default auto modes, seasonal dropdowns are collapsed while Arena stays directly visible
    const seasonalDetails = mustQuery<HTMLDetailsElement>(
      container,
      "details.nrc-visibility-seasonal"
    );
    expect(seasonalDetails.open).toBe(false);
    expect(container.textContent).toContain("Show Arena Tasks");
    // Controls remain accessible inside the disclosure for off-season overrides
    expect(seasonalDetails.querySelector("#nrc-vis-christmasMode")).not.toBeNull();

    // If an explicit override or active SPT event exists, seasonal disclosure opens automatically
    appStore.resetForTest({
      taskVisibility: {
        christmasMode: "show",
        halloweenMode: "auto",
        mortarStrikesMode: "auto",
        otherEventsMode: "auto",
        showArenaTasks: true,
        sptState: {
          automaticDetectionEnabled: true,
          christmasActive: false,
          halloweenActive: true,
          showNonSeasonalEventTasks: false,
        },
      },
    });
    const withOverrides = mountComponent(<SettingsView state={appStore.getState()} />);
    const openDetails = mustQuery<HTMLDetailsElement>(
      withOverrides.container,
      "details.nrc-visibility-seasonal"
    );
    expect(openDetails.open).toBe(true);

    // Show Archived Event Achievements hides when 0 archived achievements exist, and appears when present
    expect(withOverrides.container.textContent).not.toContain("Show Archived Event Achievements");
    appStore.resetForTest({
      achievementsProgress: {
        apiVersion: "1.1.0",
        achievementsVersion: "ach-1",
        generatedAtUtc: "2026-01-01T00:00:00Z",
        profile: { profileId: "p-1", nickname: "Nyx", side: "Usec", level: 1 },
        summary: {
          total: 1,
          unlocked: 0,
          commonTotal: 0,
          commonUnlocked: 0,
          rareTotal: 0,
          rareUnlocked: 0,
          legendaryTotal: 1,
          legendaryUnlocked: 0,
        },
        achievements: [
          {
            achievementId: "ach-archived",
            name: "One Last Ride",
            description: "Legacy wipe",
            rarity: "Legendary",
            side: "All",
            hidden: false,
            isCustom: false,
            index: 1,
            imageUrl: null,
            isUnlocked: false,
            unlockedAtUnix: null,
            progressPercent: 0,
            showConditions: false,
            showProgress: false,
            progressBarEnabled: false,
            conditions: [],
            rewards: [],
            isUnobtainable: true,
          },
        ],
      },
    });
    const withArchived = mountComponent(<SettingsView state={appStore.getState()} />);
    expect(withArchived.container.textContent).toContain("Show Archived Event Achievements (1)");
  });
});
