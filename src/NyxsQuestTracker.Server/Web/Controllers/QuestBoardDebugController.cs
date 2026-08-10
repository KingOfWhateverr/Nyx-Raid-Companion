using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Status;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardDebugController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly QuestBoardRuntimeSettingsStore _runtimeSettings;

    public QuestBoardDebugController(
        ISptLogger<NyxsQuestTrackerMod> logger,
        QuestBoardRuntimeSettingsStore runtimeSettings)
    {
        _logger = logger;
        _runtimeSettings = runtimeSettings;
    }

    [HttpGet("debug/raw-quest-db")]
    [HttpPost("debug/raw-quest-db")]
    public Task GetRawQuestDatabaseAsync()
        => RunIfEnabledAsync(() => QuestBoardDebugEndpoints.HandleRawQuestDbAsync(HttpContext, _logger));

    [HttpGet("debug/location-hints")]
    [HttpPost("debug/location-hints")]
    public Task GetLocationHintsAsync()
        => RunIfEnabledAsync(() => QuestBoardDebugEndpoints.HandleLocationHintsAsync(HttpContext, _logger));

    private Task RunIfEnabledAsync(Func<Task> action)
    {
        if (_runtimeSettings.Get().EnableDebugEndpoints)
        {
            return action();
        }

        Response.StatusCode = StatusCodes.Status404NotFound;
        return Task.CompletedTask;
    }
}
