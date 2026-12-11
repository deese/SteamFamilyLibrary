using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using Playnite.SDK;
using SteamFamilyLibrary.Logic;
using SteamFamilyLibrary.Services;

namespace SteamFamilyLibrary.Configuration
{
    public class SteamFamilyLibrarySettingsViewModel : ObservableObject, ISettings, IEditableObject
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly SteamFamilyLibraryPlugin plugin;
        private readonly SteamWebClient webClient;
        private SteamFamilyLibrarySettings editingClone;

        public SteamFamilyLibrarySettings Settings { get; private set; }

        public SteamFamilyLibrarySettingsViewModel(SteamFamilyLibraryPlugin plugin, SteamWebClient webClient)
        {
            this.plugin = plugin;
            this.webClient = webClient;
            Settings = plugin.LoadPluginSettings<SteamFamilyLibrarySettings>() ?? new SteamFamilyLibrarySettings();
        }

        public void BeginEdit()
        {
            editingClone = Settings.Clone();
        }

        public void CancelEdit()
        {
            if (editingClone != null)
            {
                Settings = editingClone;
            }
        }

        public void EndEdit()
        {
            plugin.SavePluginSettings(Settings);
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();

            if (string.IsNullOrWhiteSpace(Settings.SteamApiKey))
            {
                errors.Add("Enter your Steam Web API key.");
                return false;
            }

            var mySteamId = ResolveEntries(Settings.MySteamId, errors);
            if (mySteamId.Count > 1)
            {
                errors.Add("Your Steam account must be a single profile.");
            }
            else if (Settings.ExcludeOwnedGames && string.IsNullOrWhiteSpace(Settings.MySteamId))
            {
                errors.Add("Enter your own Steam profile to exclude games you already own.");
            }

            var familyIds = ResolveEntries(Settings.FamilySteamIds, errors);
            if (familyIds.Count == 0)
            {
                errors.Add("Add at least one family member.");
            }

            if (errors.Count > 0)
            {
                return false;
            }

            // Persist resolved SteamID64s so later syncs do not need to resolve names again.
            Settings.MySteamId = mySteamId.FirstOrDefault() ?? string.Empty;
            Settings.FamilySteamIds = string.Join(Environment.NewLine, familyIds);
            OnPropertyChanged(nameof(Settings));
            return true;
        }

        private List<string> ResolveEntries(string raw, List<string> errors)
        {
            var resolved = new List<string>();
            foreach (var entry in SteamIdParser.SplitEntries(raw))
            {
                var parsed = SteamIdParser.Parse(entry);
                if (!parsed.IsValid)
                {
                    errors.Add($"Not a valid Steam profile: '{entry}'.");
                    continue;
                }

                if (parsed.SteamId64 != null)
                {
                    resolved.Add(parsed.SteamId64);
                    continue;
                }

                try
                {
                    var steamId = webClient
                        .ResolveVanityUrlAsync(Settings.SteamApiKey, parsed.VanityName, CancellationToken.None)
                        .GetAwaiter().GetResult();
                    if (steamId == null)
                    {
                        errors.Add($"Steam profile name not found: '{entry}'.");
                        continue;
                    }

                    resolved.Add(steamId);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, $"Failed to resolve Steam profile name '{entry}'.");
                    errors.Add($"Could not resolve '{entry}' (network error or invalid API key).");
                }
            }

            return resolved.Distinct(StringComparer.Ordinal).ToList();
        }
    }
}
