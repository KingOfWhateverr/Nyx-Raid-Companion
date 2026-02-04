using System;
using System.IO;
using System.Text;

namespace NyxsQuestTracker.Server.Web.Rendering;

/// <summary>
/// Minimal HTML writer that centralizes escaping and avoids large interpolated string blocks.
/// </summary>
internal sealed class HtmlWriter
{
    private readonly StringBuilder _sb;

    internal HtmlWriter(StringBuilder sb)
    {
        _sb = sb ?? throw new ArgumentNullException(nameof(sb));
    }

    internal HtmlWriter(int capacity = 0)
    {
        _sb = capacity > 0 ? new StringBuilder(capacity) : new StringBuilder();
    }

    internal StringBuilder Builder => _sb;

    internal HtmlWriter Append(string? value)
    {
        _sb.Append(value);
        return this;
    }

    internal HtmlWriter Append(char value)
    {
        _sb.Append(value);
        return this;
    }

    internal HtmlWriter Append(int value)
    {
        _sb.Append(value);
        return this;
    }

    internal HtmlWriter Append(long value)
    {
        _sb.Append(value);
        return this;
    }

    internal HtmlWriter Append(bool value)
    {
        _sb.Append(value);
        return this;
    }

    internal HtmlWriter AppendLine()
    {
        _sb.AppendLine();
        return this;
    }

    internal HtmlWriter AppendLine(string? value)
    {
        _sb.AppendLine(value);
        return this;
    }

    internal HtmlWriter AppendRaw(string? value)
        => Append(value);

    internal HtmlWriter AppendEscaped(string? value)
    {
        _sb.Append(HtmlEscaper.Encode(value));
        return this;
    }

    internal HtmlWriter AppendSettingsLegacyEscaped(string? value)
    {
        _sb.Append(HtmlEscaper.EncodeSettingsLegacy(value));
        return this;
    }

    public override string ToString()
        => _sb.ToString();
}
