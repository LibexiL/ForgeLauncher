using System.Windows.Input;
using ForgeLauncher.Steam;

namespace ForgeLauncher.ViewModels;

/// <summary>The overlay shown while mods download and DayZ starts.</summary>
public sealed class JoinProgressViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    private bool _isBusy;
    private string _title = "";
    private string _stage = "";
    private string _detail = "";
    private double _percent;
    private bool _isIndeterminate = true;

    public JoinProgressViewModel()
    {
        CancelCommand = new RelayCommand(() => _cts?.Cancel(), () => IsBusy);
    }

    public bool IsBusy { get => _isBusy; private set => Set(ref _isBusy, value); }
    public string Title { get => _title; private set => Set(ref _title, value); }
    public string Stage { get => _stage; private set => Set(ref _stage, value); }
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public double Percent { get => _percent; private set => Set(ref _percent, value); }
    public bool IsIndeterminate { get => _isIndeterminate; private set => Set(ref _isIndeterminate, value); }
    public ICommand CancelCommand { get; }

    public CancellationToken Start(string title)
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        Title = title;
        Stage = "Checking mods";
        Detail = "";
        Percent = 0;
        IsIndeterminate = true;
        IsBusy = true;
        ((RelayCommand)CancelCommand).RaiseCanExecuteChanged();
        return _cts.Token;
    }

    public void Report(ModSyncProgress p)
    {
        Stage = p.Stage;
        var parts = new List<string>();
        if (p.TotalCount > 0) parts.Add($"{p.ReadyCount}/{p.TotalCount} mods ready");
        if (p.TotalBytes > 0) parts.Add($"{Format.Bytes(p.DownloadedBytes)} of {Format.Bytes(p.TotalBytes)}");
        if (!string.IsNullOrEmpty(p.CurrentMod)) parts.Add(p.CurrentMod);
        Detail = string.Join("  ·  ", parts);
        IsIndeterminate = p.TotalBytes <= 0 && p.TotalCount == 0;
        Percent = p.Fraction * 100;
    }

    public void Finish()
    {
        IsBusy = false;
        ((RelayCommand)CancelCommand).RaiseCanExecuteChanged();
    }
}
