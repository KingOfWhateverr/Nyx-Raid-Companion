using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardAdminController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestBoardAdminController(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    [HttpPost("api/admin/rebuild")]
    public Task RebuildAsync()
        => QuestBoardAdminEndpoints.HandleManualRebuildAsync(HttpContext, _logger);

    [HttpGet("api/admin/rebuild/status")]
    public Task GetRebuildStatusAsync()
        => QuestBoardAdminEndpoints.HandleRebuildStatusAsync(HttpContext, _logger);
}
