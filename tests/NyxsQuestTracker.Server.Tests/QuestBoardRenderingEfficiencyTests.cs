using NyxsQuestTracker.Server.Web;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardRenderingEfficiencyTests
{
    [Fact]
    public void MapBannerReferencesUseCacheableAssetUrls()
    {
        var resolved = QuestBoardRenderHelpers.TryGetMapBannerAssetUrl("bigmap", out var url);

        Assert.True(resolved);
        Assert.Equal("/questboard/assets/map-banner/bigmap", url);
        Assert.DoesNotContain("data:", url, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("map", null, true, false, true)]
    [InlineData("trader", null, true, true, false)]
    [InlineData("name", null, true, false, false)]
    [InlineData("globalgraph", null, false, false, false)]
    [InlineData("settings", null, false, false, false)]
    [InlineData("progress", "items", true, false, false)]
    [InlineData("progress", "quests", false, true, false)]
    [InlineData("progress", "hideout", false, false, false)]
    [InlineData("progress", "skills", false, false, false)]
    [InlineData("progress", "gunsmith", false, false, false)]
    public void PagePreparationMatchesSelectedView(
        string view,
        string? progress,
        bool buildRows,
        bool buildTraderMetadata,
        bool buildMapMetadata)
    {
        var selection = QuestBoardViewSelection.Parse(view, progress);

        var plan = QuestBoardPageRenderer.CreatePreparationPlan(selection);

        Assert.Equal(buildRows, plan.BuildRows);
        Assert.Equal(buildTraderMetadata, plan.BuildTraderMetadata);
        Assert.Equal(buildMapMetadata, plan.BuildMapMetadata);
    }
}
