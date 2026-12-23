using Replayflow.Core;

namespace Replayflow.UI;

/// <summary>What the tabs may use of the window around them.</summary>
public interface IShell
{
    RecorderClient Recorder { get; }
    ClipEditor Editor { get; }
    AppSettings Settings { get; }

    /// <summary>Stores the settings and makes the recorder use them.</summary>
    /// <returns>Null on success, otherwise what went wrong.</returns>
    Task<string?> ApplySettingsAsync(AppSettings settings);

    Task<bool> ConfirmAsync(string title, string text, string action);

    /// <returns>The entered text, or null if cancelled.</returns>
    Task<string?> AskAsync(string title, string text, string value, string action);
    Task ShowErrorAsync(string title, string text);

    /// <summary>Shows a short message in the status bar.</summary>
    void Announce(string message);

    void OpenEditor(string clip);
    void CloseEditor();
}
