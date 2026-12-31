namespace NetVanguard.Core.Models;

/// <summary>What someone typed in a search box. Every word must appear somewhere in an item, in any order and in any case.</summary>
public sealed class SearchQuery(string text)
{
    private readonly string[] _words = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    public bool IsEmpty => _words.Length == 0;

    public bool Matches(params string?[] itemTexts) =>
        _words.All(word => itemTexts.Any(itemText => itemText?.Contains(word, StringComparison.OrdinalIgnoreCase) == true));
}
