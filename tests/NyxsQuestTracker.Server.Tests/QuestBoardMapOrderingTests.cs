using System.Linq;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardMapOrderingTests
{
    [Fact]
    public void MapUiOrderIndexClassifiesEverySyntheticBucket()
    {
        var shuffled = new[]
        {
            MapConstants.NoMapId,
            MapConstants.EquipmentId,
            MapConstants.HandInId,
            MapConstants.SellId,
            MapConstants.ArenaId,
            MapConstants.HideoutId,
            MapConstants.GunsmithId,
            MapConstants.LoyaltyId,
            MapConstants.QuestId,
            MapConstants.SkillId,
            MapConstants.AnyLocationId,
        };

        var ordered = shuffled.OrderBy(QuestBoardRenderHelpers.MapUiOrderIndex);

        Assert.Equal(
            [
                MapConstants.AnyLocationId,
                MapConstants.SkillId,
                MapConstants.QuestId,
                MapConstants.LoyaltyId,
                MapConstants.GunsmithId,
                MapConstants.SellId,
                MapConstants.EquipmentId,
                MapConstants.HideoutId,
                MapConstants.HandInId,
                MapConstants.ArenaId,
                MapConstants.NoMapId,
            ],
            ordered);
    }

    [Fact]
    public void MapUiOrderIndexPreservesQuestBoardLocationOrder()
    {
        var shuffled = new[]
        {
            "labyrinth",
            "interchange",
            "bigmap",
            "terminal",
            "sandbox",
            "factory4_night",
            "shoreline",
            "woods",
        };

        var ordered = shuffled.OrderBy(QuestBoardRenderHelpers.MapUiOrderIndex);

        Assert.Equal(
            ["sandbox", "bigmap", "factory4_night", "woods", "shoreline", "interchange", "terminal", "labyrinth"],
            ordered);
    }

    [Fact]
    public void MapUiOrderIndexHandlesAliasesAndUnknownValuesWithoutOverflow()
    {
        Assert.Equal(
            QuestBoardRenderHelpers.MapUiOrderIndex("bigmap"),
            QuestBoardRenderHelpers.MapUiOrderIndex("Customs"));
        Assert.Equal(
            QuestBoardRenderHelpers.MapUiOrderIndex("factory4_day"),
            QuestBoardRenderHelpers.MapUiOrderIndex("factory4_night"));

        var unknownOrder = QuestBoardRenderHelpers.MapUiOrderIndex("future_modded_location");
        Assert.True(unknownOrder >= 0);
        Assert.True(unknownOrder > QuestBoardRenderHelpers.MapUiOrderIndex(MapConstants.ArenaId));
        Assert.True(unknownOrder < QuestBoardRenderHelpers.MapUiOrderIndex(MapConstants.NoMapId));
    }
}
