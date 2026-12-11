using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;
using SteamFamilyLibrary.Cache;
using SteamFamilyLibrary.Configuration;
using SteamFamilyLibrary.Logic;
using SteamFamilyLibrary.Models;

namespace SteamFamilyLibrary.Services
{
    public class SyncResult
    {
        public IReadOnlyCollection<SteamFamilyGame> Games { get; set; } = Array.Empty<SteamFamilyGame>();

        /// <summary>Persona names keyed by SteamID64.</summary>
        public Dictionary<string, string> OwnerNames { get; set; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Human-readable problems worth surfacing to the user.</summary>
        public List<string> Warnings { get; } = new List<string>();

        /// <summary>True when every member library was read; required before removing games.</summary>
        public bool IsComplete { get; set; }

        public bool FromCache { get; set; }
    }

    public class SteamFamilyService
    {
        private const int StoreBatchSize = 100;
        private static readonly TimeSpan StoreInfoTimeToLive = TimeSpan.FromDays(30);

        private readonly ILogger logger;
        private readonly SteamWebClient webClient;
        private readonly SteamFamilyCacheStore cacheStore;

        public SteamFamilyService(ILogger logger, SteamWebClient webClient, SteamFamilyCacheStore cacheStore)
        {
            this.logger = logger;
            this.webClient = webClient;
            this.cacheStore = cacheStore;
        }

