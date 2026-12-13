import type { JSX } from "preact";
import { useEffect } from "preact/hooks";
import type { BuiltTaskIndex, LiveStatusMaps } from "../domain/taskIndex";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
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
      <aside class="nrc-drawer">
        <div class="nrc-drawer-topbar">
          <span class="nrc-drawer-kicker">{t("detail.kicker")}</span>
          <button
            type="button"
            class="nrc-icon-btn"
            onClick={() => appStore.closeTaskDrawer()}
            aria-label={t("detail.closeAria")}
            title={t("detail.closeTitle")}
          >
            <IconClose size={16} />
          </button>
        </div>
        <div class="nrc-drawer-scroll">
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
