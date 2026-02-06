using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard;

internal static class QuestBoardPageViewSlugger
{
    internal static string CssSlug(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "unknown";
        }

        var sb = new StringBuilder(value.Length);
        foreach (var ch in value.Trim())
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                sb.Append(ch);
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                sb.Append((char)(ch + 32));
                continue;
            }

            if (ch == '_' || ch == '-' || ch == ' ')
            {
                sb.Append('-');
            }
        }

        var s = sb.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(s) ? "unknown" : s;
    }
}
