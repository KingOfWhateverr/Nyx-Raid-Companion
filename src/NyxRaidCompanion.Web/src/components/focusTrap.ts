import type { RefObject } from "preact";
import { useEffect, useRef } from "preact/hooks";

export interface FocusTrapRef<T extends HTMLElement = HTMLElement> {
  readonly current: T | null;
}

const CLOSE_CRAFT_POPOVERS_EVENT = "nrc:close-craft-popovers";

const FOCUSABLE_SELECTOR = [
  "a[href]",
  "button:not([disabled])",
  'input:not([disabled]):not([type="hidden"])',
  "select:not([disabled])",
  "textarea:not([disabled])",
  '[tabindex]:not([tabindex="-1"])',
].join(", ");

interface ActiveTrapEntry {
  id: number;
  containerRef: FocusTrapRef<HTMLElement>;
}

let nextTrapId = 0;
const activeTrapStack: ActiveTrapEntry[] = [];

function isElementFocusable(el: HTMLElement): boolean {
  if (!el.isConnected || el.hasAttribute("disabled")) {
    return false;
  }
  if (el.getAttribute("aria-hidden") === "true" || el.closest("[hidden]")) {
    return false;
  }
  if (typeof window !== "undefined" && typeof window.getComputedStyle === "function") {
    const style = window.getComputedStyle(el);
    if (style.display === "none" || style.visibility === "hidden") {
      return false;
    }
  }
  return true;
}

function getFocusableDescendants(container: HTMLElement): HTMLElement[] {
  const candidates = Array.from(container.querySelectorAll<HTMLElement>(FOCUSABLE_SELECTOR));
  return candidates.filter(isElementFocusable);
}

function focusInitialTarget(
  container: HTMLElement | null,
  initialTarget: HTMLElement | null
): void {
  if (initialTarget && isElementFocusable(initialTarget)) {
    initialTarget.focus();
    return;
  }
  if (!container?.isConnected) {
    return;
  }
  const focusables = getFocusableDescendants(container);
  if (focusables.length > 0) {
    focusables[0].focus();
    return;
  }
  if (!container.hasAttribute("tabindex")) {
    container.setAttribute("tabindex", "-1");
  }
  container.focus();
}

export function useDialogFocusTrap<
  C extends HTMLElement = HTMLElement,
  I extends HTMLElement = HTMLElement,
>(
  open: boolean,
  containerRef: RefObject<C> | FocusTrapRef<C>,
  initialFocusRef?: RefObject<I> | FocusTrapRef<I>
): void {
  const trapIdRef = useRef<number>(0);
  if (trapIdRef.current === 0) {
    trapIdRef.current = ++nextTrapId;
  }
  const latestContainerRef = useRef<FocusTrapRef<HTMLElement>>(containerRef);
  latestContainerRef.current = containerRef;
  const latestInitialRef = useRef<FocusTrapRef<HTMLElement> | undefined>(initialFocusRef);
  latestInitialRef.current = initialFocusRef;

  useEffect(() => {
    if (!open || typeof document === "undefined" || typeof window === "undefined") {
      return;
    }

    const trapId = trapIdRef.current;
    const savedFocus =
      document.activeElement instanceof HTMLElement ? document.activeElement : null;

    const existingIdx = activeTrapStack.findIndex((entry) => entry.id === trapId);
    if (existingIdx >= 0) {
      activeTrapStack.splice(existingIdx, 1);
    }
    activeTrapStack.push({
      id: trapId,
      containerRef: {
        get current() {
          return latestContainerRef.current.current;
        },
      },
    });

    window.dispatchEvent(new CustomEvent(CLOSE_CRAFT_POPOVERS_EVENT));

    focusInitialTarget(
      latestContainerRef.current.current,
      latestInitialRef.current?.current ?? null
    );

    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== "Tab" || e.ctrlKey || e.altKey || e.metaKey) {
        return;
      }
      const topTrap = activeTrapStack[activeTrapStack.length - 1];
      if (!topTrap || topTrap.id !== trapId) {
        return;
      }
      const container = latestContainerRef.current.current;
      if (!container?.isConnected) {
        return;
      }

      const focusables = getFocusableDescendants(container);
      if (focusables.length === 0) {
        e.preventDefault();
        if (!container.hasAttribute("tabindex")) {
          container.setAttribute("tabindex", "-1");
        }
        container.focus();
        return;
      }

      const first = focusables[0];
      const last = focusables[focusables.length - 1];
      const active = document.activeElement instanceof HTMLElement ? document.activeElement : null;

      if (e.shiftKey) {
        if (!active || !container.contains(active) || active === first || active === container) {
          e.preventDefault();
          last.focus();
        }
      } else if (!active || !container.contains(active) || active === last) {
        e.preventDefault();
        first.focus();
      }
    };

    window.addEventListener("keydown", onKeyDown, true);

    return () => {
      window.removeEventListener("keydown", onKeyDown, true);

      const idx = activeTrapStack.findIndex((entry) => entry.id === trapId);
      if (idx >= 0) {
        activeTrapStack.splice(idx, 1);
      }

      const remainingTop = activeTrapStack[activeTrapStack.length - 1];
      const remainingContainer = remainingTop?.containerRef.current ?? null;

      if (remainingContainer?.isConnected) {
        if (savedFocus?.isConnected && remainingContainer.contains(savedFocus)) {
          savedFocus.focus();
        } else if (
          !(document.activeElement instanceof Node) ||
          !remainingContainer.contains(document.activeElement)
        ) {
          focusInitialTarget(remainingContainer, null);
        }
        return;
      }

      if (savedFocus?.isConnected) {
        savedFocus.focus();
      }
    };
  }, [open]);
}
