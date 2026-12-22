using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Util;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SkillXpTests
{
    [Fact]
    public void FractionalSkillXpFloorsToWholePointsWithoutPrematureLevelPromotion()
    {
        Assert.Equal(399, SkillProgressMath.WholeXp(399.6d));
        Assert.Equal(3, SkillProgressMath.LevelFromTotalXp(SkillProgressMath.WholeXp(399.6d)));

        var pmc = new
        {
            Skills = new
            {
                Common = new[]
                {
                    new
                    {
                        Id = "Strength",
                        Progress = 399.6d,
                    },
                },
            },
        };

        var extracted = PmcProfileReader.ExtractSkillXp(pmc);
        Assert.Equal(399, extracted["Strength"]);
        Assert.Equal(3, SkillProgressMath.LevelFromTotalXp(extracted["Strength"]));
    }
}
