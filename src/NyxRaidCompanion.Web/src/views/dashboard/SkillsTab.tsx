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
import { clampPercent } from "./dashboardUtils";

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
      <div class="nrc-empty-state">
        <strong>{t("dashboard.noSkills")}</strong>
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
    <div class="nrc-split-shell nrc-skills-split">
      <div class="nrc-list-pane">
        <div class="nrc-panel-head">
          {t("dashboard.skillsHeading", { count: filteredSkills.length })}
        </div>
        <div class="nrc-filter-bar">
          <div class="nrc-filter-toggles">
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={hideMet}
                onChange={(e) => setHideMet(e.currentTarget.checked)}
              />
              <span>{t("dashboard.skillsHideMet")}</span>
            </label>
            <label class="nrc-toggle-chip">
              <input
                type="checkbox"
                checked={activeAvailableOnly}
                onChange={(e) => setActiveAvailableOnly(e.currentTarget.checked)}
              />
              <span>{t("dashboard.skillsActiveAvailableOnly")}</span>
            </label>
            {(!hideMet || activeAvailableOnly) && (
              <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                {t("dashboard.skillsResetFilters")}
              </button>
            )}
          </div>
        </div>
        <div class="nrc-quest-list-scroll">
          {filteredSkills.length === 0 ? (
            <div class="nrc-empty-state">
              <strong>{t("dashboard.skillsEmptyFiltered")}</strong>
              <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                {t("dashboard.skillsResetFilters")}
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
                  class={`nrc-quest-row ${active ? "is-active" : ""}`}
                  onClick={() => setSelectedSkillId(g.skillId)}
                >
                  <div class="nrc-quest-row-top">
                    <span class="nrc-quest-row-title">{g.skillName}</span>
                    <span class="nrc-mono nrc-text-xs">
                      {g.isElite
                        ? t("dashboard.elite")
                        : t("common.levelShort", { level: g.currentLevel })}
                    </span>
                  </div>
                  <div class="nrc-progress-track is-thin">
                    <div class="nrc-progress-fill" style={{ width: `${pct}%` }} />
                  </div>
                  <div class="nrc-quest-row-meta nrc-text-xs nrc-text-muted">
                    <span>
                      {t("dashboard.questRequirementsCount", {
                        count: visibleRequirements.length,
                      })}
                    </span>
                    {maxReq > 0 && (
                      <span class="nrc-mono">{t("dashboard.maxReqLv", { level: maxReq })}</span>
                    )}
                  </div>
                </button>
              );
            })
          )}
        </div>
      </div>

      <div class="nrc-detail-pane">
        {!activeEntry ? (
          <div class="nrc-empty-state">
            <strong>{t("dashboard.skillsEmptyFiltered")}</strong>
            <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
              {t("dashboard.skillsResetFilters")}
            </button>
          </div>
        ) : (
          <div class="nrc-detail-pane-scroll">
            <div class="nrc-detail-hero">
              <div class="nrc-quest-row-top">
                <h3 class="nrc-detail-title">{activeEntry.group.skillName}</h3>
                <span class="nrc-tag">
                  {activeEntry.group.isElite
                    ? t("dashboard.elite")
                    : t("common.levelFull", { level: activeEntry.group.currentLevel })}
                </span>
              </div>
              <div class="nrc-item-stats-grid">
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.currentLevel")}</span>
                  <strong class="nrc-mono">{activeEntry.group.currentLevel}</strong>
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.totalXp")}</span>
                  <strong class="nrc-mono">
                    {formatNumber(activeEntry.group.currentXp, locale)}
                  </strong>
                </div>
                <div class="nrc-kpi-mini">
                  <span>{t("dashboard.nextLevelXp")}</span>
                  <strong class="nrc-mono">
                    {activeEntry.group.isElite
                      ? t("dashboard.elite")
                      : formatNumber(activeEntry.group.nextLevelXp, locale)}
                  </strong>
                </div>
              </div>
            </div>

            {activeEntry.visibleRequirements.length === 0 ? (
              <div class="nrc-empty-state">
                <strong>{t("dashboard.skillsEmptyFiltered")}</strong>
                <button type="button" class="nrc-btn nrc-btn-xs" onClick={resetFilters}>
                  {t("dashboard.skillsResetFilters")}
                </button>
              </div>
            ) : (
              <div class="nrc-table-wrap">
                <table class="nrc-table">
                  <thead>
                    <tr>
                      <th>{t("catalog.colQuest")}</th>
                      <th>{t("catalog.colTrader")}</th>
                      <th>{t("dashboard.colRequiredLevel")}</th>
                      <th>{t("catalog.colStatus")}</th>
                      <th>{t("dashboard.colXpProgress")}</th>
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
                              class="nrc-link-btn"
                              onClick={() => appStore.openQuestDrawer(req.questId)}
                            >
                              {req.questTitle}
                            </button>
                          </td>
                          <td>{req.traderName}</td>
                          <td class="nrc-mono">
                            {t("common.levelShort", { level: req.requiredLevel })}
                          </td>
                          <td>
                            <QuestStatusBadge status={status} compact />
                          </td>
                          <td>
                            <div class="nrc-quest-row-progress">
                              <div class="nrc-progress-track is-thin">
                                <div
                                  class={`nrc-progress-fill ${pct >= 100 ? "is-complete" : ""}`}
                                  style={{ width: `${pct}%` }}
                                />
                              </div>
                              <span class="nrc-mono nrc-text-xs">{pct}%</span>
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
