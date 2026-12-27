using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Localization;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Services.Image;
using SPTarkov.Server.Core.Utils;
using Xunit;
using static NyxRaidCompanion.Server.Tests.TestSupport.HttpEndpointTestHarness;
using IOPath = System.IO.Path;

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardResponseHeaderTests
{
    private const string PraporId = "54cb50c76803fa8b248b4571";

    [Fact]
    public async Task IndexEndpoint503SerializesCamelCaseStateAndUiImageAssetsHonorWeakAndMultiValueIfNoneMatch()
    {
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

        // RaidBoardIndexEndpoints 503 building response serializes lowercase "state": { "state": "Building" }.
        var runtimeState = new TaskIndexRuntimeState();
        Assert.True(runtimeState.TryBeginBuild(blockIfReady: false));
        var warmupService = new TaskIndexWarmupService(runtimeState, null!, logger);
        var indexProvider = new TaskIndexProvider(runtimeState, null!, warmupService);

        await using (var indexServices = new ServiceCollection()
            .AddSingleton(indexProvider)
            .BuildServiceProvider())
        {
            var indexContext = CreateGetContext(indexServices);
            await RaidBoardIndexEndpoints.HandleIndexTreeAsync(indexContext, logger);

            Assert.Equal(StatusCodes.Status503ServiceUnavailable, indexContext.Response.StatusCode);
            using var doc = ReadResponseJson(indexContext);
            Assert.False(doc.RootElement.GetProperty("ok").GetBoolean());
            Assert.Equal("index_unavailable_building", doc.RootElement.GetProperty("error").GetString());
            var stateElement = doc.RootElement.GetProperty("state");
            Assert.Equal("Building", stateElement.GetProperty("state").GetString());
            Assert.False(stateElement.TryGetProperty("State", out _));
        }

        // RaidBoardUiEndpoints image asset response honors weak W/"..." and comma-separated If-None-Match lists.
        var tempDir = Directory.CreateTempSubdirectory("nrc-a-etag-");
        try
        {
            var avatarPath = IOPath.Combine(tempDir.FullName, "prapor.png");
            File.WriteAllBytes(avatarPath, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);

            var tradersTable = new TradersTable
            {
                [new MongoId(PraporId)] = new Trader
                {
                    Base = new TraderBase { Avatar = "/files/trader/prapor.png" },
                    Assort = new TraderAssort(),
                    Dialogue = [],
                    QuestAssort = [],
                },
            };
            var imageRoutes = new ImageRouterService();
            imageRoutes.AddRoute("/files/trader/prapor", avatarPath);
            var traderAvatars = new TraderAvatarResolver(tradersTable, imageRoutes, new FileUtil());

            await using var uiServices = new ServiceCollection()
                .AddSingleton(traderAvatars)
                .BuildServiceProvider();

            var initialRequest = CreateGetContext(uiServices);
            initialRequest.Request.RouteValues["traderId"] = PraporId;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(initialRequest);
            Assert.Equal(StatusCodes.Status200OK, initialRequest.Response.StatusCode);
            var etag = initialRequest.Response.Headers.ETag.ToString();
            Assert.StartsWith("W/\"", etag, StringComparison.Ordinal);
            var strongPart = etag[2..];

            var weakRequest = CreateGetContext(uiServices);
            weakRequest.Request.RouteValues["traderId"] = PraporId;
            weakRequest.Request.Headers.IfNoneMatch = etag;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(weakRequest);
            Assert.Equal(StatusCodes.Status304NotModified, weakRequest.Response.StatusCode);

            var strongRequest = CreateGetContext(uiServices);
            strongRequest.Request.RouteValues["traderId"] = PraporId;
            strongRequest.Request.Headers.IfNoneMatch = strongPart;
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(strongRequest);
            Assert.Equal(StatusCodes.Status304NotModified, strongRequest.Response.StatusCode);

            var listRequest = CreateGetContext(uiServices);
            listRequest.Request.RouteValues["traderId"] = PraporId;
            listRequest.Request.Headers.IfNoneMatch = $"\"stale-1\", {etag}, \"stale-2\"";
            await RaidBoardUiEndpoints.WriteTraderAvatarAsync(listRequest);
            Assert.Equal(StatusCodes.Status304NotModified, listRequest.Response.StatusCode);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
