using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardIndexController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestBoardIndexController(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/index")]
    [HttpPost("api/index")]
    public Task GetIndexTreeAsync()
        => QuestBoardIndexEndpoints.HandleIndexTreeAsync(HttpContext, _logger);

    [HttpGet("api/v1/index")]
    [HttpPost("api/v1/index")]
    public Task GetIndexAsync()
        => QuestBoardIndexEndpoints.HandleIndexDtoAsync(HttpContext, _logger);

    [HttpGet("api/v1/client/zones")]
    public Task GetClientZonesAsync()
        => QuestBoardIndexEndpoints.HandleClientZonesGetAsync(HttpContext, _logger);

    [HttpPost("api/v1/client/zones")]
    public Task SetClientZonesAsync()
        => QuestBoardIndexEndpoints.HandleClientZonesPostAsync(HttpContext, _logger);
}
