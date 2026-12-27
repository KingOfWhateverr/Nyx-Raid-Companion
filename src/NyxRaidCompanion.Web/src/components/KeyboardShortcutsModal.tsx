import type { JSX } from "preact";
import { useEffect, useRef } from "preact/hooks";
import type { Translator } from "../i18n";
import { useTranslation } from "../i18n/useTranslation";
import { useDialogFocusTrap } from "./focusTrap";
import { IconClose } from "./Icons";

interface KeyboardShortcutsModalProps {
  open: boolean;
  hasStory?: boolean;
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

export function buildKeyboardShortcutGroups(t: Translator, hasStory = true): ShortcutGroupSpec[] {
  const viewRows: ShortcutRowSpec[] = hasStory
    ? [
        { id: "view-raid-prep", keys: ["1"], label: t("topbar.navRaidPrep") },
        { id: "view-story", keys: ["2"], label: t("topbar.navStory") },
        { id: "view-tasks", keys: ["3"], label: t("topbar.navTasks") },
        { id: "view-tree", keys: ["4"], label: t("topbar.navTree") },
        { id: "view-stash", keys: ["5"], label: t("topbar.navStashHideout") },
        { id: "view-dossier", keys: ["6"], label: t("topbar.navDossier") },
        { id: "view-settings", keys: ["7"], label: t("topbar.navSettings") },
      ]
    : [
        { id: "view-raid-prep", keys: ["1"], label: t("topbar.navRaidPrep") },
        { id: "view-tasks", keys: ["2"], label: t("topbar.navTasks") },
        { id: "view-tree", keys: ["3"], label: t("topbar.navTree") },
        { id: "view-stash", keys: ["4"], label: t("topbar.navStashHideout") },
        { id: "view-dossier", keys: ["5"], label: t("topbar.navDossier") },
        { id: "view-settings", keys: ["6"], label: t("topbar.navSettings") },
      ];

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
      id: "views",
      heading: t("topbar.navLabel"),
      rows: viewRows,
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
  hasStory = true,
  onClose,
}: KeyboardShortcutsModalProps): JSX.Element | null {
  const { t } = useTranslation();
  const modalRef = useRef<HTMLDivElement>(null);
  const closeBtnRef = useRef<HTMLButtonElement>(null);

  useDialogFocusTrap(open, modalRef, closeBtnRef);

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

  const groups = buildKeyboardShortcutGroups(t, hasStory);

  return (
    <div
      class="nrc-modal-backdrop nrc-shortcuts-backdrop"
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
      <div ref={modalRef} tabIndex={-1} class="nrc-shortcuts-modal">
        <div class="nrc-shortcuts-head">
          <strong>{t("shortcuts.title")}</strong>
          <button
            ref={closeBtnRef}
            type="button"
            class="nrc-icon-btn"
            onClick={onClose}
            aria-label={t("shortcuts.closeAria")}
            title={t("detail.closeTitle")}
          >
            <IconClose size={15} />
          </button>
        </div>

        <div class="nrc-shortcuts-body">
          {groups.map((group) => (
            <section key={group.id} class="nrc-shortcuts-group">
              <h4 class="nrc-section-heading">{group.heading}</h4>
              <div class="nrc-shortcuts-list">
                {group.rows.map((row) => (
                  <div key={row.id} class="nrc-shortcut-row">
                    <span class="nrc-text-secondary">{row.label}</span>
                    <span class="nrc-shortcut-keys">
                      {row.keys.map((keyLabel) => (
                        <kbd key={`${row.id}-${keyLabel}`} class="nrc-kbd">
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
