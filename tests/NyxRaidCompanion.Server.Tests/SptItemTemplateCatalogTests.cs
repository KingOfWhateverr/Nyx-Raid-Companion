using NyxRaidCompanion.Server.Localization;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using Xunit;

namespace NyxRaidCompanion.Server.Tests;

public sealed class SptItemTemplateCatalogTests
{
    private const string ItemId = "abcdefabcdefabcdefabcdef";

    [Fact]
    public void CatalogObservesItemsAddedToTheInjectedTemplateTableAfterConstruction()
    {
        var templates = CreateTemplateTable();
        var catalog = new SptItemTemplateCatalog(templates);

        Assert.False(catalog.TryGet(ItemId, out _));

        templates.Items[new MongoId(ItemId)] = new TemplateItem
        {
            Id = new MongoId(ItemId),
            Name = "internal_item_name",
            Properties = new TemplateItemProperties
            {
                Name = "Fallback item name",
                ShortName = "Fallback short name",
                QuestItem = true,
                Grids = new[] { new Grid() }
            }
        };

        Assert.True(catalog.TryGet(ItemId, out var metadata));
        Assert.True(catalog.TryGet(ItemId.ToUpperInvariant(), out _));
        Assert.Equal("Fallback item name", metadata.Name);
        Assert.Equal("Fallback short name", metadata.ShortName);
        Assert.Equal("internal_item_name", metadata.InternalName);
        Assert.True(metadata.QuestItem);
        Assert.True(metadata.HasStorageGrid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-a-mongo-id")]
    public void CatalogRejectsInvalidTemplateIds(string itemId)
    {
        var catalog = new SptItemTemplateCatalog(CreateTemplateTable());

        Assert.False(catalog.TryGet(itemId, out _));
    }

    [Theory]
    [InlineData("dogtags_bear", "Standard")]
    [InlineData("Item_barter_dogtags_bear_tue", "The Unheard Edition")]
    [InlineData("Item_barter_dogtags_usec_eod", "Edge of Darkness")]
    [InlineData("item_barter_dogtags_bear_prestige_04", "Prestige 4")]
    public void DuplicateDogtagNamesReceiveFriendlyVariantLabels(string internalName, string expected)
    {
        Assert.Equal(expected, ItemDisplayNameResolver.DescribeKnownVariant(internalName));
    }

    [Fact]
    public void TryGetTemplateMaxDurabilityUsesMaxDurabilityWithDurabilityFallbackAndGuardsInvalidValues()
    {
        const string maxDurabilityId = "aaaaaaaaaaaaaaaaaaaaaa01";
        const string fallbackDurabilityId = "aaaaaaaaaaaaaaaaaaaaaa02";
        const string zeroDurabilityId = "aaaaaaaaaaaaaaaaaaaaaa03";
        const string nullPropertiesId = "aaaaaaaaaaaaaaaaaaaaaa04";
        const string missingId = "aaaaaaaaaaaaaaaaaaaaaa99";

        var templates = CreateTemplateTable();
        templates.Items[new MongoId(maxDurabilityId)] = new TemplateItem
        {
            Id = new MongoId(maxDurabilityId),
            Properties = new TemplateItemProperties { MaxDurability = 85d, Durability = 40d },
        };
        templates.Items[new MongoId(fallbackDurabilityId)] = new TemplateItem
        {
            Id = new MongoId(fallbackDurabilityId),
            Properties = new TemplateItemProperties { MaxDurability = 0d, Durability = 65d },
        };
        templates.Items[new MongoId(zeroDurabilityId)] = new TemplateItem
        {
            Id = new MongoId(zeroDurabilityId),
            Properties = new TemplateItemProperties { MaxDurability = 0d, Durability = -5d },
        };
        templates.Items[new MongoId(nullPropertiesId)] = new TemplateItem
        {
            Id = new MongoId(nullPropertiesId),
            Properties = null!,
        };

        var catalog = new SptItemTemplateCatalog(templates);

        Assert.True(catalog.TryGetTemplateMaxDurability(maxDurabilityId.ToUpperInvariant(), out var maxDurability));
        Assert.Equal(85d, maxDurability);

        Assert.True(catalog.TryGetTemplateMaxDurability(fallbackDurabilityId, out var fallbackDurability));
        Assert.Equal(65d, fallbackDurability);

        Assert.False(catalog.TryGetTemplateMaxDurability(zeroDurabilityId, out var zeroResult));
        Assert.Equal(0d, zeroResult);

        Assert.False(catalog.TryGetTemplateMaxDurability(nullPropertiesId, out _));
        Assert.False(catalog.TryGetTemplateMaxDurability(missingId, out _));
        Assert.False(catalog.TryGetTemplateMaxDurability("not-a-mongo-id", out _));
    }

    private static TemplateTable CreateTemplateTable()
        => new()
        {
            Character = [],
            CustomisationStorage = [],
            Items = [],
            Prestige = null!,
            Quests = [],
            RepeatableQuests = null!,
            Handbook = null!,
            Customization = [],
            Dialogue = null!,
            Profiles = [],
            Prices = [],
            DefaultEquipmentPresets = [],
            Achievements = [],
            CustomAchievements = [],
            LocationServices = null!,
            MainQuestNotes = [],
            MainQuests = null!,
            QuestChains = null!,
            VariableGroups = [],
            QuestVariables = [],
            SubtitleTracks = [],
            Tapes = [],
            Endings = null!,
            LeagueRanks = []
        };
}
