namespace NyxsQuestTracker.Core.Localization;

/// <summary>
/// Read-only access to the active global locale table (e.g. SPT database/locales/global/en.json).
/// </summary>
/// <remarks>
/// This intentionally exposes the minimum surface needed for map/trader display resolution.
/// Locale discovery and selection are handled at the Server layer.
/// </remarks>
public interface IGlobalLocaleCatalog
{
    /// <summary>
    /// Try to resolve a value for a locale key.
    /// </summary>
    bool TryGet(string key, out string value);
}
