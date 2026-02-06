using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using NyxsQuestTracker.Core.Models;
using NyxsQuestTracker.Server.IO;
using NyxsQuestTracker.Server.Util;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Manages the disk-backed extract catalog (<c>data/all-extracts.json</c>).
/// <para>
/// The catalog is shipped as <c>Assets/all-extracts.master.json</c> and copied on first run only.
/// When no master file is available, the service attempts to generate the catalog from SPT's
/// location database (<c>allExtracts.json</c> files per map).
/// </para>
/// </summary>
[Injectable]
public sealed class ExtractCatalogFileService
{
    private const string RuntimeFileName = "all-extracts.json";
    private const string MasterFileRelativePath = "Assets/all-extracts.master.json";

    private enum RuntimeFileProvisioning
    {
        Existing = 0,
        CopiedFromMaster = 1,
        GeneratedFromLocationDb = 2,
        CreatedEmpty = 3
    }

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private readonly object _gate = new();

    private readonly ISptLogger<NyxsQuestTrackerMod> _logger;
    private readonly ISptDatabasePathResolver _pathResolver;

    private ExtractCatalogFileDto _catalog = new();

    public ExtractCatalogFileService(
        ISptLogger<NyxsQuestTrackerMod> logger,
        ISptDatabasePathResolver pathResolver)
    {
        _logger = logger;
        _pathResolver = pathResolver;
    }

    public void LoadOrCreate()
    {
        lock (_gate)
        {
            var provisioning = EnsureRuntimeFileExists();

            _catalog = LoadUnsafe();

            if (provisioning == RuntimeFileProvisioning.CopiedFromMaster && IsEmptyCatalogUnsafe(_catalog))
            {
                var generated = TryGenerateFromLocationDbUnsafe();
                if (generated is not null && !IsEmptyCatalogUnsafe(generated))
                {
                    PersistUnsafe(GetRuntimePath(), generated);
                    _catalog = generated;
                }
            }
        }
    }

    public ExtractCatalogFileDto GetSnapshot()
    {
        lock (_gate)
        {
            return Clone(_catalog);
        }
    }

    private RuntimeFileProvisioning EnsureRuntimeFileExists()
    {
        var runtimePath = GetRuntimePath();
        if (File.Exists(runtimePath))
        {
            return RuntimeFileProvisioning.Existing;
        }

        var masterPath = GetMasterPath();
        var dataDir = ModPathResolver.EnsureDataDirectory();

        var result = CatalogFileProvisioner.EnsureRuntimeFileExists(
            runtimePath: runtimePath,
            masterPath: masterPath,
            fallbackDirectory: dataDir,
            tryGenerate: p =>
            {
                var generated = TryGenerateFromLocationDbUnsafe();
                if (generated is null)
                {
                    return false;
                }

                PersistUnsafe(p, generated);
                _logger.Info($"[Nyx''s Quest Tracker] Generated '{RuntimeFileName}' from SPT locations.");
                return true;
            },
            createEmpty: p =>
            {
                PersistUnsafe(p, new ExtractCatalogFileDto());
                _logger.Warning($"[Nyx''s Quest Tracker] Created empty '{RuntimeFileName}' (no master file and locations DB missing or unreadable).");
            });

        if (result == CatalogFileProvisioner.Result.CopiedFromMaster)
        {
            _logger.Info($"[Nyx''s Quest Tracker] Created '{RuntimeFileName}' from shipped master.");
            return RuntimeFileProvisioning.CopiedFromMaster;
        }

        if (result == CatalogFileProvisioner.Result.Generated)
        {
            return RuntimeFileProvisioning.GeneratedFromLocationDb;
        }

        if (result == CatalogFileProvisioner.Result.CreatedEmpty)
        {
            return RuntimeFileProvisioning.CreatedEmpty;
        }

        return RuntimeFileProvisioning.Existing;
    }

    private static string GetRuntimePath()
    {
        var dir = ModPathResolver.EnsureDataDirectory();
        return Path.Combine(dir, RuntimeFileName);
    }

    private static string GetMasterPath()
    {
        var asmDir = ModPathResolver.GetAssemblyDirectory();
        return Path.Combine(asmDir, MasterFileRelativePath);
    }

