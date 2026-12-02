using System.Net.Http;
using HNReader.Core.Enums;
using HNReader.Core.Interfaces;
using HNReader.Core.Models;
using HNReader.Core.Viewmodels;

namespace HNReader.Core.Tests.Viewmodels;

public class TrayViewModelTests
{
    private sealed class FakeSettings : ISettingsService
    {
        public AppTheme Theme { get; set; }
        public bool ConfirmCommentLinks { get; set; }
        public bool HasShownTrayTip { get; set; }
        public StoryType TrayCategory { get; set; } = StoryType.Top;
        public event EventHandler<AppTheme>? ThemeChanged { add { } remove { } }
        public void Save() { }
        public void Load() { }
    }

    private sealed class FakeFeed
    {
        public List<StoryType> Calls { get; } = [];
        public Exception? Throw { get; set; }

        public Task<IReadOnlyList<Story>> FetchAsync(StoryType type)
        {
            Calls.Add(type);
            if (Throw is not null) return Task.FromException<IReadOnlyList<Story>>(Throw);

            IReadOnlyList<Story> stories = Enumerable.Range(1, 15)
                .Select(i => new Story { Id = (int)type * 100 + i, Title = $"{type} {i}", Score = i, Descendants = i })
                .ToList();
            return Task.FromResult(stories);
        }
    }

    private static (TrayViewModel Vm, FakeFeed Feed, Func<DateTimeOffset> Clock, Action<TimeSpan> Advance) Create(
        FakeSettings? settings = null)
    {
        var feed = new FakeFeed();
        var now = new DateTimeOffset(2026, 12, 2, 12, 0, 0, TimeSpan.Zero);
        var vm = new TrayViewModel(feed.FetchAsync, settings ?? new FakeSettings(), now: () => now);
        return (vm, feed, () => now, span => now += span);
    }

    [Fact]
    public async Task OnOpened_LoadsTopTenOfTheSelectedFeed()
    {
        var (vm, feed, _, _) = Create();

        await vm.OnOpenedAsync();

        Assert.Equal(new[] { StoryType.Top }, feed.Calls);
        Assert.Equal(TrayViewModel.StoryCount, vm.Stories.Count);
        Assert.Equal(Enumerable.Range(1, 10), vm.Stories.Select(s => s.Rank));
        Assert.True(vm.ShowStories);
        Assert.False(vm.IsLoading);
        Assert.Equal("Updated just now", vm.UpdatedText);
    }

    [Fact]
    public async Task Reopening_WithinFiveMinutes_UsesTheCache()
    {
        var (vm, feed, _, advance) = Create();
        await vm.OnOpenedAsync();

        advance(TimeSpan.FromMinutes(4));
        await vm.OnOpenedAsync();

        Assert.Single(feed.Calls);
        Assert.Equal("Updated 4 min ago", vm.UpdatedText);
    }

    [Fact]
    public async Task Reopening_AfterFiveMinutes_Refetches()
    {
        var (vm, feed, _, advance) = Create();
        await vm.OnOpenedAsync();

        advance(TimeSpan.FromMinutes(6));
        await vm.OnOpenedAsync();

        Assert.Equal(2, feed.Calls.Count);
    }

    [Fact]
    public async Task Refresh_AlwaysRefetches()
    {
        var (vm, feed, _, _) = Create();
        await vm.OnOpenedAsync();

        await vm.RefreshAsync();

        Assert.Equal(2, feed.Calls.Count);
    }

    [Fact]
    public async Task SwitchingTabs_LoadsThatFeed_AndRemembersIt()
    {
        var settings = new FakeSettings();
        var (vm, feed, _, _) = Create(settings);
        await vm.OnOpenedAsync();

        await vm.SelectCategoryAsync(StoryType.Ask);

        Assert.Equal(StoryType.Ask, vm.SelectedCategory);
        Assert.Equal(StoryType.Ask, settings.TrayCategory);
        Assert.Equal("Ask 1", vm.Stories[0].Title);
        Assert.True(vm.Categories.Single(c => c.Type == StoryType.Ask).IsSelected);
        Assert.False(vm.Categories.Single(c => c.Type == StoryType.Top).IsSelected);
        Assert.Equal("View all Ask HN", vm.ViewAllText);

        // Back to Top: served from the cache, no new request.
        await vm.SelectCategoryAsync(StoryType.Top);
        Assert.Equal(new[] { StoryType.Top, StoryType.Ask }, feed.Calls);
        Assert.Equal("Top 1", vm.Stories[0].Title);
    }

    [Fact]
    public async Task SlowResponse_ForATabTheUserLeft_DoesNotReplaceTheNewTab()
    {
        var pending = new TaskCompletionSource<IReadOnlyList<Story>>();
        var feed = new FakeFeed();
        var slowTop = false;
        var vm = new TrayViewModel(type =>
            type == StoryType.Top && slowTop ? pending.Task : feed.FetchAsync(type));

        // Top and Ask are loaded and cached, then Top starts a slow refresh.
        await vm.OnOpenedAsync();
        await vm.SelectCategoryAsync(StoryType.Ask);
        await vm.SelectCategoryAsync(StoryType.Top);
        slowTop = true;
        var slowLoad = vm.RefreshAsync();
        slowTop = false;

        // The user goes back to the (fresh, cached) Ask tab before Top answers.
        await vm.SelectCategoryAsync(StoryType.Ask);
        pending.SetResult([new Story { Id = 1, Title = "late top story" }]);
        await slowLoad;

        Assert.Equal(StoryType.Ask, vm.SelectedCategory);
        Assert.All(vm.Stories, s => Assert.StartsWith("Ask", s.Title));
        Assert.False(vm.IsLoading);

        // The late response is still kept for when the user returns to Top.
        await vm.SelectCategoryAsync(StoryType.Top);
        Assert.Equal("late top story", vm.Stories[0].Title);
    }

    [Fact]
    public void StartsOnTheRememberedTab()
    {
        var (vm, _, _, _) = Create(new FakeSettings { TrayCategory = StoryType.Best });

        Assert.Equal(StoryType.Best, vm.SelectedCategory);
        Assert.Equal("View all Best stories", vm.ViewAllText);
    }

    [Fact]
    public async Task Offline_ShowsFriendlyError()
    {
        var (vm, feed, _, _) = Create();
        feed.Throw = new HttpRequestException("No such host is known.");

        await vm.OnOpenedAsync();

        Assert.True(vm.HasError);
        Assert.False(vm.ShowStories);
        Assert.Equal("You're offline", vm.ErrorTitle);
        Assert.False(string.IsNullOrWhiteSpace(vm.ErrorMessage));
        Assert.DoesNotContain("No such host", vm.ErrorMessage);
    }

    [Fact]
    public void TrayStory_Meta_ReadsNaturally()
    {
        var row = new TrayStory(1, new Story { Score = 1, Descendants = 2, Url = "https://www.example.com/a" });

        Assert.StartsWith("1 point · 2 comments", row.Meta);
        Assert.EndsWith("example.com", row.Meta);
    }
}
