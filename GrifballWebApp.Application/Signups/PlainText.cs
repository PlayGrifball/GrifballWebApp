using System.Text;

namespace GrifballWebApp.Application.Signups;

/// <summary>Text someone else wrote, shown in Discord as it was written: no pings, no markdown.</summary>
public static class PlainText
{
    private const char ZeroWidthSpace = '​';

    /// <summary>
    /// <paramref name="text"/> with Discord's markdown escaped (so it shows as typed) and its mentions broken (an @ is followed by a zero-width
    /// space, and the angle brackets of a user, role or channel mention are escaped), so it can't ping anyone.
    /// </summary>
    public static string ForDiscord(string text)
    {
        var shown = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (c is '\\' or '*' or '_' or '~' or '`' or '|' or '>' or '<' or '#' or '[' or ']' or '(' or ')' or '-' or ':')
                shown.Append('\\');
            shown.Append(c);
            if (c == '@')
                shown.Append(ZeroWidthSpace);
        }
        return shown.ToString();
    }
}
