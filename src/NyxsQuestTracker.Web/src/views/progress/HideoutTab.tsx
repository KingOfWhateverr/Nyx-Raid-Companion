import type { JSX } from "preact";
import { useEffect, useState } from "preact/hooks";
import { formatNumber, type Translator } from "../../i18n";
import type { HideoutProgressResponseDto } from "../../types/api";
import { clampPercent } from "./progressUtils";

export interface HideoutTabProps {
  hideoutProgress: HideoutProgressResponseDto | null;
  locale: string;
  t: Translator;
}

export function HideoutTab({ hideoutProgress, locale, t }: HideoutTabProps): JSX.Element {
  const areas = hideoutProgress?.areas ?? [];
  const [selectedType, setSelectedType] = useState<number | null>(null);

  useEffect(() => {
    if (selectedType !== null && areas.some((a) => a.type === selectedType)) {
      return;
    }
    setSelectedType(areas[0]?.type ?? null);
  }, [areas, selectedType]);

  const activeArea = areas.find((a) => a.type === selectedType) ?? areas[0] ?? null;

  if (areas.length === 0) {
    return (
      <div class="nqt-empty-state">
        <strong>{t("progress.noHideout")}</strong>
      </div>
    );
  }

  return (
    <div class="nqt-split-shell nqt-hideout-split">
      <div class="nqt-list-pane">
        <div class="nqt-panel-head">{t("progress.hideoutStations", { count: areas.length })}</div>
        <div class="nqt-hideout-cards">
          {areas.map((area) => {
            const pct = clampPercent(area.progress01, 1);
            const active = area.type === activeArea?.type;
            return (
              <button
                key={area.type}
                type="button"
                class={`nqt-hideout-card ${active ? "is-active" : ""} ${area.isConstructing ? "is-constructing" : ""}`}
                onClick={() => setSelectedType(area.type)}
              >
                <div class="nqt-quest-row-top">
                  <strong>{area.name}</strong>
                  <span class="nqt-mono nqt-text-xs">
                    {t("common.levelShortRange", {
                      current: area.currentLevel,
                      max: area.maxLevel,
                    })}
                  </span>
                </div>
                <div class="nqt-progress-track is-thin">
                  <div
                    class={`nqt-progress-fill ${pct === 100 ? "is-complete" : ""}`}
                    style={{ width: `${pct}%` }}
                  />
                </div>
                <div class="nqt-text-xs nqt-text-muted">
                  {area.isConstructing
                    ? t("progress.constructing")
                    : t("progress.pctComplete", { pct })}
                </div>
              </button>
            );
          })}
        </div>
      </div>

      <div class="nqt-detail-pane">
        {activeArea && (
          <div class="nqt-detail-pane-scroll">
            <div class="nqt-detail-hero">
              <div class="nqt-quest-row-top">
                <h3 class="nqt-detail-title">{activeArea.name}</h3>
                <span class="nqt-tag">
                  {t("common.levelRange", {
                    current: activeArea.currentLevel,
                    max: activeArea.maxLevel,
                  })}
                </span>
              </div>
              {activeArea.currentStageDescription && (
                <p class="nqt-text-secondary nqt-text-sm">{activeArea.currentStageDescription}</p>
              )}
            </div>

            {(() => {
              const stages =
                activeArea.upcomingStages.length > 0
                  ? activeArea.upcomingStages
                  : activeArea.nextStage
                    ? [activeArea.nextStage]
                    : [];

              if (stages.length === 0) {
                return <p class="nqt-ok-text">{t("progress.maxStationLevel")}</p>;
              }

              return stages.map((stage) => (
                <section key={stage.level} class="nqt-detail-section">
                  <h4 class="nqt-section-heading">
                    {t("progress.levelUpgrade", { level: stage.level })}
                  </h4>
                  {stage.description && (
                    <p class="nqt-text-muted nqt-text-sm">{stage.description}</p>
                  )}
                  <div class="nqt-table-wrap">
                    <table class="nqt-table">
                      <thead>
                        <tr>
                          <th>{t("progress.colType")}</th>
                          <th>{t("progress.colRequirement")}</th>
                          <th>{t("progress.colProgress")}</th>
                          <th>{t("catalog.colStatus")}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {stage.requirements.map((req, idx) => (
                          <tr key={`${stage.level}-${req.kind}-${idx}`}>
                            <td>{req.kind}</td>
                            <td>
                              {req.display}
                              {req.requiresFoundInRaid && (
                                <span class="nqt-fir-badge"> {t("common.fir")}</span>
                              )}
                            </td>
                            <td class="nqt-mono">
                              {req.current !== null && req.required !== null
                                ? `${formatNumber(req.current, locale)} / ${formatNumber(req.required, locale)}`
                                : "—"}
                            </td>
                            <td>
                              <span
                                class={`nqt-status-badge is-compact ${req.isMet ? "is-complete" : "is-locked"}`}
                              >
                                {req.isMet ? t("progress.met") : t("progress.unmet")}
                              </span>
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>
                </section>
              ));
            })()}
          </div>
        )}
      </div>
    </div>
  );
}
