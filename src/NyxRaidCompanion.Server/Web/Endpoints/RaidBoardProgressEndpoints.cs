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

            var raidResolver = services.GetService<ActiveRaidStateResolver>()
                ?? new ActiveRaidStateResolver(services.GetService<SaveServer>());
            var raidState = raidResolver.Resolve(resolved.ProfileId);
            var story = services.GetService<Story.ProfileStoryStatusSnapshotProvider>()?.Get(resolved);

            string? squadVersion = null;
            var squadProvider = services.GetService<SquadProgressSnapshotProvider>();
            if (squadProvider is not null)
            {
                var requestedSquadIds = MergeSquadProfileIds(
                    ReadQueryParam(context, "squadIds"),
                    raidState.FikaRaid,
                    resolved.ProfileId);
                if (requestedSquadIds.Count > 0)
                {
                    var squadIncludeAvailable = ReadBoolQueryParam(context, "squadIncludeAvailable");
                    var computed = squadProvider.BuildVersion(requestedSquadIds, squadIncludeAvailable, raidState.FikaRaid);
                    if (!string.IsNullOrWhiteSpace(computed))
                    {
                        squadVersion = computed;
                    }
                }
            }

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
                raidState.InRaid,
                raidState.InRaid ? raidState.Location : null,
                raidState.InRaid ? raidState.Character : null,
                StoryIndexVersion: story?.StoryIndexVersion,
                StoryStatusVersion: story?.StoryStatusVersion,
                FikaRaid: raidState.FikaRaid,
                SquadVersion: squadVersion);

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

    internal static async Task HandleSquadAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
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

            var requestedSelf = ReadProfileId(context);
            var resolvedSelf = services.GetService<SelectedPmcProfileResolver>()?.Resolve(requestedSelf).ProfileId;
            var excludeSelf = !string.IsNullOrWhiteSpace(resolvedSelf) ? resolvedSelf : requestedSelf;
            var raidResolver = services.GetService<ActiveRaidStateResolver>()
                ?? new ActiveRaidStateResolver(services.GetService<SaveServer>());
            var selfFikaRaid = !string.IsNullOrWhiteSpace(excludeSelf)
                ? raidResolver.Resolve(excludeSelf).FikaRaid
                : null;
            var rawProfileIds = ReadQueryParam(context, "profileIds");
            var profileIds = !string.IsNullOrWhiteSpace(rawProfileIds)
                ? SquadProgressSnapshotProvider.ParseProfileIds(rawProfileIds, excludeSelf)
                : MergeSquadProfileIds(null, selfFikaRaid, excludeSelf);
            var includeAvailable = ReadBoolQueryParam(context, "includeAvailable");

            var provider = services.GetRequiredService<SquadProgressSnapshotProvider>();
            var dto = provider.Build(profileIds, includeAvailable, selfFikaRaid);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Squad endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "squad_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
        }
    }

    private static System.Collections.Generic.IReadOnlyList<string> MergeSquadProfileIds(
        string? rawSquadIds,
        FikaRaidSquadDto? fikaRaid,
        string? selfProfileId)
    {
        var merged = new System.Collections.Generic.List<string>(SquadProgressSnapshotProvider.MaxSquadMembers);
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(selfProfileId))
        {
            seen.Add(selfProfileId.Trim());
        }

        if (fikaRaid?.Squadmates is { Count: > 0 })
        {
            foreach (var mate in fikaRaid.Squadmates)
            {
                if (!string.IsNullOrWhiteSpace(mate.ProfileId) && seen.Add(mate.ProfileId.Trim()))
                {
                    merged.Add(mate.ProfileId.Trim());
                    if (merged.Count >= SquadProgressSnapshotProvider.MaxSquadMembers)
                    {
                        return merged;
                    }
                }
            }
        }

        foreach (var id in SquadProgressSnapshotProvider.ParseProfileIds(rawSquadIds, selfProfileId))
        {
            if (seen.Add(id))
            {
                merged.Add(id);
                if (merged.Count >= SquadProgressSnapshotProvider.MaxSquadMembers)
                {
                    break;
                }
            }
        }

        return merged;
    }

    private static string? ReadQueryParam(HttpContext context, string name)
        => context.Request.Query.TryGetValue(name, out var values) ? values.ToString() : null;

    private static bool ReadBoolQueryParam(HttpContext context, string name)
    {
        var raw = ReadQueryParam(context, name);
        return string.Equals(raw, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(raw, "1", StringComparison.Ordinal);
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
