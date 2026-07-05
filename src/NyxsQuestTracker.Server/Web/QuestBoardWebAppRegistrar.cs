using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;

namespace NyxsQuestTracker.Server.Web;

internal static class QuestBoardWebAppRegistrar
{
    private static int s_registered;

    public static void EnsureRegistered(WebApplication app, Action<string>? log = null)
    {
        if (System.Threading.Interlocked.CompareExchange(ref s_registered, 1, 1) == 1)
        {
            return;
        }

        try
        {
            // Multiple capture points can fire during dev reloads; register once.
            if (System.Threading.Interlocked.CompareExchange(ref s_registered, 1, 0) != 0)
            {
                return;
            }

            // Resolve endpoints from DI once the captured WebApplication is available.
            using var scope = app.Services.CreateScope();
            var endpoints = scope.ServiceProvider.GetRequiredService<NyxsQuestTrackerWebAppEndpoints>();

            endpoints.RegisterEndpoints(app);

            var provider = scope.ServiceProvider.GetRequiredService<QuestIndexProvider>();
            provider.KickoffStartupWarmAsync();

            log?.Invoke("[Nyx''s Quest Tracker] QuestBoard endpoints registered (capture).");
        }
        catch (Exception ex)
        {
            // Leave the gate open after a failed registration attempt.
            System.Threading.Interlocked.Exchange(ref s_registered, 0);
            log?.Invoke($"[Nyx''s Quest Tracker] EnsureRegistered failed: {ex}");
        }
    }
}
