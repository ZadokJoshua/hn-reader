using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using AsyncImageLoader;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;
using HNReader.Avalonia.Controls;
using HNReader.Avalonia.Factories;
using HNReader.Avalonia.Services;
using HNReader.Avalonia.Views;
using HNReader.Core.Enums;
using HNReader.Core.Constants;
using HNReader.Core.Interfaces;
using HNReader.Core.Models;
using HNReader.Core.Services;
using HNReader.Core.Services.Logging;
using HNReader.Avalonia.Viewmodels;
using HNReader.Core.Viewmodels;
using Microsoft.Extensions.DependencyInjection;

namespace HNReader.Avalonia;

public partial class App : Application
{
    // Cleanup that would otherwise only happen at startup; the app can live in the tray for weeks.
    private static readonly TimeSpan MaintenanceInterval = TimeSpan.FromDays(1);

    private Logger? _logger;
    private TrayService? _tray;
    private Timer? _maintenanceTimer;
    private bool _quitting;

    public IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        // Logger is constructed first so it can capture any later DI/startup failures.
        // Warnings and errors only: enough to diagnose a reported bug, nothing about
        // what the user reads.
        _logger = new Logger(AppPaths.LogDirectory) { MinLevel = LogLevel.Warning };

        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        Services = ConfigureServices(_logger);

        // Must happen before the XAML loads, so no binding can run against the
        // library default. Favicon requests are dispatched by sentinel; ordinary
        // image URLs are passed through to the stock web loader.
        ImageLoader.AsyncImageLoader = Services.GetRequiredService<FaviconImageLoader>();

        AvaloniaXamlLoader.Load(this);

        // The markdown theme goes in once, here, instead of once per comment. It is inserted
        // BEFORE the app's MarkdownLinks/MarkdownComments styles (the last two entries) so
        // those still win on equal specificity, as they did when they were control-local.
        var insertAt = Math.Max(0, Styles.Count - 2);
        Styles.Insert(insertAt, global::Markdown.Avalonia.MarkdownStyle.FluentTheme);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Closing the window hides it to the tray; the process ends from the tray's Quit.
            desktop.ShutdownMode = global::Avalonia.Controls.ShutdownMode.OnExplicitShutdown;

            var mainViewModel = Services.GetRequiredService<MainViewModel>();
            var window = new MainWindow(mainViewModel);

            // Before the window is shown, so the startup location centres the
            // size it actually opens at.
            WindowSizing.ClampToWorkingArea(window);
            window.Closing += OnMainWindowClosing;

            desktop.MainWindow = window;

            desktop.Exit += async (_, __) =>
            {
                _maintenanceTimer?.Dispose();
                _tray?.Dispose();
                if (_logger is not null)
                {
                    try { await _logger.FlushAsync(); }
                    catch { /* best effort during shutdown */ }
                }
            };

            var settingsService = Services.GetRequiredService<ISettingsService>();
            settingsService.ThemeChanged += (_, theme) => ApplyTheme(theme);
            ApplyTheme(settingsService.Theme);

            _tray = new TrayService(
                Services.GetRequiredService<TrayViewModel>(),
                OpenFromTray,
                Quit);

