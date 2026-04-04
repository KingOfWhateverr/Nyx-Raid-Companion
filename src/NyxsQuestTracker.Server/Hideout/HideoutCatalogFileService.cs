using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

/// <summary>
/// Loads hideout area definitions from the SPT database (areas.json).
/// </summary>
[Injectable]
public sealed class HideoutCatalogFileService
{
    private readonly object _gate = new();
    private readonly SptHideoutDatabasePathResolver _paths;
    private string? _cachedSourceFilePath;
    private long _cachedLastWriteUtcTicks;
    private bool _hasCachedAreas;
    private IReadOnlyList<HideoutAreaDefinition> _cachedAreas = Array.Empty<HideoutAreaDefinition>();

    /// <summary>
    /// Creates a hideout catalog loader.
    /// </summary>
    /// <param name="paths">Resolver for hideout database directories.</param>
    public HideoutCatalogFileService(SptHideoutDatabasePathResolver paths)
    {
        _paths = paths;
    }

    /// <summary>
    /// Loads hideout area definitions from the resolved SPT database location.
    /// </summary>
    /// <param name="sourceFilePath">Resolved source file path when found.</param>
    /// <param name="probedDirectories">Directories probed while resolving the database path.</param>
    public IReadOnlyList<HideoutAreaDefinition> LoadAreas(out string? sourceFilePath, out IReadOnlyList<string> probedDirectories)
    {
        var dir = _paths.FindHideoutDirectory(out probedDirectories);
        if (string.IsNullOrWhiteSpace(dir))
        {
            sourceFilePath = null;
            return Array.Empty<HideoutAreaDefinition>();
        }

        var file = Path.Combine(dir, "areas.json");
        sourceFilePath = file;
        if (!File.Exists(file))
        {
            return Array.Empty<HideoutAreaDefinition>();
        }

        var lastWriteUtcTicks = File.GetLastWriteTimeUtc(file).Ticks;

        lock (_gate)
        {
            if (_hasCachedAreas
                && string.Equals(_cachedSourceFilePath, file, StringComparison.OrdinalIgnoreCase)
                && _cachedLastWriteUtcTicks == lastWriteUtcTicks)
            {
                return _cachedAreas;
            }
        }

        var parsed = ParseAreas(file);

        lock (_gate)
        {
            _cachedSourceFilePath = file;
            _cachedLastWriteUtcTicks = lastWriteUtcTicks;
            _cachedAreas = parsed;
            _hasCachedAreas = true;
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

/// <summary>
/// Parsed hideout area definition with normalized stage data.
/// </summary>
/// <param name="Type">Area type identifier.</param>
/// <param name="MaxLevel">Maximum stage level observed for the area.</param>
/// <param name="Stages">Stage definitions keyed by level.</param>
public sealed record HideoutAreaDefinition(
    int Type,
    int MaxLevel,
    IReadOnlyDictionary<int, HideoutStageDefinition> Stages);

/// <summary>
/// Parsed hideout stage definition.
/// </summary>
/// <param name="Level">Stage level.</param>
/// <param name="Requirements">Raw requirement entries for this stage.</param>
public sealed record HideoutStageDefinition(
    int Level,
    IReadOnlyList<HideoutRequirementRaw> Requirements);

/// <summary>
/// Raw requirement entry from the DB. We retain the JSON payload so the evaluator can remain tolerant.
/// </summary>
public sealed record HideoutRequirementRaw(
    string Kind,
    JsonElement Payload);
