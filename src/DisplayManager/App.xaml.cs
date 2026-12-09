using System.Windows;
using System.Windows.Threading;
using DisplayManager.Services;
using DisplayManager.Themes;

namespace DisplayManager;

public partial class App : Application
{
    private Mutex? _singleInstance;

    public static AppSettingsStore SettingsStore { get; } = new();

    public static AppSettings Settings { get; private set; } = new();

    protected override void OnStartup(StartupEventArgs e)
    {
        _singleInstance = new Mutex(true, @"Local\DisplayManager.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            MessageBox.Show("O Display Manager já está aberto.", "Display Manager",
                MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += OnUnhandledException;
        base.OnStartup(e);

        Settings = SettingsStore.Load();
        ThemeManager.Apply(Settings.Theme);

        MainWindow = new MainWindow();
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _singleInstance?.Dispose();
        base.OnExit(e);
    }

    public static void SaveSettings()
    {
        try { SettingsStore.Save(Settings); }
        catch { /* Preferências não são críticas. */ }
    }

    private static void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        MessageBox.Show($"Ocorreu um erro inesperado:\n\n{e.Exception.Message}", "Display Manager",
            MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
