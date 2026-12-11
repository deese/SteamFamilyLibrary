using System;
using System.Collections.Generic;
using System.Linq;
using SteamFamilyLibrary.Logic;
using SteamFamilyLibrary.Models;
using Xunit;

namespace SteamFamilyLibrary.Tests
{
    public class FamilyLibraryBuilderTests
    {
        private static readonly DateTime Now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        private static readonly TimeSpan Ttl = TimeSpan.FromDays(30);

        private static SteamOwnedGame Owned(uint appId, string name = null, ulong playtime = 0)
        {
            return new SteamOwnedGame { AppId = appId, Name = name ?? $"App {appId}", PlaytimeMinutes = playtime };
        }

        private static AppStoreInfo Info(bool shareable, bool free = false, DateTime? checkedUtc = null)
        {
            return new AppStoreInfo { IsShareable = shareable, IsFree = free, CheckedUtc = checkedUtc ?? Now };
        }

        [Fact]
        public void MergeOwners_CombinesOwnersOfSameApp()
        {
            var merged = FamilyLibraryBuilder.MergeOwners(new Dictionary<string, IReadOnlyCollection<SteamOwnedGame>>
            {
                ["ana"] = new[] { Owned(1, "Portal 2", 100), Owned(2) },
                ["luis"] = new[] { Owned(1, "Portal 2", 50) }
            });

            Assert.Equal(2, merged.Count);
            Assert.Equal(new[] { "ana", "luis" }, merged[1].Owners.OrderBy(o => o));
            Assert.Equal("Portal 2", merged[1].Name);
            Assert.Single(merged[2].Owners);
        }

        [Fact]
        public void MergeOwners_ToleratesNullLibrary()
        {
            var merged = FamilyLibraryBuilder.MergeOwners(new Dictionary<string, IReadOnlyCollection<SteamOwnedGame>>
            {
                ["ana"] = null
            });

            Assert.Empty(merged);
        }

        [Fact]
        public void Filter_ExcludesOwnedNonShareableFreeAndUnknown()
        {
            var games = new[] { 1u, 2u, 3u, 4u, 5u }.Select(id => new SteamFamilyGame { AppId = id }).ToList();
            var store = new Dictionary<uint, AppStoreInfo>
            {
                [1] = Info(shareable: true),
                [2] = Info(shareable: false),
                [3] = Info(shareable: true, free: true),
                [4] = Info(shareable: true)
            };

            var result = FamilyLibraryBuilder.Filter(games, new HashSet<uint> { 4 }, store, new FamilyFilterOptions());

            Assert.Equal(new uint[] { 1 }, result.Games.Select(g => g.AppId));
            Assert.Equal(new uint[] { 5 }, result.UnknownAppIds);
        }

        [Fact]
        public void Filter_IncludeFreeAndAllSharing_SkipsStoreLookup()
        {
            var games = new[] { new SteamFamilyGame { AppId = 7 } };
            var options = new FamilyFilterOptions { OnlyShareable = false, IncludeFreeGames = true };

            var result = FamilyLibraryBuilder.Filter(games, new HashSet<uint>(), new Dictionary<uint, AppStoreInfo>(), options);

            Assert.Single(result.Games);
            Assert.Empty(result.UnknownAppIds);
        }

        [Fact]
        public void GetAppIdsToRefresh_ReturnsMissingAndExpiredOnly()
        {
            var cache = new Dictionary<uint, AppStoreInfo>
            {
                [1] = Info(true, checkedUtc: Now.AddDays(-1)),
                [2] = Info(true, checkedUtc: Now.AddDays(-30)),
                [3] = null
            };

            var refresh = FamilyLibraryBuilder.GetAppIdsToRefresh(new uint[] { 1, 2, 3, 4, 4 }, cache, Now, Ttl);

            Assert.Equal(new uint[] { 2, 3, 4 }, refresh);
        }

        [Fact]
        public void AppStoreInfo_IsExpired_AtTtlBoundary()
        {
            Assert.False(Info(true, checkedUtc: Now - Ttl + TimeSpan.FromSeconds(1)).IsExpired(Now, Ttl));
            Assert.True(Info(true, checkedUtc: Now - Ttl).IsExpired(Now, Ttl));
        }
    }
}
