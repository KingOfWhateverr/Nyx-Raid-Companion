using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Maps;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Ui;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardProgressEndpoints
{
    internal static async Task HandleProfilesAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var provider = context.RequestServices.GetRequiredService<ProfileCatalogProvider>();
            var dto = provider.Build();

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Profiles endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "profiles_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleVersionsAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var services = context.RequestServices;
            var indexProvider = services.GetRequiredService<TaskIndexProvider>();
            if (indexProvider.IsIndexBuildInProgress && !indexProvider.HasCachedIndex)
            {
                await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(context, indexProvider, isBuildFailure: false);
                return;
            }

            var resolver = services.GetRequiredService<SelectedPmcProfileResolver>();
            var resolved = new SelectedPmcProfileResult(resolver.Resolve(ReadProfileId(context)));
            var outcome = indexProvider.TryResolveTreeForRequest(resolved, out var tree);
            if (outcome != ColdIndexOutcome.Ready || tree is null)
            {
                await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(
                    context,
                    indexProvider,
                    isBuildFailure: outcome == ColdIndexOutcome.BuildFailed);
                return;
            }

            var saves = services.GetService<SaveServer>();
            var inraid = saves is not null && MongoId.IsValidMongoId(resolved.ProfileId)
                && saves.GetProfiles().TryGetValue(new MongoId(resolved.ProfileId), out var profile)
                ? profile.InraidData : null;
            // Both PMC and Scav raids use the location marker.
            var location = inraid?.Location;
            var inRaid = !string.IsNullOrWhiteSpace(location)
                && !string.Equals(location, "none", StringComparison.OrdinalIgnoreCase);
            if (inRaid && MapIdentityRegistry.TryResolveCanonicalId(location) is { } resolvedMapId)
            {
                location = RaidBoardUiMetadataHelper.NormalizeMapBucketId(resolvedMapId) ?? location;
            }
            var inRaidCharacter = (inRaid ? inraid?.Character?.Trim().ToLowerInvariant() : null) switch
            {
                "scav" or "savage" => "scav",
                "pmc" => "pmc",
                _ => null,
            };
            var story = services.GetService<Story.ProfileStoryStatusSnapshotProvider>()?.Get(resolved);
            var hasStoryChapters = story?.Chapters.Count > 0;
            var storyIndexVersion = hasStoryChapters ? story!.StoryIndexVersion : null;
            var storyStatusVersion = hasStoryChapters ? story!.StoryStatusVersion : null;
            var dto = new RaidBoardVersionsResponseDto(
                RaidBoardVersions.ApiVersion,
                tree.IndexVersion,
                resolved.ProfileId,
                services.GetRequiredService<ProfileTaskStatusSnapshotProvider>().BuildStatusVersion(resolved, tree).StatusVersion,
                services.GetRequiredService<ProfileRequiredItemInventorySnapshotProvider>().BuildVersion(resolved, tree).ItemsVersion,
                services.GetRequiredService<ProfileHideoutProgressSnapshotProvider>().BuildVersion(resolved, tree).HideoutVersion,
                services.GetRequiredService<ProfileSkillProgressSnapshotProvider>().BuildVersion(resolved, tree).SkillsVersion,
                services.GetRequiredService<ProfileAchievementProgressSnapshotProvider>().BuildVersion(resolved, tree).AchievementsVersion,
                BuildSettingsVersion(services, resolved.ProfileId),
                inRaid,
                inRaid ? location : null,
                inRaidCharacter, StoryIndexVersion: storyIndexVersion, StoryStatusVersion: storyStatusVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Versions endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "versions_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleStatusAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var profileId = ReadProfileId(context);
            if (await TryEnsureTreeReadyForProgressAsync(context, profileId) is not { } ready)
            {
                return;
            }

            var knownStatusVersion = ReadKnownStatusVersion(context);

            var provider = context.RequestServices.GetRequiredService<ProfileTaskStatusSnapshotProvider>();
            var prepared = ready.Resolved is { } resolved
                ? provider.PrepareStatusSnapshot(resolved, ready.Tree)
                : provider.PrepareStatusSnapshot(profileId);
            var version = ProfileTaskStatusSnapshotProvider.BuildStatusVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownStatusVersion)
                && string.Equals(version.StatusVersion, knownStatusVersion, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(provider.BuildUnchangedStatus(version));
                return;
            }

            var dto = provider.BuildStatusSnapshot(prepared);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Status endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "status_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleItemsAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var profileId = ReadProfileId(context);
            if (await TryEnsureTreeReadyForProgressAsync(context, profileId) is not { } ready)
            {
                return;
            }

            var knownItemsVersion = ReadKnownItemsVersion(context);

            var provider = context.RequestServices.GetRequiredService<ProfileRequiredItemInventorySnapshotProvider>();
            var prepared = ready.Resolved is { } resolved
                ? provider.PrepareSnapshot(resolved, ready.Tree)
                : provider.PrepareSnapshot(profileId);
            var version = ProfileRequiredItemInventorySnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownItemsVersion)
                && string.Equals(version.ItemsVersion, knownItemsVersion, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(ProfileRequiredItemInventorySnapshotProvider.BuildUnchanged(version));
                return;
            }

            var dto = ProfileRequiredItemInventorySnapshotProvider.Build(prepared);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Required items endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "items_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleHideoutAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardIndexEndpoints.TryWriteColdBuildResponseAsync(context))
            {
                return;
            }

            var profileId = ReadProfileId(context);
            var knownHideoutVersion = ReadKnownHideoutVersion(context);

            var provider = context.RequestServices.GetRequiredService<ProfileHideoutProgressSnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileHideoutProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownHideoutVersion)
                && string.Equals(version.HideoutVersion, knownHideoutVersion, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                return;
            }

            var dto = provider.Build(prepared);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Hideout endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "hideout_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleSkillsAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            var profileId = ReadProfileId(context);
            if (await TryEnsureTreeReadyForProgressAsync(context, profileId) is not { } ready)
            {
                return;
            }

            var knownSkillsVersion = ReadKnownSkillsVersion(context);

            var provider = context.RequestServices.GetRequiredService<ProfileSkillProgressSnapshotProvider>();
            var prepared = ready.Resolved is { } resolved
                ? provider.PrepareSnapshot(resolved, ready.Tree)
                : provider.PrepareSnapshot(profileId);
            var version = ProfileSkillProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownSkillsVersion)
                && string.Equals(version.SkillsVersion, knownSkillsVersion, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                return;
            }

            var dto = provider.Build(prepared);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Skills endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "skills_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    internal static async Task HandleAchievementsAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
    {
        try
        {
            if (await RaidBoardIndexEndpoints.TryWriteColdBuildResponseAsync(context))
            {
                return;
            }

            var profileId = ReadProfileId(context);
            var knownAchievementsVersion = ReadKnownAchievementsVersion(context);

            var provider = context.RequestServices.GetRequiredService<ProfileAchievementProgressSnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileAchievementProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownAchievementsVersion)
                && string.Equals(version.AchievementsVersion, knownAchievementsVersion, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                return;
            }

            var dto = provider.Build(prepared);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Achievements endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "achievements_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    private static string BuildSettingsVersion(IServiceProvider services, string? profileId)
    {
        var pinsStore = services.GetService<PinnedTasksStore>();
        var notesStore = services.GetService<TaskNotesStore>();
        var visibilityStore = services.GetService<TaskVisibilityStore>();
        if (pinsStore is null && notesStore is null && visibilityStore is null)
        {
            return string.Empty;
        }

        var pinsRev = pinsStore?.GetProfileRevision(profileId) ?? string.Empty;
        var notesRev = notesStore?.GetProfileRevision(profileId) ?? string.Empty;
        var visibilityRev = visibilityStore?.GetRevision() ?? string.Empty;
        return Sha256Hex.Compute($"{profileId}|{pinsRev}|{notesRev}|{visibilityRev}");
    }

    private static async Task<(SelectedPmcProfileResult? Resolved, TaskTreeIndexResponseDto? Tree)?> TryEnsureTreeReadyForProgressAsync(
        HttpContext context, string? requestedProfileId)
    {
        var indexProvider = context.RequestServices.GetService<TaskIndexProvider>();
        if (indexProvider is null)
        {
            return (null, null);
        }

        if (indexProvider.IsIndexBuildInProgress && !indexProvider.HasCachedIndex)
        {
            await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(context, indexProvider, isBuildFailure: false);
            return null;
        }

        var resolver = context.RequestServices.GetService<SelectedPmcProfileResolver>();
        var resolved = resolver is null ? null : new SelectedPmcProfileResult(resolver.Resolve(requestedProfileId));
        var outcome = indexProvider.TryResolveTreeForRequest(resolved, out var tree);
        if (outcome != ColdIndexOutcome.Ready)
        {
            await RaidBoardIndexEndpoints.WriteIndexUnavailableOrFailedAsync(
                context,
                indexProvider,
                isBuildFailure: outcome == ColdIndexOutcome.BuildFailed);
            return null;
        }

        return (resolved, tree);
    }

    private static string? ReadProfileId(HttpContext context)
        => context.Request.Query["profileId"].FirstOrDefault();

    private static string? ReadKnownStatusVersion(HttpContext context)
        => context.Request.Query["knownStatusVersion"].FirstOrDefault();

    private static string? ReadKnownHideoutVersion(HttpContext context)
        => context.Request.Query["knownHideoutVersion"].FirstOrDefault();

    private static string? ReadKnownSkillsVersion(HttpContext context)
        => context.Request.Query["knownSkillsVersion"].FirstOrDefault();

    private static string? ReadKnownItemsVersion(HttpContext context)
        => context.Request.Query["knownItemsVersion"].FirstOrDefault();

    private static string? ReadKnownAchievementsVersion(HttpContext context)
        => context.Request.Query["knownAchievementsVersion"].FirstOrDefault();
}
