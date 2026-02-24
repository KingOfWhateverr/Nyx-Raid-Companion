#nullable enable
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Microsoft.AspNetCore.Builder;
using NyxsQuestTracker.Server.Web;

namespace NyxsQuestTracker.Server.Patching;

/// <summary>
/// Captures the host <see cref="WebApplication"/> as soon as it is built so we can register QuestBoard endpoints
/// using ASP.NET endpoint routing (Option 1).
/// </summary>
internal static class SptWebApplicationCapturePatch
{
    private static int s_patched;

    #pragma warning disable CA2255 // ModuleInitializer required here to patch ASP.NET build/create as early as possible in the SPT host.
    [ModuleInitializer]
    #pragma warning restore CA2255
    internal static void Init()
    {
        // Make patching idempotent even if the assembly is loaded multiple times in dev.
        if (System.Threading.Interlocked.Exchange(ref s_patched, 1) != 0)
            return;

        try
        {
            var harmony = new Harmony("nyxsquesttracker.webapp.capture");

            // Primary: WebApplicationBuilder.Build()
            PatchIfFound(
                harmony,
                typeName: "Microsoft.AspNetCore.Builder.WebApplicationBuilder",
                methodName: "Build",
                postfixName: nameof(WebApplicationBuilder_Build_Postfix));

            // Fallback: WebApplication.Create(string[] args)
            PatchIfFound(
                harmony,
                typeName: "Microsoft.AspNetCore.Builder.WebApplication",
                methodName: "Create",
                postfixName: nameof(WebApplication_Create_Postfix),
                args: new[] { typeof(string[]) });
        }
        catch
        {
            // Never fail mod load due to patching errors; route registration may fall back to other mechanisms.
        }
    }

    private static void PatchIfFound(Harmony harmony, string typeName, string methodName, string postfixName, Type[]? args = null)
    {
        var t = AccessTools.TypeByName(typeName);
        if (t is null)
            return;

        var original = args is null
            ? AccessTools.Method(t, methodName)
            : AccessTools.Method(t, methodName, args);

        if (original is null)
            return;

        var postfix = new HarmonyMethod(typeof(SptWebApplicationCapturePatch), postfixName);
        harmony.Patch(original, postfix: postfix);
    }

    // ReSharper disable once InconsistentNaming
    private static void WebApplicationBuilder_Build_Postfix(object __result)
    {
        if (__result is WebApplication app)
        {
            SptWebApplicationHolder.TrySet(app);
            QuestBoardWebAppRegistrar.EnsureRegistered(app);
        }
    }

    // ReSharper disable once InconsistentNaming
    private static void WebApplication_Create_Postfix(object __result)
    {
        if (__result is WebApplication app)
        {
            SptWebApplicationHolder.TrySet(app);
            QuestBoardWebAppRegistrar.EnsureRegistered(app);
        }
    }
}

