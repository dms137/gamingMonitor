namespace GamingMonitor.Infrastructure;

/// <summary>
/// Length capping for text shown in length-limited UI.
/// </summary>
public static class TextLimit
{
    /// <summary>
    /// Returns the text unchanged when it fits, otherwise cut to
    /// maxLength characters including a trailing ellipsis. Never splits
    /// a surrogate pair.
    /// </summary>
    public static string Fit(string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        int cut = maxLength - 1;
        if (cut > 0 && char.IsHighSurrogate(text[cut - 1]))
        {
            cut--;
        }

        return text[..cut].TrimEnd() + "…";
    }
}
