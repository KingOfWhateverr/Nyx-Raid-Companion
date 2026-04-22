using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Views.Display;

internal static class QuestCssSlugFormatter
{
    internal static string TraderCssSlug(string? traderName)
    {
        if (string.IsNullOrWhiteSpace(traderName))
        {
            return "unknown";
        }

        var name = traderName.Trim();
        var builder = new StringBuilder(name.Length);
        var lastDash = false;

        foreach (var ch in name)
        {
            if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
            {
                builder.Append(ch);
                lastDash = false;
                continue;
            }

            if (ch >= 'A' && ch <= 'Z')
            {
                builder.Append((char)(ch + 32));
                lastDash = false;
                continue;
            }

            if (ch == ' ' || ch == '_' || ch == '-')
            {
                if (!lastDash && builder.Length > 0)
                {
                    builder.Append('-');
                    lastDash = true;
                }
            }
        }

        var slug = builder.ToString().Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "unknown" : slug;
    }
}
