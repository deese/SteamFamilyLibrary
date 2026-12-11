using System;
using System.Collections.Generic;
using System.Linq;
using SteamFamilyLibrary.Models;

namespace SteamFamilyLibrary.Logic
{
    public class FamilyFilterOptions
    {
        public bool OnlyShareable { get; set; } = true;

        public bool IncludeFreeGames { get; set; }
    }

    public class FamilyFilterResult
    {
        public List<SteamFamilyGame> Games { get; } = new List<SteamFamilyGame>();

        /// <summary>App ids skipped because their store data could not be determined.</summary>
        public List<uint> UnknownAppIds { get; } = new List<uint>();
    }

    /// <summary>
    /// Pure functions that merge family members' libraries and apply filters.
    /// </summary>
    public static class FamilyLibraryBuilder
    {
        public static Dictionary<uint, SteamFamilyGame> MergeOwners(
            IDictionary<string, IReadOnlyCollection<SteamOwnedGame>> gamesByOwner)
        {
            var aggregate = new Dictionary<uint, SteamFamilyGame>();
            foreach (var entry in gamesByOwner)
            {
                foreach (var ownedGame in entry.Value ?? Array.Empty<SteamOwnedGame>())
                {
                    if (!aggregate.TryGetValue(ownedGame.AppId, out var familyGame))
                    {
                        familyGame = new SteamFamilyGame
                        {
                            AppId = ownedGame.AppId,
                            AddedOnUtc = DateTime.UtcNow
                        };
                        aggregate.Add(familyGame.AppId, familyGame);
                    }

                    familyGame.RegisterOwner(entry.Key, ownedGame);
                }
            }

            return aggregate;
        }

        /// <summary>
        /// Returns app ids whose cached store info is missing or older than the TTL.
        /// </summary>
        public static List<uint> GetAppIdsToRefresh(
            IEnumerable<uint> appIds,
            IDictionary<uint, AppStoreInfo> cache,
            DateTime nowUtc,
            TimeSpan timeToLive)
        {
            return appIds
                .Where(appId => !cache.TryGetValue(appId, out var info) || info == null || info.IsExpired(nowUtc, timeToLive))
                .Distinct()
                .ToList();
        }

        public static FamilyFilterResult Filter(
            IEnumerable<SteamFamilyGame> games,
            ISet<uint> excludedAppIds,
            IDictionary<uint, AppStoreInfo> storeInfo,
            FamilyFilterOptions options)
        {
            var result = new FamilyFilterResult();
            var needsStoreInfo = options.OnlyShareable || !options.IncludeFreeGames;

            foreach (var game in games)
            {
                if (excludedAppIds != null && excludedAppIds.Contains(game.AppId))
                {
                    continue;
                }

                if (!needsStoreInfo)
                {
                    result.Games.Add(game);
                    continue;
                }

                if (!storeInfo.TryGetValue(game.AppId, out var info) || info == null)
                {
                    result.UnknownAppIds.Add(game.AppId);
                    continue;
                }

                if (options.OnlyShareable && !info.IsShareable)
                {
                    continue;
                }

                if (!options.IncludeFreeGames && info.IsFree)
                {
                    continue;
                }

                result.Games.Add(game);
            }

            return result;
        }
    }
}
