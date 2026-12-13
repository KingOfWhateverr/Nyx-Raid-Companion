using NyxRaidCompanion.Server.Skills;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SkillProgressMathTests
{
    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(99, 0)]
    [InlineData(100, 1)]
    [InlineData(3999, 39)]
    [InlineData(4000, 40)]
    [InlineData(4099, 40)]
    [InlineData(5100, 51)]
    [InlineData(9999, 51)]
    public void LevelFromTotalXpUsesHundredPointLevels(int totalXp, int expectedLevel)
    {
        Assert.Equal(expectedLevel, SkillProgressMath.LevelFromTotalXp(totalXp));
    }

    [Theory]
    [InlineData(-1, 0)]
    [InlineData(0, 0)]
    [InlineData(1, 100)]
    [InlineData(40, 4000)]
    [InlineData(41, 4100)]
    [InlineData(51, 5100)]
    [InlineData(52, 5100)]
    public void TotalXpForLevelUsesHundredPointLevels(int level, int expectedXp)
    {
        Assert.Equal(expectedXp, SkillProgressMath.TotalXpForLevel(level));
    }
}