        /// <param name="playniteOwnedAppIds">App ids already imported by Playnite's official Steam library plugin.</param>
        public async Task<SyncResult> GetFamilyGamesAsync(
            SteamFamilyLibrarySettings settings,
            ISet<uint> playniteOwnedAppIds,
            CancellationToken cancellationToken)
        {
            if (settings == null || !settings.IsConfigured)
            {
                return new SyncResult();
            }

            var cache = cacheStore.Load() ?? new SteamFamilyCache();
            try
            {
                return await SyncAsync(settings, playniteOwnedAppIds, cache, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception ex)
            {
                logger.Error(ex, "Failed to synchronize the Steam family library. Falling back to cache if enabled.");
                if (settings.UseCacheWhenOffline && cache.Games?.Any() == true)
                {
                    var fallback = new SyncResult
                    {
                        Games = cache.Games,
                        OwnerNames = cache.OwnerNames ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                        FromCache = true
                    };
                    fallback.Warnings.Add($"Steam sync failed ({ex.Message}); using the cached library.");
                    return fallback;
                }

                throw;
            }
        }

        private async Task<SyncResult> SyncAsync(
            SteamFamilyLibrarySettings settings,
            ISet<uint> playniteOwnedAppIds,
            SteamFamilyCache cache,
            CancellationToken cancellationToken)
        {
            var result = new SyncResult { IsComplete = true };
            var memberIds = settings.GetNormalizedSteamIds().ToList();

            var gamesByOwner = new Dictionary<string, IReadOnlyCollection<SteamOwnedGame>>(StringComparer.Ordinal);
            foreach (var memberId in memberIds)
            {
                var games = await TryGetOwnedGamesAsync(settings, memberId, result, cancellationToken).ConfigureAwait(false);
                if (games == null)
                {
                    result.IsComplete = false;
                    continue;
                }

                gamesByOwner[memberId] = games;
            }

            if (gamesByOwner.Count == 0)
            {
                throw new InvalidOperationException("No family member library could be read.");
            }

            var excluded = await GetExcludedAppIdsAsync(settings, playniteOwnedAppIds, result, cancellationToken).ConfigureAwait(false);
            var candidates = FamilyLibraryBuilder.MergeOwners(gamesByOwner).Values
                .Where(game => !excluded.Contains(game.AppId))
                .ToList();

            var storeInfo = cache.AppStoreInfo ?? new Dictionary<uint, AppStoreInfo>();
            if (settings.OnlyShareable || !settings.IncludeFreeGames)
            {
                var refreshed = await RefreshStoreInfoAsync(settings, candidates.Select(g => g.AppId), storeInfo, cancellationToken).ConfigureAwait(false);
                if (!refreshed)
                {
                    // Games skipped by a transient store failure must not look "no longer shared".
                    result.IsComplete = false;
                    result.Warnings.Add("Some Steam store requests failed; affected games were skipped this time.");
                }
            }

            var filtered = FamilyLibraryBuilder.Filter(candidates, excluded, storeInfo, new FamilyFilterOptions
            {
                OnlyShareable = settings.OnlyShareable,
                IncludeFreeGames = settings.IncludeFreeGames
            });

            if (filtered.UnknownAppIds.Count > 0)
            {
                logger.Warn($"Skipped {filtered.UnknownAppIds.Count} apps with unknown store data: {string.Join(",", filtered.UnknownAppIds)}");
            }

            result.Games = filtered.Games
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            result.OwnerNames = await GetOwnerNamesAsync(settings, gamesByOwner.Keys.ToList(), cache, cancellationToken).ConfigureAwait(false);

            cacheStore.Save(new SteamFamilyCache
            {
                LastSyncUtc = DateTime.UtcNow,
                SteamIds = memberIds,
                Games = result.Games.ToList(),
                LastSyncComplete = result.IsComplete,
                AppStoreInfo = storeInfo,
                OwnerNames = result.OwnerNames
            });

            return result;
        }

        /// <summary>Returns the member's games, or null when the library is private or unreachable.</summary>
        private async Task<List<SteamOwnedGame>> TryGetOwnedGamesAsync(
            SteamFamilyLibrarySettings settings,
            string steamId,
            SyncResult result,
            CancellationToken cancellationToken)
        {
            try
            {
                var response = await webClient.GetOwnedGamesAsync(settings.SteamApiKey, steamId, cancellationToken).ConfigureAwait(false);
                await DelayAsync(settings, cancellationToken).ConfigureAwait(false);

                var games = response?.Response?.Games;
                if (games == null)
                {
                    result.Warnings.Add($"Steam profile {steamId} returned no games: its profile or game details are private.");
                }

                return games;
            }
            catch (HttpRequestException ex)
            {
                logger.Warn(ex, $"Failed to read owned games for {steamId}.");
                result.Warnings.Add($"Could not read the library of Steam profile {steamId}: {ex.Message}");
                return null;
            }
        }

        private async Task<HashSet<uint>> GetExcludedAppIdsAsync(
            SteamFamilyLibrarySettings settings,
            ISet<uint> playniteOwnedAppIds,
            SyncResult result,
            CancellationToken cancellationToken)
        {
            var excluded = new HashSet<uint>();
            if (!settings.ExcludeOwnedGames)
            {
                return excluded;
            }

            if (playniteOwnedAppIds != null)
            {
                excluded.UnionWith(playniteOwnedAppIds);
            }

            if (!SteamIdParser.IsSteamId64(settings.MySteamId))
            {
                return excluded;
            }

            var myGames = await TryGetOwnedGamesAsync(settings, settings.MySteamId, result, cancellationToken).ConfigureAwait(false);
            if (myGames != null)
            {
                excluded.UnionWith(myGames.Select(g => g.AppId));
            }

            return excluded;
        }

        /// <returns>False when any batch request failed.</returns>
        private async Task<bool> RefreshStoreInfoAsync(
            SteamFamilyLibrarySettings settings,
            IEnumerable<uint> appIds,
            Dictionary<uint, AppStoreInfo> storeInfo,
            CancellationToken cancellationToken)
        {
            var toRefresh = FamilyLibraryBuilder.GetAppIdsToRefresh(appIds, storeInfo, DateTime.UtcNow, StoreInfoTimeToLive);
            if (toRefresh.Count > 0)
            {
                logger.Info($"Refreshing store data for {toRefresh.Count} apps.");
            }

            var allSucceeded = true;
            for (var offset = 0; offset < toRefresh.Count; offset += StoreBatchSize)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var batch = toRefresh.Skip(offset).Take(StoreBatchSize).ToList();
                try
                {
                    var fetched = await webClient.GetStoreInfoAsync(batch, settings.MetadataRegion, cancellationToken).ConfigureAwait(false);
                    foreach (var entry in fetched)
                    {
                        storeInfo[entry.Key] = entry.Value;
                    }
                }
                catch (HttpRequestException ex)
                {
                    // Stale entries are kept; apps never resolved are skipped by the filter.
                    logger.Warn(ex, $"Store data request failed for {batch.Count} apps.");
                    allSucceeded = false;
                }

                await DelayAsync(settings, cancellationToken).ConfigureAwait(false);
            }

            return allSucceeded;
        }

        private async Task<Dictionary<string, string>> GetOwnerNamesAsync(
            SteamFamilyLibrarySettings settings,
            IReadOnlyCollection<string> steamIds,
            SteamFamilyCache cache,
            CancellationToken cancellationToken)
        {
            try
            {
                return await webClient.GetPlayerNamesAsync(settings.SteamApiKey, steamIds, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                logger.Warn(ex, "Failed to fetch family member names; using cached names.");
                return cache.OwnerNames ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private static Task DelayAsync(SteamFamilyLibrarySettings settings, CancellationToken cancellationToken)
        {
            return settings.RequestDelayMs > 0
                ? Task.Delay(settings.RequestDelayMs, cancellationToken)
                : Task.CompletedTask;
        }
    }
}
