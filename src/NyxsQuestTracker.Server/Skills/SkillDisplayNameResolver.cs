using System.Text;
using NyxsQuestTracker.Server.Localization;
using SPTarkov.DI.Annotations;

namespace NyxsQuestTracker.Server.Skills;

[Injectable(InjectionType.Singleton)]
public sealed class SkillDisplayNameResolver
{
    private readonly SptDisplayNameResolver _display;

    public SkillDisplayNameResolver(SptDisplayNameResolver display)
    {
        _display = display;
    }

    public string ActiveLocaleCode => _display.ActiveLocaleCode;

    public string Resolve(string? skillId)
    {
        if (string.IsNullOrWhiteSpace(skillId))
        {
            return ServerPhraseCatalog.Get(_display.ActiveLocaleCode, "skill.fallback");
        }

        var value = skillId.Trim();
        var candidates = new[]
        {
            value,
            value + " Name",
            "skill_" + value,
            "Skill " + value,
        };

        foreach (var candidate in candidates)
        {
            if (_display.TryGetGlobalLocaleValue(candidate, out var localized) && !string.IsNullOrWhiteSpace(localized))
            {
                return localized.Trim();
            }
        }

        return SplitCamelCase(value);
    }

    private static string SplitCamelCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var sb = new StringBuilder(value.Length + 8);
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (i > 0 && char.IsUpper(ch) && !char.IsUpper(value[i - 1]))
            {
                sb.Append(' ');
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }
}
