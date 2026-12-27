using System;
using System.IO;
using System.Text;
using System.Text.Json;
using NyxRaidCompanion.Core.Models;

namespace NyxRaidCompanion.DataAudit;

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
        var overridesPath = Path.Combine("src", "NyxRaidCompanion.Server", "Assets", "task-map-overrides.json");
        var eventsPath = Path.Combine("src", "NyxRaidCompanion.Server", "Assets", "event-tasks.master.json");
        var assetsPath = Path.GetDirectoryName(eventsPath)!;
        string? reportOut = null;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "--spt-db":
                case "--spt-root":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine($"Missing value for {arg}.");
                        return 2;
                    }

                    sptDbArg = args[++i];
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
                case "--assets" when i + 1 < args.Length:
                    assetsPath = args[++i];
                    break;
                case "--report-out":
                    if (i + 1 >= args.Length)
                    {
                        Console.Error.WriteLine("Missing value for --report-out.");
                        return 2;
                    }

                    reportOut = args[++i];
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
            Console.Error.WriteLine("--spt-db or --spt-root is required.");
            PrintUsage();
            return 2;
        }

        var resolvedDbPath = ResolveDatabaseDirectory(sptDbArg);
        if (resolvedDbPath is null)
        {
            Console.Error.WriteLine($"Could not locate an SPT database directory under '{sptDbArg}'.");
            return 1;
        }

        var overrides = TryDeserializeFile<TaskMapOverrideFileDto>(overridesPath);
        var events = TryDeserializeFile<EventTaskCatalogFileDto>(eventsPath);

        var result = TaskDatabaseAuditAnalyzer.Analyze(
            resolvedDbPath,
            overrides,
            events, assetsPath,
            !Path.TrimEndingDirectorySeparator(Path.GetFullPath(sptDbArg)).Equals(Path.TrimEndingDirectorySeparator(resolvedDbPath), StringComparison.OrdinalIgnoreCase));

        var markdown = TaskDatabaseAuditAnalyzer.FormatMarkdownReport(result.Report);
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

        if (result.Report.IntegrityIssues.Count > 0)
        {
            Console.Error.WriteLine($"Data audit failed with {result.Report.IntegrityIssues.Count} integrity issue(s).");
            return 1;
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
        Console.WriteLine("Usage: NyxRaidCompanion-DataAudit --spt-db|--spt-root <path> [--overrides <path>] [--events <path>] [--assets <directory>] [--report-out <prefix>]");
    }
}
