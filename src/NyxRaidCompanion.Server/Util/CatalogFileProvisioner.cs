using System;
using System.IO;

namespace NyxRaidCompanion.Server.Util;

public static class CatalogFileProvisioner
{
    public enum Result
    {
        Existing = 0,
        CopiedFromMaster = 1,
        Generated = 2,
        CreatedEmpty = 3
    }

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
            IO.AtomicFileWriter.WriteAllBytes(runtimePath, File.ReadAllBytes(masterPath), overwrite: false);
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
                // Callers already handle missing/invalid upstream data and will fall back to an empty file.
            }
        }

        createEmpty(runtimePath);
        return Result.CreatedEmpty;
    }
}
