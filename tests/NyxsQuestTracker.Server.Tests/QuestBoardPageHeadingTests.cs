using System;
using System.Collections.Generic;
using System.Text;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Web.Rendering;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard;
using NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Models;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardPageHeadingTests
{
    [Theory]
    [InlineData("progress", "items", "Items")]
    [InlineData("progress", "quests", "Traders")]
    [InlineData("progress", "skills", "Skills")]
    [InlineData("progress", "hideout", "Hideout")]
    [InlineData("progress", "gunsmith", "Gunsmith")]
    [InlineData("globalgraph", null, "Quest Tree")]
    public void HeaderRendererUsesTheActiveViewAsTheCenteredPageHeading(
        string view,
        string? progress,
        string expectedTitle)
    {
        var context = CreateContext(QuestBoardViewSelection.Parse(view, progress));
        var html = new HtmlWriter();

        QuestBoardHeaderRenderer.Render(html, context);

        Assert.Contains($"<h1 class=\"qbHeaderPageTitle\">{expectedTitle}</h1>", html.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("qbPageHeading", html.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void HeaderPlacesProfileBeforeTheCenteredTitleAndSettingsBesideProgress()
    {
        var context = CreateContext(QuestBoardViewSelection.Parse("progress", "items"));
        var html = new HtmlWriter();

        QuestBoardHeaderRenderer.Render(html, context);
        var rendered = html.ToString();

        var profileIndex = rendered.IndexOf("qbProfileCard", StringComparison.Ordinal);
        var titleIndex = rendered.IndexOf("qbHeaderPageTitle", StringComparison.Ordinal);
        var progressIndex = rendered.IndexOf(">Progress</a>", StringComparison.Ordinal);
        var settingsIndex = rendered.IndexOf(">Settings</a>", StringComparison.Ordinal);
        Assert.True(profileIndex >= 0);
        Assert.True(titleIndex > profileIndex);
        Assert.True(progressIndex >= 0);
        Assert.True(settingsIndex > progressIndex);
        Assert.DoesNotContain("qbBrand", rendered, StringComparison.Ordinal);
    }

    private static RenderContext CreateContext(QuestBoardViewSelection selection)
    {
        var snapshot = new QuestTreeIndexResponseDto(
            "1",
            "heading-test",
            DateTimeOffset.UnixEpoch.ToString("O"),
            0,
            new QuestTreeIndexStatsDto(0, 0, 0, 0),
            []);
        return RenderContext.ForQuestBoardPage(
            bodyClass: string.Empty,
            flags: new RenderContext.RenderFlags(false, false, false, false),
            hideCompleted: false,
            hideLocked: false,
            snapshot: snapshot,
            allRows: Array.Empty<Row>(),
            rows: Array.Empty<Row>(),
            viewSelection: selection,
            trader: null,
            map: null,
            traderIds: Array.Empty<string>(),
            traderNameById: new Dictionary<string, string>(),
            mapIds: Array.Empty<string>(),
            hasUnresolvedMapBucket: false,
            mapDisplayName: static value => value,
            globalLocaleValue: static _ => null,
            isSpecialItemTpl: static _ => false,
            traderAvatarById: new Dictionary<string, string>());
    }
}
