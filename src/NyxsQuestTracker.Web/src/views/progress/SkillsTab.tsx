import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import { QuestStatusBadge } from "../../components/StatusViews";
import { getQuestStatus, type LiveStatusMaps } from "../../domain/questIndex";
import { formatNumber, type Translator } from "../../i18n";
import { appStore } from "../../state/store";
import type { SkillProgressGroupDto } from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface SkillsTabProps {
  skillGroups: readonly SkillProgressGroupDto[];
  statusMaps: LiveStatusMaps;
  locale: string;
  t: Translator;
}

export function SkillsTab({ skillGroups, statusMaps, locale, t }: SkillsTabProps): JSX.Element {
  const [selectedSkillId, setSelectedSkillId] = useState<string | null>(null);

  useEffect(() => {
    if (selectedSkillId && skillGroups.some((g) => g.skillId === selectedSkillId)) {
      return;
    }
    setSelectedSkillId(skillGroups[0]?.skillId ?? null);
  }, [skillGroups, selectedSkillId]);

  const activeSkill =
    skillGroups.find((g) => g.skillId === selectedSkillId) ?? skillGroups[0] ?? null;

  if (skillGroups.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noSkills")}</strong>
      </div>
    );
  }

  const levelPercent = (g: SkillProgressGroupDto) => {
    if (g.isElite) return 100;
    const span = Math.max(1, g.nextLevelXp - g.currentLevelStartXp);
    return clampPercent(g.currentXp - g.currentLevelStartXp, span);
  };

  return (
    <div class="nqt-split-shell nqt-skills-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">
          {t("progress.skillsHeading", { count: skillGroups.length })}
        </div>
        <div class="nqt-quest-list-scroll">
          {skillGroups.map((g) => {
            const pct = levelPercent(g);
            const maxReq = g.requirements.reduce((mx, r) => Math.max(mx, r.requiredLevel), 0);
            const active = g.skillId === activeSkill?.skillId;
            return (
              <button
                key={g.skillId}
                type="button"
                class={`nqt-quest-row ${active ? "is-active" : ""}`}
                onClick={() => setSelectedSkillId(g.skillId)}
              >
                <div class="nqt-quest-row-top">
                  <span class="nqt-quest-row-title">{g.skillName}</span>
                  <span class="nqt-mono nqt-text-xs">
                    {g.isElite
                      ? t("progress.elite")
                      : t("common.levelShort", { level: g.currentLevel })}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div class="nqt-progress-fill" style={{ width: `${pct}%` }} />
                </div>
                <div class="nqt-quest-row-meta nqt-text-xs nqt-text-muted">
                  <span>
                    {t("progress.questRequirementsCount", {
                      count: g.requirements.length,
                    })}
                  </span>
                  {maxReq > 0 && (
                    <span class="nqt-mono">{t("progress.maxReqLv", { level: maxReq })}</span>
                  )}
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeSkill && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeSkill.skillName}</h3>
                <span class="nqt-tag">
                  {activeSkill.isElite
                    ? t("progress.elite")
                    : t("common.levelFull", { level: activeSkill.currentLevel })}
                </span>
              </div>
              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>{t("progress.currentLevel")}</span>
                  <strong class="nqt-mono">{activeSkill.currentLevel}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.totalXp")}</span>
                  <strong class="nqt-mono">{formatNumber(activeSkill.currentXp, locale)}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.nextLevelXp")}</span>
                  <strong class="nqt-mono">
                    {activeSkill.isElite
                      ? t("progress.elite")
                      : formatNumber(activeSkill.nextLevelXp, locale)}
                  </strong>
                </div>
              </div>
            </div>

            <div class="nqt-table-wrap">
              <table class="nqt-table">
                <thead>
                  <tr>
                    <th>{t("catalog.colQuest")}</th>
                    <th>{t("catalog.colTrader")}</th>
                    <th>{t("progress.colRequiredLevel")}</th>
                    <th>{t("catalog.colStatus")}</th>
                    <th>{t("progress.colXpProgress")}</th>
                  </tr>
                </thead>
                <tbody>
                  {activeSkill.requirements.map((req, idx) => {
                    const status = getQuestStatus(req.questId, statusMaps);
                    const pct = clampPercent(activeSkill.currentXp, req.requiredTotalXp, 100);

                    return (
                      <tr key={`${req.questId}-${idx}`}>
                        <td>
                          <button
                            type="button"
                            class="nqt-link-btn"
                            onClick={() => appStore.openQuestDrawer(req.questId)}
                          >
                            {req.questTitle}
                          </button>
                        </td>
                        <td>{req.traderName}</td>
                        <td class="nqt-mono">
                          {t("common.levelShort", { level: req.requiredLevel })}
                        </td>
                        <td>
                          <QuestStatusBadge status={status} compact />
                        </td>
                        <td>
                          <div class="nqt-quest-row-progress">
                            <div class="nqt-progress-track is-thin">
                              <div
                                class={`nqt-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                                style={{ width: `${pct}%` }}
                              />
                            </div>
                            <span class="nqt-mono nqt-text-xs">{pct}%</span>
                          </div>
                        </td>
                      </tr>
                    );
                  })}
                </tbody>
              </table>
            </div>
          </div>
        )}
      </div>
    </div>
  );
}
