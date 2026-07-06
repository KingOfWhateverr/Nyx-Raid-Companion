using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static partial class QuestBoardRenderHelpers
{
    private static readonly Lazy<HashSet<string>> EventQuestIds = new(LoadEventQuestIds);

    internal static bool IsEventQuest(string? questId)
    {
        if (string.IsNullOrWhiteSpace(questId))
        {
            return false;
        }

        return EventQuestIds.Value.Contains(questId);
    }

    private static HashSet<string> LoadEventQuestIds()
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var assemblyDir = Path.GetDirectoryName(typeof(QuestBoardRenderHelpers).Assembly.Location) ?? string.Empty;
            var candidates = new[]
            {
                Path.Combine(baseDir, "Assets", "event-quests.master.json"),
                Path.Combine(baseDir, "event-quests.master.json"),
                Path.Combine(assemblyDir, "Assets", "event-quests.master.json"),
                Path.Combine(assemblyDir, "event-quests.master.json"),
                Path.Combine(Environment.CurrentDirectory, "Assets", "event-quests.master.json"),
                Path.Combine(Environment.CurrentDirectory, "src", "NyxsQuestTracker.Server", "Assets", "event-quests.master.json")
            };

            var path = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrWhiteSpace(path))
            {
                return result;
            }

            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            Add(root, "halloweenQuestIds");
            Add(root, "christmasQuestIds");
            Add(root, "generalQuestIds");
            Add(root, "mortarStrikesQuestIds");
        }
        catch
        {
            return result;
        }

        return result;

        void Add(JsonElement root, string key)
        {
            if (!root.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (var item in arr.EnumerateArray())
            {
                var id = item.GetString();
                if (!string.IsNullOrWhiteSpace(id))
                {
                    result.Add(id);
                }
            }
        }
    }
}
