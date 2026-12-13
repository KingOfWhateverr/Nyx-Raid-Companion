using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardAdminController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardAdminController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpPost("api/admin/rebuild")]
    public Task RebuildAsync()
        => RaidBoardAdminEndpoints.HandleManualRebuildAsync(HttpContext, _logger);

    [HttpGet("api/admin/rebuild/status")]
    public Task GetRebuildStatusAsync()
        => RaidBoardAdminEndpoints.HandleRebuildStatusAsync(HttpContext, _logger);
}
