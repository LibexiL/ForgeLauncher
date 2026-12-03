namespace ForgeLauncher.Core.Launch;

public enum LaunchMethod
{
    /// <summary>steam.exe -applaunch 221100 ... (Steam starts BattlEye for us).</summary>
    Steam,

    /// <summary>Start DayZ_BE.exe directly from the game folder.</summary>
    Direct,
}

public sealed class LaunchSettings
{
    /// <summary>In-game character/profile name (-name=).</summary>
    public string ProfileName { get; set; } = "Survivor";

    public bool NoSplash { get; set; } = true;
    public bool SkipIntro { get; set; } = true;
    public bool WorldEmpty { get; set; }
    public bool NoPause { get; set; }
    public bool Windowed { get; set; }

    /// <summary>0 = let the game decide.</summary>
    public int CpuCount { get; set; }

    /// <summary>0 = let the game decide.</summary>
    public int ExThreads { get; set; }

    /// <summary>MB. 0 = let the game decide.</summary>
    public int MaxMem { get; set; }

    /// <summary>Extra arguments appended as-is.</summary>
    public string CustomArgs { get; set; } = "";

    public LaunchMethod Method { get; set; } = LaunchMethod.Steam;

    /// <summary>Arguments put before the game args when launching DayZ_BE.exe directly.</summary>
    public string BattlEyeArgs { get; set; } = "0 1 1 -exe DayZ_x64.exe";
}

public sealed record ConnectTarget(string Ip, int GamePort, string? Password);
