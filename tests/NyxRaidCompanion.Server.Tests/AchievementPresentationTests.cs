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

    [Fact]
    public void AchievementsLocalizeExitsBotRolesLeagueRanksAndSuppressRawIds()
    {
        const string customization = "64ef3fa81a5f313cb144bf89";
        var templates = CreateTemplates();
        templates.LeagueRanks.Add(new() { Name = "league_rank_1", Picture = "", Rewards = [] });
        templates.LeagueRanks.Add(new() { Name = "league_rank_2", Picture = "", Rewards = [] });
        templates.Achievements.Add(CreateAchievement("6512ea68d94f62c7d905a1b0") with
        {
            Conditions = new AchievementQuestConditionTypes
            {
                AvailableForFinish =
                [
                    Counter("600000000000000000000011", 1,
                        new QuestConditionCounterCondition { ConditionType = "ExitStatus", Status = ["Survived"] },
                        new QuestConditionCounterCondition { ConditionType = "ExitName", ExitName = "ex_interchange_coop_basement" },
                        new QuestConditionCounterCondition { ConditionType = "Location", Target = new ListOrT<string>(["Interchange"], null!) }),
                    Counter("600000000000000000000012", 1,
                        new QuestConditionCounterCondition { ConditionType = "ExitStatus", Status = ["Survived"] },
                        new QuestConditionCounterCondition { ConditionType = "ExitName", ExitName = "ex_unknown_internal_exit" },
                        new QuestConditionCounterCondition { ConditionType = "Location", Target = new ListOrT<string>(["Interchange"], null!) }),
                    Counter("600000000000000000000013", 3,
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "Kills",
                            SavageRole = ["followerTagilla", "followerWedgeLab", "infectedCivil", "infectedLaborant", "infectedScreamer"],
                        },
                        new QuestConditionCounterCondition
                        {
                            ConditionType = "HealthBuff",
                            Target = new ListOrT<string>(["Buffs_KultistsToxin"], null!),
                        }),
                    new QuestCondition
                    {
                        DynamicLocale = false,
                        ConditionType = "LeagueRank",
                        Id = new MongoId("600000000000000000000014"),
                        Value = 2,
                    },
                    new QuestCondition
                    {
                        DynamicLocale = false,
                        ConditionType = "SelectModifiers",
                        Id = new MongoId("600000000000000000000015"),
                        Value = 1,
                    },
                ],
            },
            Rewards =
            [
                new Reward { Type = RewardType.CustomizationDirect, Target = customization },
            ],
        });

        var locale = new GlobalLocaleDictionary
        {
            ["ex_interchange_coop_basement"] = "Scav Camp (Co-Op)",
            ["league_rank_2 name"] = "Survivor",
            [$"{customization} Name"] = "Predator Upper",
        };

        var entry = Assert.Single(CreateAchievementCatalog(templates, locale).LoadAll());

        Assert.Equal(4, entry.Conditions.Count);
        Assert.Equal("Survive and extract via Scav Camp (Co-Op) on Interchange", entry.Conditions[0].Text);
        Assert.Equal("Survive and extract on Interchange", entry.Conditions[1].Text);
        Assert.DoesNotContain("ex_unknown_internal_exit", entry.Conditions[1].Text, StringComparison.Ordinal);
        Assert.Contains("Tagilla Guard", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Contains("Wedge Guard (The Lab)", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Contains("Infected Civilian", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Contains("Infected Scientist", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Contains("Infected Screamer", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Contains("Cultist Toxin", entry.Conditions[2].Text, StringComparison.Ordinal);
        Assert.Equal("Reach League rank Survivor", entry.Conditions[3].Text);
        Assert.DoesNotContain(entry.Conditions, c => c.ConditionType == "SelectModifiers");
        var reward = Assert.Single(entry.Rewards);
        Assert.Equal("Predator Upper", reward.Label);
    }
}
