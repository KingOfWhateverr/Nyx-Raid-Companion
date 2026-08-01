#nullable enable
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Microsoft.AspNetCore.Builder;
using NyxsQuestTracker.Server.Web;

namespace NyxsQuestTracker.Server.Patching;

// Capture the ASP.NET host early enough to attach QuestBoard endpoint routing.
internal static class SptWebApplicationCapturePatch
{
    private static int s_patched;
    private static string s_status = "not initialized";

    internal static string Status => System.Threading.Volatile.Read(ref s_status);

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

            // Prefer WebApplicationBuilder.Build().
            var builderPatched = PatchIfFound(
                harmony,
                typeName: "Microsoft.AspNetCore.Builder.WebApplicationBuilder",
                methodName: "Build",
                postfixName: nameof(WebApplicationBuilder_Build_Postfix));

            // Also handle WebApplication.Create(string[] args).
            var createPatched = PatchIfFound(
                harmony,
                typeName: "Microsoft.AspNetCore.Builder.WebApplication",
                methodName: "Create",
                postfixName: nameof(WebApplication_Create_Postfix),
                args: new[] { typeof(string[]) });

            s_status =
                $"builder-build={FormatStatus(builderPatched)}, " +
                $"web-application-create={FormatStatus(createPatched)}";
        }
        catch (Exception exception)
        {
            s_status = $"failed ({exception.GetType().Name}: {exception.Message})";
        }
    }

    private static bool PatchIfFound(
        Harmony harmony,
        string typeName,
        string methodName,
        string postfixName,
        Type[]? args = null)
    {
        var t = AccessTools.TypeByName(typeName);
        if (t is null)
            return false;

        var original = args is null
            ? AccessTools.Method(t, methodName)
            : AccessTools.Method(t, methodName, args);

        if (original is null)
            return false;

        var postfix = new HarmonyMethod(typeof(SptWebApplicationCapturePatch), postfixName);
        harmony.Patch(original, postfix: postfix);
        return true;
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

    private static string FormatStatus(bool patched)
    {
        return patched ? "patched" : "missing";
    }
}
