using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using HNReader.Core.Enums;
using HNReader.Core.Helpers;
using HNReader.Core.Interfaces;
using HNReader.Core.Models;
using HNReader.Core.Services.Logging;

namespace HNReader.Core.Viewmodels;

/// <summary>One row in the tray panel.</summary>
public sealed class TrayStory
{
    public TrayStory(int rank, Story story)
    {
        Rank = rank;
        Story = story;
    }

    public int Rank { get; }
    public Story Story { get; }
    public string Title => Story.Title ?? "(untitled)";

    /// <summary>"429 points · 90 comments · 7h ago · deepmind.google"</summary>
    public string Meta
    {
        get
        {
            var parts = new List<string>(4)
            {
                Story.DisplayScore == 1 ? "1 point" : $"{Story.DisplayScore} points",
                Story.CommentCount == 1 ? "1 comment" : $"{Story.CommentCount} comments",
            };
            if (!string.IsNullOrEmpty(Story.TimeAgo)) parts.Add(Story.TimeAgo!);
            if (!string.IsNullOrEmpty(Story.DisplayDomain)) parts.Add(Story.DisplayDomain!);
            return string.Join(" · ", parts);
        }
    }
}

/// <summary>A tab in the tray panel.</summary>
public sealed partial class TrayCategoryItem : ObservableObject
{
    public TrayCategoryItem(StoryType type, string label)
    {
        Type = type;
        Label = label;
    }

    public StoryType Type { get; }
    public string Label { get; }

    [ObservableProperty]
    private bool _isSelected;
}

/// <summary>
/// The tray panel: the top stories of each feed, fetched only when the panel is open (no
/// background polling) and kept for <see cref="StaleAfter"/> so reopening is instant.
/// </summary>
public sealed partial class TrayViewModel : ObservableObject
{
    public const int StoryCount = 10;

    public static readonly TimeSpan StaleAfter = TimeSpan.FromMinutes(5);

    private readonly Func<StoryType, Task<IReadOnlyList<Story>>> _fetchTop;
    private readonly ISettingsService? _settings;
    private readonly ILogger? _logger;
    private readonly Func<DateTimeOffset> _now;
    private readonly Dictionary<StoryType, (IReadOnlyList<Story> Stories, DateTimeOffset FetchedAt)> _cache = new();

    // Bumped on every load so a slow response for a tab the user has already left is dropped.
    private int _loadVersion;

    /// <param name="fetchTop">Returns the first page of a feed. Should use its own client so
    /// the tray never disturbs the main window's paging.</param>
    public TrayViewModel(
        Func<StoryType, Task<IReadOnlyList<Story>>> fetchTop,
        ISettingsService? settings = null,
        ILogger? logger = null,
        Func<DateTimeOffset>? now = null)
    {
        _fetchTop = fetchTop ?? throw new ArgumentNullException(nameof(fetchTop));
        _settings = settings;
        _logger = logger;
        _now = now ?? (() => DateTimeOffset.UtcNow);

        Categories =
        [
            new(StoryType.Top, "Top"),
            new(StoryType.New, "New"),
            new(StoryType.Best, "Best"),
            new(StoryType.Ask, "Ask"),
            new(StoryType.Show, "Show"),
        ];

        var initial = settings?.TrayCategory ?? StoryType.Top;
        if (Categories.All(c => c.Type != initial)) initial = StoryType.Top;
        SetSelected(initial);
    }

    public IReadOnlyList<TrayCategoryItem> Categories { get; }

    public ObservableCollection<TrayStory> Stories { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ViewAllText))]
    private StoryType _selectedCategory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStories), nameof(ShowSkeleton))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowStories), nameof(ShowSkeleton))]
    private bool _hasError;

    [ObservableProperty]
    private string _errorTitle = string.Empty;

    [ObservableProperty]
    private string _errorMessage = string.Empty;

    [ObservableProperty]
    private string _updatedText = string.Empty;

    public bool ShowStories => !HasError && Stories.Count > 0;

    /// <summary>Skeleton rows only on a first load; a refresh keeps the old list visible.</summary>
    public bool ShowSkeleton => IsLoading && !HasError && Stories.Count == 0;

    public string ViewAllText => SelectedCategory switch
    {
        StoryType.Ask => "View all Ask HN",
        StoryType.Show => "View all Show HN",
        _ => $"View all {Categories.First(c => c.Type == SelectedCategory).Label} stories",
    };

    /// <summary>Call when the panel opens: loads the current tab unless its data is fresh.</summary>
    public Task OnOpenedAsync()
    {
        UpdateUpdatedText();
        return LoadAsync(force: false);
    }

    [RelayCommand]
    public Task SelectCategoryAsync(StoryType type)
    {
        if (type == SelectedCategory && Stories.Count > 0) return Task.CompletedTask;

        // Anything still loading belongs to the previous tab: stop it from landing here.
        _loadVersion++;
        IsLoading = false;

        SetSelected(type);
        if (_settings is not null) _settings.TrayCategory = type;

        // Show what we have for this tab straight away, even if it is about to refresh.
        Stories.Clear();
        if (_cache.TryGetValue(type, out var cached)) Fill(cached.Stories);
        HasError = false;
        UpdateUpdatedText();
        RaiseListChanged();

        return LoadAsync(force: false);
    }

    [RelayCommand]
    public Task RefreshAsync() => LoadAsync(force: true);

    private async Task LoadAsync(bool force)
    {
        var type = SelectedCategory;

        if (!force && _cache.TryGetValue(type, out var cached) && _now() - cached.FetchedAt < StaleAfter)
        {
            if (Stories.Count == 0) Fill(cached.Stories);
            HasError = false;
            RaiseListChanged();
            return;
        }

        var version = ++_loadVersion;
        IsLoading = true;

        try
        {
            var stories = await _fetchTop(type);

            // Cached even if the user has moved to another tab, so it's ready when they return.
            var top = stories.Take(StoryCount).ToList();
            _cache[type] = (top, _now());
            if (version != _loadVersion) return;

            Stories.Clear();
            Fill(top);
            HasError = false;
        }
        catch (Exception ex)
        {
            if (version != _loadVersion) return;

            _logger?.LogError("Tray", "Error loading tray stories", ex);
            var friendly = ErrorMessageHelper.Describe(ex);
            ErrorTitle = friendly.IsOffline ? "You're offline" : "Couldn't load stories";
            ErrorMessage = friendly.Message;
            HasError = true;
        }
        finally
        {
            if (version == _loadVersion)
            {
                IsLoading = false;
                UpdateUpdatedText();
                RaiseListChanged();
            }
        }
    }

    private void Fill(IReadOnlyList<Story> stories)
    {
        var rank = 1;
        foreach (var story in stories) Stories.Add(new TrayStory(rank++, story));
    }

    private void SetSelected(StoryType type)
    {
        SelectedCategory = type;
        foreach (var c in Categories) c.IsSelected = c.Type == type;
    }

    private void RaiseListChanged()
    {
        OnPropertyChanged(nameof(ShowStories));
        OnPropertyChanged(nameof(ShowSkeleton));
    }

    private void UpdateUpdatedText()
    {
        if (!_cache.TryGetValue(SelectedCategory, out var cached))
        {
            UpdatedText = string.Empty;
            return;
        }

        var age = _now() - cached.FetchedAt;
        UpdatedText = age.TotalMinutes < 1 ? "Updated just now"
            : age.TotalMinutes < 60 ? $"Updated {(int)age.TotalMinutes} min ago"
            : $"Updated {(int)age.TotalHours} h ago";
    }
}