    private ExtractCatalogFileDto LoadUnsafe()
    {
        var runtimePath = GetRuntimePath();

        try
        {
            var json = File.ReadAllText(runtimePath);
            var dto = JsonSerializer.Deserialize<ExtractCatalogFileDto>(json, s_json) ?? new ExtractCatalogFileDto();
            return Normalize(dto);
        }
        catch (Exception ex)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Failed to read '{RuntimeFileName}' (using empty catalog): {ex.Message}");
            return new ExtractCatalogFileDto();
        }
    }

    private ExtractCatalogFileDto? TryGenerateFromLocationDbUnsafe()
    {
        var locationsDir = _pathResolver.FindLocationsDirectory(out var probed);
        if (locationsDir is null)
        {
            _logger.Warning($"[Nyx''s Quest Tracker] Could not locate locations directory for extract catalog. Probed: {string.Join(" | ", probed)}");
            return null;
        }

        var maps = new Dictionary<string, ExtractCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase);

        foreach (var locDir in Directory.EnumerateDirectories(locationsDir))
        {
            var mapId = new DirectoryInfo(locDir).Name;

            var file = Path.Combine(locDir, "allExtracts.json");
            if (!File.Exists(file))
            {
                file = Path.Combine(locDir, "allExtracts.JSON");
                if (!File.Exists(file))
                {
                    continue;
                }
            }

            var extracts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var exitName in ReadExtractNames(file))
            {
                if (string.IsNullOrWhiteSpace(exitName))
                {
                    continue;
                }

                extracts.Add(exitName.Trim());
            }

            maps[mapId] = new ExtractCatalogFileMapDto
            {
                Extracts = extracts.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList()
            };
        }

        return new ExtractCatalogFileDto
        {
            Maps = maps
        };
    }

    private static IEnumerable<string> ReadExtractNames(string filePath)
    {
        using var doc = JsonDocument.Parse(File.ReadAllBytes(filePath), new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip
        });

        JsonElement root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetPropertyIgnoreCase("allExtracts", out var arr) && arr.ValueKind == JsonValueKind.Array)
            {
                root = arr;
            }
        }

        if (root.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var el in root.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (el.TryGetPropertyIgnoreCase("name", out var n) && n.ValueKind == JsonValueKind.String)
            {
                yield return n.GetString() ?? string.Empty;
                continue;
            }

            if (el.TryGetPropertyIgnoreCase("Name", out var n2) && n2.ValueKind == JsonValueKind.String)
            {
                yield return n2.GetString() ?? string.Empty;
            }
        }
    }

    private static void PersistUnsafe(string runtimePath, ExtractCatalogFileDto dto)
    {
        var normalized = Normalize(dto);
        var json = JsonSerializer.Serialize(normalized, s_json);
        File.WriteAllText(runtimePath, json);
    }

    private static ExtractCatalogFileDto Normalize(ExtractCatalogFileDto dto)
    {
        var normalizedMaps = new Dictionary<string, ExtractCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase);

        var sourceMaps = dto.Maps ?? new Dictionary<string, ExtractCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase);

        foreach (var (mapId, mapDto) in sourceMaps)
        {
            if (string.IsNullOrWhiteSpace(mapId))
            {
                continue;
            }

            normalizedMaps[mapId.Trim()] = new ExtractCatalogFileMapDto
            {
                Extracts = SortDistinct(mapDto?.Extracts)
            };
        }

        dto.Maps = normalizedMaps;
        return dto;
    }

    private static List<string> SortDistinct(IEnumerable<string>? extracts)
    {
        if (extracts is null)
        {
            return [];
        }

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var extract in extracts)
        {
            if (string.IsNullOrWhiteSpace(extract))
            {
                continue;
            }

            set.Add(extract.Trim());
        }

        return set.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsEmptyCatalogUnsafe(ExtractCatalogFileDto dto)
    {
        if (dto.Maps.Count == 0)
        {
            return true;
        }

        foreach (var map in dto.Maps.Values)
        {
            if (map?.Extracts is { Count: > 0 })
            {
                return false;
            }
        }

        return true;
    }

    private static ExtractCatalogFileDto Clone(ExtractCatalogFileDto dto)
    {
        var maps = new Dictionary<string, ExtractCatalogFileMapDto>(StringComparer.OrdinalIgnoreCase);

        foreach (var (mapId, mapDto) in dto.Maps)
        {
            maps[mapId] = new ExtractCatalogFileMapDto
            {
                Extracts = mapDto?.Extracts?.ToList() ?? []
            };
        }

        return new ExtractCatalogFileDto
        {
            Version = dto.Version,
            Maps = maps
        };
    }
}
