using System;
using System.Threading.Tasks;
using NyxsQuestTracker.Server.Indexing;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Startup;

/// <summary>
/// Triggers a best-effort quest index warm/persist during the official SPT startup lifecycle.
/// <para>
/// This runs after the database import phase (PostDBModLoader) and kicks off the build asynchronously
/// so the SPT server can finish starting even if a full rebuild is required.
/// </para>
/// </summary>
[Injectable(InjectionType.Singleton, typePriority: OnLoadOrder.PostDBModLoader + 10)]
public sealed class QuestBoardStartupWarm : IOnLoad
{
    private readonly QuestIndexProvider _indexProvider;
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    /// <summary>Creates the startup warm coordinator.</summary>
    /// <summary>Creates the startup warm component.</summary>
    /// <param name="indexProvider">Quest index provider.</param>
    /// <param name="logger">SPT logger.</param>
    public QuestBoardStartupWarm(QuestIndexProvider indexProvider, ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _indexProvider = indexProvider;
        _logger = logger;
    }

    /// <summary>Kicks off a best-effort index warm/persist on startup.</summary>
    public Task OnLoad()
    {
        try
        {
            _indexProvider.KickoffStartupWarmAsync();
        }
        catch (Exception ex)
        {
            // Never block server startup. Endpoints can still build lazily on first request.
            _logger.Error($"[Nyx''s Quest Tracker] Post-DB startup warm kickoff failed (ignored): {ex}");
        }

        return Task.CompletedTask;
    }
}
