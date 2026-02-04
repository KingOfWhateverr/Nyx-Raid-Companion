using System;
using System.IO;
using System.Reflection;

namespace NyxsQuestTracker.Server.IO;

/// <summary>
/// Resolves file-system paths relative to the loaded server-mod assembly.
/// This avoids relying on the process working directory or AppContext.BaseDirectory,
/// which can vary between dev builds and SPT runtime.
/// </summary>
internal static class ModPathResolver
{
    /// <summary>
    /// Returns the directory that contains the loaded server mod assembly (the .dll).
    /// </summary>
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

    /// <summary>
    /// Returns a subdirectory under the assembly directory and ensures it exists.
    /// </summary>
    public static string EnsureSubdirectory(string name)
    {
        var dir = Path.Combine(GetAssemblyDirectory(), name);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string EnsureDataDirectory() => EnsureSubdirectory("data");
    public static string EnsureDebugDirectory() => EnsureSubdirectory("debug");
}
