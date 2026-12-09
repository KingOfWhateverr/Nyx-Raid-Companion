using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Indexing;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.Common.Models.Logging;
using Xunit;

namespace NyxsQuestTracker.Server.Tests;

public sealed class SeasonalEventVisibilityTests
{
    [Theory]
    [InlineData("auto", "auto", "auto", "auto", true, false, false, false, false, false, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, true, false, false, true, false, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, false, true, false, false, true, false, false, true)]
    [InlineData("auto", "auto", "auto", "auto", true, false, false, true, false, false, true, true, true)]
    [InlineData("show", "show", "show", "show", false, false, false, false, true, true, true, true, false)]
    [InlineData("hide", "hide", "hide", "hide", true, true, true, true, false, false, false, false, true)]
    [InlineData("hide", "auto", "show", "auto", false, true, true, false, false, true, true, false, false)]
    [InlineData("SHOW", " Hide ", "AUTO", "show", true, false, true, false, true, false, false, true, true)]
    public void ResolveEvaluatesAutoShowHideAndMixedOverridesAcrossSptSeasonalStates(
        string christmasMode,
        string halloweenMode,
        string mortarMode,
        string otherMode,
        bool showArena,
        bool christmasActive,
        bool halloweenActive,
        bool showNonSeasonal,
        bool expectedChristmas,
        bool expectedHalloween,
        bool expectedMortar,
        bool expectedOther,
        bool expectedArena)
    {
        var settings = new QuestVisibilityStore.QuestVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: christmasMode,
            halloweenMode: halloweenMode,
            mortarStrikesMode: mortarMode,
            otherEventsMode: otherMode,
            showArenaQuests: showArena);

        var sptState = new SptSeasonalState(
            AutomaticDetectionEnabled: true,
            ChristmasActive: christmasActive,
            HalloweenActive: halloweenActive,
            ShowNonSeasonalEventQuests: showNonSeasonal);

        var resolver = new SptSeasonalEventVisibilityResolver(() => sptState);
        var instanceSnapshot = resolver.Resolve(settings);
        var staticSnapshot = SptSeasonalEventVisibilityResolver.Resolve(settings, sptState);

