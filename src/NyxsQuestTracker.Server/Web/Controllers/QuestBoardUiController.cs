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
        => QuestBoardUiEndpoints.RenderQuestBoardPageAsync(HttpContext);

    [HttpGet("css/site.css")]
    [HttpGet("assets/app.css")]
    public Task WriteSiteCssAsync()
        => QuestBoardUiEndpoints.WriteSiteCssAsync(HttpContext);

    [HttpGet("js/{asset}")]
    [HttpGet("assets/app.js")]
    public Task WriteScriptAssetAsync()
        => QuestBoardUiEndpoints.WriteScriptAssetAsync(HttpContext);

    [HttpGet("assets/map-banner/{mapId}")]
    public Task WriteMapBannerAsync()
        => QuestBoardUiEndpoints.WriteMapBannerAsync(HttpContext);

    [HttpGet("assets/trader-avatar/{traderId}")]
    public Task WriteTraderAvatarAsync()
        => QuestBoardUiEndpoints.WriteTraderAvatarAsync(HttpContext);

    [HttpGet("assets/achievement-icon/{achievementId}")]
    public Task WriteAchievementIconAsync()
        => QuestBoardUiEndpoints.WriteAchievementIconAsync(HttpContext);

    [HttpGet("api/meta")]
    public Task WriteMetaAsync()
        => QuestBoardUiEndpoints.WriteMetaAsync(HttpContext, _logger);

    [HttpGet("ping")]
    public Task WritePingAsync()
        => QuestBoardUiEndpoints.WritePingAsync(HttpContext);
}
