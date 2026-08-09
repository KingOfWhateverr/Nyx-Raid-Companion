using System.Threading;
using Microsoft.AspNetCore.Routing;
using NyxsQuestTracker.Server.Patching;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server;

[Injectable(InjectionType.Singleton)]
public sealed class NyxsQuestTrackerWebAppEndpoints
{
    private int _compatibilityStatusLogged;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly QuestBoardRuntimeSettingsStore _runtimeSettings;

    public NyxsQuestTrackerWebAppEndpoints(
        ISptLogger<NyxsQuestTrackerMod> logger,
        QuestBoardRuntimeSettingsStore runtimeSettings)
    {
        _logger = logger;
        _runtimeSettings = runtimeSettings;
    }

    public void Register(IEndpointRouteBuilder endpoints)
    {
        RegisterEndpoints(endpoints);
    }

    internal void RegisterEndpoints(IEndpointRouteBuilder app)
    {
        if (Interlocked.Exchange(ref _compatibilityStatusLogged, 1) == 0)
        {
            _logger.Info(
                $"[Nyx''s Quest Tracker] SPT compatibility target {NyxsQuestTrackerBuildInfo.SptVersion}: " +
                $"web capture [{SptWebApplicationCapturePatch.Status}]; " +
                $"active profile capture [{SptActiveProfileCapturePatch.Status}].");
        }

        QuestBoardUiEndpoints.Register(app, _logger);
        QuestBoardSettingsEndpoints.Register(app, _logger);
        QuestBoardAdminEndpoints.Register(app, _logger);
        QuestBoardIndexEndpoints.Register(app, _logger);
        QuestBoardProgressEndpoints.Register(app, _logger);

        if (_runtimeSettings.Get().EnableDebugEndpoints)
        {
            QuestBoardDebugEndpoints.Register(app, _logger);
        }
    }
}
