using System.Text.Json;
using System.Text.Json.Serialization;
using AutoBotJazzRoblox.Native;

namespace AutoBotJazzRoblox.Core;

public sealed class LaneConfig
{
    public string Name { get; set; } = string.Empty;
    public ushort ScanCode { get; set; }
    public int X { get; set; }
    public int Y { get; set; }
    public int SampleWidth { get; set; } = 14;
    public int SampleHeight { get; set; } = 12;
    public float HueMin { get; set; }
    public float HueMax { get; set; }
    public float HeadMinSat { get; set; }
    public float HeadMinVal { get; set; }
    public float TailMinSat { get; set; }
    public float TailMinVal { get; set; }
    public string OverlayColorHex { get; set; } = "#FFFFFF";
}

public sealed class BotConfig
{
    public const int CurrentConfigVersion = 5;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string DefaultConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "config.json");

    public int ConfigVersion { get; set; } = CurrentConfigVersion;
    public LaneConfig[] Lanes { get; set; } = [];
    public int OffsetY { get; set; } = -15;
    public int TargetFps { get; set; } = 240;
    public float HeadMatchRatio { get; set; } = 0.35f;
    public float TailMatchRatio { get; set; } = 0.25f;
    public int ReleaseConfirmFrames { get; set; } = 2;
    public bool ShowOverlay { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = true;
    public bool AutoPauseOnSolo { get; set; } = true;
    public bool UseLookAheadHold { get; set; } = true;
    public float TailContrastMinLuma { get; set; } = 16f;
    public int ScanDistancePx { get; set; } = 260;
    public int TimingTrimMs { get; set; } = 0;
    public float HeadContrastMinLuma { get; set; } = 24f;
    public int HoldReleaseConfirmFrames { get; set; } = 4;
    public bool AutoTimingEnabled { get; set; } = false;
    public float AutoTimingLearningRate { get; set; } = 0.25f;
    public float AutoTimingMaxOffsetMs { get; set; } = 50f;
    public float AutoTimingDeadzoneMs { get; set; } = 4f;
    public bool DiagnosticMode { get; set; } = false;

    public float GetAverageLaneSpacing()
    {
        if (Lanes.Length < 2) return 83f;
        float span = Math.Abs(Lanes[^1].X - Lanes[0].X);
        return Math.Max(40f, span / (Lanes.Length - 1));
    }

    public int GetGateGapPx()
    {
        return Math.Clamp((int)MathF.Round(GetAverageLaneSpacing() * 0.65f), 40, 100);
    }

    public static BotConfig CreateDefaultForScreen(int width, int height)
    {
        int y = (int)Math.Round(0.885 * height);
        return new BotConfig
        {
            ConfigVersion = CurrentConfigVersion,
            OffsetY = -15,
            TargetFps = 240,
            HeadMatchRatio = 0.35f,
            TailMatchRatio = 0.25f,
            ReleaseConfirmFrames = 2,
            ShowOverlay = true,
            AlwaysOnTop = true,
            AutoPauseOnSolo = true,
            UseLookAheadHold = true,
            TailContrastMinLuma = 16f,
            ScanDistancePx = (int)Math.Round(0.28 * height),
            TimingTrimMs = 0,
            HeadContrastMinLuma = 24f,
            HoldReleaseConfirmFrames = 4,
            AutoTimingEnabled = false,
            AutoTimingLearningRate = 0.25f,
            AutoTimingMaxOffsetMs = 50f,
            AutoTimingDeadzoneMs = 4f,
            DiagnosticMode = false,
            Lanes =
            [
                new LaneConfig
                {
                    Name = "D",
                    ScanCode = Win32.SCAN_D,
                    X = (int)Math.Round(0.376 * width),
                    Y = y,
                    SampleWidth = 14,
                    SampleHeight = 12,
                    HueMin = 18f,
                    HueMax = 62f,
                    HeadMinSat = 0.20f,
                    HeadMinVal = 0.65f,
                    TailMinSat = 0.12f,
                    TailMinVal = 0.45f,
                    OverlayColorHex = "#E6B84C"
                },
                new LaneConfig
                {
                    Name = "F",
                    ScanCode = Win32.SCAN_F,
                    X = (int)Math.Round(0.457 * width),
                    Y = y,
                    SampleWidth = 14,
                    SampleHeight = 12,
                    HueMin = 320f,
                    HueMax = 18f,
                    HeadMinSat = 0.28f,
                    HeadMinVal = 0.52f,
                    TailMinSat = 0.16f,
                    TailMinVal = 0.38f,
                    OverlayColorHex = "#E85D75"
                },
                new LaneConfig
                {
                    Name = "J",
                    ScanCode = Win32.SCAN_J,
                    X = (int)Math.Round(0.538 * width),
                    Y = y,
                    SampleWidth = 14,
                    SampleHeight = 12,
                    HueMin = 170f,
                    HueMax = 215f,
                    HeadMinSat = 0.28f,
                    HeadMinVal = 0.45f,
                    TailMinSat = 0.14f,
                    TailMinVal = 0.35f,
                    OverlayColorHex = "#57C4E5"
                },
                new LaneConfig
                {
                    Name = "K",
                    ScanCode = Win32.SCAN_K,
                    X = (int)Math.Round(0.619 * width),
                    Y = y,
                    SampleWidth = 14,
                    SampleHeight = 12,
                    HueMin = 235f,
                    HueMax = 300f,
                    HeadMinSat = 0.22f,
                    HeadMinVal = 0.52f,
                    TailMinSat = 0.12f,
                    TailMinVal = 0.38f,
                    OverlayColorHex = "#9B72CF"
                }
            ]
        };
    }

    public static BotConfig Load(int fallbackScreenWidth, int fallbackScreenHeight)
    {
        string path = DefaultConfigPath;
        if (!File.Exists(path))
        {
            var created = CreateDefaultForScreen(fallbackScreenWidth, fallbackScreenHeight);
            created.Save();
            return created;
        }

        try
        {
            string json = File.ReadAllText(path);
            var loaded = JsonSerializer.Deserialize<BotConfig>(json, JsonOptions);
            if (loaded is { Lanes.Length: 4 })
            {
                if (loaded.ConfigVersion < CurrentConfigVersion)
                {
                    var defaults = CreateDefaultForScreen(fallbackScreenWidth, fallbackScreenHeight);
                    if (loaded.ConfigVersion < 2)
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            var d = defaults.Lanes[i];
                            var l = loaded.Lanes[i];
                            l.SampleWidth = d.SampleWidth;
                            l.SampleHeight = d.SampleHeight;
                            l.HueMin = d.HueMin;
                            l.HueMax = d.HueMax;
                            l.HeadMinSat = d.HeadMinSat;
                            l.HeadMinVal = d.HeadMinVal;
                            l.TailMinSat = d.TailMinSat;
                            l.TailMinVal = d.TailMinVal;
                        }
                        loaded.HeadMatchRatio = defaults.HeadMatchRatio;
                        loaded.TailMatchRatio = defaults.TailMatchRatio;
                        loaded.AutoPauseOnSolo = true;
                    }

                    if (loaded.ConfigVersion < 4)
                    {
                        loaded.UseLookAheadHold = defaults.UseLookAheadHold;
                        loaded.TailContrastMinLuma = defaults.TailContrastMinLuma;
                        loaded.ScanDistancePx = defaults.ScanDistancePx;
                        loaded.TimingTrimMs = defaults.TimingTrimMs;
                        loaded.HeadContrastMinLuma = defaults.HeadContrastMinLuma;
                        loaded.ReleaseConfirmFrames = defaults.ReleaseConfirmFrames;
                    }

                    loaded.HoldReleaseConfirmFrames = defaults.HoldReleaseConfirmFrames;
                    loaded.AutoTimingLearningRate = defaults.AutoTimingLearningRate;
                    loaded.AutoTimingMaxOffsetMs = defaults.AutoTimingMaxOffsetMs;
                    loaded.AutoTimingDeadzoneMs = defaults.AutoTimingDeadzoneMs;
                    loaded.ConfigVersion = CurrentConfigVersion;
                    loaded.Save();
                }

                return loaded;
            }
        }
        catch
        {
            // Fall back to default if config.json is corrupted
        }

        var fallback = CreateDefaultForScreen(fallbackScreenWidth, fallbackScreenHeight);
        fallback.Save();
        return fallback;
    }

    public void Save()
    {
        string json = JsonSerializer.Serialize(this, JsonOptions);
        File.WriteAllText(DefaultConfigPath, json);
    }
}
