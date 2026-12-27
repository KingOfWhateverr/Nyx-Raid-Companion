using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Util;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardStoryEndpoints
{
    internal static Task HandleIndexAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
        => WriteAsync(context, logger, () => context.RequestServices.GetRequiredService<StoryIndexProvider>().Get());

    internal static Task HandleStatusAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger)
        => WriteAsync(context, logger, () =>
        {
            var services = context.RequestServices;
            var selected = services.GetRequiredService<SelectedPmcProfileResolver>().Resolve(context.Request.Query["profileId"].FirstOrDefault());
            var snapshot = services.GetRequiredService<ProfileStoryStatusSnapshotProvider>().Get(new(selected));
            return ProfileStoryStatusSnapshotProvider.Response(snapshot, context.Request.Query["knownStoryStatusVersion"].FirstOrDefault());
        });

    private static async Task WriteAsync<T>(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger, Func<T> response)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            if (await RaidBoardIndexEndpoints.TryWriteColdBuildResponseAsync(context))
            {
                return;
            }

            await context.Response.WriteAsJsonAsync(response());
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Story endpoint", ex);
            context.Response.StatusCode = 500;
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "story_endpoint_failed" });
        }
    }
}
