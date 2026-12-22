using NyxRaidCompanion.Server.Story;
using NyxRaidCompanion.Server.Util;

namespace NyxRaidCompanion.Server.Web.Endpoints;

internal static class RaidBoardStoryEndpoints
{
    internal static async Task HandleAsync(HttpContext context, ISptLogger<NyxRaidCompanionMod> logger, bool status)
    {
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            var services = context.RequestServices;
            if (!status)
            {
                await context.Response.WriteAsJsonAsync(services.GetRequiredService<StoryIndexProvider>().Get());
                return;
            }
            var selected = services.GetRequiredService<SelectedPmcProfileResolver>().Resolve(context.Request.Query["profileId"].FirstOrDefault());
            var snapshot = services.GetRequiredService<ProfileStoryStatusSnapshotProvider>().Get(new(selected));
            await context.Response.WriteAsJsonAsync(ProfileStoryStatusSnapshotProvider.Response(snapshot, context.Request.Query["knownStoryStatusVersion"].FirstOrDefault()));
        }
        catch (Exception ex)
        {
            RaidBoardEndpointUtilities.LogFailureRateLimited(logger, "Story endpoint", ex);
            context.Response.StatusCode = 500;
            await context.Response.WriteAsJsonAsync(new { ok = false, error = "story_endpoint_failed" });
        }
    }
}
