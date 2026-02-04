using System;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Indexing;

namespace NyxsQuestTracker.Server.Web;

internal static class QuestBoardWebAppRegistrar
{
    private static int s_registered;

    // Back-compat shim for capture patch. Safe to call multiple times.
    public static void TryRegister(WebApplication app, Action<string>? log = null)
    {
        EnsureRegistered(app, log);
    }


    public static void EnsureRegistered(WebApplication app, Action<string>? log = null)
    {
        if (System.Threading.Interlocked.CompareExchange(ref s_registered, 1, 1) == 1)
        {
            return;
        }

        try
        {
            // Ensure we only register once even if multiple capture points fire.
            if (System.Threading.Interlocked.CompareExchange(ref s_registered, 1, 0) != 0)
            {
                return;
            }

            // Resolve the endpoints component from DI and register on the provided WebApplication.
            using var scope = app.Services.CreateScope();
            var endpoints = scope.ServiceProvider.GetRequiredService<NyxsQuestTrackerWebAppEndpoints>();

            endpoints.RegisterEndpoints(app);

            log?.Invoke("[Nyx''s Quest Tracker] QuestBoard endpoints registered (capture).");
        }
        catch (Exception ex)
        {
            // Allow retry if registration failed.
            System.Threading.Interlocked.Exchange(ref s_registered, 0);
            log?.Invoke($"[Nyx''s Quest Tracker] EnsureRegistered failed: {ex}");
        }
    }
}
