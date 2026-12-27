using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

// Browsers opening /raidboard lack the Tarkov client's encrypted session headers.
// Allow anonymous access on SPT's host, which binds to localhost by default.
[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardSettingsController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardSettingsController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/settings/task-visibility")]
    [HttpGet("api/settings/quest-visibility")]
    public Task GetTaskVisibilityAsync()
        => RaidBoardSettingsEndpoints.HandleTaskVisibilityGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/task-visibility")]
    [HttpPost("api/settings/quest-visibility")]
    public Task SetTaskVisibilityAsync()
        => RaidBoardSettingsEndpoints.HandleTaskVisibilityPostAsync(HttpContext, _logger);

    [HttpGet("api/settings/locale")]
    public Task GetLocaleAsync()
        => RaidBoardSettingsEndpoints.HandleLocaleGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/locale")]
    public Task SetLocaleAsync()
        => RaidBoardSettingsEndpoints.HandleLocalePostAsync(HttpContext, _logger);

    [HttpPost("api/settings/profile")]
    public Task SetProfileAsync()
        => RaidBoardSettingsEndpoints.HandleProfilePostAsync(HttpContext, _logger);

    [HttpGet("api/settings/pins")]
    public Task GetPinsAsync()
        => RaidBoardSettingsEndpoints.HandlePinsGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/pins")]
    public Task SetPinsAsync()
        => RaidBoardSettingsEndpoints.HandlePinsPostAsync(HttpContext, _logger);

    [HttpGet("api/settings/notes")]
    public Task GetNotesAsync()
        => RaidBoardSettingsEndpoints.HandleNotesGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/notes")]
    public Task SetNotesAsync()
        => RaidBoardSettingsEndpoints.HandleNotesPostAsync(HttpContext, _logger);
}
