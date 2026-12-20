namespace NyxRaidCompanion.Server.Skills;

// EFT/SPT stores skill progress in hundred-point levels: 4,000 progress is level 40.
internal static class SkillProgressMath
{
    internal const int MaxLevel = 51;
    internal const int XpPerLevel = 100;

    internal static int WholeXp(double progress)
        => double.IsNaN(progress) ? 0 : (int)Math.Clamp(Math.Floor(progress), 0d, int.MaxValue);

    internal static int TotalXpForLevel(int level)
    {
        if (level <= 0)
        {
            return 0;
        }

        if (level > MaxLevel)
        {
            level = MaxLevel;
        }

        return level * XpPerLevel;
    }

    internal static int LevelFromTotalXp(int totalXp)
    {
        if (totalXp <= 0)
        {
            return 0;
        }

        return Math.Min(totalXp / XpPerLevel, MaxLevel);
    }
}
