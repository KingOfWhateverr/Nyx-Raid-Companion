using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NyxRaidCompanion.Server.Hideout;
using NyxRaidCompanion.Server.Indexing;
using NyxRaidCompanion.Server.Story;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Status;

// Soft-reflection listener for TimeGates live web-UI updates (/timegates).
// When TimeGates mutates story delays or craft times at runtime without restarting SPT,
// immediately invalidate Nyx's static caches and trigger a non-blocking index rebuild.
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 100_001)]
public sealed class TimeGatesChangeWatcher : IOnLoad
{
    private const string ConfigStoreTypeName = "TimeGates.TimeGatesConfigStore";

    private readonly IServiceProvider _serviceProvider;
    private readonly HideoutProductionCatalogFileService _productionCatalog;
    private readonly StoryIndexProvider _storyIndexProvider;
    private readonly TaskIndexProvider _taskIndexProvider;
    private readonly ISptLogger<NyxRaidCompanionMod> _logger;
    private readonly RaidBoardSnapshotCache? _snapshotCache;
    private bool _subscribed;

    public TimeGatesChangeWatcher(
        IServiceProvider serviceProvider,
        HideoutProductionCatalogFileService productionCatalog,
        StoryIndexProvider storyIndexProvider,
        TaskIndexProvider taskIndexProvider,
        ISptLogger<NyxRaidCompanionMod> logger,
        RaidBoardSnapshotCache? snapshotCache = null)
    {
        _serviceProvider = serviceProvider;
        _productionCatalog = productionCatalog;
        _storyIndexProvider = storyIndexProvider;
        _taskIndexProvider = taskIndexProvider;
        _logger = logger;
        _snapshotCache = snapshotCache;
    }

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TrySubscribe();
        return Task.CompletedTask;
    }

    internal bool TrySubscribe()
    {
        if (_subscribed)
        {
            return true;
        }

        try
        {
            Type? storeType = null;
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                storeType = assembly.GetType(ConfigStoreTypeName, throwOnError: false);
                if (storeType is not null)
                {
                    break;
                }
            }

            if (storeType is null)
            {
                return false;
            }

            var storeInstance = _serviceProvider.GetService(storeType);
            if (storeInstance is null)
            {
                return false;
            }

            var changedEvent = storeType.GetEvent("ConfigChanged", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (changedEvent?.EventHandlerType is null)
            {
                return false;
            }

            var handlerMethod = typeof(TimeGatesChangeWatcher).GetMethod(
                nameof(OnTimeGatesConfigChanged),
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (handlerMethod is null)
            {
                return false;
            }

            var del = Delegate.CreateDelegate(changedEvent.EventHandlerType, this, handlerMethod, throwOnBindFailure: false);
            if (del is null)
            {
                return false;
            }

            changedEvent.AddEventHandler(storeInstance, del);
            _subscribed = true;
            return true;
        }
        catch
        {
            // Optional integration — never block startup if TimeGates is absent or changes its event signature.
            return false;
        }
    }

    private void OnTimeGatesConfigChanged(string? reason)
    {
        try
        {
            _productionCatalog.Invalidate();
            (_serviceProvider.GetService(typeof(HideoutCatalogFileService)) as HideoutCatalogFileService)?.Invalidate();
            (_serviceProvider.GetService(typeof(HideoutTaskProductionUnlockIndex)) as HideoutTaskProductionUnlockIndex)?.Invalidate();
            _storyIndexProvider.Invalidate();
            _snapshotCache?.Clear();
            (_serviceProvider.GetService(typeof(TaskIndexBuilder)) as TaskIndexBuilder)?.InvalidateDelayChecksumCache();
            TaskIndexProvider.InvalidateDependentStaticCaches();
            _taskIndexProvider.TryKickoffRebuildAsync("timegates_changed");
            _logger.Info($"{NyxRaidCompanionMod.LogPrefix} Refreshed caches after TimeGates update ({reason ?? "applied"}).");
        }
        catch (Exception ex)
        {
            _logger.Warning($"{NyxRaidCompanionMod.LogPrefix} Failed handling TimeGates update: {ex.Message}");
        }
    }
}
