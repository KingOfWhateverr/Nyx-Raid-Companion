using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutCatalogFileService
{
    private readonly object _gate = new();
    private readonly SptHideoutDatabasePathResolver _paths;
    private string? _cachedSourceFilePath;
    private long _cachedLastWriteUtcTicks;
    private long _cachedLength;
    private string _cachedVersion = string.Empty;
    private bool _hasCachedAreas;
    private IReadOnlyList<HideoutAreaDefinition> _cachedAreas = Array.Empty<HideoutAreaDefinition>();

    public HideoutCatalogFileService(SptHideoutDatabasePathResolver paths)
    {
        _paths = paths;
    }

    public IReadOnlyList<HideoutAreaDefinition> LoadAreas(
        out string? sourceFilePath,
        out IReadOnlyList<string> probedDirectories,
        out string catalogVersion)
    {
        var dir = _paths.FindHideoutDirectory(out probedDirectories);
        if (string.IsNullOrWhiteSpace(dir))
        {
            sourceFilePath = null;
            catalogVersion = string.Empty;
            return Array.Empty<HideoutAreaDefinition>();
        }

        var file = Path.Combine(dir, "areas.json");
        sourceFilePath = file;
        if (!File.Exists(file))
        {
            catalogVersion = string.Empty;
            return Array.Empty<HideoutAreaDefinition>();
        }

        var fileInfo = new FileInfo(file);
        var lastWriteUtcTicks = fileInfo.LastWriteTimeUtc.Ticks;
        var length = fileInfo.Length;

        lock (_gate)
        {
            if (_hasCachedAreas
                && string.Equals(_cachedSourceFilePath, file, StringComparison.OrdinalIgnoreCase)
                && _cachedLastWriteUtcTicks == lastWriteUtcTicks
                && _cachedLength == length)
            {
                catalogVersion = _cachedVersion;
                return _cachedAreas;
            }
        }

        var parsed = ParseAreas(file);
        var parsedVersion = $"{lastWriteUtcTicks:x}-{length:x}";

        lock (_gate)
        {
            _cachedSourceFilePath = file;
            _cachedLastWriteUtcTicks = lastWriteUtcTicks;
            _cachedLength = length;
            _cachedVersion = parsedVersion;
            _cachedAreas = parsed;
            _hasCachedAreas = true;
            catalogVersion = _cachedVersion;
            return _cachedAreas;
        }
    }

    private static IReadOnlyList<HideoutAreaDefinition> ParseAreas(string file)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);

        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<HideoutAreaDefinition>();
        }

        var list = new List<HideoutAreaDefinition>();

        foreach (var el in doc.RootElement.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (!el.TryGetProperty("type", out var typeEl) || typeEl.ValueKind != JsonValueKind.Number)
            {
                continue;
            }

            var type = typeEl.GetInt32();

            var stages = new Dictionary<int, HideoutStageDefinition>();
            if (el.TryGetProperty("stages", out var stagesEl) && stagesEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var stageProp in stagesEl.EnumerateObject())
                {
                    if (!int.TryParse(stageProp.Name, out var level))
                    {
                        continue;
                    }

                    if (stageProp.Value.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var stageObj = stageProp.Value;

                    var requirements = new List<HideoutRequirementRaw>();
                    if (stageObj.TryGetProperty("requirements", out var reqEl) && reqEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var r in reqEl.EnumerateArray())
                        {
                            if (r.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var kind = r.TryGetProperty("type", out var kindEl) && kindEl.ValueKind == JsonValueKind.String
                                ? (kindEl.GetString() ?? string.Empty)
                                : string.Empty;

                            requirements.Add(new HideoutRequirementRaw(kind, r.Clone()));
                        }
                    }

                    stages[level] = new HideoutStageDefinition(level, requirements);
                }
            }

            var maxLevel = stages.Count == 0 ? 0 : stages.Keys.Max();
            list.Add(new HideoutAreaDefinition(type, maxLevel, stages));
        }

        return list
            .OrderBy(a => a.Type)
            .ToArray();
    }
}

public sealed record HideoutAreaDefinition(
    int Type,
    int MaxLevel,
    IReadOnlyDictionary<int, HideoutStageDefinition> Stages);

public sealed record HideoutStageDefinition(
    int Level,
    IReadOnlyList<HideoutRequirementRaw> Requirements);

// Keep the raw JSON payload so requirement evaluation can stay tolerant of DB drift.
public sealed record HideoutRequirementRaw(
    string Kind,
    JsonElement Payload);
