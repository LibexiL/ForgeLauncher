using System.Diagnostics;

namespace ForgeLauncher.Core.Launch;

/// <summary>
/// DayZ loads mods by path relative to its folder. Instead of copying Workshop content we
/// create directory junctions: DayZ\!forge\@1559212036 -> ...\workshop\content\221100\1559212036.
/// Junctions need no admin rights and take no disk space.
/// </summary>
public sealed class ModLinker
{
    public const string DefaultFolderName = "!forge";

    private readonly string _dayzDir;
    private readonly string _folderName;

    public ModLinker(string dayzDir, string folderName = DefaultFolderName)
    {
        _dayzDir = dayzDir;
        _folderName = folderName;
    }

    public string LinkRoot => Path.Combine(_dayzDir, _folderName);

    /// <summary>Path DayZ should get in -mod= for this mod.</summary>
    public string RelativePathFor(ulong workshopId) => Path.Combine(_folderName, $"@{workshopId}");

    /// <summary>Makes sure the link exists and points at the target. Returns the relative path.</summary>
    public string EnsureLink(ulong workshopId, string targetDir)
    {
        if (!Directory.Exists(targetDir))
            throw new DirectoryNotFoundException($"Mod {workshopId} is not on disk: {targetDir}");

        Directory.CreateDirectory(LinkRoot);
        var link = Path.Combine(_dayzDir, RelativePathFor(workshopId));
        var info = new DirectoryInfo(link);

        if (info.Exists || info.LinkTarget is not null)
        {
            if (info.LinkTarget is { } current && SamePath(ResolveTarget(link, current), targetDir))
                return RelativePathFor(workshopId);

            RemoveLink(link);
        }

        CreateJunction(link, targetDir);
        return RelativePathFor(workshopId);
    }

    /// <summary>Removes links whose target is gone or that aren't in <paramref name="keep"/> (when given).</summary>
    public int Prune(IReadOnlySet<ulong>? keep = null)
    {
        if (!Directory.Exists(LinkRoot)) return 0;
        var removed = 0;
        // File-system entries, not directories: a link whose target is gone may not count as a directory.
        foreach (var dir in Directory.EnumerateFileSystemEntries(LinkRoot, "@*"))
        {
            var info = new DirectoryInfo(dir);
            if (info.LinkTarget is null) continue; // never touch real folders

            var idText = info.Name.TrimStart('@');
            var unwanted = keep is not null && ulong.TryParse(idText, out var id) && !keep.Contains(id);
            var broken = !Directory.Exists(ResolveTarget(dir, info.LinkTarget));
            if (unwanted || broken)
            {
                RemoveLink(dir);
                removed++;
            }
        }
        return removed;
    }

    private static string ResolveTarget(string link, string target) =>
        Path.IsPathRooted(target) ? target : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(link)!, target));

    private static bool SamePath(string a, string b) =>
        string.Equals(
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)),
            Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>Deletes only the link itself, never the files it points to.</summary>
    private static void RemoveLink(string link)
    {
        var info = new DirectoryInfo(link);
        if (info.LinkTarget is null && info.Exists)
            throw new IOException($"{link} is a real folder, not a link. Remove it yourself if it's not needed.");
        try
        {
            Directory.Delete(link, recursive: false);
        }
        catch (IOException) when (info.LinkTarget is not null)
        {
            File.Delete(link); // dangling symlink on non-Windows systems
        }
    }

    private static void CreateJunction(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        var psi = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        psi.ArgumentList.Add("/d");      // skip AutoRun scripts
        psi.ArgumentList.Add("/v:off");  // no delayed expansion, so the "!" in "!forge" survives
        psi.ArgumentList.Add("/c");
        psi.ArgumentList.Add("mklink");
        psi.ArgumentList.Add("/J");
        psi.ArgumentList.Add(link);
        psi.ArgumentList.Add(target);

        using var p = Process.Start(psi) ?? throw new IOException("Could not start cmd.exe to create a mod link");
        var error = p.StandardError.ReadToEnd();
        p.WaitForExit();
        if (p.ExitCode != 0 || !Directory.Exists(link))
            throw new IOException($"Could not link mod folder ({error.Trim()})");
    }
}
