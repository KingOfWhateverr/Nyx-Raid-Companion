using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using NyxsQuestTracker.Server.Web.Endpoints;

namespace NyxsQuestTracker.Server.Web.Controllers;

[AllowAnonymous]
[Route(QuestBoardRoutes.ControllerRoot)]
public sealed class QuestBoardProgressController : ControllerBase
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestBoardProgressController(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    [HttpGet("api/profiles")]
    public Task GetProfilesAsync()
        => QuestBoardProgressEndpoints.HandleProfilesAsync(HttpContext, _logger);

    [HttpGet("api/status/version")]
    public Task GetStatusVersionAsync()
        => QuestBoardProgressEndpoints.HandleStatusVersionAsync(HttpContext, _logger);

    [HttpGet("api/status")]
    public Task GetStatusAsync()
        => QuestBoardProgressEndpoints.HandleStatusAsync(HttpContext, _logger);

    [HttpGet("api/items/version")]
    public Task GetItemsVersionAsync()
        => QuestBoardProgressEndpoints.HandleItemsVersionAsync(HttpContext, _logger);

    [HttpGet("api/items")]
    public Task GetItemsAsync()
        => QuestBoardProgressEndpoints.HandleItemsAsync(HttpContext, _logger);

    [HttpGet("api/hideout/version")]
    public Task GetHideoutVersionAsync()
        => QuestBoardProgressEndpoints.HandleHideoutVersionAsync(HttpContext, _logger);

    [HttpGet("api/hideout")]
    public Task GetHideoutAsync()
        => QuestBoardProgressEndpoints.HandleHideoutAsync(HttpContext, _logger);

    [HttpGet("api/skills/version")]
    public Task GetSkillsVersionAsync()
        => QuestBoardProgressEndpoints.HandleSkillsVersionAsync(HttpContext, _logger);

    [HttpGet("api/skills")]
    public Task GetSkillsAsync()
        => QuestBoardProgressEndpoints.HandleSkillsAsync(HttpContext, _logger);

    [HttpGet("api/achievements/version")]
    public Task GetAchievementsVersionAsync()
        => QuestBoardProgressEndpoints.HandleAchievementsVersionAsync(HttpContext, _logger);

    [HttpGet("api/achievements")]
    public Task GetAchievementsAsync()
        => QuestBoardProgressEndpoints.HandleAchievementsAsync(HttpContext, _logger);
}
