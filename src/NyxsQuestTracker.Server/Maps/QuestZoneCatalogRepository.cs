using System;
using System.IO;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Maps;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

[Injectable(InjectionType.Singleton)]
public sealed class QuestZoneCatalogRepository
{
    private const string RuntimeFileName = "quest-zones.json";
    private const string OverridesFileName = "quest-zones.overrides.json";
    private const string MasterFileRelativePath = "Assets/quest-zones.master.json";
    private const string ShippedOverridesRelativePath = "Assets/quest-zones.overrides.json";

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    public QuestZoneCatalogRepository(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public QuestZoneCatalogFileDto LoadOrCreate()
    {
        var runtimePath = EnsureRuntimeFileExists();
        var catalog = Load(runtimePath);

        var assemblyDir = ModPathResolver.GetAssemblyDirectory();
        var shippedOverridesPath = Path.Combine(assemblyDir, ShippedOverridesRelativePath);
        var shippedOverrides = TryLoad(shippedOverridesPath);
        if (shippedOverrides is not null)
        {
            catalog = QuestZoneCatalogMerger.Merge(catalog, shippedOverrides);
        }

        var dataDir = ModPathResolver.EnsureDataDirectory();
        var runtimeOverridesPath = Path.Combine(dataDir, OverridesFileName);
        var runtimeOverrides = TryLoad(runtimeOverridesPath);
        if (runtimeOverrides is not null)
        {
            catalog = QuestZoneCatalogMerger.Merge(catalog, runtimeOverrides);
        }

        return catalog;
    }

    private string EnsureRuntimeFileExists()
    {
        var dataDir = ModPathResolver.EnsureDataDirectory();
        var runtimePath = Path.Combine(dataDir, RuntimeFileName);
        if (File.Exists(runtimePath))
        {
            return runtimePath;
        }

        var assemblyDir = ModPathResolver.GetAssemblyDirectory();
        var masterPath = Path.Combine(assemblyDir, MasterFileRelativePath);
        if (!File.Exists(masterPath))
        {
            var message =
                $"[Nyx''s Quest Tracker] Quest zone catalog missing. Runtime file not found at '{runtimePath}' and master file not found at '{masterPath}'.";
            _logger.Error(message);
            throw new InvalidOperationException(message);
        }

        File.Copy(masterPath, runtimePath, overwrite: false);
        return runtimePath;
    }

    private QuestZoneCatalogFileDto Load(string runtimePath)
    {
        var dto = TryLoad(runtimePath);
        if (dto is not null)
        {
            return dto;
        }

        var message = $"[Nyx''s Quest Tracker] Failed to read quest zone catalog from '{runtimePath}'.";
        _logger.Error(message);
        throw new InvalidOperationException(message);
    }

    private static QuestZoneCatalogFileDto? TryLoad(string path)
    {
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = File.ReadAllText(path, Encoding.UTF8);
            var dto = JsonSerializer.Deserialize<QuestZoneCatalogFileDto>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return dto is not null && dto.Version >= 3 ? dto : null;
        }
        catch
        {
            return null;
        }
    }
}
