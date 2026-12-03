using System.IO;
using System.Windows;
using System.Windows.Threading;
using ForgeLauncher.App.Services;
using ForgeLauncher.Core.Storage;
using ForgeLauncher.Steam;
using ForgeLauncher.ViewModels;
using Velopack;

namespace ForgeLauncher.App;

public partial class App : Application
{
    private MainViewModel? _viewModel;

    [STAThread]
    private static void Main(string[] args)
    {
        // Must run first: handles install/update/uninstall hooks and may exit the process.
        VelopackApp.Build().Run();

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        DispatcherUnhandledException += OnUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += (_, ex) => LogError(ex.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, ex) =>
        {
            LogError(ex.Exception);
            ex.SetObserved();
        };

        var store = new SettingsStore();
        var settings = store.Load();
        ApplyTheme(settings.Theme);

        var ui = new WpfUiServices();
        var updates = new VelopackUpdateService();
        var steam = new SteamService();
        _viewModel = new MainViewModel(store, settings, ui, updates, steam);

        var window = new MainWindow(_viewModel);
        MainWindow = window;
        window.Show();

        _ = StartAsync(_viewModel);
    }

    private static async Task StartAsync(MainViewModel vm)
    {
        try
        {
            await vm.InitializeAsync();
        }
        catch (Exception ex)
        {
            LogError(ex);
            MessageBox.Show(ex.Message, "ForgeLauncher", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _viewModel?.Dispose();
        base.OnExit(e);
    }

    public static void ApplyTheme(AppTheme theme)
    {
#pragma warning disable WPF0001
        Current.ThemeMode = theme switch
        {
            AppTheme.Light => ThemeMode.Light,
            AppTheme.System => ThemeMode.System,
            _ => ThemeMode.Dark,
        };
#pragma warning restore WPF0001
    }

    private void OnUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError(e.Exception);
        MessageBox.Show(
            $"Something went wrong:\n\n{e.Exception.Message}\n\nDetails were saved to error.log in {SettingsStore.DefaultDirectory}.",
            "ForgeLauncher", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }

    internal static void LogError(Exception? ex)
    {
        if (ex is null) return;
        try
        {
            Directory.CreateDirectory(SettingsStore.DefaultDirectory);
            File.AppendAllText(Path.Combine(SettingsStore.DefaultDirectory, "error.log"),
                $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {ex}\n\n");
        }
        catch (IOException)
        {
        }
    }
}
