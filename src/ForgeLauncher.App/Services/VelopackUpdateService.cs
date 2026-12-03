using System.Reflection;
using ForgeLauncher.ViewModels;
using Velopack;
using Velopack.Sources;

namespace ForgeLauncher.App.Services;

/// <summary>
/// Self-updates from GitHub Releases. New versions download in the background; the user
/// clicks "Restart to update" to swap them in (takes a second or two).
/// </summary>
internal sealed class VelopackUpdateService : IUpdateService
{
    public const string RepoUrl = "https://github.com/LibexiL/ForgeLauncher";

    private readonly UpdateManager? _manager;
    private UpdateInfo? _pending;

    public VelopackUpdateService()
    {
        try
        {
            _manager = new UpdateManager(new GithubSource(RepoUrl, null, false));
        }
        catch (Exception ex)
        {
            App.LogError(ex);
        }
    }

    public bool IsSupported => _manager?.IsInstalled == true;

    public string CurrentVersion =>
        _manager?.CurrentVersion?.ToString()
        ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)
        ?? "dev";

    public async Task<string?> CheckAndDownloadAsync(IProgress<int>? progress, CancellationToken ct)
    {
        if (_manager is null || !IsSupported) return null;

        var info = await _manager.CheckForUpdatesAsync();
        if (info is null) return null;

        await _manager.DownloadUpdatesAsync(info, p => progress?.Report(p));
        _pending = info;
        return info.TargetFullRelease.Version.ToString();
    }

    public void ApplyAndRestart()
    {
        if (_manager is null || _pending is null) return;
        _manager.ApplyUpdatesAndRestart(_pending.TargetFullRelease);
    }
}
