using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using ForgeLauncher.Core.Storage;

namespace ForgeLauncher.ViewModels;

public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnPropertyChanged(name);
        return true;
    }
}

public sealed class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Func<object?, bool>? _canExecute;

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute is null ? null : _ => canExecute()) { }

    public RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => _canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) => _execute(parameter);
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

/// <summary>Runs an async action; ignores re-entry while it's running and routes errors to a handler.</summary>
public sealed class AsyncCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Func<object?, bool>? _canExecute;
    private readonly Action<Exception>? _onError;
    private bool _running;

    public AsyncCommand(Func<Task> execute, Action<Exception>? onError = null, Func<bool>? canExecute = null)
        : this(_ => execute(), onError, canExecute is null ? null : _ => canExecute()) { }

    public AsyncCommand(Func<object?, Task> execute, Action<Exception>? onError = null, Func<object?, bool>? canExecute = null)
    {
        _execute = execute;
        _onError = onError;
        _canExecute = canExecute;
    }

    public event EventHandler? CanExecuteChanged;

    public bool CanExecute(object? parameter) => !_running && (_canExecute?.Invoke(parameter) ?? true);

    public async void Execute(object? parameter)
    {
        if (!CanExecute(parameter)) return;
        _running = true;
        RaiseCanExecuteChanged();
        try
        {
            await _execute(parameter);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            _onError?.Invoke(ex);
        }
        finally
        {
            _running = false;
            RaiseCanExecuteChanged();
        }
    }

    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}

public sealed record Choice<T>(T Value, string Label);

public sealed record DirectConnectRequest(string Address, int? QueryPort, string? Password);

/// <summary>Everything the view models need from the UI framework.</summary>
public interface IUiServices
{
    void Post(Action action);
    IDisposable StartTimer(TimeSpan interval, Action tick);
    bool Confirm(string title, string message);
    void ShowError(string title, string message);
    void ShowInfo(string title, string message);
    string? PromptText(string title, string message, string? initial = null, bool isPassword = false);
    DirectConnectRequest? PromptDirectConnect();
    string? BrowseFolder(string title, string? initialPath);
    void OpenUrl(string url);
    void OpenFolder(string path);
    void CopyText(string text);
    void MinimizeMainWindow();
    void ApplyTheme(AppTheme theme);
}

public interface IUpdateService
{
    /// <summary>False for dev builds that weren't installed by the installer.</summary>
    bool IsSupported { get; }

    string CurrentVersion { get; }

    /// <summary>Checks GitHub Releases and downloads a newer version if there is one. Returns its version.</summary>
    Task<string?> CheckAndDownloadAsync(IProgress<int>? progress, CancellationToken ct);

    void ApplyAndRestart();
}

internal static class Format
{
    public static string Bytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        double mb = bytes / 1024d / 1024d;
        return mb >= 1024 ? $"{mb / 1024d:0.0} GB" : $"{mb:0} MB";
    }

    public static string Ago(DateTime utc)
    {
        var span = DateTime.UtcNow - utc;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours} h ago";
        return $"{(int)span.TotalDays} d ago";
    }
}
