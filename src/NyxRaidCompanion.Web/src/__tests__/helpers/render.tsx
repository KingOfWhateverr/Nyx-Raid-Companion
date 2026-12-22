import { type ComponentChild, render } from "preact";
import { act } from "preact/test-utils";
import { type AppStore, type AppStoreState, appStore } from "../../state/store";

export interface MountedComponent {
  container: HTMLDivElement;
  rerender: (nextVnode: ComponentChild) => void;
  unmount: () => void;
}

export interface MountComponentOptions {
  container?: HTMLDivElement;
}

export interface RenderWithStoreOptions extends MountComponentOptions {
  /**
   * When true, resets the store via `resetForTest(statePatch)` before mounting.
   * Defaults to false so tests can layer `statePatch` over `beforeEach` store setup.
   */
  reset?: boolean;
  store?: AppStore;
}

const activeUnmounters = new Set<() => void>();

export async function flushMicrotasks(turns = 4): Promise<void> {
  for (let i = 0; i < turns; i++) {
    await Promise.resolve();
  }
}

export function mountComponent(
  vnode: ComponentChild,
  options: MountComponentOptions = {}
): MountedComponent {
  const ownsContainer = !options.container;
  const container = options.container ?? document.createElement("div");
  if (ownsContainer && !container.parentNode) {
    document.body.appendChild(container);
  }

  let unmounted = false;

  act(() => {
    render(vnode, container);
  });

  const unmount = () => {
    if (unmounted) return;
    unmounted = true;
    activeUnmounters.delete(unmount);
    act(() => {
      render(null, container);
    });
    if (ownsContainer) {
      container.remove();
    }
  };

  activeUnmounters.add(unmount);

  return {
    container,
    rerender(nextVnode: ComponentChild) {
      if (unmounted) {
        throw new Error("Cannot rerender an unmounted component");
      }
      act(() => {
        render(nextVnode, container);
      });
    },
    unmount,
  };
}

export function renderWithStore(
  vnode: ComponentChild,
  statePatch?: Partial<AppStoreState>,
  options: RenderWithStoreOptions = {}
): MountedComponent {
  const targetStore = options.store ?? appStore;
  if (options.reset) {
    act(() => {
      targetStore.resetForTest(statePatch);
    });
  } else if (statePatch) {
    act(() => {
      targetStore.applyTestState(statePatch);
    });
  }
  return mountComponent(vnode, options);
}

export function cleanupMountedComponents(): void {
  for (const unmount of Array.from(activeUnmounters)) {
    unmount();
  }
}

export function waitForStoreCondition(
  predicate: (state: AppStoreState) => boolean,
  store: AppStore = appStore
): Promise<void> {
  if (predicate(store.getState())) {
    return Promise.resolve();
  }
  return new Promise<void>((resolve) => {
    const unsubscribe = store.subscribe(() => {
      if (predicate(store.getState())) {
        unsubscribe();
        resolve();
      }
    });
  });
}

export function mustQuery<T extends Element>(root: ParentNode, selector: string): T {
  const el = root.querySelector(selector);
  if (!el) {
    throw new Error(`Expected selector "${selector}" to match an element`);
  }
  return el as T;
}

export function findButtonByText(
  root: ParentNode,
  textOrRegex: string | RegExp
): HTMLButtonElement {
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

export function findCheckboxByLabel(root: ParentNode, labelText: string): HTMLInputElement {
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

export const LEAKED_I18N_KEY_RE =
  /\b(?:common|status|event|reward|objectiveType|trigger|topbar|boot|search|detail|tree|traders|maps|catalog|progress|settings|pin|repeatable|timegate|constraint|derank|fork|pathCost|alert|recap|loadout|handIn|overview|craft|globalLoot|hideout|verdict|dashboard|dossier|stash|items|tasks|unlocks|achievements|raidPrep|traderOffer|tooltip|keys|notes)\.[a-zA-Z0-9_]+/;
