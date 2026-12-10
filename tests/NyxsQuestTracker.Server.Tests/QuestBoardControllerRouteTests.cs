using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ActionConstraints;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Tests.TestSupport;
using NyxsQuestTracker.Server.Util;
using NyxsQuestTracker.Server.Web.Controllers;
using SPTarkov.Server.Core.Helpers.Profile;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;
using Xunit;
using IOPath = System.IO.Path;
using SptInfo = SPTarkov.Server.Core.Models.Eft.Common.Tables.Info;
using SptProfileInfo = SPTarkov.Server.Core.Models.Eft.Profile.Info;

namespace NyxsQuestTracker.Server.Tests;

public sealed class QuestBoardControllerRouteTests
{
    [Fact]
    public void MvcControllersExposeTheQuestBoardRouteContractWithoutDuplicates()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(QuestBoardUiController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var actionProvider = serviceProvider.GetRequiredService<IActionDescriptorCollectionProvider>();
        var controllerNamespace = typeof(QuestBoardUiController).Namespace;

        var descriptors = actionProvider.ActionDescriptors.Items
            .OfType<ControllerActionDescriptor>()
            .Where(action => string.Equals(action.ControllerTypeInfo.Namespace, controllerNamespace, StringComparison.Ordinal))
            .ToList();

        Assert.All(descriptors, action =>
            Assert.Contains(action.EndpointMetadata, metadata => metadata is IAllowAnonymous));

        var actual = descriptors
            .SelectMany(ExpandRoutes)
            .ToList();

        var expected = new[]
        {
            "GET /questboard",
            "GET /questboard/api/meta",
            "GET /questboard/assets/app.css",
            "GET /questboard/assets/app.js",
            "GET /questboard/assets/achievement-icon/{achievementId}",
            "GET /questboard/assets/map-banner/{mapId}",
            "GET /questboard/assets/trader-avatar/{traderId}",
            "GET /questboard/css/site.css",
            "GET /questboard/js/{asset}",
            "GET /questboard/ping",
            "GET /questboard/api/achievements",
            "GET /questboard/api/achievements/version",
            "GET /questboard/api/admin/rebuild/status",
            "POST /questboard/api/admin/rebuild",
            "GET /questboard/api/hideout",
            "GET /questboard/api/hideout/version",
            "GET /questboard/api/index",
            "GET /questboard/api/items",
            "GET /questboard/api/items/version",
            "POST /questboard/api/index",
            "GET /questboard/api/profiles",
            "GET /questboard/api/settings/locale",
            "POST /questboard/api/settings/locale",
            "GET /questboard/api/settings/pins",
            "POST /questboard/api/settings/pins",
            "POST /questboard/api/settings/profile",
            "GET /questboard/api/settings/quest-visibility",
            "POST /questboard/api/settings/quest-visibility",
            "GET /questboard/api/skills",
            "GET /questboard/api/skills/version",
            "GET /questboard/api/status",
            "GET /questboard/api/status/version",
            "GET /questboard/api/v1/index",
            "POST /questboard/api/v1/index",
            "GET /questboard/debug/location-hints",
            "POST /questboard/debug/location-hints",
            "GET /questboard/debug/raw-quest-db",
            "POST /questboard/debug/raw-quest-db"
        };

        Assert.Equal(actual.Count, actual.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            expected.OrderBy(route => route, StringComparer.Ordinal),
            actual.OrderBy(route => route, StringComparer.Ordinal));
    }

