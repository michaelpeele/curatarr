using Curatarr.Engine;
using Xunit;

namespace Curatarr.Tests;

public sealed class TitleNormalizerTests
{
    [Theory]
    [InlineData("Hunted (US)", "hunted")]
    [InlineData("Hunted [US]", "hunted")]
    [InlineData("Pickle and Peanut!", "pickle and peanut")]
    [InlineData("⚠️ CANDIDATE FOR DELETION ⚠️ 'LOWDOWN' SERIES COPY", "lowdown")]
    [InlineData("Junk: The   Show", "the show")]
    [InlineData("C:\\Media\\Some.Show.2020\\file.mkv", "some show")]
    public void Normalize_strips_junk_and_punctuation(string input, string expected) =>
        Assert.Equal(expected, TitleNormalizer.Normalize(input));

    [Fact]
    public void GenerateQueries_splits_short_title_from_long_dash_descriptor()
    {
        var queries = TitleNormalizer.GenerateQueries("Opal Hunters - Red Dirt Roadtrip");

        Assert.Equal("opal hunters", queries.Primary);
        Assert.Contains("opal hunters red dirt roadtrip", queries.Variants);
    }

    [Fact]
    public void GenerateQueries_emits_both_ampersand_variants()
    {
        var queries = TitleNormalizer.GenerateQueries("Pickle and Peanut");

        Assert.Equal("pickle and peanut", queries.Primary);
        Assert.Contains("pickle & peanut", queries.Variants);
        Assert.Contains("pickle peanut", queries.Fallbacks);
        Assert.Contains("pickle", queries.Fallbacks);
    }

    [Fact]
    public void GenerateQueries_keeps_year_for_match_wizard()
    {
        var queries = TitleNormalizer.GenerateQueries("Hunted (US)");

        Assert.Equal("hunted", queries.Primary);
    }

    [Fact]
    public void Rank_prefers_exact_then_prefix_then_token_match()
    {
        Assert.Equal(0, TitleNormalizer.Rank("Hunted", "hunted"));
        Assert.Equal(1, TitleNormalizer.Rank("Hunted: The Beginning", "hunted"));
        Assert.Equal(2, TitleNormalizer.Rank("The Lowdown", "lowdown"));
        Assert.Equal(3, TitleNormalizer.Rank("Unrelated Show", "hunted"));
    }

    [Fact]
    public void ContainsTokens_accepts_lowercase_containment()
    {
        Assert.True(TitleNormalizer.ContainsTokens("The Lowdown", "lowdown"));
        Assert.False(TitleNormalizer.ContainsTokens("Something Else", "lowdown"));
    }
}
