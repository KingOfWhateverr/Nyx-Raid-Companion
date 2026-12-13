using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardIndexController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardIndexController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/index")]
    public Task GetIndexTreeAsync()
        => RaidBoardIndexEndpoints.HandleIndexTreeAsync(HttpContext, _logger);
}
