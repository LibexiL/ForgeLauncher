using System.Windows.Input;
using ForgeLauncher.Core.Game;
using ForgeLauncher.Core.Launch;
using ForgeLauncher.Core.Storage;

namespace ForgeLauncher.ViewModels;

/// <summary>The Settings tab. Every change is saved straight away.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly AppSettings _s;
    private readonly IUiServices _ui;
    private readonly Action _save;
    private readonly Action _dayzPathChanged;

    public SettingsViewModel(AppSettings settings, IUiServices ui, Action save, Action dayzPathChanged, string appVersion)
    {
        _s = settings;
        _ui = ui;
        _save = save;
        _dayzPathChanged = dayzPathChanged;
        AppVersion = appVersion;

        BrowseDayZCommand = new RelayCommand(BrowseDayZ);
        DetectDayZCommand = new RelayCommand(() =>
        {
            DayZPath = null;
            _dayzPathChanged();
        });
        OpenDataFolderCommand = new RelayCommand(() => _ui.OpenFolder(SettingsStore.DefaultDirectory));
        OpenRepoCommand = new RelayCommand(() => _ui.OpenUrl("https://github.com/LibexiL/ForgeLauncher"));
    }

    public string AppVersion { get; }

    public IReadOnlyList<Choice<AppTheme>> ThemeChoices { get; } =
    [
        new(AppTheme.Dark, "Dark"),
        new(AppTheme.Light, "Light"),
        new(AppTheme.System, "Match Windows"),
    ];

    public IReadOnlyList<Choice<LaunchMethod>> LaunchMethodChoices { get; } =
    [
        new(LaunchMethod.Steam, "Through Steam (recommended)"),
        new(LaunchMethod.Direct, "Directly (DayZ_BE.exe)"),
    ];

    public ICommand BrowseDayZCommand { get; }
    public ICommand DetectDayZCommand { get; }
    public ICommand OpenDataFolderCommand { get; }
    public ICommand OpenRepoCommand { get; }

    /// <summary>The configured folder, or null for auto-detect.</summary>
    public string? DayZPath
    {
        get => _s.DayZPath;
        set
        {
            if (_s.DayZPath == value) return;
            _s.DayZPath = value;
            Save();
        }
    }

    private string _effectiveDayZPath = "";

    /// <summary>What's actually in use (configured or detected), for display.</summary>
    public string EffectiveDayZPath
    {
        get => _effectiveDayZPath;
        set => Set(ref _effectiveDayZPath, value);
    }

    public string ProfileName { get => _s.Launch.ProfileName; set => Edit(() => _s.Launch.ProfileName = value ?? ""); }
    public bool NoSplash { get => _s.Launch.NoSplash; set => Edit(() => _s.Launch.NoSplash = value); }
    public bool SkipIntro { get => _s.Launch.SkipIntro; set => Edit(() => _s.Launch.SkipIntro = value); }
    public bool WorldEmpty { get => _s.Launch.WorldEmpty; set => Edit(() => _s.Launch.WorldEmpty = value); }
    public bool NoPause { get => _s.Launch.NoPause; set => Edit(() => _s.Launch.NoPause = value); }
    public bool Windowed { get => _s.Launch.Windowed; set => Edit(() => _s.Launch.Windowed = value); }
    public int CpuCount { get => _s.Launch.CpuCount; set => Edit(() => _s.Launch.CpuCount = Math.Max(0, value)); }
    public int ExThreads { get => _s.Launch.ExThreads; set => Edit(() => _s.Launch.ExThreads = Math.Max(0, value)); }
    public int MaxMem { get => _s.Launch.MaxMem; set => Edit(() => _s.Launch.MaxMem = Math.Max(0, value)); }
    public string CustomArgs { get => _s.Launch.CustomArgs; set => Edit(() => _s.Launch.CustomArgs = value ?? ""); }
    public LaunchMethod LaunchMethod { get => _s.Launch.Method; set => Edit(() => _s.Launch.Method = value); }
    public string BattlEyeArgs { get => _s.Launch.BattlEyeArgs; set => Edit(() => _s.Launch.BattlEyeArgs = value ?? ""); }

    public bool ForceModUpdateCheck { get => _s.ForceModUpdateCheck; set => Edit(() => _s.ForceModUpdateCheck = value); }
    public bool MinimizeOnLaunch { get => _s.MinimizeOnLaunch; set => Edit(() => _s.MinimizeOnLaunch = value); }
    public bool PruneUnusedLinks { get => _s.PruneUnusedLinks; set => Edit(() => _s.PruneUnusedLinks = value); }
    public bool CheckForUpdates { get => _s.CheckForUpdates; set => Edit(() => _s.CheckForUpdates = value); }
    public string ServerListUrl { get => _s.ServerListUrl; set => Edit(() => _s.ServerListUrl = string.IsNullOrWhiteSpace(value) ? Core.Sources.DzsaServerSource.DefaultUrl : value.Trim()); }
    public int PingRatePerSecond { get => _s.PingRatePerSecond; set => Edit(() => _s.PingRatePerSecond = Math.Clamp(value, 50, 2000)); }

    public AppTheme Theme
    {
        get => _s.Theme;
        set
        {
            if (_s.Theme == value) return;
            _s.Theme = value;
            _ui.ApplyTheme(value);
            Save();
        }
    }

    public string LaunchPreview =>
        LaunchArgsBuilder.ToCommandLine(LaunchArgsBuilder.BuildGameArgs(_s.Launch, new ConnectTarget("1.2.3.4", 2302, null), [@"!forge\@1559212036"]));

    private void BrowseDayZ()
    {
        var picked = _ui.BrowseFolder("Pick your DayZ folder (the one with DayZ_x64.exe)", _s.DayZPath ?? EffectiveDayZPath);
        if (picked is null) return;
        if (!DayZLocator.IsDayZFolder(picked))
        {
            _ui.ShowError("Not a DayZ folder", $"{DayZLocator.GameExe} isn't in that folder.");
            return;
        }
        DayZPath = picked;
        _dayzPathChanged();
    }

    private void Edit(Action change, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        change();
        OnPropertyChanged(name);
        OnPropertyChanged(nameof(LaunchPreview));
        Save();
    }

    private void Save() => _save();
}
