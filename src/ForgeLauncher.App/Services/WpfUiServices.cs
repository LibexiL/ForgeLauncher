using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ForgeLauncher.App.Views;
using ForgeLauncher.Core.Storage;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.App.Services;

internal sealed class WpfUiServices : IUiServices
{
    private static Window? Owner => Application.Current?.MainWindow is { IsLoaded: true } w ? w : null;
    private static Dispatcher Dispatcher => Application.Current.Dispatcher;

    public void Post(Action action)
    {
        if (Dispatcher.CheckAccess()) action();
        else Dispatcher.BeginInvoke(action);
    }

    public IDisposable StartTimer(TimeSpan interval, Action tick)
    {
        var timer = new DispatcherTimer(interval, DispatcherPriority.Background, (_, _) => tick(), Dispatcher);
        timer.Start();
        return new TimerHandle(timer);
    }

    public bool Confirm(string title, string message) =>
        Show(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public void ShowError(string title, string message) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Warning);

    public void ShowInfo(string title, string message) =>
        Show(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public string? PromptText(string title, string message, string? initial = null, bool isPassword = false) =>
        TextPromptWindow.Prompt(Owner, title, message, initial, isPassword);

    public DirectConnectRequest? PromptDirectConnect() => DirectConnectWindow.Prompt(Owner);

    public string? BrowseFolder(string title, string? initialPath)
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Title = title };
        if (!string.IsNullOrWhiteSpace(initialPath) && Directory.Exists(initialPath))
            dialog.InitialDirectory = initialPath;
        var ok = Owner is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        return ok == true ? dialog.FolderName : null;
    }

    public void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception ex)
        {
            ShowError("Couldn't open link", ex.Message);
        }
    }

    public void OpenFolder(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            psi.ArgumentList.Add(path);
            Process.Start(psi)?.Dispose();
        }
        catch (Exception ex)
        {
            ShowError("Couldn't open folder", ex.Message);
        }
    }

    public void CopyText(string text)
    {
        try
        {
            Clipboard.SetText(text);
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // Clipboard busy in another app; not worth an error dialog.
        }
    }

    public void MinimizeMainWindow()
    {
        if (Application.Current?.MainWindow is { } w) w.WindowState = WindowState.Minimized;
    }

    public void ApplyTheme(AppTheme theme) => App.ApplyTheme(theme);

    private static MessageBoxResult Show(string message, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        Owner is { } owner
            ? MessageBox.Show(owner, message, title, buttons, image)
            : MessageBox.Show(message, title, buttons, image);

    private sealed class TimerHandle(DispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }
}
