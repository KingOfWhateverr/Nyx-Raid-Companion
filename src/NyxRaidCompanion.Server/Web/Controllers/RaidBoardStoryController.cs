using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardStoryController(ISptLogger<NyxRaidCompanionMod> logger) : ControllerBase
{
    [HttpGet("api/story/index")]
    public Task GetIndexAsync() => RaidBoardStoryEndpoints.HandleAsync(HttpContext, logger, false);
    [HttpGet("api/story/status")]
    public Task GetStatusAsync() => RaidBoardStoryEndpoints.HandleAsync(HttpContext, logger, true);
}
