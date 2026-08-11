namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

internal static class QuestBoardMapNavigationCss
{
    internal const string Value = """
.qbMapNav {
  width: 100%;
  display: grid;
  gap: 10px;
  min-width: 0;
  padding-top: 4px;
}
.qbMapNavGroup {
  min-width: 0;
  display: grid;
  gap: 6px;
}
.qbMapNavHeading {
  display: flex;
  align-items: baseline;
  gap: 8px;
  color: #e2e8f0;
  font-size: 12px;
  font-weight: 700;
  letter-spacing: 0.035em;
  text-transform: uppercase;
}
.qbMapNavHint {
  color: #7f8a9d;
  font-size: 10px;
  font-weight: 500;
  letter-spacing: normal;
  text-transform: none;
}
.qbMapActivityRail {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
  align-items: center;
}
.qbMapActivityChip {
  min-height: 28px;
  box-sizing: border-box;
  display: inline-flex;
  align-items: center;
  gap: 7px;
  padding: 5px 7px 5px 10px;
  border: 1px solid #2a3342;
  border-radius: 999px;
  background: #0f131b;
  color: #dbe4f0;
  font-size: 12px;
  line-height: 1;
  text-decoration: none;
  white-space: nowrap;
}
.qbMapActivityChip:hover {
  border-color: #526178;
  background: #151b26;
  text-decoration: none;
}
.qbMapActivityChip.is-diagnostic {
  border-style: dashed;
  color: #b6c0cf;
}
.qbMapActivityChip.active {
  border-color: #3b82f6;
  background: #172554;
  color: #eff6ff;
  box-shadow: 0 0 0 1px rgb(59 130 246 / 0.35) inset;
}
.qbMapFilterCount {
  min-width: 18px;
  height: 18px;
  box-sizing: border-box;
  display: inline-grid;
  place-items: center;
  padding: 0 5px;
  border: 1px solid #344155;
  border-radius: 999px;
  background: #18202d;
  color: #aebbd0;
  font-size: 10px;
  font-weight: 700;
  font-variant-numeric: tabular-nums;
}
.qbMapActivityChip.active .qbMapFilterCount {
  border-color: #3b82f6;
  background: #1e3a8a;
  color: #dbeafe;
}
.qbMapLocationRail {
  min-width: 0;
  display: grid;
  grid-auto-flow: column;
  grid-auto-columns: minmax(138px, 168px);
  gap: 8px;
  overflow-x: auto;
  overscroll-behavior-inline: contain;
  padding: 0 0 5px;
  scrollbar-gutter: stable;
  scroll-snap-type: inline proximity;
}
.qbMapLocationCard {
  position: relative;
  min-width: 0;
  height: 58px;
  overflow: hidden;
  box-sizing: border-box;
  border: 1px solid #2d3748;
  border-radius: 9px;
  background: #0b0f16;
  color: #f8fafc;
  text-decoration: none;
  isolation: isolate;
  scroll-snap-align: start;
}
.qbMapLocationCard:hover {
  border-color: #64748b;
  text-decoration: none;
}
.qbMapLocationCard.active {
  border-color: #60a5fa;
  box-shadow: 0 0 0 1px #3b82f6 inset;
}
.qbMapLocationImage,
.qbMapLocationShade {
  position: absolute;
  inset: 0;
  width: 100%;
  height: 100%;
}
.qbMapLocationImage {
  z-index: -2;
  display: block;
  object-fit: cover;
  filter: saturate(0.8) brightness(0.72);
}
.qbMapLocationShade {
  z-index: -1;
  background: linear-gradient(90deg, rgb(5 9 15 / 0.88) 0%, rgb(5 9 15 / 0.52) 68%, rgb(5 9 15 / 0.25) 100%);
}
.qbMapLocationCard:hover .qbMapLocationImage,
.qbMapLocationCard.active .qbMapLocationImage {
  filter: saturate(1) brightness(0.85);
}
.qbMapLocationCard.is-fallback .qbMapLocationImage {
  object-fit: cover;
  opacity: 0.82;
}
.qbMapLocationLabel {
  position: absolute;
  inset: auto 32px 7px 9px;
  overflow: hidden;
  color: #f8fafc;
  font-size: 12px;
  font-weight: 700;
  line-height: 1.15;
  text-overflow: ellipsis;
  text-shadow: 0 1px 3px #000;
  white-space: nowrap;
}
.qbMapLocationCount {
  position: absolute;
  top: 6px;
  right: 6px;
  border-color: rgb(148 163 184 / 0.55);
  background: rgb(9 14 23 / 0.82);
  color: #f1f5f9;
}
.qbMapLocationCard.active .qbMapLocationCount {
  border-color: #60a5fa;
  background: rgb(30 58 138 / 0.9);
  color: #eff6ff;
}
.qbMapActivityChip:focus-visible,
.qbMapLocationCard:focus-visible {
  outline: 2px solid #93c5fd;
  outline-offset: 2px;
}

@media (max-width: 900px) {
  .qbMapNavHint { display: none; }
  .qbMapActivityRail { flex-wrap: nowrap; overflow-x: auto; padding-bottom: 4px; }
  .qbMapLocationRail { grid-auto-columns: minmax(128px, 42vw); }
}

@media (prefers-reduced-motion: reduce) {
  .qbMapLocationRail { scroll-snap-type: none; }
}
""";
}
