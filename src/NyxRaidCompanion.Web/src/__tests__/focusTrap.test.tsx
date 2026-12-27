// @vitest-environment happy-dom

import type { ComponentChildren } from "preact";
import { useRef } from "preact/hooks";
import { afterEach, describe, expect, it, vi } from "vitest";
import { useDialogFocusTrap } from "../components/focusTrap";
import { cleanupMountedComponents, mountComponent } from "./helpers/render";

function TestDialog({
  open,
  useInitialFocus = false,
  children,
}: {
  open: boolean;
  useInitialFocus?: boolean;
  children?: ComponentChildren;
}) {
  const containerRef = useRef<HTMLDivElement>(null);
  const initialRef = useRef<HTMLButtonElement>(null);
  useDialogFocusTrap(open, containerRef, useInitialFocus ? initialRef : undefined);

  if (!open) return null;

  return (
    <div ref={containerRef} role="dialog" data-testid="dialog">
      {useInitialFocus && (
        <button ref={initialRef} type="button" data-testid="initial-target">
          Initial Target
        </button>
      )}
      {children}
    </div>
  );
}

function dispatchTab(shiftKey = false, extra: Partial<KeyboardEventInit> = {}): KeyboardEvent {
  const evt = new KeyboardEvent("keydown", {
    key: "Tab",
    shiftKey,
    bubbles: true,
    cancelable: true,
    ...extra,
  });
  window.dispatchEvent(evt);
  return evt;
}

