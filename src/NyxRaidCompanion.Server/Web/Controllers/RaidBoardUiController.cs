using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Prestige;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

// Browsers opening /raidboard lack the Tarkov client's encrypted session headers.
// Allow anonymous access on SPT's host, which binds to localhost by default.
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

    [HttpGet("assets/prestige/{prestigeId}")]
    public IActionResult GetPrestigeIcon(string prestigeId, [FromServices] PrestigeIconResolver? icons = null)
    {
        if (icons?.TryGetIconFilePath(prestigeId, out var file) != true || file is null)
        {
            return NotFound();
        }

        Response.Headers.CacheControl = "public,max-age=86400";
        return PhysicalFile(file, Ui.RaidBoardUiMetadataHelper.GetImageContentType(file));
    }

    [HttpGet("assets/tasks/{taskId}")]
    public Task WriteTaskImageAsync()
        => RaidBoardUiEndpoints.WriteTaskImageAsync(HttpContext);

    [HttpGet("assets/handbook/{iconFile}")]
    public Task WriteHandbookIconAsync()
        => RaidBoardUiEndpoints.WriteHandbookIconAsync(HttpContext);

    [HttpGet("assets/factions/{side}")]
    public Task WriteFactionCrestAsync()
        => RaidBoardUiEndpoints.WriteFactionCrestAsync(HttpContext);

    [HttpGet("assets/hideout/{iconName}")]
    public Task WriteHideoutIconAsync()
        => RaidBoardUiEndpoints.WriteHideoutIconAsync(HttpContext);

    [HttpGet("api/meta")]
    public Task WriteMetaAsync()
        => RaidBoardUiEndpoints.WriteMetaAsync(HttpContext, _logger);

    [HttpGet("ping")]
    public Task WritePingAsync()
        => RaidBoardUiEndpoints.WritePingAsync(HttpContext);
}
