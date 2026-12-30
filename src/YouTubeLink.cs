using System;
using System.Text.RegularExpressions;

internal static class YouTubeLink
{
    private static readonly Regex VideoId = new Regex(@"\A[A-Za-z0-9_-]{11}\z", RegexOptions.CultureInvariant);

    public static bool IsYouTube(Uri uri)
    {
        string host = uri.IdnHost.TrimEnd('.');
        return host.Equals("youtu.be", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("youtube.com", StringComparison.OrdinalIgnoreCase) ||
               host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("youtube-nocookie.com", StringComparison.OrdinalIgnoreCase) ||
               host.Equals("www.youtube-nocookie.com", StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryGetVideoId(Uri uri, out string id)
    {
        id = null;
        string host = uri.IdnHost.TrimEnd('.').ToLowerInvariant();
        string[] parts = uri.AbsolutePath.Trim('/').Split('/');
        if (host == "youtu.be" && parts.Length == 1)
            id = parts[0];
        else if (host == "youtube.com" || host == "www.youtube.com" || host == "m.youtube.com")
        {
            if (parts.Length == 2 && (parts[0] == "shorts" || parts[0] == "embed" || parts[0] == "live"))
                id = parts[1];
            else if (parts.Length == 1 && parts[0] == "watch")
            {
                foreach (string item in uri.Query.TrimStart('?').Split('&'))
                {
                    if (!item.StartsWith("v=", StringComparison.Ordinal)) continue;
                    id = Uri.UnescapeDataString(item.Substring(2));
                    break;
                }
            }
        }
        else if ((host == "youtube-nocookie.com" || host == "www.youtube-nocookie.com") &&
                 parts.Length == 2 && parts[0] == "embed")
            id = parts[1];

        return id != null && VideoId.IsMatch(id);
    }
}
