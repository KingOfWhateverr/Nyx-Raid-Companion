using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Hashing;
using NyxRaidCompanion.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Hideout;

[Injectable(InjectionType.Singleton)]
public sealed class HideoutProductionCatalogFileService
{
    private const int MaxCachedProfileOverrides = 16;

    private readonly object _gate = new();
    private readonly HideoutTable _hideout;
    private readonly JsonUtil _jsonUtil;
    private readonly HcmProfileScopeReader? _hcmProfileScopeReader;
    private HideoutProductionData? _cachedProductionSource;
    private ProductionSourceSignature _cachedSignature;
    private string _cachedVersion = string.Empty;
    private bool _hasCachedRecipes;
    private IReadOnlyList<HideoutProductionRecipeDefinition> _cachedRecipes = Array.Empty<HideoutProductionRecipeDefinition>();
    private readonly Dictionary<string, ProfileOverrideCacheEntry> _profileOverrideCache = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _profileOverrideLru = new(MaxCachedProfileOverrides);

    public HideoutProductionCatalogFileService(
        HideoutTable hideout,
        JsonUtil jsonUtil,
        HcmProfileScopeReader? hcmProfileScopeReader = null)
    {
        _hideout = hideout;
        _jsonUtil = jsonUtil;
        _hcmProfileScopeReader = hcmProfileScopeReader;
    }

    public void Invalidate()
    {
        lock (_gate)
        {
            ResetCacheUnsafe();
        }
    }

    internal double GeneratorSpeedWithoutFuel
    {
        get
        {
            var speed = _hideout.Settings?.GeneratorSpeedWithoutFuel;
            return speed is >= 0d && double.IsFinite(speed.Value) ? speed.Value : 0.07d;
        }
    }

    internal double GpuBoostRate
    {
        get
        {
            var rate = _hideout.Settings?.GpuBoostRate;
            return rate is >= 0d && double.IsFinite(rate.Value) ? rate.Value : 0.041225d;
        }
    }

    internal static string NormalizeEdition(string edition)
        => EditionTokenNormalizer.Normalize(edition);

    public IReadOnlyList<HideoutProductionRecipeDefinition> LoadRecipes(out string catalogVersion)
        => LoadRecipes(profileId: null, out catalogVersion);

    public IReadOnlyList<HideoutProductionRecipeDefinition> LoadRecipes(string? profileId, out string catalogVersion)
    {
        var production = _hideout.Production;

        lock (_gate)
        {
            if (production is null)
            {
                ResetCacheUnsafe();
                catalogVersion = string.Empty;
                return Array.Empty<HideoutProductionRecipeDefinition>();
            }

            if (!string.IsNullOrWhiteSpace(profileId)
                && _hcmProfileScopeReader is not null
                && _hcmProfileScopeReader.TryGetProfileRecipes(profileId, out var hcmRecipes)
                && hcmRecipes is not null)
            {
                return LoadProfileOverrideRecipesUnsafe(profileId.Trim(), production, hcmRecipes, out catalogVersion);
            }

            var signature = ProductionSourceSignature.Capture(production);
            if (_hasCachedRecipes
                && ReferenceEquals(_cachedProductionSource, production)
                && _cachedSignature.Matches(signature))
            {
                catalogVersion = _cachedVersion;
                return _cachedRecipes;
            }

            var productionJson = _jsonUtil.Serialize(production) ?? "{}";
            var version = ComputeVersion(productionJson);

            using var doc = JsonDocument.Parse(productionJson);
            var parsed = ParseRecipes(doc.RootElement);

            _cachedProductionSource = production;
            _cachedSignature = signature;
            _cachedVersion = version;
            _cachedRecipes = parsed;
            _hasCachedRecipes = true;
            catalogVersion = _cachedVersion;
            return _cachedRecipes;
        }
    }

    internal bool TryGetProfileOverrideVersion(string? profileId, out string catalogVersion)
    {
        catalogVersion = string.Empty;
        if (string.IsNullOrWhiteSpace(profileId) || _hcmProfileScopeReader is null)
        {
            return false;
        }

        var production = _hideout.Production;
        if (production is null)
        {
            return false;
        }

        lock (_gate)
        {
            if (!_hcmProfileScopeReader.TryGetProfileRecipes(profileId, out var hcmRecipes) || hcmRecipes is null)
            {
                return false;
            }

            _ = LoadProfileOverrideRecipesUnsafe(profileId.Trim(), production, hcmRecipes, out catalogVersion);
            return !string.IsNullOrEmpty(catalogVersion);
        }
    }

