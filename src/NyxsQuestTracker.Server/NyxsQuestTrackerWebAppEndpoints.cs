using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.External;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server;

/// <summary>
/// Web-app build hook used by SPT to allow mods to register web UI endpoints.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class NyxsQuestTrackerWebAppEndpoints : IOnWebAppBuildModAsync
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    /// <summary>
    /// Initializes QuestBoard endpoint registration.
    /// </summary>
    /// <param name="logger">SPT logger.</param>
    public NyxsQuestTrackerWebAppEndpoints(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    /// <summary>
    /// Registers QuestBoard endpoints onto an <see cref="IEndpointRouteBuilder"/>.
    /// </summary>
    /// <remarks>
    /// This overload is used when SPT exposes only the route builder abstraction.
    /// </remarks>
    /// <param name="endpoints">Route builder to attach endpoints to.</param>
    public void Register(IEndpointRouteBuilder endpoints)
    {
        RegisterEndpoints(endpoints);
    }

    /// <inheritdoc />
    public Task OnWebAppBuildAsync()
    {
        return Task.CompletedTask;
    }

    internal void RegisterEndpoints(IEndpointRouteBuilder app)
    {
        QuestBoardUiEndpoints.Register(app, _logger);
        QuestBoardSettingsEndpoints.Register(app, _logger);
        QuestBoardAdminEndpoints.Register(app, _logger);
        QuestBoardIndexEndpoints.Register(app, _logger);
        QuestBoardProgressEndpoints.Register(app, _logger);
        QuestBoardDebugEndpoints.Register(app, _logger);
    }
}
