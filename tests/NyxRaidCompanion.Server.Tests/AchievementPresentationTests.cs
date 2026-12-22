using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class AchievementPresentationTests
{
    [Fact]
    public void AchievementsHidePlaceholderConditionsAndHumanizeStatusEffects()
    {
        var templates = CreateTemplates();
        templates.Achievements.Add(CreateAchievement("675998a894008342eb04e47f") with
        {
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    Counter("600000000000000000000003", 10000,
                        new QuestConditionCounterCondition { ConditionType = "Kills", SavageRole = ["shooterBTR"] }),
                    Counter("600000000000000000000004", 1,
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "VisitPlace",
                            Target = new ListOrT<string>(["meh_50_visit_area_check_1"], null!),
                        }),
                    Counter("600000000000000000000005", 2,
                        new QuestConditionCounterCondition { ConditionType = "Kills", SavageRole = ["assault"] },
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "HealthEffect",
                            Target = new ListOrT<string>(null!, "Buffs_drink_vodka"),
                        }),
                ],
            },
        });

        var achievement = Assert.Single(CreateAchievementCatalog(templates).LoadAll());

        Assert.True(achievement.IsArchivedEvent);
        var condition = Assert.Single(achievement.Conditions);
        Assert.Contains("Alcohol", condition.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Buffs_drink_vodka", condition.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void VanillaAchievementWithSptTriggerDeduplicatesClothingRewardLabels()
    {
        const string clothing = "64ef3fa81a5f313cb144bf89";
        const string clothingVariant = "64ef3fa81a5f313cb144bf90";
        var templates = CreateTemplates();
        templates.CustomAchievements.Add(CreateAchievement("651413e9c31fcb0e163577c9") with
        {
            Rewards =
            [
                new Reward { Type = RewardType.CustomizationOffer, Target = clothing },
                new Reward { Type = RewardType.CustomizationOffer, Target = clothingVariant },
            ],
        });
        var locale = new GlobalLocaleDictionary
        {
            [$"{clothing} Name"] = "USEC Predator",
            [$"{clothingVariant} Name"] = "USEC Predator",
        };

        var achievement = Assert.Single(CreateAchievementCatalog(templates, locale).LoadAll());

        Assert.False(achievement.IsCustom);
        var reward = Assert.Single(achievement.Rewards);
        Assert.Equal("CustomizationUnlock", reward.Type);
        Assert.Equal("USEC Predator", reward.Label);
    }

    [Theory]
    [InlineData("68d3fe84757f8967ec09099b", true)]
    [InlineData("68d3ff840531ed76e808866c", true)]
    [InlineData("6912168c52ddd29bf002d37a", false)]
    [InlineData("651417d6ec10ff011f17cc31", false)]
    public void VanillaTriggersOnlyStripPrestigeBlocks(string id, bool prestige)
    {
        var templates = CreateTemplates();
        var achievement = CreateAchievement(id);
        achievement.Conditions!.AvailableForFinish!.Add(new QuestCondition
        {
            DynamicLocale = false,
            ConditionType = "Block",
            Id = new MongoId(id)
        });
        templates.CustomAchievements.Add(achievement);
        var entry = Assert.Single(CreateAchievementCatalog(templates).LoadAll());
        Assert.False(entry.IsCustom);
        Assert.Equal(!prestige, entry.ProgressBarEnabled);
        Assert.Equal(prestige, entry.Conditions.Count == 0);
    }

    [Fact]
    public void ArchivedDuckHuntHidesItsPlaceholderBlock()
    {
        const string id = "6984ab58ee0ae2c0d5075f33";
        var templates = CreateTemplates();
        var achievement = CreateAchievement(id);
        achievement.Conditions!.AvailableForFinish!.Add(new QuestCondition
        {
            DynamicLocale = false,
            ConditionType = "Block",
            Id = new MongoId(id)
        });
        templates.Achievements.Add(achievement);
        var entry = Assert.Single(CreateAchievementCatalog(templates).LoadAll());
        Assert.True(entry.IsArchivedEvent);
        Assert.False(entry.ProgressBarEnabled);
        Assert.Empty(entry.Conditions);
    }
}
