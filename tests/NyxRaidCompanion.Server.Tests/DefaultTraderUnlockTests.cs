using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HideoutFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxRaidCompanion.Server.Tests;

public sealed class DefaultTraderUnlockTests
{
    private const string ProfileAId = "111111111111111111111111";

    [Fact]
    public void UnlockedByDefaultTradersUnlockLockedJaegerRefAndMissingCustomTradersInStatusAndHideout()
    {
        // TraderBase.UnlockedByDefault == true unlocks Jaeger/Ref (even if profile TradersInfo has Unlocked=false)
        // and synthesizes missing custom traders in both ProfileTaskStatusSnapshotProvider and ProfileHideoutProgressSnapshotProvider.
        ProfileHideoutProgressSnapshotProvider.InvalidateStaticCache();
        const HideoutAreas lavatoryArea = (HideoutAreas)2;
        const string jaegerId = "5c0647fdd443bc2504c2d371";
        const string refId = "6617beeaa9cfa777ca915b7c";
        const string customTraderId = "694000000000000000000001";

        var tradersTable = new TradersTable
        {
            [new MongoId(jaegerId)] = new Trader { Base = new TraderBase { Id = new MongoId(jaegerId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            [new MongoId(refId)] = new Trader { Base = new TraderBase { Id = new MongoId(refId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
            [new MongoId(customTraderId)] = new Trader { Base = new TraderBase { Id = new MongoId(customTraderId), UnlockedByDefault = true }, Assort = new TraderAssort(), Dialogue = [], QuestAssort = [] },
        };

        var pmc = new PmcData
        {
            Info = new SptInfo { Nickname = "TraderUnlock", Side = "Usec", Level = 15, GameVersion = "standard" },
            TradersInfo = new Dictionary<MongoId, TraderInfo>
            {
                [new MongoId(jaegerId)] = new TraderInfo { Unlocked = false, Disabled = false, LoyaltyLevel = 1 },
                [new MongoId(refId)] = new TraderInfo { Unlocked = false, Disabled = false, LoyaltyLevel = 1 },
            },
            Hideout = new SPTarkov.Server.Core.Models.Eft.Common.Tables.Hideout
            {
                Areas = [new BotHideoutArea { Type = lavatoryArea, Level = 0 }],
            },
        };

        var tempDir = Directory.CreateTempSubdirectory("nrc-trader-unlock-");
        try
        {
            var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
            var jsonUtil = CreateJsonUtil();
            var profile = new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(ProfileAId), Edition = "standard" },
                CharacterData = new Characters { PmcData = pmc },
            };
            var profileResolver = CreateProfileResolver(logger, IOPath.Combine(tempDir.FullName, "sel.json"), profile);
            var taskIndexProvider = CreatePreloadedTaskIndexProvider(CreateEmptyTree("idx-m07"), tempDir.FullName, jsonUtil, logger);

            var statusProvider = new ProfileTaskStatusSnapshotProvider(
                profileResolver: profileResolver,
                taskIndexProvider: taskIndexProvider,
                statusVersionCache: new TaskStatusVersionCache(),
                snapshotCache: new RaidBoardSnapshotCache(),
                tradersTable: tradersTable);
            var statusSnap = statusProvider.BuildStatusSnapshot(ProfileAId);
            Assert.NotNull(statusSnap.Traders);
            var byTrader = statusSnap.Traders.ToDictionary(static t => t.TraderId, StringComparer.OrdinalIgnoreCase);
            Assert.True(byTrader[jaegerId].Unlocked);
            Assert.True(byTrader[refId].Unlocked);
            Assert.True(byTrader[customTraderId].Unlocked);
            Assert.Equal(1, byTrader[customTraderId].LoyaltyLevel);

            var hideout = CreateHideoutTable();
            hideout.Areas!.Add(new HideoutArea
            {
                NeedsFuel = default!,
                IsTakeFromSlotLocked = default!,
                CraftGivesExperience = default!,
                DisplayLevel = default!,
                EnableAreaRequirements = default!,
                Id = new MongoId("600000000000000000000701"),
                Type = lavatoryArea,
                IsEnabled = true,
                Requirements = [],
                Stages = new Dictionary<string, Stage>
                {
                    ["0"] = Activator.CreateInstance<Stage>() with { Requirements = [] },
                    ["1"] = Activator.CreateInstance<Stage>() with
                    {
                        Requirements =
                        [
                            new StageRequirement { Type = "TraderUnlock", TraderId = jaegerId },
                            new StageRequirement { Type = "TraderUnlock", TraderId = customTraderId },
                        ],
                    },
                },
            });

            using var temp = new TempTestDirectory();
            var hideoutSnap = CreateHideoutProvider(temp, hideout, pmc, ProfileAId, "standard", jsonUtil, tradersTable: tradersTable)
                .Build(ProfileAId);
            var lavatory = Assert.Single(hideoutSnap.Areas, static a => a.Type == (int)lavatoryArea);
            Assert.True(lavatory.CanUpgradeNow);
            Assert.All(lavatory.NextStage!.Requirements, static r => Assert.True(r.IsMet));
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
