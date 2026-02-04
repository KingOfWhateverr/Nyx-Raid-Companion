using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.Server.Diagnostics;

/// <summary>
/// Collects condition type counts and shape information (observed keys/value kinds) during
/// quest condition flattening.
/// </summary>
internal sealed class ConditionDiagnosticsCollector : IConditionDiagnosticsSink
{
    private sealed class Accumulator
    {
        public int Count { get; set; }
        public HashSet<string> Keys { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, HashSet<JsonValueKind>> PropertyKinds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public string? ExampleJson { get; set; }
    }

    private readonly Dictionary<string, Accumulator> _byType = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _maxExampleChars;

    public ConditionDiagnosticsCollector(int maxExampleChars = 512)
    {
        _maxExampleChars = Math.Max(64, maxExampleChars);
    }

    /// <inheritdoc />
    public void Observe(JsonElement node, string conditionType)
    {
        if (!_byType.TryGetValue(conditionType, out var acc))
        {
            acc = new Accumulator();
            _byType[conditionType] = acc;
        }

        acc.Count++;

        if (node.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in node.EnumerateObject())
            {
                acc.Keys.Add(prop.Name);

                if (!acc.PropertyKinds.TryGetValue(prop.Name, out var kinds))
                {
                    kinds = new HashSet<JsonValueKind>();
                    acc.PropertyKinds[prop.Name] = kinds;
                }

                kinds.Add(prop.Value.ValueKind);
            }
        }

        if (acc.ExampleJson is null)
        {
            // Keep one truncated example per condition type. This is meant for developer diagnostics
            // and should remain small enough to view in a browser.
            var raw = SafeGetRawText(node);
            acc.ExampleJson = raw.Length <= _maxExampleChars ? raw : raw[.._maxExampleChars] + "…";
        }
    }

    public IReadOnlyList<ConditionTypeDiagnosticsDto> ToDtos(int maxTypes = 250)
    {
        return _byType
            .OrderByDescending(kv => kv.Value.Count)
            .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Take(Math.Max(1, maxTypes))
            .Select(kv => new ConditionTypeDiagnosticsDto(
                ConditionType: kv.Key,
                Count: kv.Value.Count,
                Keys: kv.Value.Keys.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList(),
                PropertyKinds: kv.Value.PropertyKinds.ToDictionary(
                    pk => pk.Key,
                    pk => (IReadOnlyList<string>)pk.Value
                        .Select(vk => vk.ToString())
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                        .ToList(),
                    StringComparer.OrdinalIgnoreCase),
                ExampleJson: kv.Value.ExampleJson
            ))
            .ToList();
    }

    private static string SafeGetRawText(JsonElement node)
    {
        try
        {
            return node.GetRawText();
        }
        catch
        {
            return "<unavailable>";
        }
    }
}
