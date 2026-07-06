using System.Text;
using NyxsQuestTracker.Server.Web.Rendering;

namespace NyxsQuestTracker.Server.Web.Rendering.QuestBoard.Assets;

internal static class QuestBoardInlineAssetRenderer
{
    internal static void AppendScript(HtmlWriter writer, string scriptBody)
    {
        writer.Append("<script>");
        writer.Append(scriptBody);
        writer.Append("</script>");
    }

    internal static void AppendScript(StringBuilder builder, string scriptBody)
    {
        builder.Append("<script>");
        builder.Append(scriptBody);
        builder.Append("</script>");
    }

    internal static void AppendScriptReference(HtmlWriter writer, string source)
    {
        writer.Append("<script src=\"");
        writer.Append(source);
        writer.Append(QuestBoardAssetVersion.Query);
        writer.Append("\"></script>");
    }

    internal static void AppendScriptReference(StringBuilder builder, string source)
    {
        builder.Append("<script src=\"");
        builder.Append(source);
        builder.Append(QuestBoardAssetVersion.Query);
        builder.Append("\"></script>");
    }
}
