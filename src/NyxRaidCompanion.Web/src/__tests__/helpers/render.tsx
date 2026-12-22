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
