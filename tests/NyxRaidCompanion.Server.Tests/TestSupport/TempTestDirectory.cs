using System;
using System.IO;

namespace NyxRaidCompanion.Server.Tests.TestSupport;

internal sealed class TempTestDirectory : IDisposable
{
    public string FullName { get; } = Directory.CreateTempSubdirectory("nyx-tests-").FullName;

    public string FilePath(string name) => Path.Combine(FullName, name);

    public void Dispose()
    {
        try
        {
            Directory.Delete(FullName, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup should not mask the test failure.
        }
    }
}
