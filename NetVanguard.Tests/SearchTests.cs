using NetVanguard.Core.Models;

namespace NetVanguard.Tests;

public class SearchTests
{
    private const string FirefoxPath = @"C:\Program Files\Mozilla Firefox\firefox.exe";

    [Theory]
    [InlineData("fire")]
    [InlineData("FIREFOX")]
    [InlineData("3120")]
    [InlineData("  mozilla  ")]
    [InlineData("3120 fire")]
    [InlineData(FirefoxPath)]
    public void An_item_matches_when_every_word_appears_in_one_of_its_texts(string text) =>
        Assert.True(new SearchQuery(text).Matches("firefox", "3120", FirefoxPath));

    [Theory]
    [InlineData("chrome")]
    [InlineData("fire chrome")]
    [InlineData("*")]
    public void An_item_does_not_match_when_a_word_is_missing(string text) =>
        Assert.False(new SearchQuery(text).Matches("firefox", "3120", FirefoxPath));

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void An_empty_search_matches_everything(string text)
    {
        var query = new SearchQuery(text);

        Assert.True(query.IsEmpty);
        Assert.True(query.Matches("firefox"));
        Assert.True(query.Matches((string?)null));
    }

    [Fact]
    public void A_missing_text_does_not_match() => Assert.False(new SearchQuery("firefox").Matches(null, "Remote Desktop"));

    [Fact]
    public void A_list_shows_only_matches_and_everything_again_when_the_search_is_cleared()
    {
        var list = CreateList("example.com", "1.1.1.1");

        list.Search(new SearchQuery("example"));
        Assert.Equal(["example.com"], list.Matches);
        Assert.Equal(["example.com", "1.1.1.1"], list.All);

        list.Search(new SearchQuery(""));
        Assert.Equal(["example.com", "1.1.1.1"], list.Matches);
    }

    [Fact]
    public void A_search_still_applies_after_the_items_are_loaded_again()
    {
        var list = CreateList("example.com");
        list.Search(new SearchQuery("example"));

        list.ReplaceAll(["example.org", "1.1.1.1"]);

        Assert.Equal(["example.org"], list.Matches);
    }

    [Fact]
    public void An_added_item_that_does_not_match_stays_hidden_until_the_search_is_cleared()
    {
        var list = CreateList("example.com");
        list.Search(new SearchQuery("example"));

        list.Add("1.1.1.1");
        Assert.Equal(["example.com"], list.Matches);

        list.Search(new SearchQuery(""));
        Assert.Equal(["example.com", "1.1.1.1"], list.Matches);
    }

    [Fact]
    public void Having_no_matches_is_reported_only_when_the_search_hides_something()
    {
        var list = CreateList();
        list.Search(new SearchQuery("example"));
        Assert.False(list.HasNoMatches);

        list.ReplaceAll(["1.1.1.1", "example.com"]);
        Assert.False(list.HasNoMatches);

        var changes = new List<string?>();
        list.PropertyChanged += (_, change) => changes.Add(change.PropertyName);
        list.Remove("example.com");

        Assert.True(list.HasNoMatches);
        Assert.Contains(nameof(list.HasNoMatches), changes);
    }

    private static SearchableList<string> CreateList(params string[] items)
    {
        var list = new SearchableList<string>(item => [item]);
        list.ReplaceAll(items);
        return list;
    }
}
