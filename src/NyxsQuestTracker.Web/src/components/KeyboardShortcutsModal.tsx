import type { JSX } from "preact";
import { useEffect, useRef } from "preact/hooks";
import type { Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { IconClose } from "./Icons";

interface KeyboardShortcutsModalProps {
  open: boolean;
  onClose: () => void;
}

export interface ShortcutRowSpec {
  id: string;
  keys: string[];
  label: string;
}

export interface ShortcutGroupSpec {
  id: string;
  heading: string;
  rows: ShortcutRowSpec[];
}

export function buildKeyboardShortcutGroups(t: Translator): ShortcutGroupSpec[] {
  return [
    {
      id: "global",
      heading: t("shortcuts.groupGlobal"),
      rows: [
        { id: "open-search", keys: ["Ctrl+K", "/"], label: t("shortcuts.openSearch") },
        { id: "toggle-shortcuts", keys: ["?"], label: t("shortcuts.toggleShortcuts") },
        { id: "close-overlay", keys: ["Esc"], label: t("shortcuts.closeOverlay") },
      ],
    },
    {
      id: "search",
      heading: t("shortcuts.groupSearch"),
      rows: [
        { id: "search-nav", keys: ["↑", "↓"], label: t("shortcuts.searchNav") },
        { id: "search-open", keys: ["Enter"], label: t("shortcuts.searchOpen") },
        { id: "search-focus", keys: ["Shift+Enter"], label: t("shortcuts.searchFocusPath") },
      ],
    },
    {
      id: "tree",
      heading: t("shortcuts.groupTree"),
      rows: [
        {
          id: "tree-zoom",
          keys: ["+", "-", t("shortcuts.scrollKey")],
          label: t("shortcuts.treeZoom"),
        },
        { id: "tree-fit", keys: ["F"], label: t("shortcuts.treeFit") },
        { id: "tree-center", keys: ["C"], label: t("shortcuts.treeCenter") },
        { id: "tree-pan", keys: [t("shortcuts.dragKey")], label: t("shortcuts.treePan") },
      ],
    },
  ];
}

export function KeyboardShortcutsModal({
  open,
  onClose,
}: KeyboardShortcutsModalProps): JSX.Element | null {
  const { t } = useTranslation();
  const closeBtnRef = useRef<HTMLButtonElement>(null);
  const prevFocusedRef = useRef<HTMLElement | null>(null);
  const wasOpenRef = useRef(false);

  useEffect(() => {
    if (open && !wasOpenRef.current) {
      wasOpenRef.current = true;
      prevFocusedRef.current =
        document.activeElement instanceof HTMLElement ? document.activeElement : null;
      const timer = window.setTimeout(() => closeBtnRef.current?.focus(), 10);
      return () => window.clearTimeout(timer);
    }
    if (!open && wasOpenRef.current) {
      wasOpenRef.current = false;
      const prev = prevFocusedRef.current;
      prevFocusedRef.current = null;
      if (prev?.isConnected) {
        window.setTimeout(() => {
          const drawerEl = document.querySelector(".nqt-drawer-backdrop");
          if (prev.isConnected && (!drawerEl || drawerEl.contains(prev))) {
            prev.focus();
          }
        }, 0);
      }
    }
  }, [open]);

  useEffect(() => {
    if (!open) return;
    const onWindowKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        e.stopImmediatePropagation?.();
        onClose();
      }
    };
    window.addEventListener("keydown", onWindowKeyDown, true);
    return () => window.removeEventListener("keydown", onWindowKeyDown, true);
  }, [open, onClose]);

  if (!open) return null;

  const groups = buildKeyboardShortcutGroups(t);

  return (
    <div
      class="nqt-modal-backdrop"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          onClose();
        }
      }}
      onKeyDown={(e) => {
        if (e.key === "Escape") {
          e.preventDefault();
          e.stopPropagation();
          onClose();
        }
      }}
      role="dialog"
      aria-modal="true"
      aria-label={t("shortcuts.dialogAria")}
    >
      <div class="nqt-shortcuts-modal">
        <div class="nqt-shortcuts-head">
          <strong>{t("shortcuts.title")}</strong>
          <button
            ref={closeBtnRef}
            type="button"
            class="nqt-icon-btn"
            onClick={onClose}
            aria-label={t("shortcuts.closeAria")}
            title={t("detail.closeTitle")}
          >
            <IconClose size={15} />
          </button>
        </div>

        <div class="nqt-shortcuts-body">
          {groups.map((group) => (
            <section key={group.id} class="nqt-shortcuts-group">
              <h4 class="nqt-section-heading">{group.heading}</h4>
              <div class="nqt-shortcuts-list">
                {group.rows.map((row) => (
                  <div key={row.id} class="nqt-shortcut-row">
                    <span class="nqt-text-secondary">{row.label}</span>
                    <span class="nqt-shortcut-keys">
                      {row.keys.map((keyLabel) => (
                        <kbd key={`${row.id}-${keyLabel}`} class="nqt-kbd">
                          {keyLabel}
                        </kbd>
                      ))}
                    </span>
                  </div>
                ))}
              </div>
            </section>
          ))}
        </div>
      </div>
    </div>
  );
}
