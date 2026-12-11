import type { JSX } from "preact";
import { useEffect, useMemo, useState } from "preact/hooks";
import { QuestStatusBadge } from "../../components/StatusViews";
import {
  getQuestStatus,
  isQuestActiveStatus,
  isQuestAvailableStatus,
  type LiveStatusMaps,
} from "../../domain/questIndex";
import { formatNumber, type Translator } from "../../i18n";
import { appStore } from "../../state/store";
import type { SkillProgressGroupDto, SkillRequirementProgressDto } from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface SkillsTabProps {
  skillGroups: readonly SkillProgressGroupDto[];
  statusMaps: LiveStatusMaps;
  locale: string;
  t: Translator;
}

function isSkillRequirementMet(
  skill: SkillProgressGroupDto,
  req: SkillRequirementProgressDto
): boolean {
  if (skill.currentLevel >= req.requiredLevel) {
    return true;
  }
  if (req.requiredTotalXp > 0 && skill.currentXp >= req.requiredTotalXp) {
    return true;
  }
  return false;
}

export function SkillsTab({ skillGroups, statusMaps, locale, t }: SkillsTabProps): JSX.Element {
  const [selectedSkillId, setSelectedSkillId] = useState<string | null>(null);
  const [hideMet, setHideMet] = useState(true);
  const [activeAvailableOnly, setActiveAvailableOnly] = useState(false);

  const filteredSkills = useMemo(() => {
    return skillGroups
      .map((group) => {
        const visibleRequirements = group.requirements.filter((req) => {
          if (hideMet && isSkillRequirementMet(group, req)) {
            return false;
          }
          if (activeAvailableOnly) {
            const st = getQuestStatus(req.questId, statusMaps);
            if (!isQuestActiveStatus(st) && !isQuestAvailableStatus(st)) {
              return false;
            }
          }
          return true;
        });
        return { group, visibleRequirements };
      })
      .filter((entry) => entry.visibleRequirements.length > 0);
  }, [skillGroups, hideMet, activeAvailableOnly, statusMaps]);

  useEffect(() => {
    if (selectedSkillId && filteredSkills.some((g) => g.group.skillId === selectedSkillId)) {
      return;
    }
    setSelectedSkillId(filteredSkills[0]?.group.skillId ?? null);
  }, [filteredSkills, selectedSkillId]);

  const activeEntry =
    filteredSkills.find((g) => g.group.skillId === selectedSkillId) ?? filteredSkills[0] ?? null;

  if (skillGroups.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noSkills")}</strong>
      </div>
    );
  }

  const resetFilters = () => {
    setHideMet(false);
    setActiveAvailableOnly(false);
  };

  const levelPercent = (g: SkillProgressGroupDto) => {
    if (g.isElite) return 100;
    const span = Math.max(1, g.nextLevelXp - g.currentLevelStartXp);
    return clampPercent(g.currentXp - g.currentLevelStartXp, span);
  };

  return (
    <div class="nqt-split-shell nqt-skills-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">
          {t("progress.skillsHeading", { count: filteredSkills.length })}
        </div>
        <div class="nqt-filter-bar">
          <div class="nqt-filter-toggles">
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={hideMet}
                onChange={(e) => setHideMet(e.currentTarget.checked)}
              />
              <span>{t("progress.skillsHideMet")}</span>
            </label>
            <label class="nqt-toggle-chip">
              <input
                type="checkbox"
                checked={activeAvailableOnly}
                onChange={(e) => setActiveAvailableOnly(e.currentTarget.checked)}
              />
              <span>{t("progress.skillsActiveAvailableOnly")}</span>
            </label>
            {(!hideMet || activeAvailableOnly) && (
              <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
                {t("progress.skillsResetFilters")}
              </button>
            )}
          </div>
        </div>
        <div class="nqt-quest-list-scroll">
          {filteredSkills.length === 0 ? (
            <div class="nqt-empty-state">
              <strong>{t("progress.skillsEmptyFiltered")}</strong>
              <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
                {t("progress.skillsResetFilters")}
              </button>
            </div>
          ) : (
            filteredSkills.map(({ group: g, visibleRequirements }) => {
              const pct = levelPercent(g);
              const maxReq = visibleRequirements.reduce(
                (mx, r) => Math.max(mx, r.requiredLevel),
                0
              );
              const active = g.skillId === activeEntry?.group.skillId;
              return (
                <button
                  key={g.skillId}
                  type="button"
                  aria-pressed={active}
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
                        count: visibleRequirements.length,
                      })}
                    </span>
                    {maxReq > 0 && (
                      <span class="nqt-mono">{t("progress.maxReqLv", { level: maxReq })}</span>
                    )}
                  </div>
                </button>
              );
            })
          )}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {!activeEntry ? (
          <div class="nqt-empty-state">
            <strong>{t("progress.skillsEmptyFiltered")}</strong>
            <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
              {t("progress.skillsResetFilters")}
            </button>
          </div>
        ) : (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeEntry.group.skillName}</h3>
                <span class="nqt-tag">
                  {activeEntry.group.isElite
                    ? t("progress.elite")
                    : t("common.levelFull", { level: activeEntry.group.currentLevel })}
                </span>
              </div>
              <div class="nqt-item-stats-grid">
                <div class="nqt-kpi-mini">
                  <span>{t("progress.currentLevel")}</span>
                  <strong class="nqt-mono">{activeEntry.group.currentLevel}</strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.totalXp")}</span>
                  <strong class="nqt-mono">
                    {formatNumber(activeEntry.group.currentXp, locale)}
                  </strong>
                </div>
                <div class="nqt-kpi-mini">
                  <span>{t("progress.nextLevelXp")}</span>
                  <strong class="nqt-mono">
                    {activeEntry.group.isElite
                      ? t("progress.elite")
                      : formatNumber(activeEntry.group.nextLevelXp, locale)}
                  </strong>
                </div>
              </div>
            </div>

            {activeEntry.visibleRequirements.length === 0 ? (
              <div class="nqt-empty-state">
                <strong>{t("progress.skillsEmptyFiltered")}</strong>
                <button type="button" class="nqt-btn nqt-btn-xs" onClick={resetFilters}>
                  {t("progress.skillsResetFilters")}
                </button>
              </div>
            ) : (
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
                    {activeEntry.visibleRequirements.map((req, idx) => {
                      const status = getQuestStatus(req.questId, statusMaps);
                      const pct = clampPercent(
                        activeEntry.group.currentXp,
                        req.requiredTotalXp,
                        100
                      );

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
            )}
          </div>
        )}
      </div>
    </div>
  );
}