    [Fact]
    public async Task SettingsPinsHttpRoutesBindGetAndPostThroughMvcController()
    {
        const string profileId = "111111111111111111111111";
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nqt-pins-route-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var logger = TestLoggerFactory.Create<NyxsQuestTrackerMod>();

        try
        {
            var store = new PinnedQuestsStore(logger, IOPath.Combine(tempDirectory, "pins.json"));
            var saveServer = new SaveServer(
                fileUtil: null!,
                saveLoadRouters: [],
                jsonUtil: null!,
                hashUtil: null!,
                profileValidatorService: null!,
                backupService: null!,
                logger: TestLoggerFactory.Create<SaveServer>(),
                coreConfig: null!);
            saveServer.AddProfile(new SptProfile
            {
                ProfileInfo = new SptProfileInfo { ProfileId = new MongoId(profileId) },
                CharacterData = new Characters
                {
                    PmcData = new PmcData
                    {
                        Info = new SptInfo { Nickname = "RouterTester", Side = "Usec", Level = 10 }
                    }
                }
            });
            var profileHelper = new ProfileHelper(
                logger: TestLoggerFactory.Create<ProfileHelper>(),
                templateTable: null!,
                globalTable: null!,
                cloner: null!,
                saveServer: saveServer,
                watermark: null!,
                timeUtil: new TimeUtil(),
                serverLocalisationService: null!,
                inventoryConfig: null!);
            var profileResolver = new SelectedPmcProfileResolver(
                new ProfileSelectionService(
                    profileHelper,
                    new ActiveProfileTracker(profileActivityService: null!),
                    new SelectedProfileStore(logger)));

            var diagnosticListener = new DiagnosticListener("NyxsQuestTracker.Server.Tests");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(diagnosticListener);
            services.AddSingleton<DiagnosticSource>(diagnosticListener);
            services.AddRouting();
            services.AddSingleton(logger);
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            services.AddControllers().AddApplicationPart(typeof(QuestBoardSettingsController).Assembly);

            await using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseRouting();
            app.UseEndpoints(static endpoints => endpoints.MapControllers());
            var pipeline = app.Build();

            // 1) POST /questboard/api/settings/pins through ASP.NET MVC routing
            var postContext = CreateHttpContext(
                provider,
                HttpMethods.Post,
                "/questboard/api/settings/pins",
                bodyJson: $$"""{"profileId":"{{profileId}}","pinnedQuestIds":["q-route"],"pinnedHideoutTargets":[" 10:2 ","0:1"]}""");
            await pipeline(postContext);

            Assert.Equal(StatusCodes.Status200OK, postContext.Response.StatusCode);
            using (var postDoc = ReadResponseJson(postContext))
            {
                Assert.True(postDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(profileId, postDoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(["q-route"], ReadStringArray(postDoc.RootElement, "pinnedQuestIds"));
                Assert.Equal(["10:2", "0:1"], ReadStringArray(postDoc.RootElement, "pinnedHideoutTargets"));
            }

            // 2) GET /questboard/api/settings/pins through ASP.NET MVC routing
            var getContext = CreateHttpContext(
                provider,
                HttpMethods.Get,
                "/questboard/api/settings/pins",
                queryString: $"?profileId={profileId}");
            await pipeline(getContext);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            using (var getDoc = ReadResponseJson(getContext))
            {
                Assert.True(getDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(profileId, getDoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(["q-route"], ReadStringArray(getDoc.RootElement, "pinnedQuestIds"));
                Assert.Equal(["10:2", "0:1"], ReadStringArray(getDoc.RootElement, "pinnedHideoutTargets"));
            }
        }
        finally
        {
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static DefaultHttpContext CreateHttpContext(
        IServiceProvider services,
        string method,
        string path,
        string? queryString = null,
        string? bodyJson = null)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = method;
        context.Request.Path = path;
        if (!string.IsNullOrEmpty(queryString))
        {
            context.Request.QueryString = new QueryString(queryString);
        }

        if (bodyJson is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(bodyJson);
            context.Request.ContentType = "application/json";
            context.Request.ContentLength = bytes.Length;
            context.Request.Body = new MemoryStream(bytes);
        }

        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    private static string[] ReadStringArray(JsonElement root, string propertyName)
        => root.GetProperty(propertyName).EnumerateArray().Select(static x => x.GetString()!).ToArray();

    private static IEnumerable<string> ExpandRoutes(ControllerActionDescriptor action)
    {
        var template = action.AttributeRouteInfo?.Template?.Trim('/');
        Assert.False(string.IsNullOrWhiteSpace(template));

        var methods = action.ActionConstraints?
            .OfType<HttpMethodActionConstraint>()
            .SelectMany(constraint => constraint.HttpMethods)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Assert.NotNull(methods);
        Assert.NotEmpty(methods);

        return methods.Select(method => $"{method.ToUpperInvariant()} /{template}");
    }
}
