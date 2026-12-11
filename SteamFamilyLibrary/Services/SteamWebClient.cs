using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SteamFamilyLibrary.Models;

namespace SteamFamilyLibrary.Services
{
    public class SteamWebClient
    {
        private static readonly Uri OwnedGamesEndpoint = new Uri("https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/", UriKind.Absolute);
        private const string ResolveVanityEndpoint = "https://api.steampowered.com/ISteamUser/ResolveVanityURL/v1/";
        private const string PlayerSummariesEndpoint = "https://api.steampowered.com/ISteamUser/GetPlayerSummaries/v2/";
        private const string StoreItemsEndpoint = "https://api.steampowered.com/IStoreBrowseService/GetItems/v1/";
        private static readonly string AppDetailsUrlTemplate = "https://store.steampowered.com/api/appdetails?appids={0}&l={1}&cc={2}";
        private static readonly HttpClient HttpClient;

        static SteamWebClient()
        {
            HttpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(30)
            };

            HttpClient.DefaultRequestHeaders.UserAgent.ParseAdd("SteamFamilyPlaynitePlugin/1.0 (+https://playnite.link)");
        }

        public async Task<SteamOwnedGamesResponse> GetOwnedGamesAsync(string apiKey, string steamId, CancellationToken cancellationToken)
        {
            var builder = new UriBuilder(OwnedGamesEndpoint)
            {
                Query = $"key={Uri.EscapeDataString(apiKey)}&steamid={Uri.EscapeDataString(steamId)}&include_appinfo=1&include_played_free_games=1"
            };

            using (var response = await HttpClient.GetAsync(builder.Uri, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return JsonConvert.DeserializeObject<SteamOwnedGamesResponse>(json);
            }
        }

        /// <summary>Resolves a custom profile name to a SteamID64, or null when it does not exist.</summary>
        public async Task<string> ResolveVanityUrlAsync(string apiKey, string vanityName, CancellationToken cancellationToken)
        {
            var url = $"{ResolveVanityEndpoint}?key={Uri.EscapeDataString(apiKey)}&vanityurl={Uri.EscapeDataString(vanityName)}";
            var parsed = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            var response = parsed?["response"];
            if (response?["success"]?.Value<int>() != 1)
            {
                return null;
            }

            return response["steamid"]?.Value<string>();
        }

        /// <summary>Returns persona names keyed by SteamID64. At most 100 ids per call.</summary>
        public async Task<Dictionary<string, string>> GetPlayerNamesAsync(string apiKey, IReadOnlyCollection<string> steamIds, CancellationToken cancellationToken)
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (steamIds == null || steamIds.Count == 0)
            {
                return names;
            }

            var url = $"{PlayerSummariesEndpoint}?key={Uri.EscapeDataString(apiKey)}&steamids={Uri.EscapeDataString(string.Join(",", steamIds))}";
            var parsed = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            if (!(parsed?["response"]?["players"] is JArray players))
            {
                return names;
            }

            foreach (var player in players)
            {
                var id = player["steamid"]?.Value<string>();
                var name = player["personaname"]?.Value<string>();
                if (!string.IsNullOrWhiteSpace(id) && !string.IsNullOrWhiteSpace(name))
                {
                    names[id] = name.Trim();
                }
            }

            return names;
        }

        /// <summary>
        /// Queries store data for a batch of apps (no API key needed). Apps the store
        /// does not know or failed to return are absent from the result.
        /// </summary>
        public async Task<Dictionary<uint, AppStoreInfo>> GetStoreInfoAsync(IReadOnlyCollection<uint> appIds, string countryCode, CancellationToken cancellationToken)
        {
            var result = new Dictionary<uint, AppStoreInfo>();
            if (appIds == null || appIds.Count == 0)
            {
                return result;
            }

            var input = new JObject
            {
                ["ids"] = new JArray(appIds.Select(id => new JObject { ["appid"] = id })),
                ["context"] = new JObject
                {
                    ["language"] = "english",
                    ["country_code"] = string.IsNullOrWhiteSpace(countryCode) ? "US" : countryCode.ToUpperInvariant()
                },
                ["data_request"] = new JObject()
            };

            var url = $"{StoreItemsEndpoint}?input_json={Uri.EscapeDataString(input.ToString(Formatting.None))}";
            var parsed = await GetJsonAsync(url, cancellationToken).ConfigureAwait(false);
            if (!(parsed?["response"]?["store_items"] is JArray items))
            {
                return result;
            }

            var now = DateTime.UtcNow;
            foreach (var item in items)
            {
                var appId = item["appid"]?.Value<uint?>();
                if (!appId.HasValue || item["success"]?.Value<int>() != 1)
                {
                    continue;
                }

                var features = item["categories"]?["feature_categoryids"] as JArray;
                result[appId.Value] = new AppStoreInfo
                {
                    IsShareable = features?.Any(f => f.Value<int>() == AppStoreInfo.FamilySharingCategoryId) == true,
                    IsFree = item["is_free"]?.Value<bool>() == true,
                    CheckedUtc = now
                };
            }

            return result;
        }

        private static async Task<JObject> GetJsonAsync(string url, CancellationToken cancellationToken)
        {
            using (var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                return JsonConvert.DeserializeObject<JObject>(json);
            }
        }

        public async Task<JToken> GetAppDetailsAsync(uint appId, string languageCode, string countryCode, CancellationToken cancellationToken)
        {
            var url = string.Format(AppDetailsUrlTemplate, appId, languageCode ?? "es", countryCode ?? "es");
            using (var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var parsed = JsonConvert.DeserializeObject<JObject>(json);
                if (parsed == null)
                {
                    return null;
                }

                if (!parsed.TryGetValue(appId.ToString(), out var payload))
                {
                    return null;
                }

                var success = payload["success"]?.Value<bool>() ?? false;
                if (!success)
                {
                    return null;
                }

                return payload["data"];
            }
        }

        public async Task<byte[]> DownloadBytesAsync(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return null;
            }

            using (var response = await HttpClient.GetAsync(url, cancellationToken).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
            }
        }
    }
}

