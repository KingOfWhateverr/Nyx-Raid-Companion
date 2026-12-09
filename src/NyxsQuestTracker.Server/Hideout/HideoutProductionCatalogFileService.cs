using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxsQuestTracker.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutProductionCatalogFileService
{
    private readonly object _gate = new();
    private readonly HideoutTable _hideout;
    private readonly JsonUtil _jsonUtil;
    private string _cachedVersion = string.Empty;
    private bool _hasCachedRecipes;
    private IReadOnlyList<HideoutProductionRecipeDefinition> _cachedRecipes = Array.Empty<HideoutProductionRecipeDefinition>();

    public HideoutProductionCatalogFileService(HideoutTable hideout, JsonUtil jsonUtil)
    {
        _hideout = hideout;
        _jsonUtil = jsonUtil;
    }

    public IReadOnlyList<HideoutProductionRecipeDefinition> LoadRecipes(out string catalogVersion)
    {
        var production = _hideout.Production;
        if (production is null)
        {
            catalogVersion = string.Empty;
            return Array.Empty<HideoutProductionRecipeDefinition>();
        }

        var productionJson = _jsonUtil.Serialize(production) ?? "{}";
        var version = ComputeVersion(productionJson);

        lock (_gate)
        {
            if (_hasCachedRecipes
                && string.Equals(_cachedVersion, version, StringComparison.Ordinal))
            {
                catalogVersion = _cachedVersion;
                return _cachedRecipes;
            }
        }

        using var doc = JsonDocument.Parse(productionJson);
        var parsed = ParseRecipes(doc.RootElement);

        lock (_gate)
        {
            _cachedVersion = version;
            _cachedRecipes = parsed;
            _hasCachedRecipes = true;
            catalogVersion = _cachedVersion;
            return _cachedRecipes;
        }
    }

    private static IReadOnlyList<HideoutProductionRecipeDefinition> ParseRecipes(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return Array.Empty<HideoutProductionRecipeDefinition>();
        }

        var list = new List<HideoutProductionRecipeDefinition>();
        foreach (var section in root.EnumerateObject())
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
                var productionTimeSeconds = TryGetNonNegativeRoundedSeconds(el, "productionTime");
                var continuous = TryGetBool(el, "continuous") ?? false;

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
                    requirements,
                    productionTimeSeconds,
                    continuous));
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

        if (value.ValueKind == JsonValueKind.String
            && Enum.TryParse<HideoutAreas>(value.GetString(), ignoreCase: true, out var area))
        {
            return (int)area;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt32(out var i) ? i : null,
            JsonValueKind.String => int.TryParse(value.GetString(), out var si) ? si : null,
            _ => null,
        };
    }

    private static int? TryGetNonNegativeRoundedSeconds(JsonElement obj, string name)
    {
        var seconds = TryGetDouble(obj, name);
        if (seconds is null || !double.IsFinite(seconds.Value) || seconds.Value < 0d)
        {
            return null;
        }

        var rounded = (int)Math.Round(Math.Min(seconds.Value, int.MaxValue), MidpointRounding.AwayFromZero);
        return rounded >= 0 ? rounded : null;
    }

    private static double? TryGetDouble(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number))
        {
            return number;
        }

        if (value.ValueKind == JsonValueKind.String
            && double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out number))
        {
            return number;
        }

        return null;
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

    private static string ComputeVersion(string json)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json))).ToLowerInvariant();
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
    IReadOnlyList<HideoutProductionRequirementDefinition> Requirements,
    int? ProductionTimeSeconds = null,
    bool Continuous = false);

// Keep the raw requirement payload because the SPT schema drifts and downstream checks still
// need fields we do not normalize yet.
public sealed record HideoutProductionRequirementDefinition(
    string Kind,
    string? QuestId,
    int? AreaType,
    int? RequiredLevel,
    JsonElement Payload);
