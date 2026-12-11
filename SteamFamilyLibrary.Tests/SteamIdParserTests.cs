using System.Linq;
using SteamFamilyLibrary.Configuration;
using SteamFamilyLibrary.Logic;
using Xunit;

namespace SteamFamilyLibrary.Tests
{
    public class SteamIdParserTests
    {
        private const string SampleId = "76561197960287930";

        [Theory]
        [InlineData(SampleId)]
        [InlineData("https://steamcommunity.com/profiles/" + SampleId)]
        [InlineData("https://steamcommunity.com/profiles/" + SampleId + "/")]
        [InlineData("steamcommunity.com/profiles/" + SampleId + "/?tab=all")]
        public void Parse_SteamId64Forms_ReturnsId(string input)
        {
            var parsed = SteamIdParser.Parse(input);

            Assert.Equal(SampleId, parsed.SteamId64);
            Assert.Null(parsed.VanityName);
        }

        [Theory]
        [InlineData("https://steamcommunity.com/id/gabelogannewell/", "gabelogannewell")]
        [InlineData("http://www.steamcommunity.com/id/some_name", "some_name")]
        [InlineData("some-name", "some-name")]
        public void Parse_VanityForms_ReturnsVanity(string input, string expected)
        {
            var parsed = SteamIdParser.Parse(input);

            Assert.Null(parsed.SteamId64);
            Assert.Equal(expected, parsed.VanityName);
        }

        [Theory]
        [InlineData("")]
        [InlineData("https://example.com/id/foo")]
        [InlineData("https://steamcommunity.com/profiles/123")]
        [InlineData("bad name!")]
        public void Parse_Invalid_ReturnsInvalid(string input)
        {
            Assert.False(SteamIdParser.Parse(input).IsValid);
        }

        [Fact]
        public void SplitEntries_HandlesMixedSeparatorsAndDuplicates()
        {
            var entries = SteamIdParser.SplitEntries("a, b;\r\nc  a\tB").ToList();

            Assert.Equal(new[] { "a", "b", "c" }, entries);
        }

        [Fact]
        public void Settings_GetNormalizedSteamIds_ExcludesOwnAccountAndUnresolved()
        {
            var settings = new SteamFamilyLibrarySettings
            {
                MySteamId = SampleId,
                FamilySteamIds = SampleId + "\n76561197960287931\nunresolved-name"
            };

            Assert.Equal(new[] { "76561197960287931" }, settings.GetNormalizedSteamIds().ToList());
        }
    }
}
