using System;
using System.IO;

namespace NyxsQuestTracker.Server.Util;

/// <summary>
/// Shared helper for provisioning disk-backed JSON catalog files.
/// </summary>
public static class CatalogFileProvisioner
{
    /// <summary>Represents how the runtime file was provisioned.</summary>
    public enum Result
    {
        Existing = 0,
        CopiedFromMaster = 1,
        Generated = 2,
        CreatedEmpty = 3
    }

    /// <summary>
    /// Ensures the runtime file exists, optionally copying from a shipped master file, optionally generating content,
    /// and finally creating an empty/default file as a last resort.
    /// </summary>
    /// <param name="runtimePath">Full path to the runtime file under the mod data directory.</param>
    /// <param name="masterPath">Full path to the shipped master file under the mod assembly directory.</param>
    /// <param name="fallbackDirectory">
    /// Directory to create when <see cref="Path.GetDirectoryName(string?)"/> returns null for <paramref name="runtimePath"/>.
    /// </param>
    /// <param name="tryGenerate">
    /// Optional callback to generate and persist the runtime file. Return true if the file was created.
    /// The callback must perform the write.
    /// </param>
    /// <param name="createEmpty">
    /// Required callback to create an empty/default runtime file as the final fallback. The callback must perform the write.
    /// </param>
    public static Result EnsureRuntimeFileExists(
        string runtimePath,
        string masterPath,
        string fallbackDirectory,
        Func<string, bool>? tryGenerate,
        Action<string> createEmpty)
    {
        if (File.Exists(runtimePath))
        {
            return Result.Existing;
        }

        var dir = Path.GetDirectoryName(runtimePath);
        if (string.IsNullOrWhiteSpace(dir))
        {
            dir = fallbackDirectory;
        }

        Directory.CreateDirectory(dir);

        if (!string.IsNullOrWhiteSpace(masterPath) && File.Exists(masterPath))
        {
            File.Copy(masterPath, runtimePath, overwrite: false);
            return Result.CopiedFromMaster;
        }

        if (tryGenerate is not null)
        {
            try
            {
                if (tryGenerate(runtimePath))
                {
                    return Result.Generated;
                }
            }
            catch
            {
                // Swallow: callers already handle errors around their data sources and will fall back to empty.
            }
        }

        createEmpty(runtimePath);
        return Result.CreatedEmpty;
    }
}
