using System.IO;
using System.Windows;
using Replayflow.Core;

namespace Replayflow.UI;

public partial class App : Application
{
    private Mutex? _mutex;
    private ControlServer? _server;
    private Task? _errorMessage;

    /// <param name="e">An optional clip path, which opens the editor.</param>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, error) =>
        {
            CrashLog.Write(error.Exception);
            error.Handled = true;
            string text = $"{error.Exception.Message}\n\nDetails: {CrashLog.FilePath}";
            if (MainWindow is MainWindow { IsLoaded: true } window)
            {
                // Another error behind an open message means that drawing itself fails, which would repeat
                // forever. Close the window then; the recorder is a different program and carries on.
                if (_errorMessage is { IsCompleted: false }) Shutdown();
                else _errorMessage = window.ShowErrorAsync("Unexpected error", text);
                return;
            }
            // Without a window there is nothing to draw on, and nothing left to run for.
            MessageBox.Show(text, "Replayflow: Unexpected error", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        };

        string? clip = e.Args.FirstOrDefault(File.Exists);
        _mutex = new Mutex(initiallyOwned: true, @"Local\Replayflow.UI", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            await ControlChannel.SendAsync(ControlChannel.WindowPipe, new(ControlCommand.Show, ClipPath: clip));
            Shutdown();
            return;
        }

        FormerName.TakeOver();
        var window = new MainWindow();
        MainWindow = window;
        window.Show();
        if (clip is not null) window.OpenEditor(clip);
        _server = new ControlServer(ControlChannel.WindowPipe, async request =>
        {
            await Dispatcher.InvokeAsync(() => window.Handle(request));
            return new();
        });
    }
}
