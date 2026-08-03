using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardProgressEndpoints
{
    public static void Register(IEndpointRouteBuilder app, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        app.MapGet(QuestBoardRoutes.UnderRoot("api/profiles"), context => HandleProfilesAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/status/version"), context => HandleStatusVersionAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/status"), context => HandleStatusAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/hideout/version"), context => HandleHideoutVersionAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/hideout"), context => HandleHideoutAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/skills/version"), context => HandleSkillsVersionAsync(context, logger));
        app.MapGet(QuestBoardRoutes.UnderRoot("api/skills"), context => HandleSkillsAsync(context, logger));
    }

    private static async Task HandleProfilesAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/profiles");
        try
        {
            var provider = context.RequestServices.GetRequiredService<ProfileCatalogProvider>();
            var dto = provider.Build();
            perf.Set("profileCount", dto.Profiles.Count);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Profiles endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "profiles_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleStatusVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/status/version");
        try
        {
            var profileId = ReadProfileId(context);
            perf.Set("requestedProfile", profileId ?? "<selected>");

            var provider = context.RequestServices.GetRequiredService<ProfileQuestStatusSnapshotProvider>();
            var dto = provider.BuildStatusVersion(profileId);
            perf.Set("profileId", dto.Profile.ProfileId).Set("statusVersion", dto.StatusVersion).Set("indexVersion", dto.IndexVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Status version endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "status_version_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleStatusAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/status");
        try
        {
            var profileId = ReadProfileId(context);
            var knownStatusVersion = ReadKnownStatusVersion(context);
            perf.Set("requestedProfile", profileId ?? "<selected>").Set("hasKnownVersion", !string.IsNullOrWhiteSpace(knownStatusVersion));

            var provider = context.RequestServices.GetRequiredService<ProfileQuestStatusSnapshotProvider>();
            var prepared = provider.PrepareStatusSnapshot(profileId);
            var version = ProfileQuestStatusSnapshotProvider.BuildStatusVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownStatusVersion))
            {
                if (string.Equals(version.StatusVersion, knownStatusVersion, StringComparison.OrdinalIgnoreCase))
                {
                    perf.Set("mode", "unchanged").Set("profileId", version.Profile.ProfileId).Set("statusVersion", version.StatusVersion);
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(provider.BuildUnchangedStatus(version));
                    return;
                }
            }

            var dto = provider.BuildStatusSnapshot(prepared);
            perf.Set("mode", "full")
                .Set("profileId", dto.Profile.ProfileId)
                .Set("statusVersion", dto.StatusVersion)
                .Set("questCount", dto.Stats.QuestCount)
                .Set("objectiveCount", dto.Stats.ObjectiveCount);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Status endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "status_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleHideoutVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/hideout/version");
        try
        {
            var profileId = ReadProfileId(context);
            perf.Set("requestedProfile", profileId ?? "<selected>");

            var provider = context.RequestServices.GetRequiredService<ProfileHideoutProgressSnapshotProvider>();
            var dto = provider.BuildVersion(profileId);
            perf.Set("profileId", dto.Profile.ProfileId).Set("hideoutVersion", dto.HideoutVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Hideout version endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "hideout_version_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleHideoutAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/hideout");
        try
        {
            var profileId = ReadProfileId(context);
            var knownHideoutVersion = ReadKnownHideoutVersion(context);
            perf.Set("requestedProfile", profileId ?? "<selected>").Set("hasKnownVersion", !string.IsNullOrWhiteSpace(knownHideoutVersion));

            var provider = context.RequestServices.GetRequiredService<ProfileHideoutProgressSnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileHideoutProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownHideoutVersion))
            {
                if (string.Equals(version.HideoutVersion, knownHideoutVersion, StringComparison.OrdinalIgnoreCase))
                {
                    perf.Set("mode", "unchanged").Set("profileId", version.Profile.ProfileId).Set("hideoutVersion", version.HideoutVersion);
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                    return;
                }
            }

            var dto = provider.Build(prepared);
            perf.Set("mode", "full").Set("hideoutVersion", dto.HideoutVersion).Set("areaCount", dto.Areas.Count);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Hideout endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "hideout_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleSkillsVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/skills/version");
        try
        {
            var profileId = ReadProfileId(context);
            perf.Set("requestedProfile", profileId ?? "<selected>");

            var provider = context.RequestServices.GetRequiredService<ProfileSkillProgressSnapshotProvider>();
            var dto = provider.BuildVersion(profileId);
            perf.Set("profileId", dto.Profile.ProfileId).Set("skillsVersion", dto.SkillsVersion).Set("indexVersion", dto.IndexVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Skills version endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "skills_version_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static async Task HandleSkillsAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/skills");
        try
        {
            var profileId = ReadProfileId(context);
            var knownSkillsVersion = ReadKnownSkillsVersion(context);
            perf.Set("requestedProfile", profileId ?? "<selected>").Set("hasKnownVersion", !string.IsNullOrWhiteSpace(knownSkillsVersion));

            var provider = context.RequestServices.GetRequiredService<ProfileSkillProgressSnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileSkillProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownSkillsVersion))
            {
                if (string.Equals(version.SkillsVersion, knownSkillsVersion, StringComparison.OrdinalIgnoreCase))
                {
                    perf.Set("mode", "unchanged").Set("profileId", version.Profile.ProfileId).Set("skillsVersion", version.SkillsVersion);
                    context.Response.Headers["Cache-Control"] = "no-store";
                    await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                    return;
                }
            }

            var dto = provider.Build(prepared);
            perf.Set("mode", "full").Set("skillsVersion", dto.SkillsVersion).Set("skillGroupCount", dto.Groups.Count);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Skills endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "skills_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    private static string? ReadProfileId(HttpContext context)
        => context.Request.Query["profileId"].FirstOrDefault();

    private static string? ReadKnownStatusVersion(HttpContext context)
        => context.Request.Query["knownStatusVersion"].FirstOrDefault();

    private static string? ReadKnownHideoutVersion(HttpContext context)
        => context.Request.Query["knownHideoutVersion"].FirstOrDefault();

    private static string? ReadKnownSkillsVersion(HttpContext context)
        => context.Request.Query["knownSkillsVersion"].FirstOrDefault();
}