            _maintenanceTimer = new Timer(_ => RunMaintenance(), null, MaintenanceInterval, MaintenanceInterval);
        }

        base.OnFrameworkInitializationCompleted();
    }

    /// <summary>Shows, restores and focuses the main window (from the tray or a second launch).</summary>
    public void ShowMainWindow()
    {
        if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window }) return;

        window.Show();
        if (window.WindowState == global::Avalonia.Controls.WindowState.Minimized)
            window.WindowState = global::Avalonia.Controls.WindowState.Normal;
        window.Activate();
    }

    private void OpenFromTray(Story? story, bool viewAll)
    {
        ShowMainWindow();

        var navigation = Services.GetRequiredService<NavigationService>();
        var page = Services.GetRequiredService<TrayViewModel>().SelectedCategory switch
        {
            StoryType.New => ApplicationPages.New,
            StoryType.Best => ApplicationPages.Best,
            StoryType.Ask => ApplicationPages.Ask,
            StoryType.Show => ApplicationPages.Show,
            _ => ApplicationPages.Top,
        };

        if (story is not null) _ = navigation.ShowStoryAsync(page, story);
        else if (viewAll && navigation.CurrentPage != page) navigation.NavigateToPage(page);
    }

    private async void OnMainWindowClosing(object? sender, global::Avalonia.Controls.WindowClosingEventArgs e)
    {
        // Quit from the tray, or Windows signing out / shutting down: really close.
        if (_quitting || e.CloseReason is global::Avalonia.Controls.WindowCloseReason.OSShutdown
                                       or global::Avalonia.Controls.WindowCloseReason.ApplicationShutdown)
            return;

        e.Cancel = true;
        if (sender is not global::Avalonia.Controls.Window window) return;

        var settings = Services.GetRequiredService<ISettingsService>();
        if (!settings.HasShownTrayTip)
        {
            settings.HasShownTrayTip = true;
            await AppDialogWindow.ShowAsync(
                window,
                "HN Reader is still running",
                new global::Avalonia.Controls.TextBlock
                {
                    Text = "It keeps running in the system tray so your top stories are a click away. "
                         + "To quit, right-click the HN Reader icon in the tray and choose Quit.",
                    TextWrapping = global::Avalonia.Media.TextWrapping.Wrap,
                    MaxWidth = 420,
                });
        }

        window.Hide();
    }

    private void Quit()
    {
        _quitting = true;
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
    }

    private void RunMaintenance()
    {
        try { _logger?.PurgeExpiredLogs(); } catch { /* best effort */ }
        try { (Services.GetService<IFaviconService>() as FaviconService)?.PurgeDiskCache(); } catch { /* best effort */ }
    }

    private void ApplyTheme(AppTheme theme)
    {
        RequestedThemeVariant = theme switch
        {
            AppTheme.Light => ThemeVariant.Light,
            AppTheme.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default
        };
    }

    private void OnDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e)
    {
        try
        {
            if (e.ExceptionObject is Exception ex)
            {
                _logger?.LogFatal("App.Domain", "unhandled AppDomain exception", ex);
            }
            else
            {
                _logger?.LogFatal("App.Domain", "unhandled non-Exception AppDomain error");
            }

            try { _logger?.FlushAsync().GetAwaiter().GetResult(); }
            catch { /* best effort */ }
        }
        catch
        {
            // Last resort — never throw from an unhandled-exception handler.
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        try
        {
            _logger?.LogError("App.TaskScheduler", "unobserved task exception", e.Exception);
            e.SetObserved();
        }
        catch
        {
            // Never throw from this handler.
        }
    }

    private static ServiceProvider ConfigureServices(ILogger logger)
    {
        var services = new ServiceCollection();

        services.AddSingleton<ILogger>(logger);

        services.AddSingleton<Lazy<IFavoritesService>>(_ => new Lazy<IFavoritesService>(
            () => new FavoritesService(AppPaths.FavouritesDbPath),
            LazyThreadSafetyMode.ExecutionAndPublication));
        services.AddSingleton<ISettingsService>(_ => new SettingsService(AppPaths.SettingsDirectory, logger));

        services.AddTransient<TopPageViewModel>(sp => new TopPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddTransient<NewPageViewModel>(sp => new NewPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddTransient<FavouritesPageViewModel>(sp => new FavouritesPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddTransient<BestPageViewModel>(sp => new BestPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddTransient<ShowPageViewModel>(sp => new ShowPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddTransient<AskPageViewModel>(sp => new AskPageViewModel(
            sp.GetRequiredService<HNClient>(),
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetRequiredService<HNWebClient>(),
            sp.GetService<ILogger>()));
        services.AddSingleton<SettingsViewModel>();

        services.AddSingleton<MainViewModel>(sp => new MainViewModel(
            sp.GetRequiredService<Lazy<IFavoritesService>>(),
            sp.GetService<ILogger>()));

        services.AddSingleton<PageFactory>();
        services.AddSingleton<NavigationService>();
        services.AddSingleton<NavigationViewModel>();
        services.AddSingleton<NotificationService>();
        services.AddSingleton<LinkConfirmationService>();

        services.AddTransient<TopView>();
        services.AddTransient<NewView>();
        services.AddTransient<FavouritesView>();
        services.AddTransient<BestView>();
        services.AddTransient<ShowView>();
        services.AddTransient<AskView>();
        services.AddTransient<SettingsView>();

        services.AddHttpClient<HNClient>((sp, client) =>
        {
            client.BaseAddress = new Uri("https://hacker-news.firebaseio.com/v0/");
            client.Timeout = TimeSpan.FromSeconds(15);
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All
        });
        services.AddTransient<HNClient>(sp => new HNClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(HNClient)),
            sp.GetService<ILogger>()));

        services.AddHttpClient<HNWebClient>((sp, client) =>
        {
            client.BaseAddress = new Uri("https://news.ycombinator.com/");
            client.Timeout = TimeSpan.FromSeconds(30);
            client.DefaultRequestHeaders.Add("User-Agent", "HNReader/1.0");
        });
        services.AddSingleton<HNWebRequestCoordinator>();
        services.AddTransient<HNWebClient>(sp => new HNWebClient(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(HNWebClient)),
            sp.GetService<ILogger>(),
            sp.GetRequiredService<HNWebRequestCoordinator>()));

        // Favicons. Singleton, unlike the clients above: this service IS its caches, and a
        // transient would hand every caller an empty one.
        services.AddHttpClient<FaviconService>((sp, client) =>
        {
            client.Timeout = TimeSpan.FromSeconds(AppFileNames.FAVICON_CHAIN_TIMEOUT_SECONDS + 2);
            client.DefaultRequestHeaders.Add("User-Agent", "HNReader/1.0");
        })
        .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            AllowAutoRedirect = true,
            MaxAutomaticRedirections = AppFileNames.FAVICON_MAX_REDIRECTS
        });
        services.AddSingleton<IFaviconService>(sp => new FaviconService(
            sp.GetRequiredService<IHttpClientFactory>().CreateClient(nameof(FaviconService)),
            AppPaths.FaviconCacheDirectory,
            sp.GetService<ILogger>(),
            FaviconNormalizer.Normalize));

        // The tray gets its own HNClient (they're transient): each client caches its feed's
        // ID list, and a tray refresh must not reshuffle the paging of the list on screen.
        services.AddSingleton<TrayViewModel>(sp =>
        {
            var client = sp.GetRequiredService<HNClient>();
            return new TrayViewModel(
                async type => (await client.GetStoriesPageAsync(type, limit: TrayViewModel.StoryCount)).Stories,
                sp.GetRequiredService<ISettingsService>(),
                sp.GetService<ILogger>());
        });

        services.AddSingleton<FaviconImageLoader>(sp => new FaviconImageLoader(
            sp.GetRequiredService<IFaviconService>(),
            sp.GetService<ILogger>()));

        services.AddSingleton<Func<ApplicationPages, BaseViewModel>>(x => name => name switch
        {
            ApplicationPages.Top => x.GetRequiredService<TopPageViewModel>(),
            ApplicationPages.New => x.GetRequiredService<NewPageViewModel>(),
            ApplicationPages.Favourites => x.GetRequiredService<FavouritesPageViewModel>(),
            ApplicationPages.Best => x.GetRequiredService<BestPageViewModel>(),
            ApplicationPages.Show => x.GetRequiredService<ShowPageViewModel>(),
            ApplicationPages.Ask => x.GetRequiredService<AskPageViewModel>(),
            ApplicationPages.Settings => x.GetRequiredService<SettingsViewModel>(),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
        });

        services.AddSingleton<Func<ApplicationPages, global::Avalonia.Controls.UserControl>>(x => name => name switch
        {
            ApplicationPages.Top => x.GetRequiredService<TopView>(),
            ApplicationPages.New => x.GetRequiredService<NewView>(),
            ApplicationPages.Favourites => x.GetRequiredService<FavouritesView>(),
            ApplicationPages.Best => x.GetRequiredService<BestView>(),
            ApplicationPages.Show => x.GetRequiredService<ShowView>(),
            ApplicationPages.Ask => x.GetRequiredService<AskView>(),
            ApplicationPages.Settings => x.GetRequiredService<SettingsView>(),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null)
        });

        return services.BuildServiceProvider();
    }
}
