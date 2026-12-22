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
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Tests.TestSupport;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Controllers;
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

namespace NyxRaidCompanion.Server.Tests;

public sealed class RaidBoardControllerRouteTests
{
    [Fact]
    public void MvcControllersExposeTheRaidBoardRouteContractWithoutDuplicates()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddControllers().AddApplicationPart(typeof(RaidBoardUiController).Assembly);

        using var serviceProvider = services.BuildServiceProvider();
        var actionProvider = serviceProvider.GetRequiredService<IActionDescriptorCollectionProvider>();
        var controllerNamespace = typeof(RaidBoardUiController).Namespace;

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
            "GET /raidboard",
            "GET /raidboard/api/meta",
            "GET /raidboard/assets/app.css",
            "GET /raidboard/assets/app.js",
            "GET /raidboard/assets/achievements/{iconFile}",
            "GET /raidboard/assets/factions/{side}",
            "GET /raidboard/assets/handbook/{iconFile}",
            "GET /raidboard/assets/hideout/{iconName}",
            "GET /raidboard/assets/maps/{bannerFile}",
            "GET /raidboard/assets/prestige/{prestigeId}",
            "GET /raidboard/assets/tasks/{taskId}",
            "GET /raidboard/assets/traders/{traderId}",
            "GET /raidboard/ping",
            "GET /raidboard/api/achievements",
            "GET /raidboard/api/admin/rebuild/status",
            "POST /raidboard/api/admin/rebuild",
            "GET /raidboard/api/hideout",
            "GET /raidboard/api/index",
            "GET /raidboard/api/items",
            "GET /raidboard/api/profiles",
            "GET /raidboard/api/settings/locale",
            "POST /raidboard/api/settings/locale",
            "GET /raidboard/api/settings/notes",
            "POST /raidboard/api/settings/notes",
            "GET /raidboard/api/settings/pins",
            "POST /raidboard/api/settings/pins",
            "POST /raidboard/api/settings/profile",
            "GET /raidboard/api/settings/task-visibility",
            "POST /raidboard/api/settings/task-visibility",
            "GET /raidboard/api/settings/quest-visibility",
            "POST /raidboard/api/settings/quest-visibility",
            "GET /raidboard/api/skills",
            "GET /raidboard/api/status",
            "GET /raidboard/api/story/index",
            "GET /raidboard/api/story/status",
            "GET /raidboard/api/versions"
        };

        Assert.Equal(actual.Count, actual.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(
            expected.OrderBy(route => route, StringComparer.Ordinal),
            actual.OrderBy(route => route, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("pinnedTaskIds")]
    [InlineData("pinnedQuestIds")]
    public async Task SettingsPinsHttpRoutesBindGetAndPostThroughMvcController(string pinsProperty)
    {
        const string profileId = "111111111111111111111111";
        var tempDirectory = IOPath.Combine(IOPath.GetTempPath(), $"nrc-pins-route-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var logger = TestLoggerFactory.Create<NyxRaidCompanionMod>();

        try
        {
            var store = new PinnedTasksStore(logger, IOPath.Combine(tempDirectory, "pins.json"));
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

            var diagnosticListener = new DiagnosticListener("NyxRaidCompanion.Server.Tests");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(diagnosticListener);
            services.AddSingleton<DiagnosticSource>(diagnosticListener);
            services.AddRouting();
            services.AddSingleton(logger);
            services.AddSingleton(store);
            services.AddSingleton(profileResolver);
            services.AddControllers().AddApplicationPart(typeof(RaidBoardSettingsController).Assembly);

            await using var provider = services.BuildServiceProvider();
            var app = new ApplicationBuilder(provider);
            app.UseRouting();
            app.UseEndpoints(static endpoints => endpoints.MapControllers());
            var pipeline = app.Build();

            // 1) POST /raidboard/api/settings/pins through ASP.NET MVC routing
            var postContext = CreateHttpContext(
                provider,
                HttpMethods.Post,
                "/raidboard/api/settings/pins",
                bodyJson: $$"""{"profileId":"{{profileId}}","{{pinsProperty}}":["q-route"],"pinnedHideoutTargets":[" 10:2 ","0:1"]}""");
            await pipeline(postContext);

            Assert.Equal(StatusCodes.Status200OK, postContext.Response.StatusCode);
            using (var postDoc = ReadResponseJson(postContext))
            {
                Assert.True(postDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(profileId, postDoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(["q-route"], ReadStringArray(postDoc.RootElement, "pinnedTaskIds"));
                Assert.Equal(["10:2", "0:1"], ReadStringArray(postDoc.RootElement, "pinnedHideoutTargets"));
            }

            // 2) GET /raidboard/api/settings/pins through ASP.NET MVC routing
            var getContext = CreateHttpContext(
                provider,
                HttpMethods.Get,
                "/raidboard/api/settings/pins",
                queryString: $"?profileId={profileId}");
            await pipeline(getContext);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            using (var getDoc = ReadResponseJson(getContext))
            {
                Assert.True(getDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal(profileId, getDoc.RootElement.GetProperty("profileId").GetString());
                Assert.Equal(["q-route"], ReadStringArray(getDoc.RootElement, "pinnedTaskIds"));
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
