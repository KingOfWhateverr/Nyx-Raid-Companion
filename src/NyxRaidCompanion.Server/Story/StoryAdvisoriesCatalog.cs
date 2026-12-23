using System.Text.Json;
using NyxRaidCompanion.Core.Models;
using NyxRaidCompanion.Core.Story;
using NyxRaidCompanion.Server.IO;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Utils;

namespace NyxRaidCompanion.Server.Story;

[Injectable(InjectionType.Singleton)]
public sealed class StoryAdvisoriesCatalog(ISptLogger<StoryAdvisoriesCatalog>? logger = null)
{
    private StoryFieldAdvisoryDto[] _entries = Load(logger);

    public IReadOnlyList<StoryFieldAdvisoryDto> Entries => System.Threading.Volatile.Read(ref _entries);

    public void Invalidate() => System.Threading.Volatile.Write(ref _entries, Load(logger));

    private static StoryFieldAdvisoryDto[] Load(ISptLogger<StoryAdvisoriesCatalog>? logger)
    {
        var path = ResolveAdvisoriesFilePath();
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            logger?.Warning($"[Nyx Raid Companion] Storyline advisories catalog not found at '{path ?? "<null>"}'. Continuing with empty advisory list.");
            return [];
        }

        StoryFieldAdvisoryDto[] entries;
        try
        {
            entries = JsonSerializer.Deserialize<StoryFieldAdvisoryDto[]>(File.ReadAllBytes(path)) ?? [];
        }
        catch (Exception ex)
        {
            logger?.Warning($"[Nyx Raid Companion] Failed to load storyline advisories catalog from '{path}': {ex.Message}");
            return [];
        }

        foreach (var entry in entries)
        {
            if (!StoryAdvisoryValues.IsSeverity(entry.Severity))
                throw new InvalidDataException($"Advisory '{entry.AdvisoryId}' has unknown severity '{entry.Severity}'.");
            if (!StoryAdvisoryValues.IsCategory(entry.Category))
                throw new InvalidDataException($"Advisory '{entry.AdvisoryId}' has unknown category '{entry.Category}'.");
        }

        return entries;
    }

    private static string ResolveAdvisoriesFilePath()
    {
        var asmDir = ModPathResolver.GetAssemblyDirectory();
        var primary = Path.Combine(asmDir, "Assets", "storyline-advisories.json");
        if (File.Exists(primary))
        {
            return primary;
        }

        var fallback = Path.Combine(AppContext.BaseDirectory, "Assets", "storyline-advisories.json");
        return File.Exists(fallback) ? fallback : primary;
    }
}
