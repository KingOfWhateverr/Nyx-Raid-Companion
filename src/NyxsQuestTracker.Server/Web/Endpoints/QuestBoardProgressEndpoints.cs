using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Achievements;
using NyxsQuestTracker.Server.Diagnostics;
using NyxsQuestTracker.Server.Hideout;
using NyxsQuestTracker.Server.Items;
using NyxsQuestTracker.Server.Skills;
using NyxsQuestTracker.Server.Status;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Web.Endpoints;

internal static class QuestBoardProgressEndpoints
{
    internal static async Task HandleProfilesAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleStatusVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleStatusAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleHideoutVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleItemsVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/items/version");
        try
        {
            var profileId = ReadProfileId(context);
            perf.Set("requestedProfile", profileId ?? "<selected>");

            var provider = context.RequestServices.GetRequiredService<ProfileRequiredItemInventorySnapshotProvider>();
            var dto = provider.BuildVersion(profileId);
            perf.Set("profileId", dto.Profile.ProfileId)
                .Set("itemsVersion", dto.ItemsVersion)
                .Set("trackedTemplateCount", dto.TrackedTemplateCount);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Required items version endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "items_version_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    internal static async Task HandleItemsAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/items");
        try
        {
            var profileId = ReadProfileId(context);
            var knownItemsVersion = ReadKnownItemsVersion(context);
            perf.Set("requestedProfile", profileId ?? "<selected>")
                .Set("hasKnownVersion", !string.IsNullOrWhiteSpace(knownItemsVersion));

            var provider = context.RequestServices.GetRequiredService<ProfileRequiredItemInventorySnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileRequiredItemInventorySnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownItemsVersion)
                && string.Equals(version.ItemsVersion, knownItemsVersion, StringComparison.OrdinalIgnoreCase))
            {
                perf.Set("mode", "unchanged")
                    .Set("profileId", version.Profile.ProfileId)
                    .Set("itemsVersion", version.ItemsVersion);
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(ProfileRequiredItemInventorySnapshotProvider.BuildUnchanged(version));
                return;
            }

            var dto = ProfileRequiredItemInventorySnapshotProvider.Build(prepared);
            perf.Set("mode", "full")
                .Set("profileId", dto.Profile.ProfileId)
                .Set("itemsVersion", dto.ItemsVersion)
                .Set("ownedTemplateCount", dto.Items.Count);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Required items endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "items_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    internal static async Task HandleHideoutAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleSkillsVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleSkillsAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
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

    internal static async Task HandleAchievementsVersionAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/achievements/version");
        try
        {
            var profileId = ReadProfileId(context);
            perf.Set("requestedProfile", profileId ?? "<selected>");

            var provider = context.RequestServices.GetRequiredService<ProfileAchievementProgressSnapshotProvider>();
            var dto = provider.BuildVersion(profileId);
            perf.Set("profileId", dto.Profile.ProfileId).Set("achievementsVersion", dto.AchievementsVersion);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Achievements version endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "achievements_version_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
        }
    }

    internal static async Task HandleAchievementsAsync(HttpContext context, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        using var perf = QuestBoardPerformanceLogScope.Start(context, logger, "/api/achievements");
        try
        {
            var profileId = ReadProfileId(context);
            var knownAchievementsVersion = ReadKnownAchievementsVersion(context);
            perf.Set("requestedProfile", profileId ?? "<selected>").Set("hasKnownVersion", !string.IsNullOrWhiteSpace(knownAchievementsVersion));

            var provider = context.RequestServices.GetRequiredService<ProfileAchievementProgressSnapshotProvider>();
            var prepared = provider.PrepareSnapshot(profileId);
            var version = ProfileAchievementProgressSnapshotProvider.BuildVersion(prepared);

            if (!string.IsNullOrWhiteSpace(knownAchievementsVersion)
                && string.Equals(version.AchievementsVersion, knownAchievementsVersion, StringComparison.OrdinalIgnoreCase))
            {
                perf.Set("mode", "unchanged").Set("profileId", version.Profile.ProfileId).Set("achievementsVersion", version.AchievementsVersion);
                context.Response.Headers["Cache-Control"] = "no-store";
                await context.Response.WriteAsJsonAsync(provider.BuildUnchanged(version));
                return;
            }

            var dto = provider.Build(prepared);
            perf.Set("mode", "full").Set("profileId", dto.Profile.ProfileId).Set("achievementsVersion", dto.AchievementsVersion).Set("achievementCount", dto.Achievements.Count);

            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(dto);
        }
        catch (Exception ex)
        {
            perf.Set("error", true);
            QuestBoardEndpointUtilities.LogFailureRateLimited(logger, "Achievements endpoint", ex);
            context.Response.StatusCode = 500;
            context.Response.Headers["Cache-Control"] = "no-store";
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "achievements_endpoint_failed" }, QuestBoardEndpointUtilities.DumpJsonOptions);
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

    private static string? ReadKnownItemsVersion(HttpContext context)
        => context.Request.Query["knownItemsVersion"].FirstOrDefault();

    private static string? ReadKnownAchievementsVersion(HttpContext context)
        => context.Request.Query["knownAchievementsVersion"].FirstOrDefault();
}
