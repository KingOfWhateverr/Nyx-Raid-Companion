using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using NyxRaidCompanion.Core;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Server.Achievements;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Items;
using NyxRaidCompanion.Server.Skills;
using NyxRaidCompanion.Server.Status;
using NyxRaidCompanion.Server.Util;
using NyxRaidCompanion.Server.Web.Endpoints;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardProgressController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardProgressController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/profiles")]
    public Task GetProfilesAsync()
        => RaidBoardProgressEndpoints.HandleProfilesAsync(HttpContext, _logger);

    [HttpGet("api/versions")]
    public async Task GetVersionsAsync()
    {
        var context = HttpContext;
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
            var resolved = new SelectedPmcProfileResult(resolver.Resolve(context.Request.Query["profileId"].FirstOrDefault()));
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
            var inRaidCharacter = (inRaid ? inraid?.Character?.Trim().ToLowerInvariant() : null) switch
            {
                "scav" or "savage" => "scav",
                "pmc" => "pmc",
                _ => null,
            };
            var story = services.GetService<Story.ProfileStoryStatusSnapshotProvider>()?.Get(resolved);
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
                inRaidCharacter, StoryIndexVersion: story?.StoryIndexVersion, StoryStatusVersion: story?.StoryStatusVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(_logger, "Versions endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "versions_endpoint_failed" }, RaidBoardEndpointUtilities.JsonOptions);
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
        return Sha256Hex.Compute($"{pinsRev}|{notesRev}|{visibilityRev}");
    }

    [HttpGet("api/status")]
    public Task GetStatusAsync()
        => RaidBoardProgressEndpoints.HandleStatusAsync(HttpContext, _logger);

    [HttpGet("api/items")]
    public Task GetItemsAsync()
        => RaidBoardProgressEndpoints.HandleItemsAsync(HttpContext, _logger);

    [HttpGet("api/hideout")]
    public Task GetHideoutAsync()
        => RaidBoardProgressEndpoints.HandleHideoutAsync(HttpContext, _logger);

    [HttpGet("api/skills")]
    public Task GetSkillsAsync()
        => RaidBoardProgressEndpoints.HandleSkillsAsync(HttpContext, _logger);

    [HttpGet("api/achievements")]
    public Task GetAchievementsAsync()
        => RaidBoardProgressEndpoints.HandleAchievementsAsync(HttpContext, _logger);
}
