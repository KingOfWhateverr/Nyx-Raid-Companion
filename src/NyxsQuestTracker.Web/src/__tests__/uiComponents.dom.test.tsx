// @vitest-environment happy-dom

import { render } from "preact";
import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { App } from "../App";
import { CommandSearchModal } from "../components/CommandSearchModal";
import { GlobalPinnedLootPanel } from "../components/GlobalPinnedLootPanel";
import { QuestDetailDrawer } from "../components/QuestDetailDrawer";
import { RaidPrepPanel } from "../components/RaidPrepPanel";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import { buildSettingsBackupPayload } from "../domain/settingsBackup";
import { evaluateTraderOffersForTpls } from "../domain/traderOffers";
import { createTranslator } from "../i18n";
import { appStore, useAppStore } from "../state/store";
import type {
  HideoutProgressResponseDto,
  QuestBoardMetaDto,
  QuestBranchDto,
  QuestStatusQuestDto,
  QuestStatusTraderInfoDto,
  QuestTreeIndexResponseDto,
  RepeatableQuestDto,
  RequiredItemCategoryCountDto,
  RequiredItemInventoryStackDto,
  TraderItemOfferDto,
} from "../types/api";
import { ObjectiveProgressState, QuestStatus } from "../types/api";
import { ByTraderView } from "../views/ByTraderView";
import { DashboardOverviewTab } from "../views/dashboard/DashboardOverviewTab";
import { TradersKappaTab } from "../views/dashboard/TradersKappaTab";
import { GunsmithTab } from "../views/progress/GunsmithTab";
import { HideoutTab } from "../views/progress/HideoutTab";
import { RequiredItemsTab } from "../views/progress/RequiredItemsTab";
import { SettingsView } from "../views/SettingsView";

const PRAPOR_ID = "54cb50c76803fa8b248b4571";
const THERAPIST_ID = "54cb57776803fa99248b456e";
const SKIER_ID = "58330581ace78e27b8b10cee";
const PEACEKEEPER_ID = "5935c25fb3acc3127c3d8cd9";
const MECHANIC_ID = "5a7c2eca46aef81a7ca2145d";
const RAGMAN_ID = "5ac3b934156ae10c4430e83c";

const ROUBLES_TPL = "5449016a4bdc2d6f028b456f";
const MARKER_TPL = "5991b51486f77447b112d44f";
const HOSE_TPL = "59e35ef086f7741777737012";
const SALEWA_TPL = "544fb45d4bdc2dee738b4568";
const GASAN_TPL = "590a3efd86f77437d351a25b";
const BOLTS_TPL = "57347c5b245977448d35fa6e";
const MP133_TPL = "54491c4f4bdc2db1078b456c";
const GRIP_TPL = "5a7c147ce899ef001503ffb5";
const STOCK_CAT_ID = "55818a594bdc2db9688b456a";

const LEAKED_KEY_RE =
  /\b(?:common|status|event|reward|objectiveType|trigger|topbar|boot|search|detail|tree|traders|maps|catalog|progress|settings|pin|repeatable|timegate|constraint|derank|fork|pathCost|alert|recap|loadout|handIn|overview|craft|globalLoot|hideout|verdict|dashboard|tasks|unlocks|achievements|raidPrep|traderOffer|tooltip|keys|notes)\.[a-zA-Z0-9_]+/;

interface BackendFixture {
  indexVersion: string;
  localeCode?: string;
  playerLevel?: number;
  meta: QuestBoardMetaDto;
  tree: QuestTreeIndexResponseDto;
  questsStatus: QuestStatusQuestDto[];
  tradersStatus: QuestStatusTraderInfoDto[];
  repeatableQuests?: RepeatableQuestDto[];
  inventoryStacks?: RequiredItemInventoryStackDto[];
  categoryCounts?: Record<string, RequiredItemCategoryCountDto>;
  hideoutProgress?: HideoutProgressResponseDto | null;
  pinnedQuestIds?: string[];
  pinnedHideoutTargets?: string[];
  pinnedCraftIds?: string[];
}

let activeFixture: BackendFixture | null = null;
let mountContainer: HTMLDivElement | null = null;

function mustQuery<T extends Element>(root: ParentNode, selector: string): T {
  const el = root.querySelector(selector);
  if (!el) {
    throw new Error(`Expected selector "${selector}" to match an element`);
  }
  return el as T;
}

function findButtonByText(root: ParentNode, textOrRegex: string | RegExp): HTMLButtonElement {
  const buttons = Array.from(root.querySelectorAll("button"));
  const match = buttons.find((btn) => {
    const content = btn.textContent?.trim() ?? "";
    return typeof textOrRegex === "string"
      ? content.includes(textOrRegex)
      : textOrRegex.test(content);
  });
  if (!match) {
    const labels = buttons.map((b) => b.textContent?.trim()).join(" | ");
    throw new Error(`Button matching ${String(textOrRegex)} not found. Available: [${labels}]`);
  }
  return match;
}

function findCheckboxByLabel(root: ParentNode, labelText: string): HTMLInputElement {
  const labels = Array.from(root.querySelectorAll("label"));
  for (const label of labels) {
    if ((label.textContent ?? "").includes(labelText)) {
      const input = label.querySelector('input[type="checkbox"]');
      if (input instanceof HTMLInputElement) {
        return input;
      }
    }
  }
  throw new Error(`Checkbox with label "${labelText}" not found`);
}

function makeQuest(
  partial: Partial<QuestBranchDto> & Pick<QuestBranchDto, "questId" | "traderId">
): QuestBranchDto {
  return {
    questName: partial.questName ?? partial.title ?? partial.questId,
    title: partial.title ?? partial.questId,
    minLevel: 1,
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
    objectives: [],
    failConditions: [],
    failRules: [],
    ...partial,
  };
}

function jsonResponse(payload: unknown): Response {
  return new Response(JSON.stringify(payload), {
    status: 200,
    headers: { "Content-Type": "application/json" },
  });
}

function setupFetchMock(): void {
  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const urlStr = typeof input === "string" ? input : input.toString();
    const parsedUrl = new URL(urlStr, "http://localhost");
    const path = parsedUrl.pathname;
    const fx = activeFixture;
    if (!fx) {
      throw new Error(`Unexpected fetch without activeFixture: ${path}`);
    }

    const profile = {
      profileId: "pmc-test-1",
      nickname: "NyxTester",
      side: "Usec",
      level: fx.playerLevel ?? 10,
      experience: 50000,
    };

    if (path === "/questboard/api/meta") {
      return jsonResponse({
        ...fx.meta,
        localeCode: fx.localeCode ?? fx.meta.localeCode ?? "en",
      });
    }
    if (path === "/questboard/api/profiles") {
      return jsonResponse({
        selectedProfileId: profile.profileId,
        profiles: [
          {
            profileId: profile.profileId,
            nickname: profile.nickname,
            side: profile.side,
            level: profile.level,
          },
        ],
      });
    }
    if (path === "/questboard/api/index") {
      return jsonResponse(fx.tree);
    }
    if (path === "/questboard/api/status") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: fx.indexVersion,
        statusVersion: `st-${fx.indexVersion}`,
        generatedAtUtc: "2026-01-01T00:00:00Z",
        stats: {
          questCount: fx.questsStatus.length,
          objectiveCount: 0,
          completeObjectiveCount: 0,
          inProgressObjectiveCount: 0,
          unknownObjectiveCount: 0,
        },
        profile,
        traders: fx.tradersStatus,
        quests: fx.questsStatus,
        repeatableQuests: fx.repeatableQuests ?? [],
      });
    }
    if (path === "/questboard/api/items") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: fx.indexVersion,
        itemsVersion: `it-${fx.indexVersion}`,
        generatedAtUtc: "2026-01-01T00:00:00Z",
        profile,
        trackedTemplateCount: fx.inventoryStacks?.length ?? 0,
        items: fx.inventoryStacks ?? [],
        categoryCounts: fx.categoryCounts ?? {},
        loadout: null,
      });
    }
    if (path === "/questboard/api/hideout") {
      return jsonResponse(
        fx.hideoutProgress ?? {
          apiVersion: "1.0.0",
          hideoutVersion: `ho-${fx.indexVersion}`,
          generatedAtUtc: "2026-01-01T00:00:00Z",
          profile,
          areas: [],
          hideoutFirPolicy: "mixed",
          craftRecipes: [],
          activeCrafts: [],
        }
      );
    }
    if (path === "/questboard/api/skills") {
      return jsonResponse({
        apiVersion: "1.0.0",
        indexVersion: fx.indexVersion,
        skillsVersion: `sk-${fx.indexVersion}`,
        generatedAtUtc: "2026-01-01T00:00:00Z",
        profile,
        groups: [],
      });
    }
    if (path === "/questboard/api/achievements") {
      return jsonResponse({
        apiVersion: "1.0.0",
        achievementsVersion: `ach-${fx.indexVersion}`,
        generatedAtUtc: "2026-01-01T00:00:00Z",
        profile,
        summary: {
          total: 0,
          unlocked: 0,
          commonTotal: 0,
          commonUnlocked: 0,
          rareTotal: 0,
          rareUnlocked: 0,
          legendaryTotal: 0,
          legendaryUnlocked: 0,
        },
        achievements: [],
      });
    }
    if (path === "/questboard/api/settings/quest-visibility") {
      return jsonResponse({
        christmasMode: "auto",
        halloweenMode: "auto",
        mortarStrikesMode: "auto",
        otherEventsMode: "auto",
        showArenaQuests: true,
        effective: {
          christmas: false,
          halloween: false,
          mortarStrikes: false,
          otherEvents: false,
          arena: true,
        },
        sptState: {
          christmas: false,
          halloween: false,
          mortarStrikes: false,
        },
        showChristmasEventQuests: false,
        showHalloweenEventQuests: false,
        showMortarStrikesEventQuests: false,
        showAllEventQuests: false,
      });
    }
    if (path === "/questboard/api/settings/locale") {
      const code = fx.localeCode ?? fx.meta.localeCode ?? "en";
      return jsonResponse({
        ok: true,
        currentLocaleCode: code,
        availableLocaleCodes: ["en", "ge", "ru", "jp", "ch"],
        enabledLocaleCodes: ["en", "ge", "ru", "jp", "ch"],
      });
    }
    if (path === "/questboard/api/settings/pins") {
      if (init?.method === "POST" && typeof init.body === "string") {
        const body = JSON.parse(init.body) as {
          pinnedQuestIds?: string[];
          pinnedHideoutTargets?: string[];
          pinnedCraftIds?: string[];
        };
        if (body.pinnedQuestIds !== undefined) fx.pinnedQuestIds = [...body.pinnedQuestIds];
        if (body.pinnedHideoutTargets !== undefined) {
          fx.pinnedHideoutTargets = [...body.pinnedHideoutTargets];
        }
        if (body.pinnedCraftIds !== undefined) fx.pinnedCraftIds = [...body.pinnedCraftIds];
      }
      return jsonResponse({
        ok: true,
        profileId: profile.profileId,
        pinnedQuestIds: fx.pinnedQuestIds ?? [],
        pinnedHideoutTargets: fx.pinnedHideoutTargets ?? [],
        pinnedCraftIds: fx.pinnedCraftIds ?? [],
      });
    }
    if (path === "/questboard/api/settings/notes") {
      return jsonResponse({
        ok: true,
        profileId: profile.profileId,
        notes: {},
      });
    }

    return jsonResponse({ ok: true });
  });

  vi.stubGlobal("fetch", fetchMock);
}

