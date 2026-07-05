using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Traders;

/// <summary>
/// Loads trader service definitions from trader database folders (services.json).
/// </summary>
[Injectable(InjectionType.Singleton)]
public sealed class TraderServiceCatalogFileService
{
    /// <summary>
    /// Loads all trader service definitions available in the resolved SPT traders database.
    /// </summary>
    /// <param name="tradersRoot">Resolved traders root when found.</param>
    public IReadOnlyList<TraderServiceDefinition> LoadServices(out string? tradersRoot)
    {
        tradersRoot = ResolveTradersRootOrNull();
        if (string.IsNullOrWhiteSpace(tradersRoot))
        {
            return Array.Empty<TraderServiceDefinition>();
        }

        var results = new List<TraderServiceDefinition>();
        foreach (var traderDir in Directory.EnumerateDirectories(tradersRoot))
        {
            var traderId = Path.GetFileName(traderDir);
            if (string.IsNullOrWhiteSpace(traderId))
            {
                continue;
            }

            var servicesPath = Path.Combine(traderDir, "services.json");
            if (!File.Exists(servicesPath))
            {
                continue;
            }

            results.AddRange(LoadServicesForTrader(traderId, servicesPath));
        }

        return results
            .OrderBy(static x => x.TraderId, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static x => x.ServiceType, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static IReadOnlyList<TraderServiceDefinition> LoadServicesForTrader(string traderId, string servicesPath)
    {
        using var stream = File.OpenRead(servicesPath);
        using var doc = JsonDocument.Parse(stream);

        if (doc.RootElement.ValueKind != JsonValueKind.Array)
        {
            return Array.Empty<TraderServiceDefinition>();
        }

        var results = new List<TraderServiceDefinition>();
        foreach (var entry in doc.RootElement.EnumerateArray())
        {
            if (entry.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var serviceType = TryGetString(entry, "serviceType") ?? string.Empty;
            if (string.IsNullOrWhiteSpace(serviceType))
            {
                continue;
            }

            var completedQuests = new List<string>();
            var itemsToReceive = new List<string>();

            if (TryGetProperty(entry, "itemsToReceive", out var itemsToReceiveEl)
                && itemsToReceiveEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var itemEl in itemsToReceiveEl.EnumerateArray())
                {
                    if (itemEl.ValueKind == JsonValueKind.String)
                    {
                        var tpl = itemEl.GetString();
                        if (!string.IsNullOrWhiteSpace(tpl))
                        {
                            itemsToReceive.Add(tpl);
                        }
                    }
                }
            }

            if (TryGetProperty(entry, "requirements", out var requirementsEl)
                && requirementsEl.ValueKind == JsonValueKind.Object
                && TryGetProperty(requirementsEl, "completedQuests", out var completedQuestsEl)
                && completedQuestsEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var questEl in completedQuestsEl.EnumerateArray())
                {
                    if (questEl.ValueKind == JsonValueKind.String)
                    {
                        var questId = questEl.GetString();
                        if (!string.IsNullOrWhiteSpace(questId))
                        {
                            completedQuests.Add(questId);
                        }
                    }
                }
            }

            results.Add(new TraderServiceDefinition(
                TraderId: traderId,
                ServiceType: serviceType,
                CompletedQuestIds: completedQuests.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).ToArray(),
                ItemsToReceive: itemsToReceive.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(static x => x, StringComparer.OrdinalIgnoreCase).ToArray()));
        }

        return results;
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

    private static string? ResolveTradersRootOrNull()
    {
        var cwd = Directory.GetCurrentDirectory();
        var baseDir = AppContext.BaseDirectory;

        var candidates = new[]
        {
            Path.Combine(cwd, "SPT_Data", "database", "traders"),
            Path.Combine(cwd, "spt_data", "database", "traders"),
            Path.Combine(cwd, "database", "traders"),
            Path.Combine(cwd, "db", "traders"),
            Path.Combine(baseDir, "SPT_Data", "database", "traders"),
            Path.Combine(baseDir, "spt_data", "database", "traders"),
            Path.Combine(baseDir, "database", "traders"),
            Path.Combine(baseDir, "db", "traders")
        };

        foreach (var candidate in candidates)
        {
            if (Directory.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }
}

/// <summary>
/// Normalized trader service definition.
/// </summary>
public sealed record TraderServiceDefinition(
    string TraderId,
    string ServiceType,
    IReadOnlyList<string> CompletedQuestIds,
    IReadOnlyList<string> ItemsToReceive);
