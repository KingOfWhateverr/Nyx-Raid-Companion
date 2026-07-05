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

/// <summary>
/// Captures the active SPT profile after launcher/client session traffic establishes it.
/// </summary>
internal static class SptActiveProfileCapturePatch
{
    private static int s_patched;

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

            PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Controllers.LauncherController",
                methodName: "Login",
                postfixName: nameof(LauncherController_Login_Postfix),
                args: new[] { typeof(LoginRequestData) });

            PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Controllers.LauncherV2Controller",
                methodName: "GetSessionId",
                postfixName: nameof(LauncherV2Controller_GetSessionId_Postfix),
                args: new[] { typeof(LoginRequestData) });

            PatchIfFound(
                harmony,
                typeName: "SPTarkov.Server.Core.Callbacks.ProfileCallbacks",
                methodName: "GetProfileData",
                postfixName: nameof(ProfileCallbacks_GetProfileData_Postfix),
                args: new[] { typeof(string), typeof(EmptyRequestData), typeof(MongoId) });
        }
        catch
        {
            // Never fail mod load due to active-profile capture patching errors.
        }
    }

    private static void PatchIfFound(Harmony harmony, string typeName, string methodName, string postfixName, Type[] args)
    {
        var type = AccessTools.TypeByName(typeName);
        if (type is null)
        {
            return;
        }

        var original = AccessTools.Method(type, methodName, args);
        if (original is null)
        {
            return;
        }

        var postfix = new HarmonyMethod(typeof(SptActiveProfileCapturePatch), postfixName);
        harmony.Patch(original, postfix: postfix);
    }

    // ReSharper disable once InconsistentNaming
    private static void LauncherController_Login_Postfix(MongoId __result)
    {
        Observe(__result);
    }

    // ReSharper disable once InconsistentNaming
    private static void LauncherV2Controller_GetSessionId_Postfix(MongoId __result)
    {
        Observe(__result);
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

        var profileIdText = profileId.ToString();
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
            var tracker = scope.ServiceProvider.GetService<ActiveProfileTracker>();
            var changed = tracker?.ObserveProfileId(profileIdText) == true;

            if (changed)
            {
                scope.ServiceProvider.GetService<SelectedProfileStore>()?.SaveSelectedProfileId(profileIdText);
            }
        }
        catch
        {
            // Active profile tracking must never affect normal SPT request handling.
        }
    }
}
