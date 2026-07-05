using System.Threading.Tasks;
using Microsoft.AspNetCore.Routing;
using NyxsQuestTracker.Server.Web.Endpoints;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.External;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server;

[Injectable(InjectionType.Singleton)]
public sealed class NyxsQuestTrackerWebAppEndpoints : IOnWebAppBuildModAsync
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public NyxsQuestTrackerWebAppEndpoints(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public void Register(IEndpointRouteBuilder endpoints)
    {
        RegisterEndpoints(endpoints);
    }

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
