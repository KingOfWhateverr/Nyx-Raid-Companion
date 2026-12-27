using System;
using System.Collections.Generic;

namespace NyxRaidCompanion.Core.Indexing;

/// <summary>
/// Known EFT task condition type names.
/// <para>
/// This is used for diagnostics only: unknown types are tracked, not treated as errors.
/// </para>
/// </summary>
public static class TaskConditionTypes
{
    public static readonly ISet<string> Known = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Common task condition types (expand over time; unknowns are logged but do not fail).
        "CounterCreator",
        "HandoverItem",
        "FindItem",
        "LeaveItemAtLocation",
        "VisitPlace",
        "InZone",
        "Kill",
        "Shoot",
        "PlaceBeacon",
        "LaunchFlare",
        "PlaceItem",
        "Extract",
        "ExitStatus",
        "ExitName",
        "Location",
        "Kills",
        "Quest",
        "TraderLoyalty",
        "WeaponAssembly",
        "Equipment",
        "HideoutArea",
        "WearItem",
        "Skill",
        "TraderLevel",
        "Level",
        "HealthEffect",
        "UseItem",
        "CollectItem",
        "FindInRaid",
        "SellItemToTrader",
        "Power",
        "PmcExtraction",
        "ScavExtraction",
        "Survive",
        "SurviveTime",
        "KillBoss",
        "KillAny",
        "KillScav",
        "KillPmc",
        "KillSavage",
        "KillBear",
        "KillUsec",
        "KillWeapon",
        "KillWithWeapon",
        "KillWithHeadshot",
        "KillWithMelee",
        "KillWithGrenade",
        "KillWithKnife",
        "ItemDelivery",
        "ItemHandover",
        "Condition",

        // Arena (EFT: Arena) - treat all Arena* types as known.
        "ArenaGameMode",
        "ArenaMatchPlace",
        "ArenaPlayerInTeamPlace",

        // Additional known types used by map rules
        "Shots",
        "UnderArtilleryFire",
        "GlobalVariableValue",
        "TraderStanding",
        "HealthBuff",

        // Seen in task DB exports
        "CompleteCondition",
        "Time",

        // EFT 1.0 / SPT 5.0 condition types
        "CompletableItem",
        "LocationTrigger",
        "HasItem",
        "SearchAndDestroy",
        "PrestigeLevel",
    };

    public static bool IsKnown(string? conditionType)
    {
        if (string.IsNullOrWhiteSpace(conditionType))
        {
            return false;
        }

        var t = conditionType.Trim();
        if (t.StartsWith("Arena", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return Known.Contains(t);
    }
}
