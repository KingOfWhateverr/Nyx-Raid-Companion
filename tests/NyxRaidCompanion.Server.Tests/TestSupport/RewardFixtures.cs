using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Skills;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal static class RewardFixtures
{
    private const string PraporId = "54cb50c76803fa8b248b4571";
    private const string TherapistId = "54cb57776803fa99248b456e";

    internal static TradersTable CreateTradersTable()
        => new()
        {
            [new MongoId(PraporId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(PraporId), Nickname = "Prapor" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
            [new MongoId(TherapistId)] = new Trader
            {
                Base = new TraderBase { Id = new MongoId(TherapistId), Nickname = "Therapist" },
                Assort = new TraderAssort(),
                Dialogue = [],
                QuestAssort = [],
            },
        };

    internal static TaskIndexRewardExtractor CreateRewardExtractor(
        SptDisplayNameResolver displayNames,
        SptLocaleCatalog localeCatalog)
        => new(
            displayNames,
            new TraderLocaleResolver(localeCatalog),
            new HideoutLocaleResolver(localeCatalog),
            new SkillDisplayNameResolver(displayNames));
}
