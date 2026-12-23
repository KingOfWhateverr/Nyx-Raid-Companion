namespace NyxRaidCompanion.Core.Story;

public static class StoryAdvisoryValues
{
    public static bool IsSeverity(string? value) => value is "Critical" or "Warning" or "Info" or "Tip";

    public static bool IsCategory(string? value) => value is
        "EndingLockout" or "EvidenceLoss" or "TapeOrder" or "SideTaskLockout" or "CostTrap" or
        "PointOfNoReturn" or "General" or "InventorySpace" or "NoDeathStreak" or "NoScavKill" or
        "PrematureLoot" or "TerminalReset";
}
