using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows.Controls;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using SteamFamilyLibrary.Cache;
using SteamFamilyLibrary.Configuration;
using SteamFamilyLibrary.Controllers;
using SteamFamilyLibrary.Models;
using SteamFamilyLibrary.Services;

namespace SteamFamilyLibrary
{
    public class SteamFamilyLibraryPlugin : LibraryPlugin
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        private readonly SteamFamilyLibrarySettingsViewModel settingsViewModel;
        private readonly SteamFamilyLibrarySettingsView settingsView;
        private readonly SteamFamilyService familyService;
        private readonly SteamMetadataService metadataService;
        private readonly SteamWebClient webClient;
        private readonly MetadataNameProperty sourceProperty = new MetadataNameProperty("Steam Family Group");
        private readonly MetadataNameProperty categoryProperty = new MetadataNameProperty("Steam Family");

        private static readonly Guid SteamLibraryPluginId = Guid.Parse("CB91DFC9-B977-43BF-8E70-55F46E410FAB");
        private const string OwnerTagPrefix = "Family: ";
        private const string SyncNotificationPrefix = "SteamFamilySync_";

        private readonly SteamFamilyCacheStore cacheStore;

        public SteamFamilyLibraryPlugin(IPlayniteAPI api) : base(api)
        {
            webClient = new SteamWebClient();
            settingsViewModel = new SteamFamilyLibrarySettingsViewModel(this, webClient);
            settingsView = new SteamFamilyLibrarySettingsView
            {
                DataContext = settingsViewModel
            };

            var dataPath = GetPluginUserDataPath();
            cacheStore = new SteamFamilyCacheStore(dataPath);

            metadataService = new SteamMetadataService(webClient);
            familyService = new SteamFamilyService(Logger, webClient, cacheStore);

            Properties = new LibraryPluginProperties
            {
                HasSettings = true,
                HasCustomizedGameImport = false,
                CanShutdownClient = false
            };
        }

        public override Guid Id { get; } = Guid.Parse("961a2c92-6384-4d00-b5e7-66f4b70ac37c");

        public override string Name => "Steam Family Group";

