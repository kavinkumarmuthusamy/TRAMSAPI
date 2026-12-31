using TRAMSAPI.Application.Services;
using Xunit;

namespace TRAMSAPI.Tests;

public class TramsAiFuzzyEntityMatchingTests
{
    [Theory]
    [InlineData("Swaraj")]
    [InlineData("swaraj")]
    [InlineData("saraj")]
    [InlineData("sawraj")]
    [InlineData("swarj")]
    [InlineData("swaraz")]
    [InlineData("sawaraaj")]
    public void BrandFuzzyMatcher_MatchesSwarajVariations(string query)
    {
        var brands = new[] { "Swaraj", "Ashok Leyland", "John Deere", "Mahindra" };
        var matches = AiFuzzyEntityMatcher.FilterAndRank(brands, query, b => [b]);
        Assert.Contains("Swaraj", matches);
        Assert.Equal("Swaraj", matches[0]);
    }

    [Theory]
    [InlineData("ashok")]
    [InlineData("suresh")]
    [InlineData("ramesh")]
    public void BrandFuzzyMatcher_DoesNotFalseMatchUnrelatedQueriesOnSwaraj(string query)
    {
        Assert.False(AiFuzzyEntityMatcher.IsAnyMatch(query, ["Swaraj"]));
    }

    [Theory]
    [InlineData("kavin kumar")]
    [InlineData("kavinkumar")]
    [InlineData("kavin")]
    [InlineData("kumar")]
    [InlineData("kavein kumar")]
    [InlineData("kawin kumar")]
    [InlineData("kawinkumar")]
    [InlineData("kavein")]
    [InlineData("kavin kmar")]
    public void ClientFuzzyMatcher_MatchesMultiWordMergedSingleAndTypoNames(string query)
    {
        var clients = new[] { "Kavin Kumar", "Murugan", "Selvam Traders" };
        var matches = AiFuzzyEntityMatcher.FilterAndRank(clients, query, c => [c]);
        Assert.Contains("Kavin Kumar", matches);
        Assert.Equal("Kavin Kumar", matches[0]);
    }

    [Theory]
    [InlineData("ramesh")]
    [InlineData("murugan")]
    [InlineData("xyz")]
    public void ClientFuzzyMatcher_RejectsUnrelatedNames(string query)
    {
        Assert.False(AiFuzzyEntityMatcher.IsAnyMatch(query, ["Kavin Kumar"]));
    }

    [Fact]
    public void PlateAndNumericCodes_DoNotFuzzyCrossMatch()
    {
        Assert.False(AiFuzzyEntityMatcher.IsAnyMatch("TN36AB8461", ["TN36AZ5470"]));
        Assert.True(AiFuzzyEntityMatcher.IsAnyMatch("TN36AB8461", ["TN 36 AB 8461"]));
    }

    [Fact]
    public void ToolRegistry_RegistersSearchEntitiesReadTool()
    {
        var registry = new AiToolRegistry();
        var tool = registry.FindTool("search_entities");
        Assert.NotNull(tool);
        Assert.False(tool.IsWrite);
        Assert.Equal("ai_assistant", tool.MenuKey);
        Assert.Equal("View", tool.RequiredAction);
    }

    [Fact]
    public void GenericTyposAcrossBrandsAndImplements_MatchWithoutHardcoding()
    {
        Assert.True(AiFuzzyEntityMatcher.IsAnyMatch("mahidra", ["Mahindra"]));
        Assert.True(AiFuzzyEntityMatcher.IsAnyMatch("ashoklayland", ["Ashok Leyland"]));
        Assert.True(AiFuzzyEntityMatcher.IsAnyMatch("spring kalapi", ["Spring kalappai"]));
        Assert.True(AiFuzzyEntityMatcher.IsAnyMatch("mrugan", ["Murugan"]));
    }
}