    private IReadOnlyList<HideoutProductionRecipeDefinition> LoadProfileOverrideRecipesUnsafe(
        string profileId,
        HideoutProductionData baseProduction,
        IReadOnlyList<HideoutProduction> hcmRecipes,
        out string catalogVersion)
    {
        var signature = ProductionSourceSignature.Capture(baseProduction, hcmRecipes);
        if (_profileOverrideCache.TryGetValue(profileId, out var cached)
            && ReferenceEquals(cached.BaseProductionSource, baseProduction)
            && ReferenceEquals(cached.OverrideRecipesRef, hcmRecipes)
            && cached.Signature.Matches(signature))
        {
            TouchProfileLruUnsafe(profileId);
            catalogVersion = cached.Version;
            return cached.Recipes;
        }

        var merged = new HideoutProductionData
        {
            Recipes = hcmRecipes as List<HideoutProduction> ?? hcmRecipes.ToList(),
            ScavRecipes = baseProduction.ScavRecipes,
            CultistRecipes = baseProduction.CultistRecipes,
            ExtensionData = baseProduction.ExtensionData,
        };

        var productionJson = _jsonUtil.Serialize(merged) ?? "{}";
        var version = ComputeVersion(productionJson);

        using var doc = JsonDocument.Parse(productionJson);
        var parsed = ParseRecipes(doc.RootElement);

        if (_profileOverrideCache.Count >= MaxCachedProfileOverrides && !_profileOverrideCache.ContainsKey(profileId))
        {
            if (_profileOverrideLru.Count > 0)
            {
                var oldest = _profileOverrideLru[0];
                _profileOverrideLru.RemoveAt(0);
                _profileOverrideCache.Remove(oldest);
            }
            else
            {
                _profileOverrideCache.Clear();
            }
        }

        _profileOverrideCache[profileId] = new ProfileOverrideCacheEntry(
            baseProduction,
            hcmRecipes,
            signature,
            version,
            parsed);
        TouchProfileLruUnsafe(profileId);

        catalogVersion = version;
        return parsed;
    }

    private void TouchProfileLruUnsafe(string profileId)
    {
        for (var i = 0; i < _profileOverrideLru.Count; i++)
        {
            if (string.Equals(_profileOverrideLru[i], profileId, StringComparison.OrdinalIgnoreCase))
            {
                _profileOverrideLru.RemoveAt(i);
                break;
            }
        }

        _profileOverrideLru.Add(profileId);
    }

    private void ResetCacheUnsafe()
    {
        _cachedProductionSource = null;
        _cachedSignature = default;
        _cachedVersion = string.Empty;
        _cachedRecipes = Array.Empty<HideoutProductionRecipeDefinition>();
        _hasCachedRecipes = false;
        _profileOverrideCache.Clear();
        _profileOverrideLru.Clear();
    }

    private sealed record ProfileOverrideCacheEntry(
        HideoutProductionData BaseProductionSource,
        IReadOnlyList<HideoutProduction> OverrideRecipesRef,
        ProductionSourceSignature Signature,
        string Version,
        IReadOnlyList<HideoutProductionRecipeDefinition> Recipes);

