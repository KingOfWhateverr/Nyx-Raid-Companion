using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardSettingsController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestBoardSettingsController(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/settings/quest-visibility")]
    public Task GetQuestVisibilityAsync()
        => QuestBoardSettingsEndpoints.HandleQuestVisibilityGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/quest-visibility")]
    public Task SetQuestVisibilityAsync()
        => QuestBoardSettingsEndpoints.HandleQuestVisibilityPostAsync(HttpContext, _logger);

    [HttpGet("api/settings/locale")]
    public Task GetLocaleAsync()
        => QuestBoardSettingsEndpoints.HandleLocaleGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/locale")]
    public Task SetLocaleAsync()
        => QuestBoardSettingsEndpoints.HandleLocalePostAsync(HttpContext, _logger);

    [HttpPost("api/settings/profile")]
    public Task SetProfileAsync()
        => QuestBoardSettingsEndpoints.HandleProfilePostAsync(HttpContext, _logger);

    [HttpGet("api/settings/pins")]
    public Task GetPinsAsync()
        => QuestBoardSettingsEndpoints.HandlePinsGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/pins")]
    public Task SetPinsAsync()
        => QuestBoardSettingsEndpoints.HandlePinsPostAsync(HttpContext, _logger);

    [HttpGet("api/settings/notes")]
    public Task GetNotesAsync()
        => QuestBoardSettingsEndpoints.HandleNotesGetAsync(HttpContext, _logger);

    [HttpPost("api/settings/notes")]
    public Task SetNotesAsync()
        => QuestBoardSettingsEndpoints.HandleNotesPostAsync(HttpContext, _logger);
}
