// @vitest-environment happy-dom

import { act } from "preact/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { TraderOffersBadge } from "../components/TraderOffersBadge";
import { DOLLARS_TPL, EUROS_TPL, ROUBLES_TPL } from "../domain/eftIds";
import type { EvaluatedTraderOffer, EvaluatedTraderOfferCost } from "../domain/traderOffers";
import { appStore } from "../state/store";
import { TaskStatus } from "../types/api";
import {
  makeMeta,
  makeTask,
  makeTestIndex,
  makeTraderStatus,
  TEST_ITEM_TPLS,
  TEST_TRADER_IDS,
} from "./helpers/fixtures";
import { cleanupMountedComponents, mountComponent } from "./helpers/render";

function makeCost(overrides: Partial<EvaluatedTraderOfferCost> = {}): EvaluatedTraderOfferCost {
  const templateId = overrides.templateId ?? ROUBLES_TPL;
  const label = overrides.label ?? "Roubles";
  const count = overrides.count ?? 10000;
  const isCurrency = overrides.isCurrency ?? true;
  return {
    cost: {
      templateId,
      label,
      count,
      isCurrency,
      dogtagMinLevel: null,
      dogtagSide: null,
    },
    templateId,
    label,
    count,
    isCurrency,
    dogtagMinLevel: null,
    dogtagSide: null,
    ownedCount: 0,
    met: false,
    formattedText: `₽${count.toLocaleString("en-US")}`,
    ...overrides,
  };
}

function makeEvaluatedOffer(overrides: Partial<EvaluatedTraderOffer> = {}): EvaluatedTraderOffer {
  const offer = {
    traderId: TEST_TRADER_IDS.PRAPOR,
    traderName: "Prapor",
    assortId: "assort-1",
    itemTpl: TEST_ITEM_TPLS.SALEWA,
    loyaltyLevel: 1,
    isBarter: false,
    isRotatingStock: false,
    buyRestrictionMax: null,
    requiredTaskId: null,
    costs: [],
    ...(overrides.offer ?? {}),
  };

  return {
    offer,
    readiness: "available_now",
    traderUnlocked: true,
    loyaltyMet: true,
    taskMet: true,
    requiredTaskTitle: null,
    canAffordBarter: true,
    canAffordCash: true,
    canAfford: true,
    costSummaries: [makeCost()],
    primaryCostText: "₽10,000",
    traderColor: "#c99a5b",
    ...overrides,
  };
}