        public override LibraryClient Client => null;

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return settingsViewModel;
        }

        public override System.Windows.Controls.UserControl GetSettingsView(bool firstRunSettings)
        {
            return settingsView;
        }

        public override IEnumerable<GameMetadata> GetGames(LibraryGetGamesArgs args)
        {
            var cancellation = args?.CancelToken ?? CancellationToken.None;

            if (!settingsViewModel.Settings.IsConfigured)
            {
                Logger.Warn("Steam family import requested but the extension is not configured.");
                yield break;
            }

            SyncResult result;
            try
            {
                result = familyService
                    .GetFamilyGamesAsync(settingsViewModel.Settings, GetSteamPluginAppIds(), cancellation)
                    .GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                yield break;
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "Failed to import Steam family games.");
                throw;
            }

            NotifyWarnings(result.Warnings);
            UpdateOwnerTagsOfImportedGames(result);

            foreach (var game in result.Games)
            {
                cancellation.ThrowIfCancellationRequested();
                yield return ConvertToMetadata(game, result.OwnerNames);
            }
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            yield return new MainMenuItem
            {
                MenuSection = "@" + Name,
                Description = "Remove games no longer shared",
                Action = _ => HandleRemoveUnsharedGames()
            };
        }

        private void HandleRemoveUnsharedGames()
        {
            var cache = cacheStore.Load();
            if (cache == null || cache.LastSyncUtc == DateTime.MinValue)
            {
                PlayniteApi.Dialogs.ShowMessage("Run a library update first.", Name);
                return;
            }

            if (!cache.LastSyncComplete)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    "The last sync could not read every family member's library, so removal is disabled to avoid deleting games by mistake. Fix the reported profiles and update the library again.",
                    Name);
                return;
            }

            var sharedAppIds = new HashSet<string>(
                cache.Games.Select(g => g.AppId.ToString(CultureInfo.InvariantCulture)),
                StringComparer.Ordinal);
            var stale = PlayniteApi.Database.Games
                .Where(g => g.PluginId == Id && !sharedAppIds.Contains(g.GameId))
                .ToList();

            if (stale.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("Nothing to remove: every imported game is still shared.", Name);
                return;
            }

            var preview = string.Join(Environment.NewLine, stale.Take(20).Select(g => "• " + g.Name));
            if (stale.Count > 20)
            {
                preview += Environment.NewLine + $"… and {stale.Count - 20} more";
            }

            var answer = PlayniteApi.Dialogs.ShowMessage(
                $"Remove {stale.Count} games that are no longer shared (last sync {cache.LastSyncUtc.ToLocalTime():g})?{Environment.NewLine}{Environment.NewLine}{preview}",
                Name,
                System.Windows.MessageBoxButton.YesNo);
            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            PlayniteApi.Database.Games.Remove(stale);
            Logger.Info($"Removed {stale.Count} games no longer shared by the family.");
        }

        private ISet<uint> GetSteamPluginAppIds()
        {
            var appIds = new HashSet<uint>();
            foreach (var game in PlayniteApi.Database.Games.Where(g => g.PluginId == SteamLibraryPluginId))
            {
                if (uint.TryParse(game.GameId, NumberStyles.None, CultureInfo.InvariantCulture, out var appId))
                {
                    appIds.Add(appId);
                }
            }

            return appIds;
        }

        private void NotifyWarnings(IEnumerable<string> warnings)
        {
            var index = 0;
            foreach (var warning in warnings)
            {
                Logger.Warn(warning);
                PlayniteApi.Notifications.Add(new NotificationMessage(
                    SyncNotificationPrefix + index++, $"{Name}: {warning}", NotificationType.Error));
            }
        }

        /// <summary>
        /// Playnite does not update games that are already imported, so owner tags
        /// are reconciled here to follow purchases and members leaving the family.
        /// </summary>
        private void UpdateOwnerTagsOfImportedGames(SyncResult result)
        {
            var gamesById = result.Games.ToDictionary(g => g.AppId.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);
            var imported = PlayniteApi.Database.Games.Where(g => g.PluginId == Id && gamesById.ContainsKey(g.GameId)).ToList();
            if (imported.Count == 0)
            {
                return;
            }

            using (PlayniteApi.Database.BufferedUpdate())
            {
                var tagIdsByName = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
                foreach (var game in imported)
                {
                    var desired = new HashSet<Guid>(GetOwnerTagNames(gamesById[game.GameId], result.OwnerNames)
                        .Select(name => GetOrCreateTagId(name, tagIdsByName)));
                    var current = game.TagIds ?? new List<Guid>();
                    var kept = current.Where(id => !IsOwnerTag(id) || desired.Contains(id)).ToList();
                    var updated = kept.Union(desired).ToList();

                    if (updated.Count == current.Count && !updated.Except(current).Any())
                    {
                        continue;
                    }

                    game.TagIds = updated;
                    PlayniteApi.Database.Games.Update(game);
                }
            }
        }

        private Guid GetOrCreateTagId(string name, Dictionary<string, Guid> tagIdsByName)
        {
            if (!tagIdsByName.TryGetValue(name, out var id))
            {
                id = PlayniteApi.Database.Tags.Add(name).Id;
                tagIdsByName[name] = id;
            }

            return id;
        }

        private bool IsOwnerTag(Guid tagId)
        {
            var tag = PlayniteApi.Database.Tags.Get(tagId);
            return tag?.Name?.StartsWith(OwnerTagPrefix, StringComparison.Ordinal) == true;
        }

        private static IEnumerable<string> GetOwnerTagNames(SteamFamilyGame game, IDictionary<string, string> ownerNames)
        {
            return game.Owners
                .Select(id => OwnerTagPrefix + (ownerNames != null && ownerNames.TryGetValue(id, out var name) ? name : id))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public override LibraryMetadataProvider GetMetadataDownloader()
        {
            return settingsViewModel.Settings.FetchMetadataOnImport
                ? new SteamFamilyMetadataProvider(metadataService, settingsViewModel)
                : null;
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            if (!IsFamilyGame(args?.Game))
            {
                yield break;
            }

            yield return new SteamFamilyInstallController(args.Game);
        }

        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            if (!IsFamilyGame(args?.Game))
            {
                yield break;
            }

            yield return new SteamFamilyPlayController(args.Game);
        }

        private GameMetadata ConvertToMetadata(SteamFamilyGame game, IDictionary<string, string> ownerNames)
        {
            var storeUri = SteamCdnHelper.GetStoreUrl(game.AppId);
            var storeUrl = storeUri?.AbsoluteUri ?? $"https://store.steampowered.com/app/{game.AppId}/";

            var metadata = new GameMetadata
            {
                GameId = game.AppId.ToString(CultureInfo.InvariantCulture),
                Name = string.IsNullOrWhiteSpace(game.Name) ? $"Steam App {game.AppId}" : game.Name.Trim(),
                Source = sourceProperty,
                Platforms = new HashSet<MetadataProperty> { new MetadataNameProperty("PC (Steam)") },
                Categories = new HashSet<MetadataProperty> { categoryProperty },
                Links = new List<Link> { new Link("Steam", storeUrl) },
                Tags = new HashSet<MetadataProperty>(
                    GetOwnerTagNames(game, ownerNames).Select(name => (MetadataProperty)new MetadataNameProperty(name)))
            };

            var iconUrl = SteamCdnHelper.GetIconUrl(game.AppId, game.IconHash);
            if (iconUrl != null)
            {
                metadata.Icon = new MetadataFile(iconUrl);
            }

            metadata.GameActions = new List<GameAction>
            {
                new GameAction
                {
                    Name = "Install via Steam",
                    Type = GameActionType.URL,
                    Path = $"steam://install/{game.AppId}"
                },
                new GameAction
                {
                    Name = "Play via Steam",
                    Type = GameActionType.URL,
                    Path = $"steam://run/{game.AppId}",
                    IsPlayAction = true
                },
                new GameAction
                {
                    Name = "Open in Steam Store",
                    Type = GameActionType.URL,
                    Path = storeUrl
                }
            };

            return metadata;
        }

        private bool IsFamilyGame(Game game)
        {
            return game != null && game.PluginId == Id;
        }
    }
}

