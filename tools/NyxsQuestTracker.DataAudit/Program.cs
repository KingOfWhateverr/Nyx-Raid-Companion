using System;
using System.IO;
using System.Text;
using System.Text.Json;
using NyxsQuestTracker.Core.Indexing;
using NyxsQuestTracker.Core.Models;

namespace NyxsQuestTracker.DataAudit;

internal static class Program
{
    private static readonly JsonSerializerOptions ReadOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private static int Main(string[] args)
    {
        string? sptDbArg = null;
        var masterPath = Path.Combine("src", "NyxsQuestTracker.Server", "Assets", "quest-zones.master.json");
        var overridesPath = Path.Combine("src", "NyxsQuestTracker.Server", "Assets", "quest-zones.overrides.json");
        var eventsPath = Path.Combine("src", "NyxsQuestTracker.Server", "Assets", "event-quests.master.json");
        string? reportOut = null;
        var writeMaster = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--spt-db":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --spt-db.");
                        return 2;
                    }

                    sptDbArg = args[++i];
                    break;
                case "--master":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --master.");
                        return 2;
                    }

                    masterPath = args[++i];
                    break;
                case "--overrides":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --overrides.");
                        return 2;
                    }

                    overridesPath = args[++i];
                    break;
                case "--events":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --events.");
                        return 2;
                    }

                    eventsPath = args[++i];
                    break;
                case "--report-out":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --report-out.");
                        return 2;
                    }

                    reportOut = args[++i];
                    break;
                case "--write-master":
                    writeMaster = true;
                    break;
                case "-h":
                case "--help":
                    PrintUsage();
                    return 0;
                default:
                    Console.Error.WriteLine($"Unknown argument: {arg}");
                    PrintUsage();
                    return 2;
            }
        }

        if (string.IsNullOrWhiteSpace(sptDbArg))
        {
            Console.Error.WriteLine("--spt-db is required.");
            PrintUsage();
            return 2;
        }

        var resolvedDbPath = ResolveDatabaseDirectory(sptDbArg);
        if (resolvedDbPath is null)
        {
            Console.Error.WriteLine($"Could not locate an SPT database directory under '{sptDbArg}'.");
            return 1;
        }

        var baseline = TryDeserializeFile<QuestZoneCatalogFileDto>(masterPath);
        var overrides = TryDeserializeFile<QuestZoneCatalogFileDto>(overridesPath);
        var events = TryDeserializeFile<EventQuestCatalogFileDto>(eventsPath);

        var result = QuestDatabaseAuditAnalyzer.Analyze(
            resolvedDbPath,
            baseline,
            overrides,
            events);

        var markdown = QuestDatabaseAuditAnalyzer.FormatMarkdownReport(result.Report);
        if (!string.IsNullOrWhiteSpace(reportOut))
        {
            var outBase = Path.GetFullPath(reportOut);
            var outDir = Path.GetDirectoryName(outBase);
            if (!string.IsNullOrWhiteSpace(outDir))
            {
                Directory.CreateDirectory(outDir);
            }

            var jsonOut = outBase + ".json";
            var mdOut = outBase + ".md";
            File.WriteAllText(jsonOut, JsonSerializer.Serialize(result.Report, WriteOptions) + Environment.NewLine, Encoding.UTF8);
            File.WriteAllText(mdOut, markdown, Encoding.UTF8);
            Console.WriteLine($"Wrote JSON report: {jsonOut}");
            Console.WriteLine($"Wrote Markdown report: {mdOut}");
        }
        else
        {
            Console.WriteLine(markdown);
        }

        if (writeMaster)
        {
            var fullMasterPath = Path.GetFullPath(masterPath);
            var masterDir = Path.GetDirectoryName(fullMasterPath);
            if (!string.IsNullOrWhiteSpace(masterDir))
            {
                Directory.CreateDirectory(masterDir);
            }

            File.WriteAllText(
                fullMasterPath,
                JsonSerializer.Serialize(result.MergedCatalog, WriteOptions) + Environment.NewLine,
                Encoding.UTF8);
            Console.WriteLine($"Updated master zone catalog: {fullMasterPath}");
        }

        return 0;
    }

    private static string? ResolveDatabaseDirectory(string inputPath)
    {
        var full = Path.GetFullPath(inputPath);
        var candidates = new[]
        {
            full,
            Path.Combine(full, "SPT_Data", "database"),
            Path.Combine(full, "SPT_Runtime", "SPT_Data", "database"),
            Path.Combine(full, "SPT_Data", "Server", "database"),
            Path.Combine(full, "SPT_Runtime", "SPT_Data", "Server", "database")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(Path.Combine(candidate, "templates", "quests.json")))
            {
                return candidate;
            }
        }

        return null;
    }

    private static T? TryDeserializeFile<T>(string path) where T : class
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            return null;
        }

        var json = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<T>(json, ReadOptions);
    }

    private static void PrintUsage()
    {
        Console.WriteLine("Usage: NyxsQuestTracker-DataAudit --spt-db <path> [--master <path>] [--overrides <path>] [--events <path>] [--report-out <prefix>] [--write-master]");
    }
}