async function hydrateStore(fixture: BackendFixture): Promise<void> {
  activeFixture = fixture;
  window.localStorage.clear();
  window.sessionStorage.clear();
  appStore.destroy();
  appStore.navigate(
    {
      view: "dashboard",
      tab: "overview",
      mode: "trader",
      trader: null,
      map: null,
      quest: null,
      focus: null,
    },
    { replace: true }
  );
  appStore.setRaidPrepPinnedOnly(false);
  appStore.setAllocationPriority("quests_first");
  appStore.setIncludeRepeatablesInItems(true);

  await act(async () => {
    await appStore.bootstrap();
  });
}

function makeRichDomainFixture(indexVersion: string, localeCode = "en"): BackendFixture {
  const armbandTpls = Array.from({ length: 14 }, (_, idx) => `tpl-armband-${idx + 1}`);
  const armbandLabels = Array.from({ length: 14 }, (_, idx) => `Armband Variant ${idx + 1}`);

  const qActiveCustoms = makeQuest({
    questId: "q-customs-raid",
    title: "BP Depot",
    traderId: PRAPOR_ID,
    minLevel: 5,
    prerequisiteQuestIds: [],
    failRules: [
      {
        rootConditionId: "fr-fork-1",
        rootConditionType: "Quest",
        category: "QuestConsequence",
        triggerKind: "QuestStatus",
        effectKind: "FailQuest",
        effectScope: "Quest",
        targetQuestId: "q-rival-therapist",
        targetStatuses: [4],
      },
    ],
    objectives: [
      {
        objectiveId: "obj-marker",
        conditionId: "c-marker",
        rootConditionId: "c-marker",
        questId: "q-customs-raid",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        questType: "PlaceBeacon",
        targetQuestId: null,
        conditionText: "Mark fuel tanks on Customs",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [MARKER_TPL],
            targetItemLabels: ["MS2000 Marker"],
            quantity: 2,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
      {
        objectiveId: "obj-vex-extract",
        conditionId: "c-vex",
        rootConditionId: "c-vex",
        questId: "q-customs-raid",
        map: { id: "bigmap", name: "Customs", source: "LocationId" },
        questType: "Extract",
        targetQuestId: null,
        conditionText: "Extract through Dorms V-Ex",
        requiredCount: 1,
        requiredItems: null,
        completionState: "Unknown",
        conditionIndex: 1,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
        exitName: "Dorms V-Ex",
      },
      {
        objectiveId: "obj-hose-quest",
        conditionId: "c-hose",
        rootConditionId: "c-hose",
        questId: "q-customs-raid",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
        conditionText: "Hand over Corrugated hose",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [HOSE_TPL],
            targetItemLabels: ["Corrugated hose"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 2,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
      {
        objectiveId: "obj-multi-armband",
        conditionId: "c-multi",
        rootConditionId: "c-multi",
        questId: "q-customs-raid",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
        conditionText: "Hand over any Armband",
        requiredCount: 3,
        requiredItems: [
          {
            targetItemTpls: armbandTpls,
            targetItemLabels: armbandLabels,
            quantity: 3,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 3,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
  });

  const qRivalTherapist = makeQuest({
    questId: "q-rival-therapist",
    title: "Supply Plans",
    traderId: THERAPIST_ID,
    minLevel: 6,
    objectives: [
      {
        objectiveId: "obj-gasan",
        conditionId: "c-gasan",
        rootConditionId: "c-gasan",
        questId: "q-rival-therapist",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
        conditionText: "Hand over Gas analyzer",
        requiredCount: 1,
        requiredItems: [
          {
            targetItemTpls: [GASAN_TPL],
            targetItemLabels: ["Gas analyzer"],
            quantity: 1,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
  });

  const qLockedFuture = makeQuest({
    questId: "q-locked-future",
    title: "Later Chain Task",
    traderId: SKIER_ID,
    minLevel: 20,
    prerequisiteQuestIds: ["q-customs-raid"],
    objectives: [
      {
        objectiveId: "obj-locked-bolts",
        conditionId: "c-bolts",
        rootConditionId: "c-bolts",
        questId: "q-locked-future",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
        conditionText: "Hand over Screw nuts",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [BOLTS_TPL],
            targetItemLabels: ["Screw nuts"],
            quantity: 2,
            foundInRaid: false,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
  });

  const qPinnedLocked = makeQuest({
    questId: "q-pinned-locked",
    title: "Pinned Future Task",
    traderId: PEACEKEEPER_ID,
    minLevel: 12,
    prerequisiteQuestIds: ["q-customs-raid"],
    objectives: [
      {
        objectiveId: "obj-pinned-salewa",
        conditionId: "c-salewa",
        rootConditionId: "c-salewa",
        questId: "q-pinned-locked",
        map: null,
        questType: "HandoverItem",
        targetQuestId: null,
        conditionText: "Hand over Salewa",
        requiredCount: 2,
        requiredItems: [
          {
            targetItemTpls: [SALEWA_TPL],
            targetItemLabels: ["Salewa first aid kit"],
            quantity: 2,
            foundInRaid: true,
            targetMatch: "AnyOf",
          },
        ],
        completionState: "Unknown",
        conditionIndex: 0,
        parentId: null,
        visibilityConditionTargets: [],
        children: [],
      },
    ],
  });

  const traderOffers: Record<string, TraderItemOfferDto[]> = {
    [MARKER_TPL]: [
      {
        assortId: "offer-marker-prapor",
        itemTpl: MARKER_TPL,
        traderId: PRAPOR_ID,
        traderName: "Prapor",
        loyaltyLevel: 1,
        isBarter: false,
        costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 17000, isCurrency: true }],
      },
    ],
    [HOSE_TPL]: [
      {
        assortId: "offer-hose-therapist",
        itemTpl: HOSE_TPL,
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        loyaltyLevel: 2,
        isBarter: false,
        costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 24500, isCurrency: true }],
      },
    ],
    [SALEWA_TPL]: [
      {
        assortId: "offer-salewa-therapist",
        itemTpl: SALEWA_TPL,
        traderId: THERAPIST_ID,
        traderName: "Therapist",
        loyaltyLevel: 1,
        isBarter: false,
        costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 35000, isCurrency: true }],
      },
    ],
    [armbandTpls[0]]: [
      {
        assortId: "offer-armband-ragman",
        itemTpl: armbandTpls[0],
        traderId: RAGMAN_ID,
        traderName: "Ragman",
        loyaltyLevel: 1,
        isBarter: false,
        costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 4200, isCurrency: true }],
      },
    ],
  };

  const meta: QuestBoardMetaDto = {
    modVersion: "4.1.0",
    indexVersion,
    indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
    collectorQuestId: "q-collector",
    localeCode,
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", slug: "prapor", order: 0 },
      { traderId: THERAPIST_ID, name: "Therapist", slug: "therapist", order: 1 },
      { traderId: SKIER_ID, name: "Skier", slug: "skier", order: 2 },
      { traderId: PEACEKEEPER_ID, name: "Peacekeeper", slug: "peacekeeper", order: 3 },
      { traderId: RAGMAN_ID, name: "Ragman", slug: "ragman", order: 4 },
    ],
    maps: [
      {
        mapId: "bigmap",
        name: "Customs",
        order: 101,
        isSynthetic: false,
        exfils: [
          {
            exitName: "Dorms V-Ex",
            displayName: "Dorms V-Ex",
            passageRequirement: "TransferItem",
            requiredItemTpl: ROUBLES_TPL,
            requiredItemLabel: "Roubles",
            requiredItemCount: 5000,
            eligibleForPmc: true,
          },
        ],
      },
    ],
    specialItemTpls: [MARKER_TPL],
    traderOffers,
  };

  const tree: QuestTreeIndexResponseDto = {
    apiVersion: "1.0.0",
    indexVersion,
    generatedAtUtc: "2026-01-01T00:00:00Z",
    buildDurationMs: 1,
    stats: { traderCount: 4, questCount: 4, leafCount: 5, unresolvedLeafCount: 0 },
    traders: [
      { traderId: PRAPOR_ID, name: "Prapor", quests: [qActiveCustoms] },
      { traderId: THERAPIST_ID, name: "Therapist", quests: [qRivalTherapist] },
      { traderId: SKIER_ID, name: "Skier", quests: [qLockedFuture] },
      { traderId: PEACEKEEPER_ID, name: "Peacekeeper", quests: [qPinnedLocked] },
    ],
  };

  const questsStatus: QuestStatusQuestDto[] = [
    {
      questId: "q-customs-raid",
      status: QuestStatus.Started,
      completedConditionIds: [],
      objectives: [
        {
          objectiveId: "obj-marker",
          conditionId: "c-marker",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 2, percent: 0 },
          quantity: null,
        },
        {
          objectiveId: "obj-vex-extract",
          conditionId: "c-vex",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 1, percent: 0 },
          quantity: null,
        },
        {
          objectiveId: "obj-hose-quest",
          conditionId: "c-hose",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 2, percent: 0 },
          quantity: null,
        },
        {
          objectiveId: "obj-multi-armband",
          conditionId: "c-multi",
          state: ObjectiveProgressState.InProgress,
          progress: { current: 0, required: 3, percent: 0 },
          quantity: null,
        },
      ],
    },
    {
      questId: "q-rival-therapist",
      status: QuestStatus.Started,
      completedConditionIds: [],
      objectives: [],
    },
    {
      questId: "q-locked-future",
      status: QuestStatus.Locked,
      completedConditionIds: [],
      objectives: [],
    },
    {
      questId: "q-pinned-locked",
      status: QuestStatus.Locked,
      completedConditionIds: [],
      objectives: [],
    },
  ];

  const tradersStatus: QuestStatusTraderInfoDto[] = [
    {
      traderId: PRAPOR_ID,
      loyaltyLevel: 2,
      salesSum: 900000,
      standing: 0.25,
      nextResupply: 0,
      unlocked: true,
      disabled: false,
    },
    {
      traderId: THERAPIST_ID,
      loyaltyLevel: 1,
      salesSum: 200000,
      standing: 0.1,
      nextResupply: 0,
      unlocked: true,
      disabled: false,
    },
    {
      traderId: RAGMAN_ID,
      loyaltyLevel: 1,
      salesSum: 0,
      standing: 0,
      nextResupply: 0,
      unlocked: true,
      disabled: false,
    },
  ];

  const inventoryStacks: RequiredItemInventoryStackDto[] = [
    // 1x FIR Gas analyzer owned (need 1) + 2 non-FIR surplus -> triggers surplus verdict for Gas analyzer!
    { templateId: GASAN_TPL, count: 1, foundInRaid: true },
    { templateId: GASAN_TPL, count: 2, foundInRaid: false },
    // 1x FIR Corrugated hose (need 2 quest + 1 hideout = 3 -> contended!)
    { templateId: HOSE_TPL, count: 1, foundInRaid: true },
    // 2 owned armband variants so defaultLimit=8 while totalCount=14
    { templateId: armbandTpls[0], count: 1, foundInRaid: true },
    { templateId: armbandTpls[1], count: 1, foundInRaid: true },
  ];

  const hideoutProgress: HideoutProgressResponseDto = {
    apiVersion: "1.0.0",
    hideoutVersion: `ho-${indexVersion}`,
    generatedAtUtc: "2026-01-01T00:00:00Z",
    profile: {
      profileId: "pmc-test-1",
      nickname: "NyxTester",
      side: "Usec",
      level: 10,
    },
    hideoutFirPolicy: "mixed",
    areas: [
      {
        type: 10,
        name: "Workbench",
        currentLevel: 1,
        maxLevel: 3,
        progress01: 0.33,
        isConstructing: false,
        currentStageDescription: "Workbench Lv 1",
        nextStage: {
          level: 2,
          description: "Upgrade Workbench",
          constructionTimeSeconds: 3600,
          requirements: [
            {
              kind: "Item",
              display: "Corrugated hose",
              required: 2,
              current: 1,
              isMet: false,
              requiresFoundInRaid: false,
              templateId: HOSE_TPL,
            },
          ],
        },
        upcomingStages: [
          {
            level: 2,
            description: "Upgrade Workbench",
            constructionTimeSeconds: 3600,
            requirements: [
              {
                kind: "Item",
                display: "Corrugated hose",
                required: 2,
                current: 1,
                isMet: false,
                requiresFoundInRaid: false,
                templateId: HOSE_TPL,
              },
            ],
          },
        ],
      },
    ],
    craftRecipes: [],
    activeCrafts: [],
  };

  return {
    indexVersion,
    localeCode,
    playerLevel: 10,
    meta,
    tree,
    questsStatus,
    tradersStatus,
    inventoryStacks,
    hideoutProgress,
    pinnedQuestIds: ["q-pinned-locked"],
    pinnedHideoutTargets: [],
    pinnedCraftIds: [],
  };
}

beforeEach(() => {
  mountContainer = document.createElement("div");
  document.body.appendChild(mountContainer);
  if (typeof HTMLElement !== "undefined" && !HTMLElement.prototype.scrollIntoView) {
    HTMLElement.prototype.scrollIntoView = () => {};
  }
  setupFetchMock();
});

afterEach(async () => {
  const container = mountContainer;
  if (container) {
    await act(async () => {
      render(null, container);
    });
    container.remove();
    mountContainer = null;
  }
  appStore.destroy();
  window.localStorage.clear();
  window.sessionStorage.clear();
  activeFixture = null;
  vi.unstubAllGlobals();
  vi.restoreAllMocks();
});

describe("uiComponents happy-dom integration", () => {
  it("1. Overlay Escape layering closes strictly the topmost overlay without closing underlying QuestDetailDrawer", async () => {
    const fixture = makeRichDomainFixture("escape-layer-1");
    activeFixture = fixture;
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");

    await act(async () => {
      render(<App />, root);
    });
    for (let i = 0; i < 15 && appStore.getState().bootPhase !== "ready"; i++) {
      await act(async () => {
        await Promise.resolve();
      });
    }

    expect(appStore.getState().bootPhase).toBe("ready");

    // Open underlying QuestDetailDrawer
    await act(async () => {
      appStore.openQuestDrawer("q-customs-raid");
    });
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");

    // Open middle PostRaidRecapPopover
    const recapBtn = mustQuery<HTMLButtonElement>(root, ".nqt-recap-trigger");
    await act(async () => {
      recapBtn.click();
    });
    expect(recapBtn.getAttribute("aria-expanded")).toBe("true");
    expect(root.querySelector(".nqt-recap-popover")).not.toBeNull();

    // Open topmost CommandSearchModal
    const searchBtn = mustQuery<HTMLButtonElement>(root, ".nqt-search-trigger");
    await act(async () => {
      searchBtn.click();
    });
    expect(root.querySelector(".nqt-command-modal")).not.toBeNull();

    // First Escape: closes ONLY CommandSearchModal; Recap & Drawer remain open
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-command-modal")).toBeNull();
    expect(recapBtn.getAttribute("aria-expanded")).toBe("true");
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");

    // Second Escape: closes ONLY PostRaidRecapPopover; Drawer remains open
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(recapBtn.getAttribute("aria-expanded")).toBe("false");
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");

    // Third Escape: closes QuestDetailDrawer
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-drawer")).toBeNull();
    expect(appStore.getState().route.quest).toBeNull();

    // Also verify direct coordinated CommandSearchModal + QuestDetailDrawer with suppressEscape
    let searchOpen = true;
    const renderCoordinated = () => {
      const state = appStore.getState();
      if (!state.questIndex) return;
      render(
        <div>
          <QuestDetailDrawer
            questId={state.route.quest}
            questIndex={state.questIndex}
            statusMaps={state.statusMaps}
            suppressEscape={searchOpen}
          />
          <CommandSearchModal
            open={searchOpen}
            questIndex={state.questIndex}
            statusMaps={state.statusMaps}
            onClose={() => {
              searchOpen = false;
              renderCoordinated();
            }}
          />
        </div>,
        root
      );
    };

    await act(async () => {
      appStore.openQuestDrawer("q-customs-raid");
      renderCoordinated();
    });
    expect(root.querySelector(".nqt-command-modal")).not.toBeNull();
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();

    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(searchOpen).toBe(false);
    expect(root.querySelector(".nqt-command-modal")).toBeNull();
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");
  });

  it("2. RequiredItemsTab handles Scope, Surplus vs Shortage exclusion, Shared disable on Quests, Accepted Items expand, TraderOffersBadge FIR note, and Reset Filters", async () => {
    const fixture = makeRichDomainFixture("req-items-1");
    await hydrateStore(fixture);

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    function Harness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <RequiredItemsTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          inventoryStacks={state.inventoryStacks}
          hideoutProgress={state.hideoutProgress}
          locale="en"
          t={t}
        />
      );
    }

    await act(async () => {
      render(<Harness />, root);
    });

    const getVisibleItemTitles = () =>
      Array.from(root.querySelectorAll(".nqt-item-row .nqt-quest-row-title")).map(
        (el) => el.textContent?.trim() ?? ""
      );

    // Scope = Now (Active & Next): shows active + hideout + pinned, hides unpinned locked Screw nuts
    expect(getVisibleItemTitles()).toContain("Corrugated hose");
    expect(getVisibleItemTitles()).toContain("Salewa first aid kit");
    expect(getVisibleItemTitles()).not.toContain("Screw nuts");

    // Scope -> All Remaining: reveals locked Screw nuts
    await act(async () => {
      findButtonByText(root, "All Remaining").click();
    });
    expect(getVisibleItemTitles()).toContain("Screw nuts");

    // Scope -> Pinned Only: restricts to pinned quest items (Salewa first aid kit)
    await act(async () => {
      findButtonByText(root, "Pinned Only").click();
    });
    expect(getVisibleItemTitles()).toEqual(["Salewa first aid kit"]);

    // Return to Now via Reset Filters (and verify Reset Filters disappears)
    await act(async () => {
      findButtonByText(root, "Reset Filters").click();
    });
    expect(root.textContent).not.toContain("Reset Filters");
    expect(getVisibleItemTitles()).toContain("Corrugated hose");

    // Mutual exclusion: Shortage Only <-> Surplus / Safe to Sell
    const shortageChk = findCheckboxByLabel(root, "Shortage Only");
    const surplusChk = findCheckboxByLabel(root, "Surplus / Safe to Sell");
    await act(async () => {
      shortageChk.click();
    });
    expect(shortageChk.checked).toBe(true);
    expect(surplusChk.checked).toBe(false);

    await act(async () => {
      surplusChk.click();
    });
    expect(surplusChk.checked).toBe(true);
    expect(shortageChk.checked).toBe(false);
    expect(getVisibleItemTitles()).toContain("Gas analyzer");

    // Switching Source to Quests disables and unchecks Shared (Quest + Hideout)
    await act(async () => {
      findButtonByText(root, "Reset Filters").click();
    });
    const sharedChk = findCheckboxByLabel(root, "Shared (Quest + Hideout)");
    await act(async () => {
      sharedChk.click();
    });
    expect(sharedChk.checked).toBe(true);
    expect(sharedChk.disabled).toBe(false);
    expect(getVisibleItemTitles()).toEqual(["Corrugated hose"]);

    await act(async () => {
      findButtonByText(root, /^Quests$/).click();
    });
    expect(sharedChk.disabled).toBe(true);
    expect(sharedChk.checked).toBe(false);

    await act(async () => {
      findButtonByText(root, "Reset Filters").click();
    });
    expect(sharedChk.disabled).toBe(false);

    // Select multi-TPL Armband group -> check Accepted Items chips + "Show all 14 accepted items"
    const listPane = mustQuery(root, ".nqt-items-list-pane");
    await act(async () => {
      findButtonByText(listPane, /^Armband/).click();
    });
    expect(root.querySelectorAll(".nqt-accepted-chip")).toHaveLength(8);
    expect(root.querySelectorAll(".nqt-accepted-chip.is-owned")).toHaveLength(2);
    expect(root.textContent).toContain("Accepted Items (14 · 2 in stash)");
    await act(async () => {
      findButtonByText(root, "Show all 14 accepted items").click();
    });
    expect(root.querySelectorAll(".nqt-accepted-chip")).toHaveLength(14);
    expect(findButtonByText(root, "Show fewer")).toBeDefined();

    // Select Corrugated hose (requiresFir + trader offer) -> TraderOffersBadge with nonFirWarning
    await act(async () => {
      findButtonByText(listPane, /^Corrugated hose/).click();
    });
    const offersCard = mustQuery(root, ".nqt-trader-offers-card");
    expect(offersCard.textContent).toContain("Therapist");
    expect(offersCard.textContent).toContain("₽24,500");
    expect(mustQuery(offersCard, ".nqt-trader-offers-fir-note").textContent).toContain(
      "not Found in Raid"
    );
  });

  it("3. GunsmithTab renders Next Up fallback, TraderOffersBadge on missing parts, Hardware Owned, and RaidPrepPanel shows Paid V-Ex, markers offers & ChoiceForkBadge", async () => {
    const gs1 = makeQuest({
      questId: "gs-1",
      questName: "Gunsmith - Part 1",
      title: "Gunsmith - Part 1",
      traderId: MECHANIC_ID,
      minLevel: 2,
    });
    const gs2 = makeQuest({
      questId: "gs-2",
      questName: "Gunsmith - Part 2",
      title: "Gunsmith - Part 2",
      traderId: MECHANIC_ID,
      minLevel: 5,
      prerequisiteQuestIds: ["gs-1"],
      objectives: [
        {
          objectiveId: "obj-gs2",
          conditionId: "c-gs2",
          rootConditionId: "c-gs2",
          questId: "gs-2",
          map: null,
          questType: "WeaponAssembly",
          targetQuestId: null,
          conditionText: "Modify MP-133 to meet specifications",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [MP133_TPL],
            targetItemLabels: ["MP-133 12ga"],
            containsItemTpls: [GRIP_TPL],
            containsItemLabels: ["Custom Plastic Grip"],
            requiredCategoryIds: [STOCK_CAT_ID],
            requiredCategoryLabels: ["Stock"],
            durability: { compareMethod: ">=", value: 60 },
            ergonomics: { compareMethod: ">=", value: 47 },
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ],
    });
    const gs3 = makeQuest({
      questId: "gs-3",
      questName: "Gunsmith - Part 3",
      title: "Gunsmith - Part 3",
      traderId: MECHANIC_ID,
      minLevel: 10,
      prerequisiteQuestIds: ["gs-2"],
    });

    const base = makeRichDomainFixture("gunsmith-locked-1");
    base.meta.traders.push({
      traderId: MECHANIC_ID,
      name: "Mechanic",
      slug: "mechanic",
      order: 5,
    });
    base.meta.traderOffers = {
      ...(base.meta.traderOffers ?? {}),
      [MP133_TPL]: [
        {
          assortId: "offer-mp133",
          itemTpl: MP133_TPL,
          traderId: PRAPOR_ID,
          traderName: "Prapor",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 22000, isCurrency: true }],
        },
      ],
      [GRIP_TPL]: [
        {
          assortId: "offer-grip",
          itemTpl: GRIP_TPL,
          traderId: SKIER_ID,
          traderName: "Skier",
          loyaltyLevel: 1,
          isBarter: false,
          costs: [{ templateId: ROUBLES_TPL, label: "Roubles", count: 4800, isCurrency: true }],
        },
      ],
    };
    base.tree.traders.push({
      traderId: MECHANIC_ID,
      name: "Mechanic",
      quests: [gs1, gs2, gs3],
    });
    base.questsStatus.push(
      { questId: "gs-1", status: QuestStatus.Success, completedConditionIds: [], objectives: [] },
      { questId: "gs-2", status: QuestStatus.Locked, completedConditionIds: [], objectives: [] },
      { questId: "gs-3", status: QuestStatus.Locked, completedConditionIds: [], objectives: [] }
    );
    base.tradersStatus.push({
      traderId: MECHANIC_ID,
      loyaltyLevel: 1,
      salesSum: 0,
      standing: 0.1,
      nextResupply: 0,
      unlocked: true,
      disabled: false,
    });

    await hydrateStore(base);
    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    // 3a) Locked Gunsmith Next Up fallback + TraderOffersBadge on missing base weapon & attachment
    function GunsmithHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <GunsmithTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          inventoryStacks={state.inventoryStacks}
          categoryCounts={state.categoryCounts}
          t={t}
        />
      );
    }

    await act(async () => {
      render(<GunsmithHarness />, root);
    });

    expect(root.textContent).toContain("Gunsmith - Part 2");
    expect(root.textContent).not.toContain("Gunsmith - Part 3");
    expect(root.textContent).toContain("Next Up");
    expect(root.textContent).toContain("Showing next upcoming locked part; 1 later parts hidden");
    const gsOfferCards = Array.from(
      root.querySelectorAll(".nqt-gunsmith-check-offers .nqt-trader-offers-card")
    );
    expect(gsOfferCards).toHaveLength(2);
    expect(gsOfferCards.map((c) => c.textContent).join(" ")).toContain("₽22,000");
    expect(gsOfferCards.map((c) => c.textContent).join(" ")).toContain("₽4,800");

    // 3b) Active Gunsmith with all hardware owned -> Hardware Owned (1)
    const ownedFixture: BackendFixture = {
      ...base,
      indexVersion: "gunsmith-owned-1",
      questsStatus: base.questsStatus.map((q) =>
        q.questId === "gs-2" ? { ...q, status: QuestStatus.Started } : q
      ),
      inventoryStacks: [
        ...(base.inventoryStacks ?? []),
        { templateId: MP133_TPL, count: 1, foundInRaid: false },
        { templateId: GRIP_TPL, count: 1, foundInRaid: false },
      ],
      categoryCounts: {
        [STOCK_CAT_ID]: { total: 1, fir: 0 },
      },
    };
    await hydrateStore(ownedFixture);
    await act(async () => {
      render(<GunsmithHarness />, root);
    });

    const hardwareOwnedBtn = findButtonByText(root, "Hardware Owned (1)");
    await act(async () => {
      hardwareOwnedBtn.click();
    });
    expect(hardwareOwnedBtn.getAttribute("aria-pressed")).toBe("true");
    expect(root.textContent).toContain("Hardware 3/3");

    // 3c) RaidPrepPanel: Paid V-Ex card, marker TraderOffersBadge, and ChoiceForkBadge on Action Checklist
    function RaidPrepHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <RaidPrepPanel
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          inventoryStacks={state.inventoryStacks}
          selectedMapId="bigmap"
          includeAvailable={false}
          onIncludeAvailableChange={() => {}}
          pinnedOnly={false}
          onPinnedOnlyChange={() => {}}
        />
      );
    }

    await act(async () => {
      render(<RaidPrepHarness />, root);
    });

    expect(root.textContent).toContain("Required Exfils & Transits (1)");
    expect(root.textContent).toContain("Dorms V-Ex");
    expect(root.textContent).toContain("Paid V-Ex · 5,000 Roubles");
    expect(root.textContent).toContain("V-Ex Fee · Dorms V-Ex");
    const markerOffer = mustQuery(root, ".nqt-prep-item-offers .nqt-trader-offers-card");
    expect(markerOffer.textContent).toContain("Prapor");
    expect(markerOffer.textContent).toContain("₽17,000");

    const choicePill = mustQuery(root, ".nqt-checklist-quest .nqt-choice-fork-pill");
    expect(choicePill.textContent).toContain("Choice Fork · Fails 1");
  });

  it("4. HideoutTab defaults Hide Completed ON, filters Station Crafts search, and Pin Craft updates appStore & GlobalPinnedLootPanel", async () => {
    const base = makeRichDomainFixture("hideout-crafts-1");
    base.hideoutProgress = {
      apiVersion: "1.0.0",
      hideoutVersion: "ho-crafts-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      profile: { profileId: "pmc-test-1", nickname: "NyxTester", side: "Usec", level: 10 },
      hideoutFirPolicy: "mixed",
      areas: [
        {
          type: 10,
          name: "Workbench",
          currentLevel: 1,
          maxLevel: 3,
          progress01: 0.33,
          isConstructing: false,
          currentStageDescription: "Workbench Lv 1",
          nextStage: null,
          upcomingStages: [],
        },
        {
          type: 1,
          name: "Security",
          currentLevel: 3,
          maxLevel: 3,
          progress01: 1,
          isConstructing: false,
          currentStageDescription: "Maxed",
          nextStage: null,
          upcomingStages: [],
        },
      ],
      craftRecipes: [
        {
          recipeId: "craft-salewa",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: SALEWA_TPL,
          endProductLabel: "Salewa first aid kit",
          count: 1,
          productionTimeSeconds: 1800,
          requiredQuestIds: [],
          ingredients: [
            {
              templateId: "tpl-car-medkit",
              label: "Car first aid kit",
              count: 1,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 0,
            },
            {
              templateId: "tpl-bandage",
              label: "Aseptic bandage",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 1,
            },
          ],
        },
        {
          recipeId: "craft-wires",
          areaType: 10,
          areaName: "Workbench",
          requiredAreaLevel: 1,
          endProductTpl: "tpl-wires",
          endProductLabel: "Wires",
          count: 8,
          productionTimeSeconds: 2400,
          requiredQuestIds: [],
          ingredients: [
            {
              templateId: "tpl-powercord",
              label: "Powercord",
              count: 2,
              isTool: false,
              requiresFoundInRaid: false,
              inStashCount: 2,
            },
          ],
        },
      ],
      activeCrafts: [],
    };
    base.pinnedQuestIds = [];

    await hydrateStore(base);
    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    function HideoutAndLootHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <div>
          <GlobalPinnedLootPanel
            questIndex={state.questIndex}
            statusMaps={state.statusMaps}
            inventoryStacks={state.inventoryStacks}
            hideoutProgress={state.hideoutProgress}
          />
          <HideoutTab
            hideoutProgress={state.hideoutProgress}
            questIndex={state.questIndex}
            statusMaps={state.statusMaps}
            locale="en"
            t={t}
          />
        </div>
      );
    }

    await act(async () => {
      render(<HideoutAndLootHarness />, root);
    });

    // Hide Completed is ON by default -> maxed "Security" hidden
    const hideCompletedChk = findCheckboxByLabel(root, "Hide Completed");
    expect(hideCompletedChk.checked).toBe(true);
    expect(root.textContent).toContain("1 maxed hidden");
    const cardNames = () =>
      Array.from(root.querySelectorAll(".nqt-hideout-card strong")).map((el) =>
        el.textContent?.trim()
      );
    expect(cardNames()).toEqual(["Workbench"]);

    // Unchecking reveals Security
    await act(async () => {
      hideCompletedChk.click();
    });
    expect(cardNames()).toEqual(["Workbench", "Security"]);

    // Station Crafts search filters by ingredient or output name
    const craftSearchInput = mustQuery<HTMLInputElement>(
      root,
      '.nqt-station-crafts-toolbar input[type="search"]'
    );
    await act(async () => {
      craftSearchInput.value = "powercord";
      craftSearchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    const craftTitles = () =>
      Array.from(root.querySelectorAll(".nqt-station-craft-title strong")).map((el) =>
        el.textContent?.trim()
      );
    expect(craftTitles()).toEqual(["Wires"]);

    // Clear search -> both recipes visible, GlobalPinnedLootPanel initially unrendered
    await act(async () => {
      craftSearchInput.value = "";
      craftSearchInput.dispatchEvent(new Event("input", { bubbles: true }));
    });
    expect(craftTitles()).toEqual(["Wires", "Salewa first aid kit"]);
    expect(root.querySelector(".nqt-global-loot-panel")).toBeNull();

    // Click "Pin Craft" on Salewa first aid kit
    const salewaCard = Array.from(root.querySelectorAll(".nqt-station-craft-card")).find((card) =>
      card.textContent?.includes("Salewa first aid kit")
    );
    if (!salewaCard) throw new Error("Salewa craft card not found");
    const pinBtn = findButtonByText(salewaCard, "Pin Craft");
    await act(async () => {
      pinBtn.click();
    });

    expect(appStore.getState().pinnedCraftIds.has("craft-salewa")).toBe(true);
    expect(findButtonByText(salewaCard, "Pinned").getAttribute("aria-pressed")).toBe("true");

    const lootPanel = mustQuery(root, ".nqt-global-loot-panel");
    expect(mustQuery(lootPanel, ".nqt-global-craft-chip").textContent).toContain(
      "Workbench · Salewa first aid kit"
    );
    expect(lootPanel.textContent).toContain("Car first aid kit");
    expect(lootPanel.textContent).toContain("Aseptic bandage");
  });

  it("5. ByTraderView shows Ragman Tasks Lv 15+ locked card and Show all locked quests toggle, and TradersKappaTab shows Next-LL gaps and Playable Now vs Locked Chain Kappa groups", async () => {
    const qRagman1 = makeQuest({
      questId: "q-ragman-only-business",
      title: "Only Business",
      traderId: RAGMAN_ID,
      minLevel: 15,
    });
    const qRagman2 = makeQuest({
      questId: "q-ragman-ultra",
      title: "Make ULTRA Great Again",
      traderId: RAGMAN_ID,
      minLevel: 15,
      prerequisiteQuestIds: ["q-ragman-only-business"],
    });
    const qKappaPlayable = makeQuest({
      questId: "q-kappa-playable",
      title: "Debut",
      traderId: PRAPOR_ID,
      minLevel: 1,
    });
    const qKappaLocked = makeQuest({
      questId: "q-kappa-locked",
      title: "Punisher - Part 1",
      traderId: PRAPOR_ID,
      minLevel: 17,
      prerequisiteQuestIds: ["q-kappa-playable"],
    });
    const qCollector = makeQuest({
      questId: "q-collector",
      title: "Collector",
      traderId: PRAPOR_ID,
      minLevel: 45,
      prerequisiteQuestIds: ["q-kappa-locked"],
    });

    const meta: QuestBoardMetaDto = {
      modVersion: "4.1.0",
      indexVersion: "traders-kappa-1",
      indexState: { state: "Ready", startedUtc: null, completedUtc: null, lastError: null },
      collectorQuestId: "q-collector",
      traders: [
        {
          traderId: PRAPOR_ID,
          name: "Prapor",
          slug: "prapor",
          order: 0,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
          ],
        },
        {
          traderId: PEACEKEEPER_ID,
          name: "Peacekeeper",
          slug: "peacekeeper",
          order: 1,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 10, minSalesSum: 11000, minStanding: 0.0 },
          ],
        },
        {
          traderId: RAGMAN_ID,
          name: "Ragman",
          slug: "ragman",
          order: 2,
          loyaltyThresholds: [
            { loyaltyLevel: 1, minLevel: 1, minSalesSum: 0, minStanding: 0 },
            { loyaltyLevel: 2, minLevel: 15, minSalesSum: 750000, minStanding: 0.2 },
          ],
        },
      ],
      maps: [],
      specialItemTpls: [],
    };

    const tree: QuestTreeIndexResponseDto = {
      apiVersion: "1.0.0",
      indexVersion: "traders-kappa-1",
      generatedAtUtc: "2026-01-01T00:00:00Z",
      buildDurationMs: 1,
      stats: { traderCount: 3, questCount: 5, leafCount: 0, unresolvedLeafCount: 0 },
      traders: [
        {
          traderId: PRAPOR_ID,
          name: "Prapor",
          quests: [qKappaPlayable, qKappaLocked, qCollector],
        },
        { traderId: PEACEKEEPER_ID, name: "Peacekeeper", quests: [] },
        { traderId: RAGMAN_ID, name: "Ragman", quests: [qRagman1, qRagman2] },
      ],
    };

    await hydrateStore({
      indexVersion: "traders-kappa-1",
      playerLevel: 5,
      meta,
      tree,
      questsStatus: [
        {
          questId: "q-kappa-playable",
          status: QuestStatus.Started,
          completedConditionIds: [],
          objectives: [],
        },
        {
          questId: "q-kappa-locked",
          status: QuestStatus.Locked,
          completedConditionIds: [],
          objectives: [],
        },
        {
          questId: "q-collector",
          status: QuestStatus.Locked,
          completedConditionIds: [],
          objectives: [],
        },
        {
          questId: "q-ragman-only-business",
          status: QuestStatus.Locked,
          completedConditionIds: [],
          objectives: [],
        },
        {
          questId: "q-ragman-ultra",
          status: QuestStatus.Locked,
          completedConditionIds: [],
          objectives: [],
        },
      ],
      tradersStatus: [
        {
          traderId: PRAPOR_ID,
          loyaltyLevel: 1,
          salesSum: 120000,
          standing: 0.1,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
        {
          traderId: PEACEKEEPER_ID,
          loyaltyLevel: 1,
          salesSum: 5000,
          standing: 0.1,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
        {
          traderId: RAGMAN_ID,
          loyaltyLevel: 1,
          salesSum: 0,
          standing: 0,
          nextResupply: 0,
          unlocked: true,
          disabled: false,
        },
      ],
    });

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    // 5a) ByTraderView on Ragman
    function ByTraderHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <ByTraderView
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          traderStatusById={state.traderStatusById}
          selectedTraderId={RAGMAN_ID}
        />
      );
    }

    await act(async () => {
      render(<ByTraderHarness />, root);
    });

    expect(mustQuery(root, ".nqt-tasks-locked-pill").textContent).toContain("Tasks Lv 15+");
    const lockedCard = mustQuery(root, ".nqt-trader-tasks-locked-card");
    expect(lockedCard.textContent).toContain("Ragman tasks are currently locked");
    expect(lockedCard.textContent).toContain("Only Business");

    await act(async () => {
      findButtonByText(lockedCard, "Show all 2 locked quests").click();
    });
    expect(root.querySelector(".nqt-trader-tasks-locked-card")).toBeNull();
    expect(root.textContent).toContain("Only Business");
    expect(root.textContent).toContain("Make ULTRA Great Again");

    // 5b) TradersKappaTab: Next-LL gap lines + Playable Now vs Locked Chain Kappa grouping
    function TradersKappaHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <TradersKappaTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          traderStatusById={state.traderStatusById}
          pinnedQuestIds={state.pinnedQuestIds}
          t={t}
        />
      );
    }

    await act(async () => {
      render(<TradersKappaHarness />, root);
    });

    const gapTexts = Array.from(root.querySelectorAll(".nqt-trader-ll-gap")).map(
      (el) => el.textContent?.trim() ?? ""
    );
    expect(gapTexts.some((txt) => txt.includes("Next LL2:") && txt.includes("₽750k"))).toBe(true);
    expect(gapTexts.some((txt) => txt.includes("Next LL2:") && txt.includes("$11k"))).toBe(true);

    const kappaGroups = Array.from(root.querySelectorAll(".nqt-kappa-group"));
    expect(kappaGroups).toHaveLength(2);
    expect(kappaGroups[0].textContent).toContain("Playable Now (1)");
    expect(kappaGroups[0].textContent).toContain("Debut");
    expect(kappaGroups[0].querySelector(".nqt-kappa-card.is-playable")).not.toBeNull();
    expect(kappaGroups[1].textContent).toContain("Locked / Prerequisite Chain (2)");
    expect(kappaGroups[1].textContent).toContain("Punisher - Part 1");
    expect(kappaGroups[1].textContent).toContain("Collector");
  });

  it("6. Multi-locale render smoke (en, ge, ru, jp, ch) mounts TraderOffersBadge, RaidPrepPanel, and RequiredItemsTab with zero errors and zero leaked raw translation keys", async () => {
    const locales = ["en", "ge", "ru", "jp", "ch"] as const;
    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");

    for (const loc of locales) {
      const fixture = makeRichDomainFixture(`i18n-smoke-${loc}`, loc);
      await hydrateStore(fixture);
      const state = appStore.getState();
      const questIndex = state.questIndex;
      if (!questIndex) throw new Error(`questIndex missing for locale ${loc}`);

      const offers = evaluateTraderOffersForTpls([HOSE_TPL, MARKER_TPL], {
        traderOffers: state.meta?.traderOffers,
        questIndex,
        statusMaps: state.statusMaps,
        traderStatusById: state.traderStatusById,
        inventoryStacks: state.inventoryStacks,
        localeCode: loc,
      });
      expect(offers.length).toBeGreaterThan(0);

      const t = createTranslator(loc);

      await act(async () => {
        render(
          <div>
            <TraderOffersBadge offers={offers} requiresFir />
            <RaidPrepPanel
              questIndex={questIndex}
              statusMaps={state.statusMaps}
              inventoryStacks={state.inventoryStacks}
              selectedMapId="bigmap"
              includeAvailable={false}
              onIncludeAvailableChange={() => {}}
              pinnedOnly={false}
              onPinnedOnlyChange={() => {}}
            />
            <RequiredItemsTab
              questIndex={questIndex}
              statusMaps={state.statusMaps}
              inventoryStacks={state.inventoryStacks}
              hideoutProgress={state.hideoutProgress}
              locale={loc}
              t={t}
            />
          </div>,
          root
        );
      });

      const renderedText = root.textContent ?? "";
      expect(renderedText.trim().length).toBeGreaterThan(50);
      expect(renderedText).not.toMatch(LEAKED_KEY_RE);

      // Verify title/aria-label attributes also did not leak raw translation keys
      const attrTexts = Array.from(root.querySelectorAll("[title], [aria-label]"))
        .map((el) => `${el.getAttribute("title") ?? ""} ${el.getAttribute("aria-label") ?? ""}`)
        .join(" ");
      expect(attrTexts).not.toMatch(LEAKED_KEY_RE);
    }
  });

  it("7. RequiredItemsTab and GunsmithTab display equipped-on-PMC pills and surplus protection note when equippedCount > 0", async () => {
    const gs2 = makeQuest({
      questId: "gs-2-equipped",
      questName: "Gunsmith - Part 2",
      title: "Gunsmith - Part 2",
      traderId: MECHANIC_ID,
      minLevel: 5,
      objectives: [
        {
          objectiveId: "obj-gs2-eq",
          conditionId: "c-gs2-eq",
          rootConditionId: "c-gs2-eq",
          questId: "gs-2-equipped",
          map: null,
          questType: "WeaponAssembly",
          targetQuestId: null,
          conditionText: "Modify MP-133 to meet specifications",
          requiredCount: 1,
          requiredItems: null,
          completionState: "Unknown",
          conditionIndex: 0,
          parentId: null,
          visibilityConditionTargets: [],
          children: [],
          weaponAssembly: {
            targetItemTpls: [MP133_TPL],
            targetItemLabels: ["MP-133 12ga"],
            containsItemTpls: [GRIP_TPL],
            containsItemLabels: ["Custom Plastic Grip"],
            requiredCategoryIds: [STOCK_CAT_ID],
            requiredCategoryLabels: ["Stock"],
            durability: null,
            ergonomics: null,
            recoil: null,
            magazineCapacity: null,
            weight: null,
            width: null,
            height: null,
            baseAccuracy: null,
            effectiveDistance: null,
            muzzleVelocity: null,
            emptyTacticalSlot: null,
          },
        },
      ],
    });

    const fixture = makeRichDomainFixture("equipped-pills-1");
    fixture.meta.traders.push({
      traderId: MECHANIC_ID,
      name: "Mechanic",
      slug: "mechanic",
      order: 5,
    });
    fixture.tree.traders.push({
      traderId: MECHANIC_ID,
      name: "Mechanic",
      quests: [gs2],
    });
    fixture.questsStatus.push({
      questId: "gs-2-equipped",
      status: QuestStatus.Started,
      completedConditionIds: [],
      objectives: [],
    });
    fixture.tradersStatus.push({
      traderId: MECHANIC_ID,
      loyaltyLevel: 1,
      salesSum: 0,
      standing: 0.1,
      nextResupply: 0,
      unlocked: true,
      disabled: false,
    });
    fixture.inventoryStacks = [
      // 1 FIR Gas analyzer (needed) + 1 equipped non-FIR copy -> protected from sell advice
      { templateId: GASAN_TPL, count: 1, foundInRaid: true },
      { templateId: GASAN_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: "tpl-armband-1", count: 1, foundInRaid: true, equippedCount: 1 },
      { templateId: MP133_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
      { templateId: GRIP_TPL, count: 1, foundInRaid: false, equippedCount: 1 },
    ];
    fixture.categoryCounts = {
      [STOCK_CAT_ID]: { total: 1, fir: 0 },
    };

    await hydrateStore(fixture);
    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    function RequiredItemsHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <RequiredItemsTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          inventoryStacks={state.inventoryStacks}
          hideoutProgress={state.hideoutProgress}
          locale="en"
          t={t}
        />
      );
    }

    await act(async () => {
      render(<RequiredItemsHarness />, root);
    });

    const listPane = mustQuery(root, ".nqt-items-list-pane");
    await act(async () => {
      findButtonByText(listPane, /^Gas analyzer/).click();
    });

    const equippedPills = Array.from(root.querySelectorAll(".nqt-equipped-pill")).map((el) =>
      el.textContent?.trim()
    );
    expect(equippedPills.length).toBeGreaterThanOrEqual(2);
    expect(equippedPills.every((txt) => txt === "1 on PMC")).toBe(true);
    expect(mustQuery(root, ".nqt-verdict-protected-note").textContent?.trim()).toBe(
      "1 equipped on PMC — protected from sell advice"
    );

    await act(async () => {
      findButtonByText(listPane, /^Armband/).click();
    });
    expect(mustQuery(root, ".nqt-accepted-chip .nqt-equipped-pill").textContent?.trim()).toBe(
      "1 on PMC"
    );

    function GunsmithHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <GunsmithTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          inventoryStacks={state.inventoryStacks}
          categoryCounts={state.categoryCounts}
          t={t}
        />
      );
    }

    await act(async () => {
      render(<GunsmithHarness />, root);
    });

    const gunsmithEquippedPills = Array.from(
      root.querySelectorAll(".nqt-gunsmith-check-row .nqt-equipped-pill")
    ).map((el) => el.textContent?.trim());
    expect(gunsmithEquippedPills).toEqual(["on PMC (1 equipped)", "on PMC (1 equipped)"]);
  });

  it("8. Global ? shortcut ignores inputs, opens KeyboardShortcutsModal outside inputs, and Escape closes modal without closing underlying QuestDetailDrawer", async () => {
    const fixture = makeRichDomainFixture("shortcuts-modal-1");
    activeFixture = fixture;
    window.localStorage.clear();
    window.sessionStorage.clear();
    appStore.destroy();

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");

    await act(async () => {
      render(<App />, root);
    });
    for (let i = 0; i < 15 && appStore.getState().bootPhase !== "ready"; i++) {
      await act(async () => {
        await Promise.resolve();
      });
    }
    expect(appStore.getState().bootPhase).toBe("ready");

    // Navigate to Tasks view so a real <input type="search"> is mounted in the view
    await act(async () => {
      appStore.setView("tasks");
    });
    const searchInput = mustQuery<HTMLInputElement>(root, '.nqt-filter-bar input[type="search"]');

    // Typing ? inside an <input> must NOT open KeyboardShortcutsModal
    await act(async () => {
      searchInput.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-shortcuts-modal")).toBeNull();

    // Open underlying QuestDetailDrawer
    await act(async () => {
      appStore.openQuestDrawer("q-customs-raid");
    });
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");

    // Typing ? outside editable inputs opens KeyboardShortcutsModal
    await act(async () => {
      document.body.dispatchEvent(
        new KeyboardEvent("keydown", { key: "?", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-shortcuts-modal")).not.toBeNull();
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();

    // Pressing Escape closes KeyboardShortcutsModal WITHOUT closing underlying QuestDetailDrawer
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-shortcuts-modal")).toBeNull();
    expect(root.querySelector(".nqt-drawer")).not.toBeNull();
    expect(appStore.getState().route.quest).toBe("q-customs-raid");

    // Pressing Escape again closes QuestDetailDrawer
    await act(async () => {
      window.dispatchEvent(
        new KeyboardEvent("keydown", { key: "Escape", bubbles: true, cancelable: true })
      );
    });
    expect(root.querySelector(".nqt-drawer")).toBeNull();
    expect(appStore.getState().route.quest).toBeNull();
  });

  it("9. SettingsView provides 2-step inline Clear All Profile Pins (no window.confirm) and imports valid .json backup files", async () => {
    const fixture = makeRichDomainFixture("settings-backup-1");
    fixture.pinnedQuestIds = ["q-customs-raid"];
    fixture.pinnedHideoutTargets = ["10:2"];
    fixture.pinnedCraftIds = ["craft-salewa"];
    await hydrateStore(fixture);

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");

    const confirmSpy = vi.spyOn(window, "confirm").mockImplementation(() => true);

    function SettingsHarness() {
      const state = useAppStore();
      return <SettingsView state={state} />;
    }

    await act(async () => {
      render(<SettingsHarness />, root);
    });

    expect(mustQuery(root, ".nqt-backup-pin-summary").textContent?.trim()).toBe(
      "1 Quests · 1 Hideout · 1 Crafts"
    );

    // Step 1: Click Clear All Profile Pins -> shows Confirm Clear All & Cancel without window.confirm
    await act(async () => {
      findButtonByText(root, "Clear All Profile Pins").click();
    });
    expect(confirmSpy).not.toHaveBeenCalled();
    expect(root.querySelector(".nqt-confirm-inline")).not.toBeNull();
    expect(findButtonByText(root, "Confirm Clear All")).toBeDefined();
    expect(findButtonByText(root, "Cancel")).toBeDefined();

    // Cancel aborts without clearing
    await act(async () => {
      findButtonByText(root, "Cancel").click();
    });
    expect(root.querySelector(".nqt-confirm-inline")).toBeNull();
    expect(appStore.getState().pinnedQuestIds.size).toBe(1);

    // Confirm clears quest, hideout, and craft pins atomically
    await act(async () => {
      findButtonByText(root, "Clear All Profile Pins").click();
    });
    await act(async () => {
      findButtonByText(root, "Confirm Clear All").click();
    });
    expect(confirmSpy).not.toHaveBeenCalled();

    expect(appStore.getState().pinnedQuestIds.size).toBe(0);
    expect(appStore.getState().pinnedHideoutTargets.size).toBe(0);
    expect(appStore.getState().pinnedCraftIds.size).toBe(0);
    expect(mustQuery(root, ".nqt-backup-pin-summary").textContent?.trim()).toBe(
      "0 Quests · 0 Hideout · 0 Crafts"
    );
    expect(mustQuery(root, ".nqt-backup-feedback.is-success").textContent?.trim()).toBe(
      "Cleared all quest, hideout, and craft pins for the active profile."
    );

    const fetchMock = vi.mocked(globalThis.fetch);
    const clearPinsCall = fetchMock.mock.calls.find(([url, init]) => {
      const pathname = new URL(typeof url === "string" ? url : url.toString(), "http://localhost")
        .pathname;
      return pathname === "/questboard/api/settings/pins" && init?.method === "POST";
    });
    expect(clearPinsCall).toBeDefined();
    expect(JSON.parse(String(clearPinsCall?.[1]?.body))).toEqual({
      profileId: "pmc-test-1",
      pinnedQuestIds: [],
      pinnedHideoutTargets: [],
      pinnedCraftIds: [],
    });

    // Import valid .json backup file -> populates pins + preferences and displays importSuccess
    const backupPayload = buildSettingsBackupPayload({
      selectedProfileId: "pmc-test-1",
      activeProfile: { profileId: "pmc-test-1", nickname: "NyxTester" },
      pinnedQuestIds: ["q-customs-raid", "q-pinned-locked"],
      pinnedHideoutTargets: ["10:2"],
      pinnedCraftIds: ["craft-salewa"],
      allocationPriority: "hideout_first",
      includeRepeatablesInItems: false,
      questVisibility: null,
    });
    const backupJson = JSON.stringify(backupPayload);
    const backupFile = new File([backupJson], "nyxs-backup.json", { type: "application/json" });
    if (typeof backupFile.text !== "function") {
      Object.defineProperty(backupFile, "text", {
        value: async () => backupJson,
      });
    }

    const fileInput = mustQuery<HTMLInputElement>(root, 'input[type="file"]');
    Object.defineProperty(fileInput, "files", {
      configurable: true,
      value: [backupFile],
    });

    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
    });
    for (
      let i = 0;
      i < 20 && !root.querySelector(".nqt-backup-feedback")?.textContent?.includes("Imported");
      i++
    ) {
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 5));
      });
    }

    expect(Array.from(appStore.getState().pinnedQuestIds)).toEqual([
      "q-customs-raid",
      "q-pinned-locked",
    ]);
    expect(Array.from(appStore.getState().pinnedHideoutTargets)).toEqual(["10:2"]);
    expect(Array.from(appStore.getState().pinnedCraftIds)).toEqual(["craft-salewa"]);
    expect(appStore.getState().allocationPriority).toBe("hideout_first");
    expect(appStore.getState().includeRepeatablesInItems).toBe(false);
    expect(mustQuery(root, ".nqt-backup-pin-summary").textContent?.trim()).toBe(
      "2 Quests · 1 Hideout · 1 Crafts"
    );
    expect(mustQuery(root, ".nqt-backup-feedback.is-success").textContent?.trim()).toBe(
      "Imported 2 quest pins, 1 hideout pins, 1 craft pins, and preferences."
    );

    // Invalid JSON backup shows localized error without wiping existing pins
    const badFile = new File(["{bad json"], "broken.json", { type: "application/json" });
    if (typeof badFile.text !== "function") {
      Object.defineProperty(badFile, "text", {
        value: async () => "{bad json",
      });
    }
    Object.defineProperty(fileInput, "files", {
      configurable: true,
      value: [badFile],
    });
    await act(async () => {
      fileInput.dispatchEvent(new Event("change", { bubbles: true }));
    });
    for (let i = 0; i < 20 && !root.querySelector(".nqt-backup-feedback.is-error"); i++) {
      await act(async () => {
        await new Promise((resolve) => setTimeout(resolve, 5));
      });
    }
    expect(mustQuery(root, ".nqt-backup-feedback.is-error").textContent?.trim()).toBe(
      "Could not parse backup file — invalid JSON."
    );
    expect(appStore.getState().pinnedQuestIds.size).toBe(2);
  });

  it("10. DashboardOverviewTab and ByTraderView render Instant Turn-In, Map Synergy (+N), and Expiring Soon operational triage pills", async () => {
    const nowUnix = Math.floor(Date.now() / 1000);
    const rqInstant: RepeatableQuestDto = {
      questId: "rq-prapor-instant",
      category: "Daily",
      traderId: PRAPOR_ID,
      traderName: "Prapor",
      title: "Immediate Customs Supply",
      status: QuestStatus.Started,
      endTimeUnix: nowUnix + 3600, // 1h left -> <= 7200s -> Expiring Soon
      xpReward: 4200,
      rewards: [],
      objectives: [
        {
          objectiveId: "rq-obj-handin",
          conditionId: "rq-c-handin",
          conditionType: "HandoverItem",
          text: "Hand over 1 Gas analyzer (FIR)",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 1,
          currentCount: 0,
          state: ObjectiveProgressState.InProgress,
          requiredItems: [
            {
              targetItemTpls: [GASAN_TPL],
              targetItemLabels: ["Gas analyzer"],
              quantity: 1,
              foundInRaid: true,
              targetMatch: "AnyOf",
            },
          ],
        },
      ],
    };

    const rqCombat: RepeatableQuestDto = {
      questId: "rq-prapor-elim",
      category: "Weekly",
      traderId: PRAPOR_ID,
      traderName: "Prapor",
      title: "Customs Scav Sweep",
      status: QuestStatus.Started,
      endTimeUnix: nowUnix + 86400, // 24h left -> NOT Expiring Soon
      xpReward: 15000,
      rewards: [],
      objectives: [
        {
          objectiveId: "rq-obj-elim",
          conditionId: "rq-c-elim",
          conditionType: "Elimination",
          text: "Eliminate 10 Scavs on Customs",
          map: { id: "bigmap", name: "Customs", source: "LocationId" },
          requiredCount: 10,
          currentCount: 2,
          state: ObjectiveProgressState.InProgress,
        },
      ],
    };

    const fixture = makeRichDomainFixture("ops-triage-1");
    // Pass non-instant first to also assert UI renders Instant Turn-In sorted first
    fixture.repeatableQuests = [rqCombat, rqInstant];
    await hydrateStore(fixture);

    const root = mountContainer;
    if (!root) throw new Error("mountContainer missing");
    const t = createTranslator("en");

    function OverviewHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <DashboardOverviewTab
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          activeProfile={state.activeProfile}
          repeatableQuests={state.repeatableQuests}
          pinnedQuestIds={state.pinnedQuestIds}
          pinnedHideoutTargets={state.pinnedHideoutTargets}
          pinnedCraftIds={state.pinnedCraftIds}
          hideoutProgress={state.hideoutProgress}
          inventoryStacks={state.inventoryStacks}
          loadout={state.loadout}
          t={t}
        />
      );
    }

    await act(async () => {
      render(<OverviewHarness />, root);
    });

    const opsCard = mustQuery(root, ".nqt-ops-triage-card");
    expect(opsCard.textContent).toContain("Operational Quests (Dailies & Weeklies) (2)");
    const opsRows = Array.from(opsCard.querySelectorAll(".nqt-ops-row"));
    expect(opsRows).toHaveLength(2);
    expect(opsRows[0].classList.contains("is-instant")).toBe(true);
    expect(opsRows[0].textContent).toContain("Immediate Customs Supply");
    expect(opsRows[0].textContent).toContain("Instant Turn-In");
    expect(mustQuery(opsRows[0], ".nqt-ops-synergy-btn").textContent?.trim()).toBe(
      "Map Synergy (+1) · Customs"
    );
    expect(mustQuery(opsRows[0], ".nqt-ops-expiring-pill").textContent).toContain(
      "Expiring Soon · "
    );

    expect(opsRows[1].classList.contains("is-instant")).toBe(false);
    expect(opsRows[1].textContent).not.toContain("Instant Turn-In");
    expect(opsRows[1].querySelector(".nqt-ops-expiring-pill")).toBeNull();
    expect(mustQuery(opsRows[1], ".nqt-ops-synergy-btn").textContent?.trim()).toBe(
      "Map Synergy (+1) · Customs"
    );

    function ByTraderHarness() {
      const state = useAppStore();
      if (!state.questIndex) return null;
      return (
        <ByTraderView
          questIndex={state.questIndex}
          statusMaps={state.statusMaps}
          traderStatusById={state.traderStatusById}
          selectedTraderId={PRAPOR_ID}
        />
      );
    }

    await act(async () => {
      render(<ByTraderHarness />, root);
    });

    const repSection = mustQuery(root, ".nqt-repeatable-section");
    expect(repSection.textContent).toContain("Operational Quests (2)");
    const repCards = Array.from(repSection.querySelectorAll(".nqt-repeatable-card"));
    expect(repCards).toHaveLength(2);
    expect(repCards[0].classList.contains("is-instant")).toBe(true);
    expect(repCards[0].textContent).toContain("Immediate Customs Supply");
    expect(repCards[0].textContent).toContain("Instant Turn-In");
    expect(mustQuery(repCards[0], ".nqt-ops-synergy-btn").textContent?.trim()).toBe(
      "Map Synergy (+1) · Customs"
    );
    expect(mustQuery(repCards[0], ".nqt-ops-expiring-pill").textContent).toContain(
      "Expiring Soon · "
    );
    expect(repCards[1].querySelector(".nqt-ops-expiring-pill")).toBeNull();
  });
});
