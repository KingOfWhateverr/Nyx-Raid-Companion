using System.Text.Json;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.LocalizationTestStack;
using static NyxRaidCompanion.Server.Tests.TestSupport.TaskIndexFixtures;

namespace NyxRaidCompanion.Server.Tests;

[Collection("MetadataCache")]
public sealed class ProgressionMetadataTests
{
    [Fact]
    public void ProgressionMetadataAndMetaPayloadExposeCustomFleaMinLevelAndTraderPurchasesAreFir()
    {
        // SptProgressionMetadataProvider & RaidBoardUiMetadataHelper.BuildMetaPayload expose
        // custom fleaMarketMinLevel and traderPurchasesAreFoundInRaid.
        RaidBoardUiMetadataHelper.InvalidateCache();
        var globals = new GlobalTable
        {
            InventoryTarcoinMigrationProdAllowedAids = [],
            LocationInfection = [],
            BotPresets = [],
            BotWeaponScatterings = [],
            ItemPresets = [],
            Configuration = Activator.CreateInstance<GlobalConfig>() with
            {
                Mastering = [],
                ArenaEftTransferSettings = null!,
                RestrictionsInRaid = [],
                EventType = [],
                RagFair = Activator.CreateInstance<SPTarkov.Server.Core.Models.Spt.Tables.Globals.RagfairGlobals>() with { MinUserLevel = 25 },
            },
        };
        var traderConfig = new TraderConfig { PurchasesAreFoundInRaid = true, Fence = null! };
        var metadata = new SptProgressionMetadataProvider(globals, new TradersTable(), traderConfig);

        Assert.Equal(25, metadata.GetFleaMarketMinLevel());
        Assert.True(metadata.GetTraderPurchasesAreFoundInRaid());

        var (localeCatalog, displayNames) = CreateLocalizationStack(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));
        var payload = RaidBoardUiMetadataHelper.BuildMetaPayload(
            modVersion: "1.0.0",
            tree: CreateEmptyTree("idx-meta-m04-m09"),
            indexState: new TaskIndexProvider.IndexBuildStateSnapshot("Ready", null, "2026-01-01T00:00:00Z", null),
            mapLocale: new MapLocaleResolver(localeCatalog),
            traderLocale: new TraderLocaleResolver(localeCatalog),
            traderAvatars: new TraderAvatarResolver(new TradersTable(), new ImageRouterService(), new FileUtil()),
            displayNameResolver: displayNames,
            progressionMetadata: metadata);

        using var doc = JsonDocument.Parse(JsonSerializer.Serialize(payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal(25, doc.RootElement.GetProperty("fleaMarketMinLevel").GetInt32());
        Assert.True(doc.RootElement.GetProperty("traderPurchasesAreFoundInRaid").GetBoolean());
        Assert.True(doc.RootElement.GetProperty("traderPurchasesAreFir").GetBoolean());
    }
}
