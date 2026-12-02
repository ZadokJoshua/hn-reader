using System;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using HNReader.Avalonia.Views;
using HNReader.Core.Models;
using HNReader.Core.Viewmodels;

namespace HNReader.Avalonia.Services;

/// <summary>
/// The notification-area icon and its panel. Left-click toggles the panel; right-click
/// shows Open / Refresh / Quit. The panel only fetches while it is open, so sitting in the
/// tray costs no network or battery.
/// </summary>
public sealed class TrayService : IDisposable
{
    // Clicking the icon while the panel is open first deactivates the panel (which hides
    // it) and then delivers the click. Without this guard that click would reopen it.
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(300);

    private readonly TrayViewModel _viewModel;
    private readonly Action<Story?, bool> _openApp;
    private readonly Action _quit;
    private readonly TrayIcon _icon;
    private TrayPanelWindow? _panel;
    private DateTime _lastHiddenUtc = DateTime.MinValue;

    /// <param name="openApp">Shows the main window: with a story to select, or (when the
    /// bool is true) on the panel's current category.</param>
    public TrayService(TrayViewModel viewModel, Action<Story?, bool> openApp, Action quit)
    {
        _viewModel = viewModel;
        _openApp = openApp;
        _quit = quit;

        var open = new NativeMenuItem("Open HN Reader");
        open.Click += (_, _) => _openApp(null, false);
        var refresh = new NativeMenuItem("Refresh");
        refresh.Click += (_, _) => ShowPanel(forceRefresh: true);
        var quitItem = new NativeMenuItem("Quit HN Reader");
        quitItem.Click += (_, _) => _quit();

        _icon = new TrayIcon
        {
            Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://HNReader.Avalonia/Assets/HnReaderIcon.ico"))),
            ToolTipText = "HN Reader",
            Menu = new NativeMenu { Items = { open, refresh, new NativeMenuItemSeparator(), quitItem } },
            IsVisible = true,
        };
        _icon.Clicked += (_, _) => TogglePanel();

        if (Application.Current is { } app) TrayIcon.SetIcons(app, new TrayIcons { _icon });
    }

    public void TogglePanel()
    {
        if (_panel is { IsVisible: true })
        {
            _panel.Hide();
            return;
        }

        if (DateTime.UtcNow - _lastHiddenUtc < ReopenGuard) return;

        ShowPanel();
    }

    private void ShowPanel(bool forceRefresh = false)
    {
        var panel = EnsurePanel();
        if (!panel.IsVisible)
        {
            panel.ResetSelection();
            Place(panel);
            panel.Show();
        }

        panel.Activate();

        // One request either way: a forced refresh, or a load only if the tab is stale.
        _ = forceRefresh ? _viewModel.RefreshAsync() : _viewModel.OnOpenedAsync();
    }

    private TrayPanelWindow EnsurePanel()
    {
        if (_panel is not null) return _panel;

        _panel = new TrayPanelWindow { DataContext = _viewModel };
        _panel.StoryRequested += story => _openApp(story, false);
        _panel.OpenAppRequested += viewAll => _openApp(null, viewAll);
        _panel.PropertyChanged += (_, e) =>
        {
            if (e.Property == Visual.IsVisibleProperty && e.NewValue is false) _lastHiddenUtc = DateTime.UtcNow;
        };
        return _panel;
    }

    /// <summary>
    /// Anchors the panel in the corner of the work area next to the notification area,
    /// whichever edge the taskbar is on.
    /// </summary>
    private static void Place(TrayPanelWindow panel)
    {
        var screens = panel.Screens;
        var screen = (TryGetCursor(out var cursor) ? screens.ScreenFromPoint(cursor) : null)
                     ?? screens.Primary;
        if (screen is null) return;

        var bounds = screen.Bounds;
        var work = screen.WorkingArea;
        var scale = screen.Scaling;
        var width = (int)Math.Ceiling(panel.Width * scale);
        var height = (int)Math.Ceiling(panel.Height * scale);

        var taskbarLeft = work.X > bounds.X;
        var taskbarTop = work.Y > bounds.Y;

        var x = taskbarLeft ? work.X : work.Right - width;
        var y = taskbarTop ? work.Y : work.Bottom - height;

        panel.Position = new PixelPoint(x, y);
    }

    private static bool TryGetCursor(out PixelPoint point)
    {
        point = default;
        if (!OperatingSystem.IsWindows() || !GetCursorPos(out var p)) return false;
        point = new PixelPoint(p.X, p.Y);
        return true;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
        _panel?.Close();
    }
}