        Assert.Equal(staticSnapshot, instanceSnapshot);
        Assert.Equal(sptState, instanceSnapshot.SptState);
        Assert.Equal(2, instanceSnapshot.Configured.SchemaVersion);
        Assert.Equal(expectedChristmas, instanceSnapshot.Effective.Christmas);
        Assert.Equal(expectedHalloween, instanceSnapshot.Effective.Halloween);
        Assert.Equal(expectedMortar, instanceSnapshot.Effective.MortarStrikes);
        Assert.Equal(expectedOther, instanceSnapshot.Effective.OtherEvents);
        Assert.Equal(expectedArena, instanceSnapshot.Effective.Arena);
    }

    [Fact]
    public void ResolveWithoutSptTreatsAutoAsHiddenAndShowAsVisible()
    {
        var settings = new QuestVisibilityStore.QuestVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: EventVisibilityModes.Auto,
            halloweenMode: EventVisibilityModes.Show,
            mortarStrikesMode: EventVisibilityModes.Hide,
            otherEventsMode: EventVisibilityModes.Auto,
            showArenaQuests: false);

        var effective = SptSeasonalEventVisibilityResolver.ResolveWithoutSpt(settings);

        Assert.False(effective.Christmas);
        Assert.True(effective.Halloween);
        Assert.False(effective.MortarStrikes);
        Assert.False(effective.OtherEvents);
        Assert.False(effective.Arena);
    }

    [Fact]
    public void ParseOrMigrateConvertsV1DefaultsToV2AllAuto()
    {
        const string legacyDefaultJson = """
            {
              "showAllEventQuests": true,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": true,
              "showMortarStrikesEventQuests": false,
              "showArenaQuests": true
            }
            """;

        var migrated = QuestVisibilityStore.ParseOrMigrate(legacyDefaultJson);
        var emptyMigrated = QuestVisibilityStore.ParseOrMigrate("{}");

        Assert.NotNull(migrated);
        Assert.Equal(QuestVisibilityStore.QuestVisibilitySettingsDto.Default, migrated);
        Assert.Equal(2, migrated.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Auto, migrated.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Auto, migrated.OtherEventsMode);
        Assert.True(migrated.ShowArenaQuests);

        Assert.Equal(QuestVisibilityStore.QuestVisibilitySettingsDto.Default, emptyMigrated);
    }

    [Fact]
    public void ParseOrMigrateConvertsV1CustomOverridesToExplicitShowAndHide()
    {
        const string customLegacyJson = """
            {
              "showAllEventQuests": false,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": false,
              "showMortarStrikesEventQuests": true,
              "showArenaQuests": false
            }
            """;

        var migrated = QuestVisibilityStore.ParseOrMigrate(customLegacyJson);

        Assert.NotNull(migrated);
        Assert.Equal(2, migrated.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Show, migrated.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Hide, migrated.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Show, migrated.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Hide, migrated.OtherEventsMode);
        Assert.False(migrated.ShowArenaQuests);

        const string singleDeltaLegacyJson = """
            {
              "showAllEventQuests": true,
              "showChristmasEventQuests": true,
              "showHalloweenEventQuests": true,
              "showMortarStrikesEventQuests": true,
              "showArenaQuests": true
            }
            """;

        var singleDelta = QuestVisibilityStore.ParseOrMigrate(singleDeltaLegacyJson);
        Assert.NotNull(singleDelta);
        Assert.Equal(2, singleDelta.SchemaVersion);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.ChristmasMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.HalloweenMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.MortarStrikesMode);
        Assert.Equal(EventVisibilityModes.Show, singleDelta.OtherEventsMode);
    }

    [Fact]
    public void ParseOrMigrateRoundTripsV2SettingsAndRejectsNonObjects()
    {
        var original = new QuestVisibilityStore.QuestVisibilitySettingsDto(
            schemaVersion: 2,
            christmasMode: EventVisibilityModes.Show,
            halloweenMode: EventVisibilityModes.Hide,
            mortarStrikesMode: EventVisibilityModes.Auto,
            otherEventsMode: EventVisibilityModes.Show,
            showArenaQuests: false);

        var json = JsonSerializer.Serialize(original);
        var roundTripped = QuestVisibilityStore.ParseOrMigrate(json);

        Assert.Equal(original, roundTripped);
        Assert.Null(QuestVisibilityStore.ParseOrMigrate("[]"));
    }

    [Theory]
    [InlineData("christmas", true, false, false, false, true)]
    [InlineData("christmas", false, true, true, true, false)]
    [InlineData("halloween", false, true, false, false, true)]
    [InlineData("halloween", true, false, true, true, false)]
    [InlineData("mortarStrikes", false, false, true, false, true)]
    [InlineData("mortarStrikes", true, true, false, true, false)]
    [InlineData("general", false, false, false, true, true)]
    [InlineData("unknown-mod-category", false, false, false, true, true)]
    [InlineData("general", true, true, true, false, false)]
    public void QuestIndexVisibilityFilterUsesResolvedQuestVisibility(
        string category,
        bool christmas,
        bool halloween,
        bool mortar,
        bool otherEvents,
        bool expected)
    {
        var resolved = new ResolvedQuestVisibility(
            Christmas: christmas,
            Halloween: halloween,
            MortarStrikes: mortar,
            OtherEvents: otherEvents,
            Arena: false);

        var metadata = new QuestEventMetadataDto(IsOfferGate: false, GateQuestIds: ["gate"], Categories: [category]);

        Assert.Equal(expected, QuestIndexVisibilityFilter.ShouldInclude("any", "usec", metadata, resolved));
    }

    [Fact]
    public void QuestIndexVisibilityFilterEnforcesProfileSideAndAllOverlappingEventCategories()
    {
        var allDisabled = new ResolvedQuestVisibility(false, false, false, false, false);
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude("usec", "usec", null, allDisabled));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude("any", "bear", null, allDisabled));
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude("usec", "bear", null, allDisabled));

        var allEnabled = new ResolvedQuestVisibility(true, true, true, true, true);
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            "usec",
            "bear",
            new QuestEventMetadataDto(false, ["gate"], ["christmas"]),
            allEnabled));

        var overlapping = new QuestEventMetadataDto(false, ["gate"], ["christmas", "mortarStrikes"]);
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            overlapping,
            new ResolvedQuestVisibility(true, false, false, false, true)));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            overlapping,
            new ResolvedQuestVisibility(true, false, true, false, true)));

        var emptyCategories = new QuestEventMetadataDto(false, ["gate"], []);
        Assert.False(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            emptyCategories,
            new ResolvedQuestVisibility(true, true, true, false, true)));
        Assert.True(QuestIndexVisibilityFilter.ShouldInclude(
            "any",
            "usec",
            emptyCategories,
            new ResolvedQuestVisibility(false, false, false, true, true)));
    }

    [Fact]
    public async Task HandleQuestVisibilityGetAndPostSupportModesLegacyBooleansAndRejectInvalidModes()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"nqt-visibility-ep-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);
        var filePath = Path.Combine(tempDirectory, "quest-visibility.json");
        var logger = CreateNoopLogger();
        var runtimeState = new QuestIndexRuntimeState();
        var warmupService = new QuestIndexWarmupService(runtimeState, null!, null!, logger);
        var provider = new QuestIndexProvider(runtimeState, null!, null!, warmupService, null!);

        try
        {
            var store = new QuestVisibilityStore(logger, filePath);
            var sptState = new SptSeasonalState(
                AutomaticDetectionEnabled: true,
                ChristmasActive: true,
                HalloweenActive: false,
                ShowNonSeasonalEventQuests: false);
            var seasonalResolver = new SptSeasonalEventVisibilityResolver(() => sptState);

            var services = new ServiceCollection();
            services.AddSingleton(store);
            services.AddSingleton(seasonalResolver);
            services.AddSingleton(provider);
            using var serviceProvider = services.BuildServiceProvider();

            // 1. Initial GET returns v2 defaults resolved against active SPT seasonal state.
            var getContext = CreateGetContext(serviceProvider);
            await QuestBoardSettingsEndpoints.HandleQuestVisibilityGetAsync(getContext, logger);

            Assert.Equal(StatusCodes.Status200OK, getContext.Response.StatusCode);
            Assert.Equal("no-store", getContext.Response.Headers.CacheControl.ToString());
            using (var getDoc = ReadResponseJson(getContext))
            {
                var root = getDoc.RootElement;
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("christmasMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("halloweenMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("mortarStrikesMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("otherEventsMode").GetString());
                Assert.True(root.GetProperty("showArenaQuests").GetBoolean());

                var effective = root.GetProperty("effective");
                Assert.True(effective.GetProperty("christmas").GetBoolean());
                Assert.False(effective.GetProperty("halloween").GetBoolean());
                Assert.False(effective.GetProperty("mortarStrikes").GetBoolean());
                Assert.False(effective.GetProperty("otherEvents").GetBoolean());
                Assert.True(effective.GetProperty("arena").GetBoolean());

                var spt = root.GetProperty("sptState");
                Assert.True(spt.GetProperty("automaticDetectionEnabled").GetBoolean());
                Assert.True(spt.GetProperty("christmasActive").GetBoolean());
                Assert.False(spt.GetProperty("halloweenActive").GetBoolean());
                Assert.False(spt.GetProperty("showNonSeasonalEventQuests").GetBoolean());

                Assert.True(root.GetProperty("showChristmasEventQuests").GetBoolean());
                Assert.False(root.GetProperty("showHalloweenEventQuests").GetBoolean());
            }

            // 2. POST with explicit v2 modes updates store and resolved output.
            var postV2Context = CreateJsonPostContext(
                serviceProvider,
                """
                {
                  "christmasMode": "HIDE",
                  "halloweenMode": " show ",
                  "mortarStrikesMode": "auto",
                  "otherEventsMode": "show",
                  "showArenaQuests": false
                }
                """);
            await QuestBoardSettingsEndpoints.HandleQuestVisibilityPostAsync(postV2Context, logger);
            await provider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, postV2Context.Response.StatusCode);
            Assert.Equal("no-store", postV2Context.Response.Headers.CacheControl.ToString());
            using (var postDoc = ReadResponseJson(postV2Context))
            {
                var root = postDoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.True(root.GetProperty("kicked").GetBoolean());
                Assert.Equal(EventVisibilityModes.Hide, root.GetProperty("christmasMode").GetString());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("halloweenMode").GetString());
                Assert.Equal(EventVisibilityModes.Auto, root.GetProperty("mortarStrikesMode").GetString());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("otherEventsMode").GetString());
                Assert.False(root.GetProperty("showArenaQuests").GetBoolean());

                var effective = root.GetProperty("effective");
                Assert.False(effective.GetProperty("christmas").GetBoolean());
                Assert.True(effective.GetProperty("halloween").GetBoolean());
                Assert.False(effective.GetProperty("mortarStrikes").GetBoolean());
                Assert.True(effective.GetProperty("otherEvents").GetBoolean());
                Assert.False(effective.GetProperty("arena").GetBoolean());
            }

            // 3. POST with legacy boolean flags maps to show/hide modes cleanly.
            var postLegacyContext = CreateJsonPostContext(
                serviceProvider,
                """
                {
                  "showChristmasEventQuests": true,
                  "showHalloweenEventQuests": false,
                  "showMortarStrikesEventQuests": true,
                  "showAllEventQuests": false,
                  "showArenaQuests": true
                }
                """);
            await QuestBoardSettingsEndpoints.HandleQuestVisibilityPostAsync(postLegacyContext, logger);
            await provider.CurrentBackgroundWork;

            Assert.Equal(StatusCodes.Status200OK, postLegacyContext.Response.StatusCode);
            using (var legacyDoc = ReadResponseJson(postLegacyContext))
            {
                var root = legacyDoc.RootElement;
                Assert.True(root.GetProperty("ok").GetBoolean());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("christmasMode").GetString());
                Assert.Equal(EventVisibilityModes.Hide, root.GetProperty("halloweenMode").GetString());
                Assert.Equal(EventVisibilityModes.Show, root.GetProperty("mortarStrikesMode").GetString());
                Assert.Equal(EventVisibilityModes.Hide, root.GetProperty("otherEventsMode").GetString());
                Assert.True(root.GetProperty("showArenaQuests").GetBoolean());
            }

            var persistedBeforeInvalid = new QuestVisibilityStore(logger, filePath).Get();
            Assert.Equal(EventVisibilityModes.Show, persistedBeforeInvalid.ChristmasMode);
            Assert.Equal(EventVisibilityModes.Hide, persistedBeforeInvalid.HalloweenMode);

            // 4. POST with invalid mode returns 400 invalid_visibility_mode without mutating store.
            foreach (var invalidPayload in new[]
                     {
                         """{"christmasMode":"always"}""",
                         """{"halloweenMode":123}""",
                         """{"mortarStrikesMode":""}""",
                         """{"otherEventsMode":"enabled"}"""
                     })
            {
                var invalidContext = CreateJsonPostContext(serviceProvider, invalidPayload);
                await QuestBoardSettingsEndpoints.HandleQuestVisibilityPostAsync(invalidContext, logger);

                Assert.Equal(StatusCodes.Status400BadRequest, invalidContext.Response.StatusCode);
                Assert.Equal("no-store", invalidContext.Response.Headers.CacheControl.ToString());
                using var errorDoc = ReadResponseJson(invalidContext);
                Assert.False(errorDoc.RootElement.GetProperty("ok").GetBoolean());
                Assert.Equal("invalid_visibility_mode", errorDoc.RootElement.GetProperty("error").GetString());
            }

            Assert.Equal(persistedBeforeInvalid, store.Get());
        }
        finally
        {
            await provider.CurrentBackgroundWork;
            if (Directory.Exists(tempDirectory))
            {
                Directory.Delete(tempDirectory, recursive: true);
            }
        }
    }

    private static DefaultHttpContext CreateGetContext(IServiceProvider services)
    {
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Get;
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static DefaultHttpContext CreateJsonPostContext(IServiceProvider services, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        var context = new DefaultHttpContext { RequestServices = services };
        context.Request.Method = HttpMethods.Post;
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = bytes.Length;
        context.Request.Body = new MemoryStream(bytes);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static JsonDocument ReadResponseJson(HttpContext context)
    {
        context.Response.Body.Position = 0;
        return JsonDocument.Parse(context.Response.Body);
    }

    private static ISptLogger<NyxsQuestTrackerMod> CreateNoopLogger()
        => DispatchProxy.Create<ISptLogger<NyxsQuestTrackerMod>, NoopLoggerProxy>();

#pragma warning disable CA1852
    private class NoopLoggerProxy : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.ReturnType != typeof(void) && targetMethod?.ReturnType.IsValueType == true
                ? Activator.CreateInstance(targetMethod.ReturnType)
                : null;
    }
#pragma warning restore CA1852
}
