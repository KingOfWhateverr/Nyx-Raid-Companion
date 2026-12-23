import type { JSX } from "preact";
import { useEffect, useRef, useState } from "preact/hooks";
import { type BuiltTaskIndex, getTaskDisplayTitle, type LiveStatusMaps } from "../domain/taskIndex";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
import { useDialogFocusTrap } from "./focusTrap";
import { IconClose } from "./Icons";
import { TaskDetailContent } from "./TaskDetailContent";

interface TaskDetailDrawerProps {
  taskId: string | null;
  taskIndex: BuiltTaskIndex;
  statusMaps: LiveStatusMaps;
  suppressEscape?: boolean;
}

export function TaskDetailDrawer({
  taskId,
  taskIndex,
  statusMaps,
  suppressEscape = false,
}: TaskDetailDrawerProps): JSX.Element | null {
  const { t } = useTranslation();
  const task = taskId ? (taskIndex.taskById.get(taskId) ?? null) : null;
  const drawerRef = useRef<HTMLElement>(null);
  const closeBtnRef = useRef<HTMLButtonElement>(null);
  const scrollRef = useRef<HTMLDivElement>(null);
  const prevTaskIdRef = useRef<string | null>(null);
  const [showHeaderTitle, setShowHeaderTitle] = useState(false);

  useDialogFocusTrap(Boolean(task), drawerRef, closeBtnRef);

  useEffect(() => {
    const currentId = task?.taskId ?? null;
    const prevId = prevTaskIdRef.current;
    prevTaskIdRef.current = currentId;
    setShowHeaderTitle(false);
    if (!currentId) {
      return;
    }
    if (scrollRef.current) {
      scrollRef.current.scrollTop = 0;
    }
    if (prevId !== null && prevId !== currentId) {
      const titleEl = drawerRef.current?.querySelector<HTMLElement>(".nrc-detail-title");
      titleEl?.focus();
    }
  }, [task?.taskId]);

  useEffect(() => {
    if (!task || suppressEscape) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        e.preventDefault();
        e.stopPropagation();
        appStore.closeTaskDrawer();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [task, suppressEscape]);

  if (!task) return null;

  return (
    <div
      class="nrc-drawer-backdrop"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          appStore.closeTaskDrawer();
        }
      }}
      onKeyDown={(e) => {
        if (e.key === "Escape" && !suppressEscape) {
          e.preventDefault();
          e.stopPropagation();
          appStore.closeTaskDrawer();
        }
      }}
      role="dialog"
      aria-modal="true"
      aria-label={t("detail.dialogAria")}
    >
      <aside ref={drawerRef} tabIndex={-1} class="nrc-drawer">
        <div class="nrc-drawer-topbar">
          <div class="nrc-drawer-topbar-lead">
            <span class="nrc-drawer-kicker">{t("detail.kicker")}</span>
            {showHeaderTitle && (
              <span class="nrc-drawer-title" title={getTaskDisplayTitle(task)}>
                {getTaskDisplayTitle(task)}
              </span>
            )}
          </div>
          <button
            ref={closeBtnRef}
            type="button"
            class="nrc-icon-btn"
            onClick={() => appStore.closeTaskDrawer()}
            aria-label={t("detail.closeAria")}
            title={t("detail.closeTitle")}
          >
            <IconClose size={16} />
          </button>
        </div>
        <div
          ref={scrollRef}
          class="nrc-drawer-scroll"
          onScroll={(e) => {
            const scrolled = e.currentTarget.scrollTop > 48;
            if (scrolled !== showHeaderTitle) {
              setShowHeaderTitle(scrolled);
            }
          }}
        >
          <TaskDetailContent
            task={task}
            taskIndex={taskIndex}
            statusMaps={statusMaps}
            onSelectTask={(nextId) => appStore.openTaskDrawer(nextId)}
          />
        </div>
      </aside>
    </div>
  );
}
