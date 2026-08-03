using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class QuestSkillRequirementCatalog
{
    private static readonly string[] ConditionSections = ["AvailableForStart", "AvailableForFinish", "Fail"];

    private readonly object _gate = new();
    private readonly SptQuestDatabasePathResolver _questPathResolver;
    private QuestSkillRequirementCatalogSnapshot _snapshot = QuestSkillRequirementCatalogSnapshot.Empty;

    public QuestSkillRequirementCatalog(SptQuestDatabasePathResolver questPathResolver)
    {
        _questPathResolver = questPathResolver;
    }

    public IReadOnlyList<QuestSkillRequirementCatalogEntry> LoadAll()
        => LoadAll(out _);

    internal IReadOnlyList<QuestSkillRequirementCatalogEntry> LoadAll(out string catalogVersion)
    {
        var path = _questPathResolver.FindQuestDatabasePath(out _);
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            catalogVersion = string.Empty;
            return Array.Empty<QuestSkillRequirementCatalogEntry>();
        }

        var fileInfo = new FileInfo(path);
        var lastWriteUtcTicks = fileInfo.LastWriteTimeUtc.Ticks;
        var length = fileInfo.Length;

        lock (_gate)
        {
            if (_snapshot.IsMatch(path, lastWriteUtcTicks, length))
            {
                catalogVersion = _snapshot.Version;
                return _snapshot.Requirements;
            }
        }

        var requirements = ParseRequirements(path);

        lock (_gate)
        {
            _snapshot = new QuestSkillRequirementCatalogSnapshot(path, lastWriteUtcTicks, length, requirements);
            catalogVersion = _snapshot.Version;
            return _snapshot.Requirements;
        }
    }

    private static IReadOnlyList<QuestSkillRequirementCatalogEntry> ParseRequirements(string path)
    {
        using var stream = File.OpenRead(path);
        using var doc = JsonDocument.Parse(stream);
        var list = new List<QuestSkillRequirementCatalogEntry>();

        foreach (var questProperty in doc.RootElement.EnumerateObject())
        {
            var questId = questProperty.Name;
            if (!questProperty.Value.TryGetProperty("conditions", out var conditions) || conditions.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var section in ConditionSections)
            {
                if (!conditions.TryGetProperty(section, out var nodes) || nodes.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var node in nodes.EnumerateArray())
                {
                    CollectSkillRequirements(node, section, questId, list);
                }
            }
        }

        return list
            .GroupBy(
                x => $"{x.SkillId}|{x.QuestId}|{x.ObjectiveId}|{x.RequiredLevel}|{x.ConditionSection}",
                StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToArray();
    }

    private static void CollectSkillRequirements(
        JsonElement node,
        string section,
        string questId,
        List<QuestSkillRequirementCatalogEntry> list)
    {
        if (node.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var conditionType = TryGetString(node, "conditionType") ?? string.Empty;
        if (conditionType.Equals("Skill", StringComparison.OrdinalIgnoreCase))
        {
            var skillId = TryGetString(node, "target") ?? TryGetString(node, "skillName") ?? string.Empty;
            var requiredLevel = TryGetInt(node, "value") ?? TryGetInt(node, "skillLevel") ?? 0;
            var objectiveId = TryGetString(node, "id") ?? string.Empty;
            if (!string.IsNullOrWhiteSpace(skillId) && requiredLevel > 0)
            {
                list.Add(new QuestSkillRequirementCatalogEntry(skillId.Trim(), questId, objectiveId, requiredLevel, section));
            }
        }

        if (node.TryGetProperty("counter", out var counter)
            && counter.ValueKind == JsonValueKind.Object
            && counter.TryGetProperty("conditions", out var counterConditions)
            && counterConditions.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in counterConditions.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, list);
            }
        }

        if (node.TryGetProperty("children", out var children) && children.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in children.EnumerateArray())
            {
                CollectSkillRequirements(child, section, questId, list);
            }
        }
    }

    private static string? TryGetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString();
    }

    private static int? TryGetInt(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var value))
        {
            return null;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
        {
            return number;
        }

        return int.TryParse(value.ToString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }
}

public sealed record QuestSkillRequirementCatalogEntry(
    string SkillId,
    string QuestId,
    string ObjectiveId,
    int RequiredLevel,
    string ConditionSection);

internal sealed record QuestSkillRequirementCatalogSnapshot(
    string Path,
    long LastWriteUtcTicks,
    long Length,
    IReadOnlyList<QuestSkillRequirementCatalogEntry> Requirements)
{
    public static QuestSkillRequirementCatalogSnapshot Empty { get; } = new(
        string.Empty,
        0L,
        0L,
        Array.Empty<QuestSkillRequirementCatalogEntry>());

    public string Version => $"{LastWriteUtcTicks:x}-{Length:x}";

    public bool IsMatch(string path, long lastWriteUtcTicks, long length)
        => string.Equals(Path, path, StringComparison.OrdinalIgnoreCase)
           && LastWriteUtcTicks == lastWriteUtcTicks
           && Length == length;
}
