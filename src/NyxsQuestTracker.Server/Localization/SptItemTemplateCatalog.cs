using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using NyxsQuestTracker;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Localization;

/// <summary>
/// Loads and caches item template metadata used by display-name resolution.
/// This keeps item-source ownership separate from locale catalog loading.
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class SptItemTemplateCatalog
{
    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;

    private bool _loaded;
    private DateTime _lastLoadAttemptUtc = DateTime.MinValue;
    private int _loadAttemptCount;
    private IReadOnlyDictionary<string, ItemTemplateLocaleMetadata> _itemTemplates =
        new Dictionary<string, ItemTemplateLocaleMetadata>(StringComparer.OrdinalIgnoreCase);

    public SptItemTemplateCatalog(ISptLogger<NyxsQuestTrackerMod> logger)
    {
        _logger = logger;
    }

    public bool TryGet(string itemTpl, out ItemTemplateLocaleMetadata metadata)
    {
        EnsureLoaded();
        return _itemTemplates.TryGetValue(itemTpl, out metadata!);
    }

    private void EnsureLoaded()
    {
        if (_loaded)
        {
            return;
        }

        var now = DateTime.UtcNow;
        if (_loadAttemptCount > 0 && (now - _lastLoadAttemptUtc) < TimeSpan.FromSeconds(1))
        {
            return;
        }

        _lastLoadAttemptUtc = now;
        _loadAttemptCount++;

        try
        {
            _itemTemplates = LoadItemTemplates();
        }
        catch (Exception ex)
        {
            _logger.Error($"[QuestBoard] Failed to load item templates: {ex}");
            _itemTemplates = new Dictionary<string, ItemTemplateLocaleMetadata>(StringComparer.OrdinalIgnoreCase);
        }

        if (_itemTemplates.Count > 0)
        {
            _loaded = true;
        }
    }

    private static IReadOnlyDictionary<string, ItemTemplateLocaleMetadata> LoadItemTemplates()
    {
        foreach (var dbRoot in SptLocaleCatalog.EnumerateDatabaseRoots())
        {
            var file = Path.Combine(dbRoot, "templates", "items.json");
            if (!File.Exists(file))
            {
                continue;
            }

            using var fs = File.OpenRead(file);
            using var doc = JsonDocument.Parse(fs);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var dict = new Dictionary<string, ItemTemplateLocaleMetadata>(StringComparer.OrdinalIgnoreCase);
            foreach (var itemProp in doc.RootElement.EnumerateObject())
            {
                var tpl = itemProp.Name;
                if (string.IsNullOrWhiteSpace(tpl) || itemProp.Value.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var obj = itemProp.Value;
                string? name = null;
                string? shortName = null;
                string? internalName = null;
                var questItem = false;
                var hasStorageGrid = false;

                if (obj.TryGetProperty("_name", out var n) && n.ValueKind == JsonValueKind.String)
                {
                    internalName = n.GetString();
                }

                if (obj.TryGetProperty("_props", out var props) && props.ValueKind == JsonValueKind.Object)
                {
                    if (props.TryGetProperty("QuestItem", out var qi)
                        && (qi.ValueKind == JsonValueKind.True || qi.ValueKind == JsonValueKind.False))
                    {
                        questItem = qi.GetBoolean();
                    }

                    if (props.TryGetProperty("Grids", out var grids) && grids.ValueKind == JsonValueKind.Array)
                    {
                        hasStorageGrid = grids.GetArrayLength() > 0;
                    }

                    if (props.TryGetProperty("Name", out var pn) && pn.ValueKind == JsonValueKind.String)
                    {
                        name = pn.GetString();
                    }

                    if (props.TryGetProperty("ShortName", out var ps) && ps.ValueKind == JsonValueKind.String)
                    {
                        shortName = ps.GetString();
                    }
                }

                dict[tpl] = new ItemTemplateLocaleMetadata(name, shortName, internalName, questItem, hasStorageGrid);
            }

            return dict;
        }

        return new Dictionary<string, ItemTemplateLocaleMetadata>(StringComparer.OrdinalIgnoreCase);
    }
}

public sealed record ItemTemplateLocaleMetadata(
    string? Name,
    string? ShortName,
    string? InternalName,
    bool QuestItem,
    bool HasStorageGrid);
