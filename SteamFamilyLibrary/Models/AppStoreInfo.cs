using System;

namespace SteamFamilyLibrary.Models
{
    /// <summary>
    /// Store facts about an app that rarely change, cached between syncs.
    /// </summary>
    public class AppStoreInfo
    {
        /// <summary>Steam store feature category "Family Sharing".</summary>
        public const int FamilySharingCategoryId = 62;

        public bool IsShareable { get; set; }

        public bool IsFree { get; set; }

        public DateTime CheckedUtc { get; set; }

        public bool IsExpired(DateTime nowUtc, TimeSpan timeToLive)
        {
            return nowUtc - CheckedUtc >= timeToLive;
        }
    }
}
