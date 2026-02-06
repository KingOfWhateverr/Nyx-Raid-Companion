using System;
using System.Collections.Generic;

namespace NyxsQuestTracker.Core.Models;

/// <summary>
/// Disk-backed extract (exit) catalog shipped with the mod and preserved at runtime.
/// </summary>
public sealed class ExtractCatalogFileDto
{
    /// <summary>Schema version for this file format.</summary>
    public int Version { get; set; } = 1;

    /// <summary>Per-map extract lists keyed by map id.</summary>
    public Dictionary<string, ExtractCatalogFileMapDto> Maps { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Assigned extract collection for a specific map.</summary>
public sealed class ExtractCatalogFileMapDto
{
    /// <summary>Extract identifiers or names for the map.</summary>
    public List<string> Extracts { get; set; } = [];
}
