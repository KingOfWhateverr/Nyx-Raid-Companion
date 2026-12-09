namespace NyxsQuestTracker.Core.Localization;

/// <summary>
/// Read-only access to the active global locale table.
/// </summary>
/// <remarks>
/// Locale discovery and selection stay at the server layer; Core only needs key lookup.
/// </remarks>
public interface IGlobalLocaleCatalog
{
    string ActiveLocaleCode => "en";

    bool TryGet(string key, out string value);
}
