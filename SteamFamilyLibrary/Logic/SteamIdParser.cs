using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace SteamFamilyLibrary.Logic
{
    /// <summary>
    /// Result of parsing a user-provided Steam profile reference.
    /// Exactly one of SteamId64 or VanityName is set when IsValid is true.
    /// </summary>
    public class ParsedSteamId
    {
        public string SteamId64 { get; set; }

        public string VanityName { get; set; }

        public bool IsValid => SteamId64 != null || VanityName != null;
    }

    /// <summary>
    /// Parses SteamID64 values, profile URLs and vanity (custom URL) names.
    /// </summary>
    public static class SteamIdParser
    {
        private static readonly Regex SteamId64Pattern = new Regex(@"^7656119\d{10}$", RegexOptions.Compiled);
        private static readonly Regex VanityPattern = new Regex(@"^[A-Za-z0-9_-]{2,32}$", RegexOptions.Compiled);
        private static readonly Regex ProfileUrlPattern = new Regex(
            @"^(?:https?://)?(?:www\.)?steamcommunity\.com/(?<kind>profiles|id)/(?<value>[^/?#\s]+)/?(?:[?#].*)?$",
            RegexOptions.Compiled | RegexOptions.IgnoreCase);

        private static readonly char[] EntrySeparators = { '\r', '\n', ',', ';', ' ', '\t' };

        public static IEnumerable<string> SplitEntries(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return Enumerable.Empty<string>();
            }

            return raw
                .Split(EntrySeparators, StringSplitOptions.RemoveEmptyEntries)
                .Select(entry => entry.Trim())
                .Where(entry => entry.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        public static bool IsSteamId64(string value)
        {
            return value != null && SteamId64Pattern.IsMatch(value);
        }

        public static ParsedSteamId Parse(string input)
        {
            var result = new ParsedSteamId();
            if (string.IsNullOrWhiteSpace(input))
            {
                return result;
            }

            var value = input.Trim();
            if (IsSteamId64(value))
            {
                result.SteamId64 = value;
                return result;
            }

            var urlMatch = ProfileUrlPattern.Match(value);
            if (urlMatch.Success)
            {
                var kind = urlMatch.Groups["kind"].Value.ToLowerInvariant();
                var segment = Uri.UnescapeDataString(urlMatch.Groups["value"].Value);
                if (kind == "profiles" && IsSteamId64(segment))
                {
                    result.SteamId64 = segment;
                }
                else if (kind == "id" && VanityPattern.IsMatch(segment))
                {
                    result.VanityName = segment;
                }

                return result;
            }

            if (VanityPattern.IsMatch(value))
            {
                result.VanityName = value;
            }

            return result;
        }
    }
}
