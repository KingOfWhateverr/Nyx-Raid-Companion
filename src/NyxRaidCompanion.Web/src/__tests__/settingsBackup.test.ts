import { describe, expect, it } from "vitest";
import {
  BACKUP_SCHEMA,
  BACKUP_VERSION,
  buildSettingsBackupPayload,
  MAX_BACKUP_PINS_PER_LIST,
  parseSettingsBackupJson,
} from "../domain/settingsBackup";

const EXPORTED_AT = "2026-12-20T12:00:00.000Z";

describe("settingsBackup schema & compatibility", () => {
  it("round-trips normalized pins, item pins, notes, preferences, autoFocusRaidMap, storySpoilerMode, and taskVisibility", () => {
    const built = buildSettingsBackupPayload({
      selectedProfileId: "pmc-1",
      activeProfile: { profileId: "pmc-1", nickname: "BearOps" },
      pinnedTaskIds: new Set([" q-1 ", "Q-1", "q-2"]),
      pinnedHideoutTargets: new Set([" 10 : 2 ", "10:02", "invalid", "5:0", "3:1"]),
      pinnedCraftIds: [" craft-a ", "CRAFT-A", "craft-b"],
      pinnedItemTpls: new Set([" knife-tpl ", "KNIFE-TPL", "", "marker-tpl"]),
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      autoFocusRaidMap: true,
      autoInRaidHud: true,
      storySpoilerMode: "full",
      exportedAtUtc: EXPORTED_AT,
      taskVisibility: {
        christmasMode: "show",
        halloweenMode: "hide",
        mortarStrikesMode: "auto",
        otherEventsMode: "auto",
        showArenaTasks: false,
      },
      taskNotes: {
        "q-1": "Bring Dorm 206 key  ",
        "q-blank": "   ",
      },
    });

    expect(built.schema).toBe(BACKUP_SCHEMA);
    expect(built.version).toBe(BACKUP_VERSION);
    expect(built.profileId).toBe("pmc-1");
    expect(built.profileNickname).toBe("BearOps");
    expect(built.pins).toEqual({
      pinnedTaskIds: ["q-1", "q-2"],
      pinnedHideoutTargets: ["10:2", "3:1"],
      pinnedCraftIds: ["craft-a", "craft-b"],
      pinnedItemTpls: ["knife-tpl", "marker-tpl"],
    });
    expect(built.preferences).toEqual({
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      autoFocusRaidMap: true,
      autoInRaidHud: true,
      storySpoilerMode: "full",
    });
    expect(built.notes).toEqual({ "q-1": "Bring Dorm 206 key" });
    expect(built.taskVisibility).toEqual({
      christmasMode: "show",
      halloweenMode: "hide",
      mortarStrikesMode: "auto",
      otherEventsMode: "auto",
      showArenaTasks: false,
    });

    const parsed = parseSettingsBackupJson(JSON.stringify(built));
    expect(parsed).toEqual({ ok: true, data: built });
  });

  it("emits explicit empty notes object when exporting with zero notes", () => {
    const emptyNotesBackup = buildSettingsBackupPayload({
      selectedProfileId: "pmc-a",
      activeProfile: { profileId: "pmc-a", nickname: "Alpha" },
      pinnedTaskIds: new Set(),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: [],
      allocationPriority: "tasks_first",
      includeRepeatablesInItems: true,
      taskVisibility: null,
      taskNotes: {},
      exportedAtUtc: EXPORTED_AT,
    });
    expect(emptyNotesBackup.notes).toEqual({});
  });

  it("accepts backward-compatible v1 backups omitting optional fields (pinnedItemTpls, storySpoilerMode, autoFocusRaidMap)", () => {
    const legacyV1 = {
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: EXPORTED_AT,
      profileId: "pmc-legacy",
      pins: {
        pinnedTaskIds: ["task-a"],
        pinnedHideoutTargets: ["0:2"],
        pinnedCraftIds: ["craft-a"],
      },
      preferences: {
        allocationPriority: "tasks_first" as const,
        includeRepeatablesInItems: false,
      },
    };

    const parsed = parseSettingsBackupJson(JSON.stringify(legacyV1));
    expect(parsed).toStrictEqual({ ok: true, data: legacyV1 });
    if (parsed.ok) {
      expect(parsed.data.preferences.storySpoilerMode).toBeUndefined();
      expect(parsed.data.pins.pinnedItemTpls).toBeUndefined();
    }
  });

  it("rejects invalid JSON, unsupported schema/version, legacy pre-release keys, and malformed fields", () => {
    const valid = buildSettingsBackupPayload({
      selectedProfileId: "pmc-1",
      pinnedTaskIds: ["q-1"],
      pinnedHideoutTargets: ["10:2"],
      pinnedCraftIds: ["c-1"],
      allocationPriority: "tasks_first",
      includeRepeatablesInItems: true,
      exportedAtUtc: EXPORTED_AT,
    });

    expect(parseSettingsBackupJson("{not-json")).toEqual({ ok: false, error: "invalid_json" });
    expect(parseSettingsBackupJson("[]")).toEqual({ ok: false, error: "invalid_payload" });

    expect(parseSettingsBackupJson(JSON.stringify({ ...valid, schema: "wrong-schema" }))).toEqual({
      ok: false,
      error: "unsupported_schema",
    });

    for (const badVersion of [2, 3, "1"]) {
      expect(parseSettingsBackupJson(JSON.stringify({ ...valid, version: badVersion }))).toEqual({
        ok: false,
        error: "unsupported_version",
      });
    }

    const { pins: _pins, ...missingPins } = valid;
    expect(parseSettingsBackupJson(JSON.stringify(missingPins))).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    const { preferences: _prefs, ...missingPrefs } = valid;
    expect(parseSettingsBackupJson(JSON.stringify(missingPrefs))).toEqual({
      ok: false,
      error: "invalid_payload",
    });

    const invalidPayloads: unknown[] = [
      { ...valid, pins: { ...valid.pins, pinnedTaskIds: ["q-1", 42] } },
      { ...valid, preferences: { ...valid.preferences, allocationPriority: "invalid" } },
      { ...valid, preferences: { ...valid.preferences, includeRepeatablesInItems: "yes" } },
      { ...valid, preferences: { ...valid.preferences, storySpoilerMode: "spoil_everything" } },
      { ...valid, taskVisibility: { christmasMode: "invalid-mode" } },
      { ...valid, notes: { q1: 123 } },
      // Legacy pre-release keys (pinnedQuestIds / quests_first) are rejected without migration shims
      {
        schema: BACKUP_SCHEMA,
        version: BACKUP_VERSION,
        exportedAtUtc: EXPORTED_AT,
        profileId: "pmc-1",
        pins: { pinnedQuestIds: ["q-debut"], pinnedHideoutTargets: ["1:2"], pinnedCraftIds: [] },
        preferences: { allocationPriority: "quests_first", includeRepeatablesInItems: false },
      },
    ];

    for (const bad of invalidPayloads) {
      expect(parseSettingsBackupJson(JSON.stringify(bad))).toEqual({
        ok: false,
        error: "invalid_payload",
      });
    }
  });

  it("deduplicates, normalizes, and caps pin arrays at MAX_BACKUP_PINS_PER_LIST", () => {
    const manyTasks = Array.from({ length: 550 }, (_, idx) => `q-${idx}`);
    const manyHideout = Array.from({ length: 550 }, (_, idx) => `${idx}:1`);
    const manyCrafts = Array.from({ length: 550 }, (_, idx) => `craft-${idx}`);

    const rawJson = JSON.stringify({
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: EXPORTED_AT,
      profileId: " pmc-cap ",
      pins: {
        pinnedTaskIds: [" dup-q ", "DUP-Q", "", ...manyTasks],
        pinnedHideoutTargets: [" 10 : 02 ", "10:2", "bad", "4:0", ...manyHideout],
        pinnedCraftIds: [" dup-c ", "DUP-C", "  ", ...manyCrafts],
      },
      preferences: {
        allocationPriority: "tasks_first",
        includeRepeatablesInItems: true,
      },
    });

    const parsed = parseSettingsBackupJson(rawJson);
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;

    expect(parsed.data.profileId).toBe("pmc-cap");
    expect(parsed.data.pins.pinnedTaskIds).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedTaskIds[0]).toBe("dup-q");
    expect(parsed.data.pins.pinnedHideoutTargets).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedHideoutTargets[0]).toBe("10:2");
    expect(parsed.data.pins.pinnedCraftIds).toHaveLength(MAX_BACKUP_PINS_PER_LIST);
    expect(parsed.data.pins.pinnedCraftIds[0]).toBe("dup-c");
  });

  it("handles adversarial inputs: pinnedItemTpls cap, malformed hideout targets, prototype-pollution keys in notes, long notes, and forward versions", () => {
    const base = {
      schema: BACKUP_SCHEMA,
      version: BACKUP_VERSION,
      exportedAtUtc: EXPORTED_AT,
      profileId: "pmc-sec",
      pins: {
        pinnedTaskIds: [] as string[],
        pinnedHideoutTargets: ["not-a-key", "-1:2", "10:0", "10:abc", "  ", "10:2", "10:02"],
        pinnedCraftIds: [] as string[],
        pinnedItemTpls: Array.from({ length: MAX_BACKUP_PINS_PER_LIST + 25 }, (_, i) => `tpl-${i}`),
      },
      preferences: {
        allocationPriority: "tasks_first" as const,
        includeRepeatablesInItems: true,
      },
    };

    // Craft raw JSON with prototype-pollution keys in notes and an oversized >1000 char note
    const longNote = "x".repeat(1250);
    const rawWithProtoKeys = JSON.stringify(base).replace(
      /\}$/,
      `,"notes":{"__proto__":"polluted_val","constructor":"ctor_val","prototype":"proto_val","q-long":"${longNote}","q-blank":"   "}}`
    );

    const parsed = parseSettingsBackupJson(rawWithProtoKeys);
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;

    // Prototype chain must NOT be polluted
    expect(({} as Record<string, unknown>).polluted_val).toBeUndefined();
    expect(Object.getPrototypeOf(parsed.data.notes)).toBe(Object.prototype);
    expect(Object.hasOwn(parsed.data.notes ?? {}, "__proto__")).toBe(false);

    // Malformed hideout targets are stripped, valid ones deduplicated, item pins capped at MAX_BACKUP_PINS_PER_LIST
    expect(parsed.data.pins.pinnedHideoutTargets).toEqual(["10:2"]);
    expect(parsed.data.pins.pinnedItemTpls).toHaveLength(MAX_BACKUP_PINS_PER_LIST);

    // Note length clamped to 1000 chars and blank notes removed
    expect(parsed.data.notes?.["q-long"]).toHaveLength(1000);
    expect(parsed.data.notes?.["q-blank"]).toBeUndefined();

    // Exact MAX_BACKUP_PINS_PER_LIST notes passes, +1 fails with invalid_payload
    const maxNotes: Record<string, string> = {};
    for (let i = 0; i < MAX_BACKUP_PINS_PER_LIST; i++) {
      maxNotes[`q-${i}`] = `note ${i}`;
    }
    expect(parseSettingsBackupJson(JSON.stringify({ ...base, notes: maxNotes })).ok).toBe(true);
    expect(
      parseSettingsBackupJson(
        JSON.stringify({ ...base, notes: { ...maxNotes, "q-overflow": "one too many" } })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });

    // Non-string hideout target & forward/invalid versions rejected
    expect(
      parseSettingsBackupJson(
        JSON.stringify({
          ...base,
          pins: { ...base.pins, pinnedHideoutTargets: ["10:2", 99] },
        })
      )
    ).toEqual({ ok: false, error: "invalid_payload" });

    for (const badVer of [BACKUP_VERSION + 1, 99, 0, -1]) {
      expect(parseSettingsBackupJson(JSON.stringify({ ...base, version: badVer }))).toEqual({
        ok: false,
        error: "unsupported_version",
      });
    }
    expect(parseSettingsBackupJson("")).toEqual({ ok: false, error: "invalid_json" });
  });

  it("round-trips optional pinnedEndingId and rejects non-string ending pins", () => {
    const payload = buildSettingsBackupPayload({
      selectedProfileId: "pmc-ending",
      activeProfile: null,
      pinnedTaskIds: new Set(["q-1"]),
      pinnedHideoutTargets: new Set(),
      pinnedCraftIds: new Set(),
      pinnedEndingId: " 68a6e8f1a7455e5e23099ad8 ",
      allocationPriority: "tasks_first",
      includeRepeatablesInItems: true,
      taskVisibility: null,
      exportedAtUtc: EXPORTED_AT,
    });

    expect(payload.pins.pinnedEndingId).toBe("68a6e8f1a7455e5e23099ad8");
    const parsed = parseSettingsBackupJson(JSON.stringify(payload));
    expect(parsed.ok).toBe(true);
    if (!parsed.ok) return;
    expect(parsed.data.pins.pinnedEndingId).toBe("68a6e8f1a7455e5e23099ad8");

    const invalid = {
      ...payload,
      pins: { ...payload.pins, pinnedEndingId: 123 },
    };
    expect(parseSettingsBackupJson(JSON.stringify(invalid))).toEqual({
      ok: false,
      error: "invalid_payload",
    });
  });
});
