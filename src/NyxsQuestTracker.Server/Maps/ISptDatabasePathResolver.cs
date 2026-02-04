using System.Collections.Generic;

namespace NyxsQuestTracker.Server.Maps;

/// <summary>
/// Resolves on-disk SPT database paths (best-effort) from a variety of likely roots.
/// </summary>
public interface ISptDatabasePathResolver
{
    /// <summary>
    /// Attempts to locate the SPT locations database directory.
    /// </summary>
    /// <param name="probedDirectories">Ordered list of all candidate directories probed.</param>
    /// <returns>The first existing locations directory found, or null.</returns>
    string? FindLocationsDirectory(out IReadOnlyList<string> probedDirectories);
}
