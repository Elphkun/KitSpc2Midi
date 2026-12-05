using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace KitSpc2Midi.Gui;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            desktop.MainWindow = window;
            // A file or folder passed on the command line (or dropped on the exe) opens straight away.
            if (desktop.Args is { Length: > 0 } args && (File.Exists(args[0]) || Directory.Exists(args[0]))) window.ViewModel.Open(args[0]);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
