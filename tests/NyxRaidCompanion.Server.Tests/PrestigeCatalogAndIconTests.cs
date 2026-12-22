using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Prestige;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using SPTarkov.Server.Core.Utils.Json;
using Xunit;
using SptPrestige = SPTarkov.Server.Core.Models.Eft.Common.Tables.Prestige;
using TaskStatus = NyxRaidCompanion.Core.Models.TaskStatus;

namespace NyxRaidCompanion.Server.Tests;

using static NyxRaidCompanion.Server.Tests.TestSupport.CatalogFixtures;
public sealed class PrestigeCatalogAndIconTests
{
    [Fact]
    public void PrestigeSummaryShowsCurrentTierAndNextTierConditionProgress()
    {
        const string nextTierId = "600000000000000000000007";
        var templates = CreateTemplates(new SptPrestige
        {
            Elements =
            [
                new PrestigeElement { Id = "600000000000000000000006" },
                new PrestigeElement
                {
                    Id = nextTierId,
                    Conditions =
                    [
                        new QuestCondition
                        {
                            Id = new MongoId("600000000000000000000008"),
                            DynamicLocale = false,
                            ConditionType = "Level",
                            CompareMethod = ">=",
                            Value = 30,
                        },
                        new QuestCondition
                        {
                            Id = new MongoId("600000000000000000000009"),
                            DynamicLocale = false,
                            ConditionType = "Level",
                            CompareMethod = ">=",
                            Value = 50,
                        },
                    ],
                },
            ],
        });
        var pmc = new PmcData { Info = new Info { Level = 42 } };
        var profile = new SelectedPmcProfileResult(("profile", pmc));
        var state = new PmcLiveConditionState(profile, PmcProfileReader.ExtractTraderInfos(pmc), new Dictionary<string, TaskStatus>());

        var summary = new SptPrestigeCatalog(templates).Build(profile, state, 1, null);

        Assert.NotNull(summary);
        Assert.Equal(1, summary.CurrentLevel);
        Assert.Equal(2, summary.MaxLevel);
        var tier = Assert.IsType<PrestigeTierDto>(summary.NextTier);
        Assert.Equal(nextTierId, tier.Id);
        Assert.Equal(2, tier.Level);
        Assert.Equal(1, tier.MetCount);
        Assert.Equal(2, tier.TotalCount);
        Assert.Collection(tier.Conditions,
            met => Assert.True(met.IsMet),
            pending => Assert.Equal(new PrestigeConditionProgressDto(
                "600000000000000000000009", "Level", 42, 50, false), pending));
    }

    [Fact]
    public void PrestigeCatalogLocalizesAllSixTiersAndSkipsStubs()
    {
        const string story = "68da33fe00868edcb6025ac4";
        var templates = CreateTemplates(new SptPrestige
        {
            Elements = Enumerable.Range(1, 6).Select(level => new PrestigeElement
            {
                Id = level.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Conditions =
                [
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "Quest", Target = new ListOrT<string>(null!, story), Status = [QuestStatusEnum.Success] },
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "HideoutArea", AreaType = (SPTarkov.Server.Core.Models.Enums.Hideout.HideoutAreas)11, Value = 1 },
                    new QuestCondition { Id = story, DynamicLocale = false, ConditionType = "Skill", Target = new ListOrT<string>(null!, "Strength"), Value = 2 }
                ],
                Rewards = [new Reward { Type = RewardType.Stub }, new Reward { Type = RewardType.Tarcoin, Value = 50 }]
            }).ToList()
        });
        templates.Quests[story] = Activator.CreateInstance<Quest>() with
        {
            Localization = new() { ["en"] = new() { [$"{story} name"] = "The Ticket" } }
        };
        var (locales, names) = CreateNames(templates, new GlobalLocaleDictionary
        {
            ["hideout_area_11_name"] = "Local area",
            ["Strength"] = "Local strength"
        });
        var profile = new SelectedPmcProfileResult(("id", new PmcData()));
        var state = new PmcLiveConditionState(profile, [], new Dictionary<string, TaskStatus> { [story] = TaskStatus.Success });
        var catalog = new SptPrestigeCatalog(templates, hideoutLocale: new HideoutLocaleResolver(locales),
            skillDisplayNames: new SkillDisplayNameResolver(names));
        for (var level = 0; level < 6; level++)
        {
            var summary = catalog.Build(profile, state, level, names)!;
            Assert.Equal(6, summary.AllTiers!.Count);
            var tier = summary.NextTier!;
            Assert.Equal(level + 1, tier.Level);
            Assert.True(tier.Conditions[0].IsMet);
            Assert.Equal(["The Ticket", "Local area", "Local strength"], tier.Conditions.Select(c => c.Label));
            Assert.Equal(new PrestigeRewardDto("Tarcoin", "Tarcoin", 50), Assert.Single(tier.Rewards!));
            Assert.Equal(tier.Rewards, summary.AllTiers[level].Rewards);
        }
        Assert.Null(catalog.Build(profile, state, 6, names)!.NextTier);
    }

    [Fact]
    public void PrestigeIconPrefersRouteOverAlternateDiskExtension()
    {
        using var temp = new TempTestDirectory();
        var directory = temp.FullName;
        var stem = Guid.NewGuid().ToString("N");
        var jpg = System.IO.Path.Combine(directory, stem + ".jpg");
        var webp = System.IO.Path.Combine(directory, stem + ".webp");
        File.WriteAllBytes(jpg, [1]);
        File.WriteAllBytes(webp, [2]);
        var templates = CreateTemplates(new SptPrestige
        {
            Elements = [new PrestigeElement { Id = "tier", Image = $"/files/prestige/{stem}.png" }]
        });
        var routes = new SPTarkov.Server.Core.Services.Image.ImageRouterService();
        var resolver = new PrestigeIconResolver(templates, routes, new FileUtil(), directory);
        Assert.True(resolver.TryGetIconFilePath("tier", out var disk));
        Assert.Equal(jpg, disk);
        routes.AddRoute($"/files/prestige/{stem}", webp);
        Assert.True(resolver.TryGetIconFilePath("tier", out var routed));
        Assert.Equal(webp, routed);
    }
}
