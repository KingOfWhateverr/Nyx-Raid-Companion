using System;

namespace NyxsQuestTracker.Server.Skills;

// SPT stores skills as cumulative XP: early levels ramp by 10 XP per step, then 100 XP until level 51.
internal static class SkillProgressMath
{
    internal const int MaxLevel = 51;

    internal static int CostToNextLevel(int currentLevel)
    {
        if (currentLevel < 0)
        {
            currentLevel = 0;
        }

        if (currentLevel >= MaxLevel)
        {
            return 0;
        }

        var baseCost = (currentLevel + 1) * 10;
        return Math.Min(baseCost, 100);
    }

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

        var total = 0;
        for (var current = 0; current < level; current++)
        {
            total += CostToNextLevel(current);
        }

        return total;
    }

    internal static int LevelFromTotalXp(int totalXp)
    {
        if (totalXp <= 0)
        {
            return 0;
        }

        for (var level = MaxLevel; level >= 0; level--)
        {
            if (totalXp >= TotalXpForLevel(level))
            {
                return level;
            }
        }

        return 0;
    }
}
