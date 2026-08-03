#nullable enable
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Web;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Launcher;

namespace NyxsQuestTracker.Server.Patching;

// Launcher/client traffic is the first reliable signal for the selected SPT profile.
internal static class SptActiveProfileCapturePatch
{
    private static int s_patched;
    private static string s_status = "not initialized";

    internal static string Status => System.Threading.Volatile.Read(ref s_status);

#pragma warning disable CA2255 // ModuleInitializer required here to patch SPT session capture as early as possible.
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Init()
    {
        if (System.Threading.Interlocked.Exchange(ref s_patched, 1) != 0)
        {
            return;
        }

        try
        {
            var harmony = new Harmony("nyxsquesttracker.activeprofile.capture");

            var launcherLoginPatched = PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Controllers.LauncherController",
                methodName: "Login",
                postfixName: nameof(LauncherController_Login_Postfix),
                args: new[] { typeof(LoginRequestData) });

            var launcherV2ProfilePatched = PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Controllers.LauncherV2Controller",
                methodName: "GetMiniProfileFromUsername",
                postfixName: nameof(LauncherV2Controller_GetMiniProfileFromUsername_Postfix),
                args: new[] { typeof(LoginRequestData) });

            var profileDataPatched = PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Callbacks.ProfileCallbacks",
                methodName: "GetProfileData",
                postfixName: nameof(ProfileCallbacks_GetProfileData_Postfix),
                args: new[] { typeof(string), typeof(EmptyRequestData), typeof(MongoId) });

            s_status =
                $"launcher-login={FormatStatus(launcherLoginPatched)}, " +
                $"launcher-v2-profile={FormatStatus(launcherV2ProfilePatched)}, " +
                $"profile-data={FormatStatus(profileDataPatched)}";
        }
        catch (Exception exception)
        {
            s_status = $"failed ({exception.GetType().Name}: {exception.Message})";
        }
    }

    private static bool PatchIfFound(Harmony harmony, string typeName, string methodName, string postfixName, Type[] args)
    {
        var type = AccessTools.TypeByName(typeName);
        if (type is null)
        {
            return false;
        }

        var original = AccessTools.Method(type, methodName, args);
        if (original is null)
        {
            return false;
        }

        var postfix = new HarmonyMethod(typeof(SptActiveProfileCapturePatch), postfixName);
        harmony.Patch(original, postfix: postfix);
        return true;
    }

    // ReSharper disable once InconsistentNaming
    private static void LauncherController_Login_Postfix(MongoId __result)
    {
        Observe(__result);
    }

    // ReSharper disable once InconsistentNaming
    private static void LauncherV2Controller_GetMiniProfileFromUsername_Postfix(MiniProfile __result)
    {
        Observe(__result?.ProfileId);
    }

    // ReSharper disable once InconsistentNaming
    private static void ProfileCallbacks_GetProfileData_Postfix(MongoId sessionID)
    {
        Observe(sessionID);
    }

    private static void Observe(MongoId profileId)
    {
        if (profileId.IsEmpty)
        {
            return;
        }

        Observe(profileId.ToString());
    }

    private static void Observe(string? profileId)
    {
        var profileIdText = profileId?.Trim();
        if (string.IsNullOrWhiteSpace(profileIdText))
        {
            return;
        }

        var app = SptWebApplicationHolder.Instance;
        if (app is null)
        {
            return;
        }

        try
        {
            using var scope = app.Services.CreateScope();
            scope.ServiceProvider.GetService<ActiveProfileTracker>()?.ObserveProfileId(profileIdText);
        }
        catch
        {
            // Active profile tracking must never affect normal SPT request handling.
        }
    }

    private static string FormatStatus(bool patched)
    {
        return patched ? "patched" : "missing";
    }
}