describe("TraderOffersBadge", () => {
  beforeEach(() => {
    appStore.resetForTest({ meta: makeMeta() });
  });

  afterEach(() => {
    cleanupMountedComponents();
    vi.restoreAllMocks();
  });

  it("reconciles RUB, USD, and EUR cashBalances to show Can Buy vs Insufficient Cash badges", () => {
    const rubOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.PRAPOR,
        traderName: "Prapor",
        assortId: "assort-rub",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 1,
        isBarter: false,
        buyRestrictionMax: 3,
        requiredTaskId: null,
        costs: [],
      },
      readiness: "insufficient_cash",
      canAffordCash: false,
      canAfford: false,
      costSummaries: [makeCost({ templateId: ROUBLES_TPL, label: "Roubles", count: 50000 })],
      primaryCostText: "₽50,000",
    });

    const usdOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.PEACEKEEPER,
        traderName: "Peacekeeper",
        assortId: "assort-usd",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 2,
        isBarter: false,
        buyRestrictionMax: null,
        requiredTaskId: null,
        costs: [],
      },
      readiness: "available_now",
      canAffordCash: true,
      canAfford: true,
      costSummaries: [makeCost({ templateId: DOLLARS_TPL, label: "Dollars", count: 400 })],
      primaryCostText: "$400",
    });

    const eurOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.MECHANIC,
        traderName: "Mechanic",
        assortId: "assort-eur",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 1,
        isBarter: false,
        isRotatingStock: true,
        buyRestrictionMax: null,
        requiredTaskId: null,
        costs: [],
      },
      readiness: "insufficient_cash",
      canAffordCash: false,
      canAfford: false,
      costSummaries: [makeCost({ templateId: EUROS_TPL, label: "Euros", count: 150 })],
      primaryCostText: "€150",
    });

    // Cash balances: enough RUB (80k >= 50k) and EUR (200 >= 150), NOT enough USD (100 < 400)
    const mounted = mountComponent(
      <TraderOffersBadge
        offers={[usdOffer, rubOffer, eurOffer]}
        cashBalances={{ rub: 80000, usd: 100, eur: 200 }}
        maxVisible={5}
      />
    );

    const rows = Array.from(mounted.container.querySelectorAll(".nrc-trader-offer-row"));
    expect(rows).toHaveLength(3);

    // Ready offers should sort before insufficient-cash offers
    const readyRows = rows.filter((r) => r.classList.contains("is-ready"));
    const shortRows = rows.filter((r) => r.classList.contains("is-insufficient-cash"));
    expect(readyRows).toHaveLength(2);
    expect(shortRows).toHaveLength(1);
    expect(shortRows[0].textContent).toContain("Peacekeeper");
    expect(shortRows[0].textContent).toContain("Insufficient Cash");

    const text = mounted.container.textContent ?? "";
    expect(text).toContain("Can Buy");
    expect(text).not.toContain("Live Stock");
    expect(text).toContain("3");
  });

  it("reconciles mixed barter + currency offers and keeps missing barter mats priority", () => {
    const barterShortMats = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.THERAPIST,
        traderName: "Therapist",
        assortId: "assort-barter-1",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 1,
        isBarter: true,
        buyRestrictionMax: null,
        requiredTaskId: null,
        costs: [],
      },
      readiness: "available_now",
      costSummaries: [
        makeCost({
          templateId: TEST_ITEM_TPLS.BOLTS,
          label: "Screw nuts",
          count: 2,
          isCurrency: false,
          ownedCount: 1,
          met: false,
          formattedText: "2x Screw nuts",
        }),
        makeCost({
          templateId: ROUBLES_TPL,
          label: "Roubles",
          count: 5000,
          isCurrency: true,
          ownedCount: 0,
          met: false,
        }),
      ],
      primaryCostText: "2x Screw nuts + ₽5,000",
    });

    const mounted = mountComponent(
      <TraderOffersBadge offers={[barterShortMats]} cashBalances={{ rub: 20000, usd: 0, eur: 0 }} />
    );

    const row = mounted.container.querySelector(".nrc-trader-offer-row");
    expect(row?.classList.contains("is-warn")).toBe(true);
    expect(mounted.container.textContent).toContain("Needs Mats");
    expect(mounted.container.querySelectorAll(".nrc-trader-offer-mat-pill")).toHaveLength(2);
  });

  it("toggles maxVisible overflow with Show more and Show fewer", () => {
    const offers = Array.from({ length: 4 }, (_, i) =>
      makeEvaluatedOffer({
        offer: {
          traderId: TEST_TRADER_IDS.PRAPOR,
          traderName: `Trader ${i + 1}`,
          assortId: `assort-${i + 1}`,
          itemTpl: TEST_ITEM_TPLS.SALEWA,
          loyaltyLevel: i + 1,
          isBarter: false,
          buyRestrictionMax: null,
          requiredTaskId: null,
          costs: [],
        },
        primaryCostText: `₽${(i + 1) * 1000}`,
      })
    );

    const mounted = mountComponent(<TraderOffersBadge offers={offers} maxVisible={2} />);

    expect(mounted.container.querySelectorAll(".nrc-trader-offer-row")).toHaveLength(2);
    const toggleBtn = mounted.container.querySelector<HTMLButtonElement>(".nrc-trader-offers-more");
    expect(toggleBtn).not.toBeNull();
    expect(toggleBtn?.textContent).toContain("2");

    act(() => {
      toggleBtn?.click();
    });
    expect(mounted.container.querySelectorAll(".nrc-trader-offer-row")).toHaveLength(4);
    expect(toggleBtn?.textContent).toMatch(/fewer|less/i);

    act(() => {
      toggleBtn?.click();
    });
    expect(mounted.container.querySelectorAll(".nrc-trader-offer-row")).toHaveLength(2);
  });

  it("invokes onOpenTask when clicking a locked-offer task chip and stops propagation", () => {
    const onOpenTask = vi.fn();
    const parentClick = vi.fn();
    const taskLockedOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.PRAPOR,
        traderName: "Prapor",
        assortId: "assort-locked",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 2,
        isBarter: false,
        buyRestrictionMax: null,
        requiredTaskId: "quest-unlock-salewa",
        costs: [],
      },
      readiness: "task_locked",
      taskMet: false,
      requiredTaskTitle: "Shortage",
    });

    const mounted = mountComponent(
      <TraderOffersBadge offers={[taskLockedOffer]} onOpenTask={onOpenTask} />
    );
    mounted.container.addEventListener("click", parentClick);

    const chip = mounted.container.querySelector<HTMLButtonElement>(".nrc-trader-offer-task");
    expect(chip).not.toBeNull();
    expect(chip?.textContent).toBe("Shortage");

    chip?.click();
    expect(onOpenTask).toHaveBeenCalledTimes(1);
    expect(onOpenTask).toHaveBeenCalledWith("quest-unlock-salewa");
    expect(parentClick).not.toHaveBeenCalled();
  });

  it("evaluates offers directly from tpls + evaluateOptions and renders non-FIR warning when needed", () => {
    const unlockTask = makeTask({ taskId: "q-unlock", title: "Unlock Quest" });
    const { built } = makeTestIndex([unlockTask]);
    const traderOffers = {
      [TEST_ITEM_TPLS.SALEWA]: [
        {
          traderId: TEST_TRADER_IDS.THERAPIST,
          traderName: "Therapist",
          assortId: "assort-eval",
          itemTpl: TEST_ITEM_TPLS.SALEWA,
          loyaltyLevel: 2,
          isBarter: false,
          buyRestrictionMax: null,
          requiredTaskId: null,
          costs: [
            {
              templateId: ROUBLES_TPL,
              label: "Roubles",
              count: 15000,
              isCurrency: true,
              dogtagMinLevel: null,
              dogtagSide: null,
            },
          ],
        },
      ],
    };

    const mounted = mountComponent(
      <TraderOffersBadge
        tpls={[TEST_ITEM_TPLS.SALEWA]}
        evaluateOptions={{
          traderOffers,
          taskIndex: built,
          traderStatusById: new Map([
            [
              TEST_TRADER_IDS.THERAPIST,
              makeTraderStatus(TEST_TRADER_IDS.THERAPIST, { loyaltyLevel: 1 }),
            ],
          ]),
        }}
        cashBalances={{ rub: 50000, usd: 0, eur: 0 }}
        requiresFir
      />
    );

    expect(mounted.container.textContent).toContain("Therapist");
    expect(mounted.container.textContent).toContain("LL2");
    expect(mounted.container.querySelector(".nrc-trader-offers-fir-note")).not.toBeNull();

    // When server marks trader purchases as FIR, the warning is hidden
    appStore.applyTestState({
      meta: makeMeta({ traderPurchasesAreFir: true }),
    });
    mounted.rerender(
      <TraderOffersBadge
        tpls={[TEST_ITEM_TPLS.SALEWA]}
        evaluateOptions={{
          traderOffers,
          taskIndex: built,
          traderStatusById: new Map([
            [
              TEST_TRADER_IDS.THERAPIST,
              makeTraderStatus(TEST_TRADER_IDS.THERAPIST, { loyaltyLevel: 2 }),
            ],
          ]),
        }}
        cashBalances={{ rub: 50000, usd: 0, eur: 0 }}
        requiresFir
      />
    );
    expect(mounted.container.querySelector(".nrc-trader-offers-fir-note")).toBeNull();

    // Empty offers renders null
    mounted.rerender(<TraderOffersBadge offers={[]} />);
    expect(mounted.container.innerHTML).toBe("");
  });

  it("falls back to appStore.openTaskDrawer when onOpenTask is omitted", () => {
    const openSpy = vi.spyOn(appStore, "openTaskDrawer").mockImplementation(() => {});
    const lockedOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.PRAPOR,
        traderName: "Prapor",
        assortId: "assort-fallback",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 1,
        isBarter: false,
        buyRestrictionMax: null,
        requiredTaskId: "q-fallback",
        costs: [],
      },
      readiness: "task_locked",
      taskMet: false,
      requiredTaskTitle: null,
    });

    const mounted = mountComponent(<TraderOffersBadge offers={[lockedOffer]} />);
    const chip = mounted.container.querySelector<HTMLButtonElement>(".nrc-trader-offer-task");
    expect(chip?.textContent).toBe("q-fallback");
    chip?.click();
    expect(openSpy).toHaveBeenCalledWith("q-fallback");

    // Verify status import is used for trader_locked rendering as well
    expect(TaskStatus.Locked).toBe(0);
    mounted.rerender(
      <TraderOffersBadge
        offers={[
          makeEvaluatedOffer({
            readiness: "trader_locked",
            traderUnlocked: false,
          }),
        ]}
        compact
      />
    );
    expect(mounted.container.querySelector(".nrc-trader-offers-head")).toBeNull();
    expect(mounted.container.textContent).toContain("Trader Locked");
  });

  it("renders out_of_stock offers with a muted Out of Stock pill even when cash is available", () => {
    const oosOffer = makeEvaluatedOffer({
      offer: {
        traderId: TEST_TRADER_IDS.PRAPOR,
        traderName: "Prapor",
        assortId: "assort-oos",
        itemTpl: TEST_ITEM_TPLS.SALEWA,
        loyaltyLevel: 1,
        isBarter: false,
        isOutOfStock: true,
        availableStock: 0,
        buyRestrictionMax: null,
        requiredTaskId: null,
        costs: [
          {
            templateId: ROUBLES_TPL,
            label: "Roubles",
            count: 5000,
            isCurrency: true,
          },
        ],
      },
      readiness: "out_of_stock",
    });

    const mounted = mountComponent(
      <TraderOffersBadge offers={[oosOffer]} cashBalances={{ rub: 50_000, usd: 0, eur: 0 }} />
    );

    const row = mounted.container.querySelector(".nrc-trader-offer-row");
    expect(row?.classList.contains("is-out-of-stock")).toBe(true);
    expect(mounted.container.textContent).toContain("Out of Stock");
  });
});
