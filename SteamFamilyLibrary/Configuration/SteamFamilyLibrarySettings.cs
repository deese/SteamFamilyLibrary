using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using SteamFamilyLibrary.Logic;

namespace SteamFamilyLibrary.Configuration
{
    public class SteamFamilyLibrarySettings
    {
        private const string DefaultLanguage = "es";
        private const string DefaultRegion = "es";

        public string SteamApiKey { get; set; } = string.Empty;

        /// <summary>Your own SteamID64 (URLs and profile names are resolved on save).</summary>
        public string MySteamId { get; set; } = string.Empty;

        /// <summary>Family members: SteamID64, profile URLs or profile names, resolved to SteamID64 on save.</summary>
        public string FamilySteamIds { get; set; } = string.Empty;

        public bool ExcludeOwnedGames { get; set; } = true;

        public bool OnlyShareable { get; set; } = true;

        public bool IncludeFreeGames { get; set; }

        public bool FetchMetadataOnImport { get; set; } = true;

        public string MetadataLanguage { get; set; } = DefaultLanguage;

        public string MetadataRegion { get; set; } = DefaultRegion;

        public int RequestDelayMs { get; set; } = 250;

        public bool UseCacheWhenOffline { get; set; } = true;

        [JsonIgnore]
        public bool IsConfigured => !string.IsNullOrWhiteSpace(SteamApiKey) && GetNormalizedSteamIds().Any();

        /// <summary>Resolved family member SteamID64s, excluding your own account.</summary>
        public IEnumerable<string> GetNormalizedSteamIds()
        {
            return SteamIdParser.SplitEntries(FamilySteamIds)
                .Where(SteamIdParser.IsSteamId64)
                .Where(id => !string.Equals(id, MySteamId?.Trim(), StringComparison.Ordinal));
        }

        public SteamFamilyLibrarySettings Clone()
        {
            return JsonConvert.DeserializeObject<SteamFamilyLibrarySettings>(JsonConvert.SerializeObject(this));
        }
    }
}

