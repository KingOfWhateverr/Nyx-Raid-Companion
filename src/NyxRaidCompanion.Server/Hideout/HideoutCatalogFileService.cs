using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutCatalogFileService
{
    private readonly object _gate = new();
    private readonly HideoutTable _hideout;
    private readonly JsonUtil _jsonUtil;
    private IReadOnlyList<HideoutArea>? _cachedAreasSource;
    private int _cachedSourceCount;
    private int _cachedStageCountSignature;
    private string _cachedVersion = string.Empty;
    private bool _hasCachedAreas;
    private IReadOnlyList<HideoutAreaDefinition> _playerFacingAreas = [];
    private IReadOnlyList<HideoutAreaDefinition> _cachedAreas = Array.Empty<HideoutAreaDefinition>();

    public HideoutCatalogFileService(HideoutTable hideout, JsonUtil jsonUtil)
    {
        _hideout = hideout;
        _jsonUtil = jsonUtil;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            ResetCacheUnsafe();
        }
    }

    public IReadOnlyList<HideoutAreaDefinition> LoadAreas(out string catalogVersion)
        => LoadAreas(out catalogVersion, playerFacingOnly: false);

    internal IReadOnlyList<HideoutAreaDefinition> LoadPlayerFacingAreas(out string catalogVersion)
        => LoadAreas(out catalogVersion, playerFacingOnly: true);

    private IReadOnlyList<HideoutAreaDefinition> LoadAreas(out string catalogVersion, bool playerFacingOnly)
    {
        // GameController merges CustomAreas into Areas before Nyx's PostLoad callback runs.
        // Reading only Areas avoids returning custom entries twice after that merge.
        var areas = _hideout.Areas;

        lock (_gate)
        {
            if (areas is null || areas.Count == 0)
            {
                ResetCacheUnsafe();
                catalogVersion = string.Empty;
                return Array.Empty<HideoutAreaDefinition>();
            }

            var sourceCount = areas.Count;
            var stageCountSignature = ComputeStageCountSignature(areas);
            if (_hasCachedAreas
                && ReferenceEquals(_cachedAreasSource, areas)
                && _cachedSourceCount == sourceCount
                && _cachedStageCountSignature == stageCountSignature)
            {
                catalogVersion = _cachedVersion;
                return playerFacingOnly ? _playerFacingAreas : _cachedAreas;
            }

            var areasJson = _jsonUtil.Serialize(areas) ?? "[]";
            var version = ComputeVersion(areasJson);

            using var doc = JsonDocument.Parse(areasJson);
            var parsed = ParseAreas(doc.RootElement);

            _cachedAreasSource = areas;
            _cachedSourceCount = sourceCount;
            _cachedStageCountSignature = stageCountSignature;
            _cachedVersion = version;
            _cachedAreas = parsed;
            _playerFacingAreas = ProfileHideoutProgressSnapshotProvider.SelectPlayerFacingAreas(parsed);
            _hasCachedAreas = true;
            catalogVersion = _cachedVersion;
            return playerFacingOnly ? _playerFacingAreas : _cachedAreas;
        }
    }

    private void ResetCacheUnsafe()
    {
        _cachedAreasSource = null;
        _cachedSourceCount = 0;
        _cachedStageCountSignature = 0;
        _cachedVersion = string.Empty;
        _cachedAreas = Array.Empty<HideoutAreaDefinition>();
        _playerFacingAreas = [];
        _hasCachedAreas = false;
    }

    private static int ComputeStageCountSignature(IReadOnlyList<HideoutArea> areas)
    {
        var hash = new HashCode();
        hash.Add(areas.Count);
        for (var i = 0; i < areas.Count; i++)
        {
            var area = areas[i];
            var stages = area?.Stages;
            hash.Add(stages?.Count ?? -1);
            if (stages is not null)
            {
                foreach (var (stageKey, stage) in stages)
                {
                    hash.Add(stageKey, StringComparer.OrdinalIgnoreCase);
                    hash.Add(stage?.ConstructionTime);
                }
            }
        }

        return hash.ToHashCode();
    }

    private static IReadOnlyList<HideoutAreaDefinition> ParseAreas(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<HideoutAreaDefinition>();
        }

        var list = new List<HideoutAreaDefinition>();

        foreach (var el in root.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var type = TryGetInt(el, "type");
            if (!type.HasValue)
            {
                continue;
            }

            var parentAreaId = TryGetString(el, "parentArea");
            var needsFuel = TryGetBool(el, "needsFuel") ?? true;

            var stages = new Dictionary<int, HideoutStageDefinition>();
            if (TryGetProperty(el, "stages", out var stagesEl) && stagesEl.ValueKind == JsonValueKind.Object)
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
                    if (TryGetProperty(stageObj, "requirements", out var reqEl) && reqEl.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var r in reqEl.EnumerateArray())
                        {
                            if (r.ValueKind != JsonValueKind.Object)
                            {
                                continue;
                            }

                            var kind = TryGetString(r, "type") ?? string.Empty;

                            requirements.Add(new HideoutRequirementRaw(kind, r.Clone()));
                        }
                    }

                    var constructionTimeSeconds = TryGetPositiveRoundedSeconds(stageObj, "constructionTime");
                    stages[level] = new HideoutStageDefinition(level, requirements, constructionTimeSeconds);
                }
            }

            var maxLevel = stages.Count == 0 ? 0 : stages.Keys.Max();
            list.Add(new HideoutAreaDefinition(type.Value, maxLevel, stages, parentAreaId, needsFuel));
        }

        return list
            .OrderBy(a => a.Type)
            .ToArray();
    }

    private static bool TryGetProperty(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(name, out value))
        {
            return true;
        }

        if (obj.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in obj.EnumerateObject())
            {
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = property.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string? TryGetString(JsonElement obj, string name)
        => TryGetProperty(obj, name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    internal static int? TryGetInt(JsonElement obj, string name)
    {
        if (!TryGetProperty(obj, name, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var text = value.GetString();
        if (int.TryParse(text, out number))
        {
            return number;
        }

        return Enum.TryParse<HideoutAreas>(text, ignoreCase: true, out var area)
            ? (int)area
            : null;
    }

    private static int? TryGetPositiveRoundedSeconds(JsonElement obj, string name)
    {
        var seconds = TryGetDouble(obj, name);
        if (seconds is null || !double.IsFinite(seconds.Value) || seconds.Value <= 0d)
        {
            return null;
        }

        var rounded = (int)Math.Round(Math.Min(seconds.Value, int.MaxValue), MidpointRounding.AwayFromZero);
        return rounded > 0 ? rounded : null;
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
        => Sha256Hex.Compute(json);
}

public sealed record HideoutAreaDefinition(
    int Type,
    int MaxLevel,
    IReadOnlyDictionary<int, HideoutStageDefinition> Stages,
    string? ParentAreaId = null,
    bool NeedsFuel = true);

public sealed record HideoutStageDefinition(
    int Level,
    IReadOnlyList<HideoutRequirementRaw> Requirements,
    int? ConstructionTimeSeconds = null);

// Keep the raw JSON payload so requirement evaluation can stay tolerant of DB drift.
public sealed record HideoutRequirementRaw(
    string Kind,
    JsonElement Payload);
