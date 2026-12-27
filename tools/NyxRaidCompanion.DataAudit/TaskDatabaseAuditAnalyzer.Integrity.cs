using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using NyxRaidCompanion.Core.Story;

namespace NyxRaidCompanion.DataAudit;

public static partial class TaskDatabaseAuditAnalyzer
{
    private static JsonElement ReadAuditFile(string path, string label, List<string> issues)
    {
        if (!File.Exists(path))
        {
            issues.Add($"Missing {label}.");
            return default;
        }

        try
        {
            using var file = ParseJsonFile(path);
            return file.RootElement.Clone();
        }
        catch (JsonException)
        {
            issues.Add($"Invalid JSON in {label}.");
            return default;
        }
    }

    private static IEnumerable<JsonElement> Rows(JsonElement root, string? property = null)
    {
        if (property != null && !TryGetArray(root, property, out root)) return [];
        return root.ValueKind == JsonValueKind.Array ? root.EnumerateArray() : [];
    }

    private const int Spt50Chapters = 10;
    private const int Spt50Endings = 4;
    private const int Spt50Tapes = 18;
    private const int Spt50PrestigeTiers = 6;
    private const int Spt50Forks = 4;
    private const int Spt50MajorEvidence = 9;
    private const int Spt50MinorEvidence = 36;

    private static HashSet<string> InspectStory(string db, Dictionary<string, int> counts, List<string> issues)
    {
        JsonElement Template(string file, string label) =>
            ReadAuditFile(Path.Combine(db, "templates", file + ".json"), label, issues);

        void Check(string label, int actual, int expected)
        {
            counts[label] = actual;
            if (actual != expected) issues.Add($"{label} expected {expected}, found {actual}.");
        }

        HashSet<string> CheckIds(string label, IEnumerable<JsonElement> rows, int? expected, string key = "id")
        {
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows)
            {
                var id = TryGetString(row, key);
                if (string.IsNullOrWhiteSpace(id) || !ids.Add(id)) issues.Add($"{label} has a missing or duplicate ID '{id}'.");
            }
            if (expected.HasValue) Check(label, ids.Count, expected.Value);
            else
            {
                counts[label] = ids.Count;
                if (ids.Count == 0) issues.Add($"No {label} found.");
            }
            return ids;
        }

        if (!File.Exists(Path.Combine(db, "templates", "mainQuests.json")))
        {
            CheckIds("Prestige tiers", Rows(Template("prestige", "prestige"), "elements"), null);
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        var chapters = CheckIds("Chapters", Rows(Template("mainQuests", "chapter index"), "chapters"), Spt50Chapters, "ChapterId");
        CheckIds("Endings", Rows(Template("endings", "endings"), "elements"), Spt50Endings);
        CheckIds("Tapes", Rows(Template("tapes", "tapes")), Spt50Tapes);
        var notes = Rows(Template("mainQuestNotes", "story notes")).ToArray();
        CheckIds("Story notes", notes, null);
        foreach (var note in notes)
        {
            var chapter = TryGetString(note, "chapterId");
            if (chapter == null || !chapters.Contains(chapter))
                issues.Add($"Note '{TryGetString(note, "id")}' references unknown chapter '{chapter}'.");
        }
        CheckIds("Prestige tiers", Rows(Template("prestige", "prestige"), "elements"), Spt50PrestigeTiers);

        var keys = Rows(Template("dialogue", "dialogue"), "elements")
            .SelectMany(dialog => Rows(dialog, "Lines"))
            .Select(line => TryGetString(line, "ConfirmationKey"))
            .OfType<string>().Where(key => !string.IsNullOrWhiteSpace(key)).Distinct().ToArray();
        counts["Confirmation keys"] = keys.Length;
        var forks = keys.Where(key => key.LastIndexOf('_') > 0 && !key.EndsWith('_'))
            .GroupBy(key => key[..key.LastIndexOf('_')]).ToArray();
        Check("ConfirmationKey forks", forks.Count(group => group.Count() >= 2), Spt50Forks);
        foreach (var fork in forks.Where(group => group.Count() < 2))
            issues.Add($"Incomplete dialogue fork '{fork.Key}'.");

        var groups = Rows(Template("variableGroups", "variable groups")).ToArray();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Evidence(string label, string id, int expected)
        {
            var members = groups.Where(group => TryGetString(group, "id") == id)
                .SelectMany(group => Rows(group, "variables")).ToArray();
            foreach (var member in members)
            {
                if (member.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(member.GetString()) || !seen.Add(member.GetString()!))
                    issues.Add($"{label} has an invalid or repeated variable '{member}'.");
            }
            Check(label, members.Length, expected);
        }
        Evidence("Kerman major evidence", StorylineIds.MajorEvidence, Spt50MajorEvidence);
        Evidence("Kerman minor evidence", StorylineIds.MinorEvidence, Spt50MinorEvidence);
        return chapters;
    }

