using Microsoft.UI.Xaml;

namespace Nawa;

public partial class App : Application
{
    private Window? _window;

    public App()
    {
        InitializeComponent();
#if DEBUG
        UnhandledException += (_, e) =>
            File.AppendAllText(Path.Combine(Settings.Folder, "crash.log"), $"{e.Message}\n{e.Exception}\n");
#endif
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        _window = new MainWindow();
        _window.Activate();
    }
}
