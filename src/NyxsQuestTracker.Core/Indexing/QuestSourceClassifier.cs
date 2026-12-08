using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Indexing;

public sealed record QuestSourceClassification(bool IsModded, string Reason);

/// <summary>
/// Clean-room heuristic classifier distinguishing vanilla EFT quests from modded quests.
/// </summary>
public static class QuestSourceClassifier
{
    private static readonly ISet<string> VanillaTraderIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "54cb50c76803fa8b248b4571", // Prapor
        "54cb57776803fa99248b456e", // Therapist
        "579dc571d53a0658a154fbec", // Fence
        "58330581ace78e27b8b10cee", // Skier
        "5935c25fb3acc3127c3d8cd9", // Peacekeeper
        "5a7c2eca46aef81a7ca2145d", // Mechanic
        "5ac3b934156ae10c4430e83c", // Ragman
        "5c0647fdd443bc2504c2d371", // Jaeger
        "638f541a29ffd1183d187f57", // Lightkeeper
        "6617beeaa9cfa777ca915b7c", // Ref
        "656f0f98d80a697f855d34b1", // BTR Driver
    };

    public static QuestSourceClassification Classify(string? questId, string? traderId)
    {
        var normalizedTraderId = traderId?.Trim();
        if (!string.IsNullOrEmpty(normalizedTraderId) && !VanillaTraderIds.Contains(normalizedTraderId))
        {
            return new QuestSourceClassification(IsModded: true, Reason: "custom_trader");
        }

        var normalizedQuestId = questId?.Trim();
        if (!IsStandardMongoId(normalizedQuestId))
        {
            return new QuestSourceClassification(IsModded: true, Reason: "non_standard_id");
        }

        return new QuestSourceClassification(IsModded: false, Reason: "vanilla_heuristic");
    }

    private static bool IsStandardMongoId(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length != 24)
        {
            return false;
        }

        for (var i = 0; i < value.Length; i++)
        {
            if (!Uri.IsHexDigit(value[i]))
            {
                return false;
            }
        }

        return true;
    }
}
