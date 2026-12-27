using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using static NyxRaidCompanion.Server.Tests.TestSupport.SptTestFixtures;

namespace NyxRaidCompanion.Server.Tests;

public sealed class StorylineEngineTests
{
    private readonly JsonUtil _json = CreateJsonUtil();
    private readonly TemplateTable _table = CreateEmptyTemplateTable();
    private readonly StoryLocalizationResolver _locale = new();
    private readonly StoryAdvisoriesCatalog _catalog = new();

    private StoryIndexProvider CreateProvider()
        => new(_table, _json, _locale, new(_locale, new(_locale), _catalog));

    [Fact]
    public void StoryIndexProviderReturnsEmptyZeroChapterSnapshotOnSpt41()
    {
        var provider = CreateProvider();
        var index = provider.Get();

        Assert.Equal(RaidBoardVersions.ApiVersion, index.ApiVersion);
        Assert.Equal(string.Empty, index.StoryIndexVersion);
        Assert.Equal("en", index.Locale);
        Assert.NotEqual(default, index.GeneratedAtUtc);
        Assert.Empty(index.Chapters);
        Assert.Empty(index.Endings);
        Assert.Empty(index.Tapes);
        Assert.Empty(index.DecisionForks);
        Assert.Empty(index.SideTaskImpacts);
        Assert.Empty(index.TraderUnlocks);
        Assert.Empty(index.LocationUnlocks);
        Assert.Empty(index.Advisories);
        Assert.Empty(index.EvidenceCatalog.MajorItems);
        Assert.Empty(index.EvidenceCatalog.MinorItems);
        Assert.Same(index, provider.Get());

        provider.Invalidate();
        var rebuilt = provider.Get();
        Assert.NotSame(index, rebuilt);
        Assert.Empty(rebuilt.Chapters);
        Assert.Empty(provider.GetSideTaskImpactsByTaskId());
        Assert.Empty(provider.GetVariableGroupMembers());
    }

    [Fact]
    public void ProfileStoryStatusSnapshotProviderReturnsEmptyStatusOnSpt41()
    {
        const string profileId = "111111111111111111111111";
        var indexProvider = CreateProvider();
        var statusProvider = new ProfileStoryStatusSnapshotProvider(indexProvider, new RaidBoardSnapshotCache());
        var selected = new SelectedPmcProfileResult((profileId, new PmcData()));

        var status = statusProvider.Get(selected);

        Assert.Equal(RaidBoardVersions.ApiVersion, status.ApiVersion);
        Assert.Equal(string.Empty, status.StoryIndexVersion);
        Assert.Equal(string.Empty, status.StoryStatusVersion);
        Assert.Equal(profileId, status.ProfileId);
        Assert.False(status.Unchanged);
        Assert.Empty(status.Chapters);
        Assert.Empty(status.StepStatuses);
        Assert.Empty(status.Variables);
        Assert.Empty(status.CompletableItems);
        Assert.Empty(status.UnlockedNoteIds);
        Assert.Empty(status.UnlockedLocations);
        Assert.Empty(status.EndingStates);
        Assert.Empty(status.EvidenceStates);
        Assert.Empty(status.TapeStates);
        Assert.Empty(status.ActiveHazards);
        Assert.Same(status, ProfileStoryStatusSnapshotProvider.Response(status, known: string.Empty));
        Assert.Same(status, ProfileStoryStatusSnapshotProvider.Response(status, known: null));
    }

    [Fact]
    public async Task StoryControllerEndpointsReturnHttp200WithEmptySnapshotsOnSpt41()
    {
        const string profileId = "111111111111111111111111";
        using var temp = new TempTestDirectory();
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();
        var indexProvider = CreateProvider();
        var resolver = CreateProfileResolver(
            logger,
            Path.Combine(temp.FullName, "profile.json"),
            new SptProfile
            {
                ProfileInfo = new Info { ProfileId = new MongoId(profileId) },
                CharacterData = new Characters { PmcData = new PmcData() },
            });

        var services = new ServiceCollection()
            .AddSingleton(indexProvider)
            .AddSingleton(resolver)
            .AddScoped(_ => new ProfileStoryStatusSnapshotProvider(indexProvider, new RaidBoardSnapshotCache()))
            .BuildServiceProvider();

        var indexContext = CreateHttpContext(services, "GET", "/raidboard/api/story/index");
        var controller = new RaidBoardStoryController(logger)
        {
            ControllerContext = new ControllerContext { HttpContext = indexContext },
        };
        await controller.GetIndexAsync();
        Assert.Equal(200, indexContext.Response.StatusCode);
        using (var indexDoc = ReadResponseJson(indexContext))
        {
            Assert.Equal(string.Empty, indexDoc.RootElement.GetProperty("storyIndexVersion").GetString());
            Assert.Equal(0, indexDoc.RootElement.GetProperty("chapters").GetArrayLength());
        }

        var statusContext = CreateHttpContext(services, "GET", "/raidboard/api/story/status", $"?profileId={profileId}");
        controller.ControllerContext = new ControllerContext { HttpContext = statusContext };
        await controller.GetStatusAsync();
        Assert.Equal(200, statusContext.Response.StatusCode);
        using (var statusDoc = ReadResponseJson(statusContext))
        {
            Assert.Equal(string.Empty, statusDoc.RootElement.GetProperty("storyIndexVersion").GetString());
            Assert.Equal(string.Empty, statusDoc.RootElement.GetProperty("storyStatusVersion").GetString());
            Assert.Equal(0, statusDoc.RootElement.GetProperty("chapters").GetArrayLength());
        }
    }
}