    private static void InspectCatalogs(string? assets, HashSet<string> tasks, HashSet<string> chapters,
        Dictionary<string, int> counts, List<string> issues)
    {
        foreach (var id in chapters.Except(tasks))
            issues.Add($"Chapter '{id}' is missing from the task database.");
        if (assets == null) return;

        if (chapters.Count > 0)
        {
            var advisories = Rows(ReadAuditFile(Path.Combine(assets, "storyline-advisories.json"), "storyline advisories", issues)).ToArray();
            counts["Advisories"] = advisories.Length;
            if (advisories.Length == 0) issues.Add("No storyline advisories found.");
            var steps = 0;
            foreach (var row in advisories)
            {
                var name = TryGetString(row, "advisoryId");
                var severity = TryGetString(row, "severity");
                var category = TryGetString(row, "category");
                if (!StoryAdvisoryValues.IsSeverity(severity))
                    issues.Add($"Advisory '{name}' has unknown severity '{severity}'.");
                if (!StoryAdvisoryValues.IsCategory(category))
                    issues.Add($"Advisory '{name}' has unknown category '{category}'.");
                var chapter = TryGetString(row, "chapterId");
                if (chapter is not null and not "general" && !chapters.Contains(chapter))
                    issues.Add($"Advisory '{name}' references unknown chapter '{chapter}'.");
                var mapId = TryGetString(row, "mapId");
                if (!string.IsNullOrWhiteSpace(mapId) && !s_concreteRaidMapIds.Contains(mapId, StringComparer.Ordinal))
                    issues.Add($"Advisory '{name}' has unrecognized mapId '{mapId}'.");
                void CheckStep(string? id)
                {
                    steps++;
                    if (id == null || !tasks.Contains(id))
                        issues.Add($"Advisory '{name}' references unknown step '{id}'.");
                }
                if (row.ValueKind != JsonValueKind.Object) continue;
                if (row.TryGetProperty("stepId", out _)) CheckStep(TryGetString(row, "stepId"));
                if (row.TryGetProperty("stepIds", out var ids) && ids.ValueKind != JsonValueKind.Array)
                    issues.Add($"Invalid step list in advisory '{name}'.");
                foreach (var step in Rows(row, "stepIds")) CheckStep(step.ToString());
            }
            counts["Advisory step references"] = steps;
        }
        var catalog = ReadAuditFile(Path.Combine(assets, "task-keys.json"), "key catalog", issues);
        var keys = TryGetObject(catalog, "tasks", out var entries) ? entries.EnumerateObject().ToArray() : [];
        counts["Key catalog tasks"] = keys.Length;
        if (keys.Length == 0) issues.Add("No key catalog tasks found.");
        foreach (var entry in keys)
            if (!tasks.Contains(entry.Name)) issues.Add($"Key catalog references unknown task '{entry.Name}'.");
    }

    private static void InspectMaps(string db, bool checkBanners, TaskAuditLocationSignalsDto signals,
        Dictionary<string, int> counts, List<string> issues)
    {
        var rogues =
            (signals.BossRoleToMaps.TryGetValue("exUsecFree", out var freeMaps) && freeMaps.Contains("lighthouse"))
            || (signals.BossRoleToMaps.TryGetValue("exUsec", out var classicMaps) && classicMaps.Contains("lighthouse"));
        counts["Lighthouse Rogues present"] = rogues ? 1 : 0;
        if (!rogues) issues.Add("Lighthouse has no active Rogue (exUsec/exUsecFree) spawn.");
        if (!checkBanners) return;

        var hasStory = File.Exists(Path.Combine(db, "templates", "mainQuests.json"));
        var banners = Path.Combine(db, "..", "images", "banners");
        var found = 0;
        foreach (var map in s_concreteRaidMapIds)
        {
            if (!hasStory && string.Equals(map, "terminal", StringComparison.OrdinalIgnoreCase)) continue;
            var basePath = Path.Combine(db, "locations", map, "base.json");
            if (!File.Exists(basePath)) continue;
            var data = ReadAuditFile(basePath, map, issues);
            var banner = Rows(data, "Banners").FirstOrDefault();
            TryGetObject(banner, "pic", out var pic);
            var path = TryGetString(pic, "path") ?? "banners/" + TryGetString(pic, "file");
            var file = Path.GetFileName(path);
            if (path != "banners/" + file || !File.Exists(Path.Combine(banners, file)))
                issues.Add($"Missing first banner for {map} ({path}).");
            else found++;
        }
        counts["Playable map banners"] = found;
    }
}
