using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutProductionCatalogFileService
{
    private readonly object _gate = new();
    private readonly SptHideoutDatabasePathResolver _paths;
    private string? _cachedSourceFilePath;
    private long _cachedLastWriteUtcTicks;
    private bool _hasCachedRecipes;
    private IReadOnlyList<HideoutProductionRecipeDefinition> _cachedRecipes = Array.Empty<HideoutProductionRecipeDefinition>();

    public HideoutProductionCatalogFileService(SptHideoutDatabasePathResolver paths)
    {
        _paths = paths;
    }

    public IReadOnlyList<HideoutProductionRecipeDefinition> LoadRecipes(out string? sourceFilePath, out IReadOnlyList<string> probedDirectories)
    {
        var dir = _paths.FindHideoutDirectory(out probedDirectories);
        if (string.IsNullOrWhiteSpace(dir))
        {
            sourceFilePath = null;
            return Array.Empty<HideoutProductionRecipeDefinition>();
        }

        var file = Path.Combine(dir, "production.json");
        sourceFilePath = file;
        if (!File.Exists(file))
        {
            return Array.Empty<HideoutProductionRecipeDefinition>();
        }

        var lastWriteUtcTicks = File.GetLastWriteTimeUtc(file).Ticks;

        lock (_gate)
        {
            if (_hasCachedRecipes
                && string.Equals(_cachedSourceFilePath, file, StringComparison.OrdinalIgnoreCase)
                && _cachedLastWriteUtcTicks == lastWriteUtcTicks)
            {
                return _cachedRecipes;
            }
        }

        var parsed = ParseRecipes(file);

        lock (_gate)
        {
            _cachedSourceFilePath = file;
            _cachedLastWriteUtcTicks = lastWriteUtcTicks;
            _cachedRecipes = parsed;
            _hasCachedRecipes = true;
            return _cachedRecipes;
        }
    }

    private static IReadOnlyList<HideoutProductionRecipeDefinition> ParseRecipes(string file)
    {
        using var stream = File.OpenRead(file);
        using var doc = JsonDocument.Parse(stream);

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<HideoutProductionRecipeDefinition>();
        }

        var list = new List<HideoutProductionRecipeDefinition>();
        foreach (var section in doc.RootElement.EnumerateObject())
        {
            if (section.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var el in section.Value.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var recipeId = TryGetString(el, "_id") ?? TryGetString(el, "id") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(recipeId))
                {
                    continue;
                }

                var areaType = TryGetInt(el, "areaType");
                var endProductTpl = TryGetString(el, "endProduct");
                var count = TryGetInt(el, "count");
                var isLocked = TryGetBool(el, "locked") ?? false;

                var requirements = new List<HideoutProductionRequirementDefinition>();
                var questIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var requiredAreaLevel = default(int?);

                if (TryGetProperty(el, "requirements", out var reqsEl) && reqsEl.ValueKind == JsonValueKind.Array)
                {
                    foreach (var req in reqsEl.EnumerateArray())
                    {
                        if (req.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var kind = TryGetString(req, "type") ?? string.Empty;
                        if (string.IsNullOrWhiteSpace(kind))
                        {
                            continue;
                        }

                        var questId = TryGetString(req, "questId");
                        if (!string.IsNullOrWhiteSpace(questId)
                            && string.Equals(kind, "QuestComplete", StringComparison.OrdinalIgnoreCase))
                        {
                            questIds.Add(questId);
                        }

                        var reqAreaType = TryGetInt(req, "areaType");
                        var reqLevel = TryGetInt(req, "requiredLevel");
                        if (requiredAreaLevel is null
                            && string.Equals(kind, "Area", StringComparison.OrdinalIgnoreCase)
                            && areaType.HasValue
                            && reqAreaType.HasValue
                            && areaType.Value == reqAreaType.Value
                            && reqLevel.HasValue)
                        {
                            requiredAreaLevel = reqLevel.Value;
                        }

                        requirements.Add(new HideoutProductionRequirementDefinition(
                            kind,
                            questId,
                            reqAreaType,
                            reqLevel,
                            req.Clone()));
                    }
                }

                list.Add(new HideoutProductionRecipeDefinition(
                    section.Name,
                    recipeId,
                    areaType,
                    requiredAreaLevel,
                    endProductTpl,
                    count,
                    isLocked,
                    questIds.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
                    requirements));
            }
        }

        return list
            .OrderBy(r => r.Section, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.AreaType ?? int.MaxValue)
            .ThenBy(r => r.RequiredAreaLevel ?? int.MaxValue)
            .ThenBy(r => r.EndProductTpl ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.RecipeId, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            value = default;
            return false;
        }

        if (obj.TryGetProperty(name, out value))
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = prop.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string name)
    {
        return TryGetProperty(obj, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int? TryGetInt(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out var i) ? i : null,
            JsonValueKind.String => int.TryParse(value.GetString(), out var si) ? si : null,
            _ => null,
        };
    }

    private static bool? TryGetBool(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => bool.TryParse(value.GetString(), out var b) ? b : null,
            _ => null,
        };
    }
}

public sealed record HideoutProductionRecipeDefinition(
    string Section,
    string RecipeId,
    int? AreaType,
    int? RequiredAreaLevel,
    string? EndProductTpl,
    int? Count,
    bool IsLocked,
    IReadOnlyList<string> QuestIds,
    IReadOnlyList<HideoutProductionRequirementDefinition> Requirements);

// Keep the raw requirement payload because the SPT schema drifts and downstream checks still
// need fields we do not normalize yet.
public sealed record HideoutProductionRequirementDefinition(
    string Kind,
    string? QuestId,
    int? AreaType,
    int? RequiredLevel,
    JsonElement Payload);
