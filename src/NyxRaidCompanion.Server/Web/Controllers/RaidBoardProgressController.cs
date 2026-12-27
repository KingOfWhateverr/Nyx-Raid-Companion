using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

// Browsers opening /raidboard lack the Tarkov client's encrypted session headers.
// Allow anonymous access on SPT's host, which binds to localhost by default.
[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardProgressController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardProgressController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/profiles")]
    public Task GetProfilesAsync()
        => RaidBoardProgressEndpoints.HandleProfilesAsync(HttpContext, _logger);

    [HttpGet("api/versions")]
    public Task GetVersionsAsync()
        => RaidBoardProgressEndpoints.HandleVersionsAsync(HttpContext, _logger);

    [HttpGet("api/status")]
    public Task GetStatusAsync()
        => RaidBoardProgressEndpoints.HandleStatusAsync(HttpContext, _logger);

    [HttpGet("api/items")]
    public Task GetItemsAsync()
        => RaidBoardProgressEndpoints.HandleItemsAsync(HttpContext, _logger);

    [HttpGet("api/hideout")]
    public Task GetHideoutAsync()
        => RaidBoardProgressEndpoints.HandleHideoutAsync(HttpContext, _logger);

    [HttpGet("api/skills")]
    public Task GetSkillsAsync()
        => RaidBoardProgressEndpoints.HandleSkillsAsync(HttpContext, _logger);

    [HttpGet("api/achievements")]
    public Task GetAchievementsAsync()
        => RaidBoardProgressEndpoints.HandleAchievementsAsync(HttpContext, _logger);

    [HttpGet("api/squad")]
    public Task GetSquadAsync()
        => RaidBoardProgressEndpoints.HandleSquadAsync(HttpContext, _logger);
}
