using System;

namespace SteamFamilyLibrary.Services
{
    public static class SteamCdnHelper
    {
        public static string GetIconUrl(uint appId, string hash)
        {
            if (appId == 0 || string.IsNullOrWhiteSpace(hash))
            {
                return null;
            }

            // img_icon_url hashes are served as JPEG; the .ico variant returns 404.
            // The legacy /steamcommunity/public/ path lacks icons for recent apps; community_assets has all.
            return $"https://shared.fastly.steamstatic.com/community_assets/images/apps/{appId}/{hash}.jpg";
        }

        public static string GetLogoUrl(uint appId, string hash)
        {
            if (appId == 0)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(hash))
            {
                return $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/{hash}.jpg";
            }

            return $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_600x900.jpg";
        }

        public static Uri GetStoreUrl(uint appId)
        {
            return new Uri($"https://store.steampowered.com/app/{appId}/");
        }
    }
}

