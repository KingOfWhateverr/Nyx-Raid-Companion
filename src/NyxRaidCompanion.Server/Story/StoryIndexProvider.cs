using System.Security.Cryptography;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Utils;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryIndexProvider(TemplateTable templates, JsonUtil json, StoryLocalizationResolver locale, StoryIndexBuilder builder)
{
    private readonly Lock _sync = new();
    private StoryIndexResponseDto? _index;
    private int _signature;
    private long _generation;
    private IReadOnlyDictionary<string, IReadOnlyList<StorySideTaskImpactDto>>? _impacts;

    public StoryIndexResponseDto Get()
    {
        lock (_sync)
        {
            // Table references and counts detect replacements and size changes without hashing every row.
            var signature = HashCode.Combine(
                HashCode.Combine(templates.Quests, templates.Quests?.Count, templates.MainQuests, templates.MainQuests?.Chapters?.Count()),
                HashCode.Combine(templates.Dialogue, templates.Dialogue?.Elements?.Count, templates.VariableGroups, templates.VariableGroups?.Count),
                HashCode.Combine(templates.QuestVariables, templates.QuestVariables?.Count, templates.MainQuestNotes, templates.MainQuestNotes?.Count),
                HashCode.Combine(templates.Endings, templates.Endings?.Elements?.Count, templates.Tapes, templates.Tapes?.Count));
            if (_index != null && _index.Locale == locale.Locale && locale.LoadGeneration == _generation && signature == _signature) return _index;
            _index = builder.Build(StoryData.Read(templates, json));
            _impacts = null;
            _generation = locale.LoadGeneration;
            _signature = signature;
            return _index;
        }
    }

    public void Invalidate() { lock (_sync) { _index = null; _impacts = null; } }

    public IReadOnlyDictionary<string, IReadOnlyList<StorySideTaskImpactDto>> GetSideTaskImpactsByTaskId()
    {
        lock (_sync)
        {
            var index = Get();
            return _impacts ??= index.SideTaskImpacts.GroupBy(x => x.SideTaskId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<StorySideTaskImpactDto>)g.ToArray(), StringComparer.OrdinalIgnoreCase);
        }
    }

    public IReadOnlyDictionary<string, IReadOnlyList<string>> GetVariableGroupMembers()
    {
        var map = new Dictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in templates.VariableGroups ?? [])
        {
            var groupId = group.Id.ToString();
            if (string.IsNullOrWhiteSpace(groupId) || group.Variables is not { Count: > 0 })
            {
                continue;
            }

            map[groupId] = group.Variables
                .Select(member => member.ToString())
                .Where(member => !string.IsNullOrWhiteSpace(member))
                .ToArray();
        }

        return map;
    }

    internal static string Version<T>(T value) => Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(value)));
}

internal sealed record StoryData(Dictionary<string, JsonElement> Tasks, JsonElement Main, JsonElement Dialogue, JsonElement[] Groups,
 JsonElement Variables, JsonElement[] Tapes, JsonElement Endings, JsonElement[] Notes)
{
    // Clone only chapters, referenced steps and prerequisites, plus LocationUnlock tasks
    // so side-task map links survive without serializing the entire quest database.
    internal static StoryData Read(TemplateTable table, JsonUtil json)
    {
        JsonElement ConvertNode(object? node)
        {
            if (node == null) return default;
            using var doc = JsonDocument.Parse(json.Serialize(node) ?? "null");
            return doc.RootElement.Clone();
        }
        JsonElement[] List(object? node) => node == null ? [] : ConvertNode(node).EnumerateArray().ToArray();
        var tasks = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
        var main = ConvertNode(table.MainQuests);
        var byId = (table.Quests ?? []).ToDictionary(x => x.Key.ToString(), x => x.Value, StringComparer.OrdinalIgnoreCase);
        void Include(string id)
        {
            if (!tasks.ContainsKey(id) && byId.TryGetValue(id, out var task)) tasks[id] = ConvertNode(task);
        }
        foreach (var chapter in main.Rows("chapters"))
        {
            var id = chapter.Str("ChapterId");
            Include(id);
            foreach (var edge in tasks.GetValueOrDefault(id).Field("conditions").Rows("AvailableForFinish")) Include(edge.FirstTarget());
        }
        foreach (var task in tasks.Values.ToArray())
        {
            var conditions = task.Field("conditions");
            foreach (var edge in conditions.Rows("AvailableForStart").Concat(conditions.Rows("Fail")).Concat(conditions.Rows("AvailableForFinish")))
                if (edge.Str("conditionType") == "Quest") Include(edge.FirstTarget());
        }
        foreach (var (id, task) in byId)
            if (task?.Rewards?.GetValueOrDefault("Success")?.Any(r => r.Type.ToString() == "LocationUnlock") == true) Include(id);
        return new(tasks, main, ConvertNode(table.Dialogue), List(table.VariableGroups), ConvertNode(table.QuestVariables), List(table.Tapes), ConvertNode(table.Endings), List(table.MainQuestNotes));
    }
}
