using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using HNReader.Core.Models;
using HNReader.Core.Viewmodels;

namespace HNReader.Avalonia.Views;

/// <summary>
/// The small panel that opens from the tray icon: the top stories of each feed, with
/// "View all" opening the main window. It hides itself as soon as it loses focus, like
/// the Windows flyouts it sits next to.
/// </summary>
public partial class TrayPanelWindow : Window
{
    public TrayPanelWindow()
    {
        InitializeComponent();
        Deactivated += (_, _) => Hide();
        KeyDown += OnWindowKeyDown;
    }

    /// <summary>A story row was chosen.</summary>
    public event Action<Story>? StoryRequested;

    /// <summary>"View all" or the open-app button was pressed.</summary>
    public event Action<bool>? OpenAppRequested;

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        Hide();
        e.Handled = true;
    }

    private void OnStoryTapped(object? sender, TappedEventArgs e)
    {
        // Only taps on a row, not on the list's empty space or scrollbar.
        if (e.Source is Control { DataContext: TrayStory row }) OpenStory(row);
    }

    private void OnStoryKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Space)) return;
        if (StoryList.SelectedItem is TrayStory row)
        {
            OpenStory(row);
            e.Handled = true;
        }
    }

    private void OpenStory(TrayStory row)
    {
        Hide();
        StoryRequested?.Invoke(row.Story);
    }

    private void OnViewAllClick(object? sender, RoutedEventArgs e)
    {
        Hide();
        OpenAppRequested?.Invoke(true);
    }

    private void OnOpenAppClick(object? sender, RoutedEventArgs e)
    {
        Hide();
        OpenAppRequested?.Invoke(false);
    }

    /// <summary>Clears the last selection so reopening doesn't show a stale highlight.</summary>
    public void ResetSelection() => StoryList.SelectedItem = null;
}
