using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

// Browsers opening /raidboard lack the Tarkov client's encrypted session headers.
// Allow anonymous access on SPT's host, which binds to localhost by default.
[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardStoryController(ISptLogger<NyxRaidCompanionMod> logger) : ControllerBase
{
    [HttpGet("api/story/index")]
    public Task GetIndexAsync() => RaidBoardStoryEndpoints.HandleIndexAsync(HttpContext, logger);
    [HttpGet("api/story/status")]
    public Task GetStatusAsync() => RaidBoardStoryEndpoints.HandleStatusAsync(HttpContext, logger);
}
