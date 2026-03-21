using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Traders;

/// <summary>
/// Derives quest-linked trader unlocks into quest reward DTOs at runtime.
/// <para>
/// Some quest "unlocks" (including trader clothing/suit availability) are not encoded in the quest's rewards block.
/// In SPT, these are represented in trader DB files (e.g. questassort.json and suits*.json).
/// </para>
/// </summary>
[Injectable]
public sealed class TraderQuestAssortUnlockIndex
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly TraderLocaleResolver _traderLocale;
    private readonly SptDisplayNameResolver _displayNameResolver;

    private readonly object _gate = new();
    private Dictionary<string, IReadOnlyList<QuestRewardDto>>? _cachedByQuestId;

    private Dictionary<string, string>? _cachedAssortUnlockLabelByAssortId;
    private Dictionary<string, string>? _cachedCustomizationLabelById;

    /// <summary>
    /// Creates a trader quest assort unlock index.
    /// </summary>
    /// <param name="logger">SPT logger.</param>
    /// <param name="traderLocale">Trader locale resolver.</param>
    /// <param name="displayNameResolver">Display name resolver for items/templates.</param>
    public TraderQuestAssortUnlockIndex(
        ISptLogger<NyxsQuestTrackerMod> logger,
        TraderLocaleResolver traderLocale,
        SptDisplayNameResolver displayNameResolver)
    {
        _logger = logger;
        _traderLocale = traderLocale;
        _displayNameResolver = displayNameResolver;
    }

    /// <summary>
    /// Gets derived trader unlock rewards for a quest id.
    /// </summary>
    /// <param name="questId">Quest id.</param>
    public IReadOnlyList<QuestRewardDto> GetRewardsForQuest(string questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return Array.Empty<QuestRewardDto>();
        }

        EnsureBuilt();
        if (_cachedByQuestId!.TryGetValue(questId, out var rewards))
        {
            return rewards;
        }

        return Array.Empty<QuestRewardDto>();
    }

    /// <summary>
    /// Tries to resolve a human-readable label for an assort unlock id.
    /// </summary>
    /// <param name="assortId">Assort item id.</param>
    /// <param name="label">Resolved label when successful.</param>
    public bool TryGetAssortmentUnlockLabel(string assortId, out string label)
    {
        label = string.Empty;
        if (string.IsNullOrWhiteSpace(assortId))
        {
            return false;
        }

        EnsureBuilt();
        if (_cachedAssortUnlockLabelByAssortId is not null
            && _cachedAssortUnlockLabelByAssortId.TryGetValue(assortId, out var resolvedLabel)
            && resolvedLabel is not null)
        {
            label = resolvedLabel;
            return true;
        }

        return false;
    }

    /// <summary>
    /// Tries to resolve a human-readable label for a customization unlock id.
    /// </summary>
    /// <param name="customizationId">Customization id.</param>
    /// <param name="label">Resolved label when successful.</param>
    public bool TryGetCustomizationUnlockLabel(string customizationId, out string label)
    {
        label = string.Empty;
        if (string.IsNullOrWhiteSpace(customizationId))
        {
            return false;
        }

        EnsureBuilt();
        if (_cachedCustomizationLabelById is not null
            && _cachedCustomizationLabelById.TryGetValue(customizationId, out var resolvedLabel)
            && resolvedLabel is not null)
        {
            label = resolvedLabel;
            return true;
        }

        return false;
    }

    private void EnsureBuilt()
    {
        if (_cachedByQuestId is not null)
        {
            return;
        }

        lock (_gate)
        {
            if (_cachedByQuestId is not null)
            {
                return;
            }

            try
            {
                _cachedByQuestId = BuildIndex(out _cachedAssortUnlockLabelByAssortId, out _cachedCustomizationLabelById);
            }
            catch (Exception ex)
            {
                _logger.Error($"Failed to build TraderQuestAssortUnlockIndex: {ex}");
                _cachedByQuestId = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
            }
        }
    }

    private Dictionary<string, IReadOnlyList<QuestRewardDto>> BuildIndex(
        out Dictionary<string, string> assortUnlockLabelByAssortId,
        out Dictionary<string, string> customizationLabelById
    )
    {
        assortUnlockLabelByAssortId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        customizationLabelById = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var tradersRoot = ResolveTradersRootOrNull();
        if (tradersRoot is null)
        {
            _logger.Error("TraderQuestAssortUnlockIndex: could not locate SPT traders database root. No derived unlocks will be shown.");
            return new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        }

        var customizationById = LoadCustomizationTemplatesBestEffort();

        var byQuest = new Dictionary<string, List<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);

        foreach (var traderDir in Directory.EnumerateDirectories(tradersRoot))
        {
            var traderId = Path.GetFileName(traderDir);
            if (string.IsNullOrWhiteSpace(traderId))
            {
                continue;
            }

            // 1) questassort.json + assort.json unlocks
            var assortPath = Path.Combine(traderDir, "assort.json");
            var questAssortPath = Path.Combine(traderDir, "questassort.json");
            if (File.Exists(assortPath) && File.Exists(questAssortPath))
            {
                TryIndexQuestAssortUnlocks(byQuest, assortUnlockLabelByAssortId, traderId, assortPath, questAssortPath);
            }

            // 2) suits*.json unlocks (cosmetics / clothing) gated by quest completion
            TryIndexSuitUnlocks(byQuest, customizationLabelById, traderId, traderDir, customizationById);
        }

        // Stabilize for renderer snapshots + deterministic API output.
        var finalized = new Dictionary<string, IReadOnlyList<QuestRewardDto>>(StringComparer.OrdinalIgnoreCase);
        foreach (var kvp in byQuest)
        {
            var stable = kvp.Value
                .OrderBy(x => x.Type, StringComparer.Ordinal)
                .ThenBy(x => x.Label ?? string.Empty, StringComparer.Ordinal)
                .ToList();

            finalized[kvp.Key] = stable;
        }

        return finalized;
    }

    private void TryIndexQuestAssortUnlocks(
        Dictionary<string, List<QuestRewardDto>> byQuest,
        Dictionary<string, string> assortUnlockLabelByAssortId,
        string traderId,
        string assortPath,
        string questAssortPath)
    {
        Dictionary<string, string> itemIdToTpl;
        Dictionary<string, int> itemIdToLoyalty;
        try
        {
            (itemIdToTpl, itemIdToLoyalty) = LoadAssortMaps(assortPath);
        }
        catch (Exception ex)
        {
            _logger.Error($"TraderQuestAssortUnlockIndex: failed parsing assort.json for trader {traderId}: {ex.Message}");
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(questAssortPath));
            foreach (var stageProp in doc.RootElement.EnumerateObject())
            {
                // questassort.json stages are typically "success", "started", "fail"
                // Each maps: itemId -> questId
                if (stageProp.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                foreach (var mapping in stageProp.Value.EnumerateObject())
                {
                    var itemId = mapping.Name;
                    var questId = mapping.Value.GetString();
                    if (string.IsNullOrWhiteSpace(itemId) || string.IsNullOrWhiteSpace(questId))
                    {
                        continue;
                    }

                    if (!itemIdToTpl.TryGetValue(itemId, out var tpl))
                    {
                        // Some traders may reference non-item entries; ignore.
                        continue;
                    }

                    itemIdToLoyalty.TryGetValue(itemId, out var ll);

                    var itemName = _displayNameResolver.ItemNameOrTpl(tpl);
                    var traderName = _traderLocale.GetNickname(traderId);

                    var suffix = ll > 0 ? $" LL{ll}" : string.Empty;
                    var label = $"Unlock purchase of {itemName} at {traderName}{suffix}";

                    assortUnlockLabelByAssortId[itemId] = label;

                    var dto = new QuestRewardDto("AssortmentUnlock", label, null);

                    if (!byQuest.TryGetValue(questId, out var list))
                    {
                        list = new List<QuestRewardDto>();
                        byQuest[questId] = list;
                    }

                    list.Add(dto);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.Error($"TraderQuestAssortUnlockIndex: failed parsing questassort.json for trader {traderId}: {ex.Message}");
        }
    }

    private void TryIndexSuitUnlocks(
        Dictionary<string, List<QuestRewardDto>> byQuest,
        Dictionary<string, string> customizationLabelById,
        string traderId,
        string traderDir,
        IReadOnlyDictionary<string, CustomizationTemplate> customizationById)
    {
        // Different SPT builds store suit offers in one or more files.
        var suitFiles = new[]
        {
            Path.Combine(traderDir, "suits.json"),
            Path.Combine(traderDir, "bearsuits.json"),
            Path.Combine(traderDir, "usecsuits.json")
        };

        var traderName = _traderLocale.GetNickname(traderId);

        foreach (var suitPath in suitFiles)
        {
            if (!File.Exists(suitPath))
            {
                continue;
            }

            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(suitPath));
                if (doc.RootElement.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var offer in doc.RootElement.EnumerateArray())
                {
                    if (!offer.TryGetProperty("suiteId", out var suiteIdEl) || suiteIdEl.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var suiteId = suiteIdEl.GetString();
                    if (string.IsNullOrWhiteSpace(suiteId))
                    {
                        continue;
                    }

                    if (!offer.TryGetProperty("requirements", out var reqEl) || reqEl.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    var loyaltyLevel = 0;
                    if (reqEl.TryGetProperty("loyaltyLevel", out var llEl) && llEl.ValueKind == JsonValueKind.Number)
                    {
                        llEl.TryGetInt32(out loyaltyLevel);
                    }

                    if (!reqEl.TryGetProperty("questRequirements", out var qrEl) || qrEl.ValueKind != JsonValueKind.Array)
                    {
                        continue;
                    }

                    // Resolve suit name from locale-aware display-name resolver first, then template metadata.
                    var suitName = ResolveCustomizationName(suiteId, customizationById);
                    var suitSide = ResolveCustomizationSide(suiteId, customizationById);

                    var suffix = loyaltyLevel > 0 ? $" LL{loyaltyLevel}" : string.Empty;

                    foreach (var q in qrEl.EnumerateArray())
                    {
                        if (q.ValueKind != JsonValueKind.String)
                        {
                            continue;
                        }

                        var questId = q.GetString();
                        if (string.IsNullOrWhiteSpace(questId))
                        {
                            continue;
                        }

                        var label = $"Unlock purchase of {suitName} clothing at {traderName}{suffix}";
                        if (!string.IsNullOrWhiteSpace(suitSide))
                        {
                            // Overlay filtering uses this prefix convention.
                            label = $"[{suitSide}] {label}";
                        }

                        customizationLabelById[suiteId] = label;

                        var dto = new QuestRewardDto("CustomizationUnlock", label, null);

                        if (!byQuest.TryGetValue(questId, out var list))
                        {
                            list = new List<QuestRewardDto>();
                            byQuest[questId] = list;
                        }

                        // Deduplicate within a quest (multiple files can repeat offers).
                        if (list.Any(x => string.Equals(x.Type, dto.Type, StringComparison.Ordinal) &&
                                          string.Equals(x.Label, dto.Label, StringComparison.Ordinal)))
                        {
                            continue;
                        }

                        list.Add(dto);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.Error($"TraderQuestAssortUnlockIndex: failed parsing suits file '{Path.GetFileName(suitPath)}' for trader {traderId}: {ex.Message}");
            }
        }
    }

    private static (Dictionary<string, string> itemIdToTpl, Dictionary<string, int> itemIdToLoyalty) LoadAssortMaps(string assortPath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(assortPath));
        var root = doc.RootElement;

        var itemIdToTpl = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var itemIdToLoyalty = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        if (root.TryGetProperty("items", out var itemsEl) && itemsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in itemsEl.EnumerateArray())
            {
                if (!item.TryGetProperty("_id", out var idEl) || idEl.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                if (!item.TryGetProperty("_tpl", out var tplEl) || tplEl.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var id = idEl.GetString();
                var tpl = tplEl.GetString();
                if (string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(tpl))
                {
                    continue;
                }

                itemIdToTpl[id] = tpl;
            }
        }

        if (root.TryGetProperty("loyal_level_items", out var llEl) && llEl.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in llEl.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Number)
                {
                    continue;
                }

                if (prop.Value.TryGetInt32(out var ll))
                {
                    itemIdToLoyalty[prop.Name] = ll;
                }
            }
        }

        return (itemIdToTpl, itemIdToLoyalty);
    }

    private IReadOnlyDictionary<string, CustomizationTemplate> LoadCustomizationTemplatesBestEffort()
    {
        var path = ResolveCustomizationJsonPathOrNull();
        if (path is null || !File.Exists(path))
        {
            return new Dictionary<string, CustomizationTemplate>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return new Dictionary<string, CustomizationTemplate>(StringComparer.OrdinalIgnoreCase);
            }

            var dict = new Dictionary<string, CustomizationTemplate>(StringComparer.OrdinalIgnoreCase);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var id = prop.Name;
                var name = id;
                var side = string.Empty;

                if (prop.Value.TryGetProperty("_props", out var propsEl) && propsEl.ValueKind == JsonValueKind.Object)
                {
                    if (propsEl.TryGetProperty("Name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String)
                    {
                        var n = nameEl.GetString();
                        if (!string.IsNullOrWhiteSpace(n))
                        {
                            name = n;
                        }
                    }
                    else if (propsEl.TryGetProperty("ShortName", out var snEl) && snEl.ValueKind == JsonValueKind.String)
                    {
                        var n = snEl.GetString();
                        if (!string.IsNullOrWhiteSpace(n))
                        {
                            name = n;
                        }
                    }

                    if (propsEl.TryGetProperty("Side", out var sideEl))
                    {
                        side = NormalizeSide(sideEl);
                    }
                }

                dict[id] = new CustomizationTemplate(name, side);
            }

            return dict;
        }
        catch (Exception ex)
        {
            _logger.Error($"TraderQuestAssortUnlockIndex: failed parsing customization.json: {ex.Message}");
            return new Dictionary<string, CustomizationTemplate>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string NormalizeSide(JsonElement sideEl)
    {
        // customization.json uses an array of strings in modern SPT
        if (sideEl.ValueKind == JsonValueKind.String)
        {
            return NormalizeSideToken(sideEl.GetString());
        }

        if (sideEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var v in sideEl.EnumerateArray())
            {
                if (v.ValueKind == JsonValueKind.String)
                {
                    var token = NormalizeSideToken(v.GetString());
                    if (!string.IsNullOrWhiteSpace(token) && token is not "SAVAGE")
                    {
                        return token;
                    }
                }
            }
        }

        return string.Empty;
    }

    private static string NormalizeSideToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return string.Empty;
        }

        var t = token.Trim();
        if (t.Equals("Bear", StringComparison.OrdinalIgnoreCase)) return "BEAR";
        if (t.Equals("Usec", StringComparison.OrdinalIgnoreCase)) return "USEC";
        if (t.Equals("Savage", StringComparison.OrdinalIgnoreCase)) return "SAVAGE";
        return t.ToUpperInvariant();
    }

    private string ResolveCustomizationName(string customizationId, IReadOnlyDictionary<string, CustomizationTemplate> byId)
    {
        var resolved = _displayNameResolver.CustomizationNameOrId(customizationId);
        if (!string.IsNullOrWhiteSpace(resolved)
            && !string.Equals(resolved, customizationId, StringComparison.OrdinalIgnoreCase))
        {
            return resolved;
        }

        if (byId.TryGetValue(customizationId, out var tpl) && !string.IsNullOrWhiteSpace(tpl.Name))
        {
            return tpl.Name;
        }

        return customizationId;
    }

    private static string ResolveCustomizationSide(string customizationId, IReadOnlyDictionary<string, CustomizationTemplate> byId)
    {
        if (byId.TryGetValue(customizationId, out var tpl) && !string.IsNullOrWhiteSpace(tpl.Side))
        {
            if (tpl.Side is "BEAR" or "USEC")
            {
                return tpl.Side;
            }
        }

        return string.Empty;
    }

    private static string? ResolveTradersRootOrNull()
    {
        // Try common SPT server layouts. We intentionally do not persist anything to disk.
        var cwd = Directory.GetCurrentDirectory();
        var baseDir = AppContext.BaseDirectory;

        var candidates = new[]
        {
            // Typical SPT server working dir (CWD = SPT server root)
            Path.Combine(cwd, "SPT_Data", "database", "traders"),
            Path.Combine(cwd, "spt_data", "database", "traders"),
            Path.Combine(cwd, "database", "traders"),
            Path.Combine(cwd, "db", "traders"),

            // In case CWD differs, try from base directory
            Path.Combine(baseDir, "SPT_Data", "database", "traders"),
            Path.Combine(baseDir, "spt_data", "database", "traders"),
            Path.Combine(baseDir, "database", "traders"),
            Path.Combine(baseDir, "db", "traders")
        };

        foreach (var c in candidates)
        {
            if (Directory.Exists(c))
            {
                return c;
            }
        }

        return null;
    }

    private static string? ResolveCustomizationJsonPathOrNull()
    {
        var cwd = Directory.GetCurrentDirectory();
        var baseDir = AppContext.BaseDirectory;

        var candidates = new[]
        {
            Path.Combine(cwd, "SPT_Data", "database", "templates", "customization.json"),
            Path.Combine(cwd, "spt_data", "database", "templates", "customization.json"),
            Path.Combine(cwd, "database", "templates", "customization.json"),
            Path.Combine(cwd, "db", "templates", "customization.json"),

            Path.Combine(baseDir, "SPT_Data", "database", "templates", "customization.json"),
            Path.Combine(baseDir, "spt_data", "database", "templates", "customization.json"),
            Path.Combine(baseDir, "database", "templates", "customization.json"),
            Path.Combine(baseDir, "db", "templates", "customization.json")
        };

        foreach (var c in candidates)
        {
            if (File.Exists(c))
            {
                return c;
            }
        }

        return null;
    }

    private readonly record struct CustomizationTemplate(string Name, string Side);
}
