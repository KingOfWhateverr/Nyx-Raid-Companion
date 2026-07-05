using System;
using System.IO;
using System.Reflection;

namespace NyxsQuestTracker.Server.IO;

// SPT runtime and dev builds can disagree about CWD/BaseDirectory; anchor paths to the loaded mod assembly.
internal static class ModPathResolver
{
    public static string GetAssemblyDirectory()
    {
        var asm = typeof(NyxsQuestTrackerMod).Assembly;
        var loc = asm.Location;

        // Some hosting environments may return empty Location; fall back to AppContext.BaseDirectory.
        if (string.IsNullOrWhiteSpace(loc))
        {
            return AppContext.BaseDirectory;
        }

        return Path.GetDirectoryName(loc) ?? AppContext.BaseDirectory;
    }

    public static string EnsureSubdirectory(string name)
    {
        var dir = Path.Combine(GetAssemblyDirectory(), name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string EnsureDataDirectory() => EnsureSubdirectory("data");
    public static string EnsureDebugDirectory() => EnsureSubdirectory("debug");
}
