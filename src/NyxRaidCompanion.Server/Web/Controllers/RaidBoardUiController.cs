using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardUiController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardUiController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet]
    public Task RenderRaidBoardPageAsync()
        => RaidBoardUiEndpoints.RenderRaidBoardPageAsync(HttpContext);

    [HttpGet("assets/app.css")]
    public Task GetAppCssAsync()
        => RaidBoardUiEndpoints.HandleAppCssAsync(HttpContext);

    [HttpGet("assets/app.js")]
    public Task GetAppJsAsync()
        => RaidBoardUiEndpoints.HandleAppJsAsync(HttpContext);

    [HttpGet("assets/maps/{bannerFile}")]
    public Task WriteMapBannerAsync()
        => RaidBoardUiEndpoints.WriteMapBannerAsync(HttpContext);

    [HttpGet("assets/traders/{traderId}")]
    public Task WriteTraderAvatarAsync()
        => RaidBoardUiEndpoints.WriteTraderAvatarAsync(HttpContext);

    [HttpGet("assets/achievements/{iconFile}")]
    public Task WriteAchievementIconAsync()
        => RaidBoardUiEndpoints.WriteAchievementIconAsync(HttpContext);

    [HttpGet("api/meta")]
    public Task WriteMetaAsync()
        => RaidBoardUiEndpoints.WriteMetaAsync(HttpContext, _logger);

    [HttpGet("ping")]
    public Task WritePingAsync()
        => RaidBoardUiEndpoints.WritePingAsync(HttpContext);
}
