/**
 * Canonical EFT/SPT MongoIds and frontend UI sentinels shared across domain
 * modules, components, and views. All IDs are lowercase for case-insensitive
 * comparison after `.trim().toLowerCase()`.
 */

// ---------------------------------------------------------------------------
// Currencies
// ---------------------------------------------------------------------------

export const ROUBLES_TPL = "5449016a4bdc2d6f028b456f"; // Roubles (RUB)
export const DOLLARS_TPL = "5696686a4bdc2da3298b456a"; // Dollars (USD)
export const EUROS_TPL = "569668774bdc2da2298b4568"; // Euros (EUR)
export const BITCOIN_TPL = "59faff1d86f7746c51718c9c"; // Physical Bitcoin
export const GP_COIN_TPL = "5d235b4d86f7742e017bc88a"; // GP coin

export const CASH_CURRENCY_TPLS: readonly string[] = [ROUBLES_TPL, DOLLARS_TPL, EUROS_TPL];

export const CURRENCY_TEMPLATE_IDS: ReadonlySet<string> = new Set([
  ROUBLES_TPL,
  DOLLARS_TPL,
  EUROS_TPL,
  BITCOIN_TPL,
  GP_COIN_TPL,
]);

// ---------------------------------------------------------------------------
// Traders
// ---------------------------------------------------------------------------

export const FENCE_TRADER_ID = "579dc571d53a0658a154fbec"; // Fence
export const PEACEKEEPER_TRADER_ID = "5935c25fb3acc3127c3d8cd9"; // Peacekeeper
export const JAEGER_TRADER_ID = "5c0647fdd443bc2504c2d371"; // Jaeger
export const LIGHTKEEPER_TRADER_ID = "638f541a29ffd1183d187f57"; // Lightkeeper
export const BTR_DRIVER_TRADER_ID = "656f0f98d80a697f855d34b1"; // BTR Driver
export const PLAYER_SELF_TRADER_ID = "67f7af56c117b6140af2a607"; // Storyline self/player pseudo-trader

// ---------------------------------------------------------------------------
// Key Tasks & 1.0 Storyline IDs
// ---------------------------------------------------------------------------

export const COLLECTOR_TASK_ID = "5c51aac186f77432ea65c552"; // Fence "Collector" (Kappa)
export const JAEGER_INTRODUCTION_TASK_ID = "5d2495a886f77425cd51e403"; // Mechanic "Introduction"
export const ARMORED_CASE_STEP_ID = "679cdee4ce3a208fee0ad657"; // Falling Skies Armored Case fork step
export const ARMORED_CASE_KEPT_VAR_ID = "68d82af444abe9f4e6f8fbaf"; // Armored Case kept-for-self story variable

// ---------------------------------------------------------------------------
// Dogtags & High-Value Loot Fallbacks
// ---------------------------------------------------------------------------

export const DOGTAG_USEC_TPL = "59f32c3b86f77472a31742f0"; // USEC dogtag
export const DOGTAG_BEAR_TPL = "59f32bb586f774757e1e8442"; // BEAR dogtag
export const DOGTAG_PARENT_TPL = "55818b224bdc2dde698b456f"; // Dogtag item parent category
export const LEDX_TPL = "5c0530ee86f774697952d952"; // LEDX Skin Transilluminator
export const GPU_TPL = "57347ca924597744596b4e71"; // Graphics card (GPU)
export const SUGAR_TPL = "59e3577886f774176a362503"; // Pack of sugar

// ---------------------------------------------------------------------------
// UI & Store Sentinels
// ---------------------------------------------------------------------------

/** Deep-link sentinel meaning "scroll to the Operational Tasks section header". */
export const OPERATIONAL_SECTION_SENTINEL = "__section__";
