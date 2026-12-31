using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NetVanguard.Core.Models;

/// <summary>A list that shows only the items that match a search.</summary>
/// <param name="getTexts">The texts of an item that can be searched.</param>
public sealed class SearchableList<T>(Func<T, string?[]> getTexts) : ObservableObject
{
    private List<T> _all = [];
    private SearchQuery _query = new(string.Empty);
    private ObservableCollection<T> _matches = [];

    /// <summary>Every item, whatever the search is.</summary>
    public IReadOnlyList<T> All => _all;

    public ObservableCollection<T> Matches
    {
        get => _matches;
        private set => SetProperty(ref _matches, value);
    }

    /// <summary>Whether the search hides everything. False when there was nothing to search.</summary>
    public bool HasNoMatches => Matches.Count == 0 && _all.Count > 0;

    public void Search(SearchQuery query)
    {
        _query = query;
        ShowMatches();
    }

    public void ReplaceAll(IEnumerable<T> items)
    {
        _all = items.ToList();
        ShowMatches();
    }

    public void Add(T item)
    {
        _all.Add(item);
        if (IsMatch(item)) Matches.Add(item);
        OnPropertyChanged(nameof(HasNoMatches));
    }

    public void Remove(T item)
    {
        _all.Remove(item);
        Matches.Remove(item);
        OnPropertyChanged(nameof(HasNoMatches));
    }

    private bool IsMatch(T item) => _query.Matches(getTexts(item));

    private void ShowMatches()
    {
        // One new collection, because a list control handles that much faster than hundreds of separate changes.
        Matches = new ObservableCollection<T>(_all.Where(IsMatch));
        OnPropertyChanged(nameof(HasNoMatches));
    }
}
