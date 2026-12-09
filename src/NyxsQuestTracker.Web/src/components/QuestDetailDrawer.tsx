import type { JSX } from "preact";
import { useEffect } from "preact/hooks";
import type { BuiltQuestIndex, LiveStatusMaps } from "../domain/questIndex";
import { useTranslation } from "../i18n/useTranslation";
import { appStore } from "../state/store";
import { IconClose } from "./Icons";
import { QuestDetailContent } from "./QuestDetailContent";

interface QuestDetailDrawerProps {
  questId: string | null;
  questIndex: BuiltQuestIndex;
  statusMaps: LiveStatusMaps;
}

export function QuestDetailDrawer({
  questId,
  questIndex,
  statusMaps,
}: QuestDetailDrawerProps): JSX.Element | null {
  const { t } = useTranslation();
  const quest = questId ? (questIndex.questById.get(questId) ?? null) : null;

  useEffect(() => {
    if (!quest) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === "Escape") {
        appStore.closeQuestDrawer();
      }
    };
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, [quest]);

  if (!quest) return null;

  return (
    <div
      class="nqt-drawer-backdrop"
      onClick={(e) => {
        if (e.target === e.currentTarget) {
          appStore.closeQuestDrawer();
        }
      }}
      onKeyDown={(e) => {
        if (e.key === "Escape") {
          appStore.closeQuestDrawer();
        }
      }}
      role="dialog"
      aria-modal="true"
      aria-label={t("detail.dialogAria")}
    >
      <aside class="nqt-drawer">
        <div class="nqt-drawer-topbar">
          <span class="nqt-drawer-kicker">{t("detail.kicker")}</span>
          <button
            type="button"
            class="nqt-icon-btn"
            onClick={() => appStore.closeQuestDrawer()}
            aria-label={t("detail.closeAria")}
            title={t("detail.closeTitle")}
          >
            <IconClose size={16} />
          </button>
        </div>
        <div class="nqt-drawer-scroll">
          <QuestDetailContent
            quest={quest}
            questIndex={questIndex}
            statusMaps={statusMaps}
            onSelectQuest={(nextId) => appStore.openQuestDrawer(nextId)}
          />
        </div>
      </aside>
    </div>
  );
}
