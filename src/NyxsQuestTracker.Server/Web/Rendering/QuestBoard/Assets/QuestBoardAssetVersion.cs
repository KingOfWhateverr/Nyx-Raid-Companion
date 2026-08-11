using System;
using System.Security.Cryptography;
using System.Text;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets.Js;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;

internal static class QuestBoardAssetVersion
{
    public static string Query { get; } = "?v=" + Compute();

    private static string Compute()
    {
        var combined = string.Concat(
            QuestBoardPageCss.Css,
            QuestBoardPreferenceScript.Value,
            QuestBoardHeaderOffsetScript.Value,
            QuestBoardItemsAllocationScript.Value,
            QuestBoardLiveStateScript.Value,
            QuestBoardSettingsScript.Value,
            QuestBoardGraphScript.Value);

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(combined));
        return Convert.ToHexString(hash.AsSpan(0, 8)).ToLowerInvariant();
    }
}