describe("useDialogFocusTrap", () => {
  afterEach(() => {
    cleanupMountedComponents();
    vi.restoreAllMocks();
  });

  it("wraps Tab from last focusable to first and Shift+Tab from first to last", () => {
    const mounted = mountComponent(
      <TestDialog open>
        <button type="button" id="first-btn">
          First
        </button>
        <input id="middle-input" type="text" />
        <button type="button" id="disabled-btn" disabled>
          Disabled
        </button>
        {/* biome-ignore lint/a11y/noAriaHiddenOnFocusable: intentionally testing focusTrap skips aria-hidden controls */}
        <button type="button" id="hidden-btn" aria-hidden="true">
          Hidden
        </button>
        <button type="button" id="last-btn">
          Last
        </button>
      </TestDialog>
    );

    const first = mounted.container.querySelector<HTMLButtonElement>("#first-btn")!;
    const last = mounted.container.querySelector<HTMLButtonElement>("#last-btn")!;

    // Initial focus lands on the first focusable descendant
    expect(document.activeElement).toBe(first);

    // Shift+Tab from first wraps to last
    const shiftEvt = dispatchTab(true);
    expect(shiftEvt.defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(last);

    // Tab from last wraps back to first
    const tabEvt = dispatchTab(false);
    expect(tabEvt.defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(first);

    // Modified Tab (Ctrl+Tab) is ignored by the trap
    const ctrlTabEvt = dispatchTab(false, { ctrlKey: true });
    expect(ctrlTabEvt.defaultPrevented).toBe(false);
  });

  it("sets tabindex=-1 and focuses container when dialog has zero focusable descendants", () => {
    const mounted = mountComponent(
      <TestDialog open>
        <p>Informational body only</p>
        <button type="button" disabled>
          Disabled action
        </button>
      </TestDialog>
    );

    const dialog = mounted.container.querySelector<HTMLDivElement>('[data-testid="dialog"]')!;
    expect(dialog.getAttribute("tabindex")).toBe("-1");
    expect(document.activeElement).toBe(dialog);

    // Tabbing inside a zero-focusable dialog keeps focus pinned on the container
    const tabEvt = dispatchTab(false);
    expect(tabEvt.defaultPrevented).toBe(true);
    expect(document.activeElement).toBe(dialog);
  });

  it("dispatches nrc:close-craft-popovers on open and focuses initialFocusRef when provided", () => {
    const onClosePopovers = vi.fn();
    window.addEventListener("nrc:close-craft-popovers", onClosePopovers);

    try {
      const mounted = mountComponent(
        <TestDialog open useInitialFocus>
          <button type="button" id="secondary-btn">
            Secondary
          </button>
        </TestDialog>
      );

      expect(onClosePopovers).toHaveBeenCalledTimes(1);
      const initialBtn = mounted.container.querySelector('[data-testid="initial-target"]');
      expect(document.activeElement).toBe(initialBtn);
    } finally {
      window.removeEventListener("nrc:close-craft-popovers", onClosePopovers);
    }
  });

  it("restores focus to the opener element when the dialog closes or unmounts", () => {
    const opener = document.createElement("button");
    opener.textContent = "Open Dialog";
    document.body.appendChild(opener);
    opener.focus();
    expect(document.activeElement).toBe(opener);

    try {
      const mounted = mountComponent(
        <TestDialog open>
          <button type="button" id="inside-btn">
            Inside
          </button>
        </TestDialog>
      );

      expect(document.activeElement?.id).toBe("inside-btn");

      mounted.rerender(
        <TestDialog open={false}>
          <button type="button" id="inside-btn">
            Inside
          </button>
        </TestDialog>
      );

      expect(document.activeElement).toBe(opener);
    } finally {
      opener.remove();
    }
  });

  it("hands off focus trapping across nested dialogs via activeTrapStack", () => {
    function NestedHost({ openSecond }: { openSecond: boolean }) {
      const firstRef = useRef<HTMLDivElement>(null);
      const secondRef = useRef<HTMLDivElement>(null);
      useDialogFocusTrap(true, firstRef);
      useDialogFocusTrap(openSecond, secondRef);

      return (
        <div>
          <div ref={firstRef} role="dialog" data-testid="first-dialog">
            <button type="button" id="d1-first">
              D1 First
            </button>
            <button type="button" id="d1-trigger">
              D1 Trigger
            </button>
          </div>
          {openSecond && (
            <div ref={secondRef} role="dialog" data-testid="second-dialog">
              <button type="button" id="d2-first">
                D2 First
              </button>
              <button type="button" id="d2-last">
                D2 Last
              </button>
            </div>
          )}
        </div>
      );
    }

    const mounted = mountComponent(<NestedHost openSecond={false} />);
    const d1Trigger = mounted.container.querySelector<HTMLButtonElement>("#d1-trigger")!;
    d1Trigger.focus();
    expect(document.activeElement).toBe(d1Trigger);

    // Open second modal: trap switches to second modal
    mounted.rerender(<NestedHost openSecond />);
    const d2First = mounted.container.querySelector<HTMLButtonElement>("#d2-first")!;
    const d2Last = mounted.container.querySelector<HTMLButtonElement>("#d2-last")!;
    expect(document.activeElement).toBe(d2First);

    // Shift+Tab wraps inside second modal only (does not escape to first modal)
    dispatchTab(true);
    expect(document.activeElement).toBe(d2Last);
    dispatchTab(false);
    expect(document.activeElement).toBe(d2First);

    // Close second modal: focus returns to the saved trigger inside first modal,
    // and Tab wrapping works again on the first modal.
    mounted.rerender(<NestedHost openSecond={false} />);
    expect(document.activeElement).toBe(d1Trigger);

    dispatchTab(false);
    expect(document.activeElement?.id).toBe("d1-first");
  });

  it("falls back to focusing the underlying dialog when savedFocus was outside it", () => {
    const outsideBtn = document.createElement("button");
    outsideBtn.textContent = "Outside";
    document.body.appendChild(outsideBtn);

    function NestedHost({ openSecond }: { openSecond: boolean }) {
      const firstRef = useRef<HTMLDivElement>(null);
      const secondRef = useRef<HTMLDivElement>(null);
      useDialogFocusTrap(true, firstRef);
      useDialogFocusTrap(openSecond, secondRef);

      return (
        <div>
          <div ref={firstRef} role="dialog">
            <button type="button" id="base-first">
              Base First
            </button>
          </div>
          {openSecond && (
            <div ref={secondRef} role="dialog">
              <button type="button" id="top-first">
                Top First
              </button>
            </div>
          )}
        </div>
      );
    }

    try {
      const mounted = mountComponent(<NestedHost openSecond={false} />);
      // Move focus outside the first dialog before opening the second dialog
      outsideBtn.focus();
      mounted.rerender(<NestedHost openSecond />);
      expect(document.activeElement?.id).toBe("top-first");

      // Closing the top dialog restores focus inside the remaining top dialog
      mounted.rerender(<NestedHost openSecond={false} />);
      expect(document.activeElement?.id).toBe("base-first");
    } finally {
      outsideBtn.remove();
    }
  });
});
