using System.IO;
using System.Windows;
using ReplayClip.Core;

namespace ReplayClip.UI;

public partial class App : Application
{
    private Mutex? _mutex;
    private ControlServer? _server;

    /// <param name="e">An optional clip path, which opens the editor.</param>
    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, error) =>
        {
            CrashLog.Write(error.Exception);
            MessageBox.Show($"{error.Exception.Message}\n\nDetails: {CrashLog.FilePath}", "ReplayClip: Unexpected error",
                MessageBoxButton.OK, MessageBoxImage.Error);
            error.Handled = true;
        };

        string? clip = e.Args.FirstOrDefault(File.Exists);
        _mutex = new Mutex(initiallyOwned: true, @"Local\ReplayClip.UI", out bool isFirstInstance);
        if (!isFirstInstance)
        {
            await ControlChannel.SendAsync(ControlChannel.WindowPipe, new(ControlCommand.Show, ClipPath: clip));
            Shutdown();
            return;
        }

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
