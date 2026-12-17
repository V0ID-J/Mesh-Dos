// Which addresses the page may reach. The page's own Content-Security-Policy says the same; this is the second lock, in the host.
using System;

namespace MeshDos
{
    public static class NetPolicy
    {
        public const string AppHost = "app.local";
        public const string TileHost = "tiles.openfreemap.org";
        const string CoverageSuffix = ".meshmapper.net";

        /// <summary>True for requests the app may make: its own files, map tiles and styles, and (for a frame the user asked for) MeshMapper.
        /// Pictures and workers made from the page itself (data: and blob:) are local.</summary>
        public static bool Allowed(string url)
        {
            if (string.IsNullOrEmpty(url) || url.Length > 4096) return false;
            if (url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || url.StartsWith("blob:https://app.local/", StringComparison.OrdinalIgnoreCase)) return true;
            if (url.Equals("about:blank", StringComparison.OrdinalIgnoreCase)) return true;
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(u.UserInfo)) return false;
            if (u.Port != 443) return false;
            string h = u.IdnHost.ToLowerInvariant();
            if (h == AppHost || h == TileHost) return true;
            return h.Length > CoverageSuffix.Length && h.EndsWith(CoverageSuffix, StringComparison.Ordinal);
        }

        /// <summary>Navigation of the main page: only the app itself.</summary>
        public static bool MainPage(string url)
        {
            return url != null && url.StartsWith("https://" + AppHost + "/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Navigation of a frame inside the page: the app itself, an empty frame, or MeshMapper.</summary>
        public static bool FramePage(string url)
        {
            if (url == null) return false;
            if (url.Equals("about:blank", StringComparison.OrdinalIgnoreCase) || url.Equals("about:srcdoc", StringComparison.OrdinalIgnoreCase)) return true;
            if (!Allowed(url)) return false;
            return !url.StartsWith("data:", StringComparison.OrdinalIgnoreCase);
        }
    }
}