    private readonly struct ProductionSourceSignature
    {
        private readonly object? _recipesRef;
        private readonly int _recipesCount;
        private readonly int _recipesContentChecksum;
        private readonly object? _scavRecipesRef;
        private readonly int _scavRecipesCount;
        private readonly int _scavRecipesContentChecksum;
        private readonly object? _cultistRecipesRef;
        private readonly int _cultistRecipesCount;
        private readonly int _extensionDataSignature;

        private ProductionSourceSignature(
            object? recipesRef,
            int recipesCount,
            int recipesContentChecksum,
            object? scavRecipesRef,
            int scavRecipesCount,
            int scavRecipesContentChecksum,
            object? cultistRecipesRef,
            int cultistRecipesCount,
            int extensionDataSignature)
        {
            _recipesRef = recipesRef;
            _recipesCount = recipesCount;
            _recipesContentChecksum = recipesContentChecksum;
            _scavRecipesRef = scavRecipesRef;
            _scavRecipesCount = scavRecipesCount;
            _scavRecipesContentChecksum = scavRecipesContentChecksum;
            _cultistRecipesRef = cultistRecipesRef;
            _cultistRecipesCount = cultistRecipesCount;
            _extensionDataSignature = extensionDataSignature;
        }

        public static ProductionSourceSignature Capture(
            HideoutProductionData production,
            IReadOnlyList<HideoutProduction>? overrideRecipes = null)
        {
            var effectiveRecipes = overrideRecipes ?? production.Recipes;
            var recipeHash = new HashCode();
            if (effectiveRecipes is not null)
            {
                for (var i = 0; i < effectiveRecipes.Count; i++)
                {
                    var recipe = effectiveRecipes[i];
                    if (recipe is null)
                    {
                        continue;
                    }

                    recipeHash.Add(recipe.Id);
                    recipeHash.Add(recipe.ProductionTime);
                    recipeHash.Add(recipe.Count);
                    recipeHash.Add(recipe.Locked);
                    recipeHash.Add(recipe.Requirements?.Count ?? -1);
                }
            }

            var scavHash = new HashCode();
            if (production.ScavRecipes is not null)
            {
                for (var i = 0; i < production.ScavRecipes.Count; i++)
                {
                    var scav = production.ScavRecipes[i];
                    if (scav is null)
                    {
                        continue;
                    }

                    scavHash.Add(scav.Id);
                    scavHash.Add(scav.ProductionTime);
                }
            }

            var extHash = new HashCode();
            if (production.ExtensionData is { Count: > 0 } extensionData)
            {
                extHash.Add(extensionData.Count);
                foreach (var kvp in extensionData)
                {
                    extHash.Add(kvp.Key, StringComparer.Ordinal);
                    if (kvp.Value is ICollection collection)
                    {
                        extHash.Add(collection.Count);
                    }
                    else if (kvp.Value is JsonElement element && element.ValueKind == JsonValueKind.Array)
                    {
                        extHash.Add(element.GetArrayLength());
                    }
                }
            }

            return new ProductionSourceSignature(
                effectiveRecipes,
                effectiveRecipes?.Count ?? -1,
                recipeHash.ToHashCode(),
                production.ScavRecipes,
                production.ScavRecipes?.Count ?? -1,
                scavHash.ToHashCode(),
                production.CultistRecipes,
                production.CultistRecipes?.Count ?? -1,
                extHash.ToHashCode());
        }

        public bool Matches(in ProductionSourceSignature other)
            => ReferenceEquals(_recipesRef, other._recipesRef)
                && _recipesCount == other._recipesCount
                && _recipesContentChecksum == other._recipesContentChecksum
                && ReferenceEquals(_scavRecipesRef, other._scavRecipesRef)
                && _scavRecipesCount == other._scavRecipesCount
                && _scavRecipesContentChecksum == other._scavRecipesContentChecksum
                && ReferenceEquals(_cultistRecipesRef, other._cultistRecipesRef)
                && _cultistRecipesCount == other._cultistRecipesCount
                && _extensionDataSignature == other._extensionDataSignature;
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
                var needFuelForAllProductionTime = TryGetBool(el, "needFuelForAllProductionTime");
                var productionLimitCount = TryGetInt(el, "productionLimitCount");

                var requirements = new List<HideoutProductionRequirementDefinition>();
                var taskIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var requiredAreaLevel = default(int?);
                var allowedEditions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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

                        if (kind.Equals("GameVersion", StringComparison.OrdinalIgnoreCase)
                            && TryGetProperty(req, "gameVersions", out var editions)
                            && editions.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var edition in editions.EnumerateArray())
                            {
                                if (edition.ValueKind == JsonValueKind.String && edition.GetString()?.Trim() is { Length: > 0 } name)
                                {
                                    allowedEditions.Add(NormalizeEdition(name));
                                }
                            }
                        }

                        var taskId = TryGetString(req, "questId");
                        if (!string.IsNullOrWhiteSpace(taskId)
                            && string.Equals(kind, "QuestComplete", StringComparison.OrdinalIgnoreCase))
                        {
                            taskIds.Add(taskId);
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
                            taskId,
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
                    taskIds.OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
                    requirements,
                    productionTimeSeconds,
                    continuous,
                    needFuelForAllProductionTime,
                    allowedEditions.Count == 0 ? null : allowedEditions.ToArray(),
                    productionLimitCount));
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
        => Sha256Hex.Compute(json);
}

public sealed record HideoutProductionRecipeDefinition(
    string Section,
    string RecipeId,
    int? AreaType,
    int? RequiredAreaLevel,
    string? EndProductTpl,
    int? Count,
    bool IsLocked,
    IReadOnlyList<string> TaskIds,
    IReadOnlyList<HideoutProductionRequirementDefinition> Requirements,
    int? ProductionTimeSeconds = null,
    bool Continuous = false,
    bool? NeedFuelForAllProductionTime = null,
    IReadOnlyList<string>? AllowedEditions = null,
    int? ProductionLimitCount = null);

// Keep the raw requirement payload because the SPT schema drifts and downstream checks still
// need fields we do not normalize yet.
public sealed record HideoutProductionRequirementDefinition(
    string Kind,
    string? TaskId,
    int? AreaType,
    int? RequiredLevel,
    JsonElement Payload);
