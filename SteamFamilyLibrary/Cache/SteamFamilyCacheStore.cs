using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using SteamFamilyLibrary.Models;

namespace SteamFamilyLibrary.Cache
{
    public class SteamFamilyCache
    {
        public DateTime LastSyncUtc { get; set; } = DateTime.MinValue;

        public List<string> SteamIds { get; set; } = new List<string>();

        public List<SteamFamilyGame> Games { get; set; } = new List<SteamFamilyGame>();

        /// <summary>False when any member's library could not be read during the last sync.</summary>
        public bool LastSyncComplete { get; set; }

        /// <summary>Shareability / free-to-play data per app, refreshed after a TTL.</summary>
        public Dictionary<uint, AppStoreInfo> AppStoreInfo { get; set; } = new Dictionary<uint, AppStoreInfo>();

        /// <summary>Persona names keyed by SteamID64, used when the summaries request fails.</summary>
        public Dictionary<string, string> OwnerNames { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public class SteamFamilyCacheStore
    {
        private readonly string cachePath;
        private readonly object fileLock = new object();

        public SteamFamilyCacheStore(string dataDirectory)
        {
            cachePath = Path.Combine(dataDirectory ?? string.Empty, "steamFamilyGamesCache.json");
        }

        public SteamFamilyCache Load()
        {
            try
            {
                if (!File.Exists(cachePath))
                {
                    return null;
                }

                lock (fileLock)
                {
                    var json = File.ReadAllText(cachePath);
                    return JsonConvert.DeserializeObject<SteamFamilyCache>(json);
                }
            }
            catch
            {
                return null;
            }
        }

        public void Save(SteamFamilyCache cache)
        {
            if (cache == null)
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(cachePath));

            lock (fileLock)
            {
                var json = JsonConvert.SerializeObject(cache, Formatting.Indented);
                File.WriteAllText(cachePath, json);
            }
        }
    }
}

