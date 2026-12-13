using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxRaidCompanion.Server.Web.Endpoints;

namespace NyxRaidCompanion.Server.Web.Controllers;

[AllowAnonymous]
[Route(RaidBoardRoutes.ControllerRoot)]
public sealed class RaidBoardSettingsController : ControllerBase
{
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;

    public RaidBoardSettingsController(ISptLogger<NyxRaidCompanionMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/settings/quest-visibility")]
    public Task GetQuestVisibilityAsync()
        => RaidBoardSettingsEndpoints.HandleQuestVisibilityGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/quest-visibility")]
    public Task SetQuestVisibilityAsync()
        => RaidBoardSettingsEndpoints.HandleQuestVisibilityPostAsync(HttpContext, _logger);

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
