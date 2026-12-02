using HNReader.Core.Enums;

namespace HNReader.Core.Interfaces;

public interface ISettingsService
{
    AppTheme Theme { get; set; }

    /// <summary>Ask before opening a link found inside a comment. On by default.</summary>
    bool ConfirmCommentLinks { get; set; }

    /// <summary>Whether the "still running in the tray" tip has been shown after closing the window.</summary>
    bool HasShownTrayTip { get; set; }

    /// <summary>The tab last selected in the tray panel.</summary>
    StoryType TrayCategory { get; set; }

    event EventHandler<AppTheme>? ThemeChanged;

    void Save();
    void Load();
}
