using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Models;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestBadgeBuilder
{
    internal static string RewardBadgeText(QuestRewardPresentationKind kind)
        => kind switch
        {
            QuestRewardPresentationKind.Item => "ITEM",
            QuestRewardPresentationKind.SpecialItem => "SPECIAL",
            QuestRewardPresentationKind.Achievement => "ACH",
            QuestRewardPresentationKind.CurrencyRoubles => "RUB",
            QuestRewardPresentationKind.CurrencyDollars => "USD",
            QuestRewardPresentationKind.CurrencyEuros => "EUR",
            QuestRewardPresentationKind.Experience => "XP",
            QuestRewardPresentationKind.SkillExperience => "SKILL",
            QuestRewardPresentationKind.TraderStandingPositive => "REP+",
            QuestRewardPresentationKind.TraderStandingNegative => "REP-",
            QuestRewardPresentationKind.Unlock => "UNLOCK",
            QuestRewardPresentationKind.QuestUnlock => "QUESTS",
            QuestRewardPresentationKind.TraderUnlock => "TRADER",
            QuestRewardPresentationKind.Service => "SERVICE",
            _ => "INFO"
        };

    internal static string FormatTriggerBadge(string triggerKind)
        => triggerKind switch
        {
            "QuestStatus" => "CHOICE",
            "Kill" => "KILL",
            "Extract" => "EXTRACT",
            "Standing" => "STANDING",
            "Plant" => "PLANT",
            "UseItem" => "USE",
            "Shots" => "SHOTS",
            "ArenaPlacement" => "ARENA",
            "Visit" => "VISIT",
            _ => "FAIL"
        };

    internal static string FormatEffectBadge(string effectKind)
        => effectKind switch
        {
            "FailThisQuest" => "FAILS QUEST",
            "FailOtherQuest" => "FAILS OTHER QUEST",
            "ResetProgress" => "RESETS PROGRESS",
            "InvalidateRaidAttempt" => "INVALIDATES RAID",
            _ => "UNKNOWN"
        };
}
