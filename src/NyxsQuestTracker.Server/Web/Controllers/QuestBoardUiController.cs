using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardUiController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestBoardUiController(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    [HttpGet]
    public Task RenderQuestBoardPageAsync()
        => QuestBoardUiEndpoints.RenderQuestBoardPageAsync(HttpContext, _logger);

    [HttpGet("css/site.css")]
    public Task WriteSiteCssAsync()
        => QuestBoardUiEndpoints.WriteSiteCssAsync(HttpContext);

    [HttpGet("js/{asset}")]
    public Task WriteScriptAssetAsync()
        => QuestBoardUiEndpoints.WriteScriptAssetAsync(HttpContext);

    [HttpGet("assets/map-banner/{mapId}")]
    public Task WriteMapBannerAsync()
        => QuestBoardUiEndpoints.WriteMapBannerAsync(HttpContext);

    [HttpGet("ping")]
    public Task WritePingAsync()
        => QuestBoardUiEndpoints.WritePingAsync(HttpContext);
}
