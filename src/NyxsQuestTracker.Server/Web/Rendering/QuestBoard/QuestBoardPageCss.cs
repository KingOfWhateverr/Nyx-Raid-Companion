using System;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Css;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardPageCss
{
    internal static string Css { get; } = string.Join(
        Environment.NewLine,
        [
            QuestBoardChromeCss.Value,
            QuestBoardMapNavigationCss.Value,
            QuestBoardGraphCss.Value,
            QuestBoardItemsPaneCss.Value,
            QuestBoardQuestPaneCss.Value,
            QuestBoardProgressQuestsCss.Value,
            QuestBoardResponsiveCss.Value,
            QuestBoardHideoutCss.Value,
            QuestBoardSettingsCss.Value,
            QuestBoardItemsProgressCss.Value,
            QuestBoardSkillsCss.Value,
            QuestBoardGunsmithCss.Value,
        ]);
}
