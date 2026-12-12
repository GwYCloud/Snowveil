using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZenSnow;

internal enum SnowStyle { Grain, Crystal, Mixed, HandDrawn, HandDrawnOnly }
internal enum SnowPreset { Custom, Eco, Balanced, Lush, Blizzard }

/// <summary>可持久化的用户设置。托盘菜单改的就是这里。</summary>
internal sealed class SnowSettings
{
    /// <summary>同时存在的雪花数量。</summary>
    public int Density { get; set; } = 340;

    /// <summary>下落速度倍率，1.0 为基准。默认偏快，让雪有重量感。</summary>
    public double Speed { get; set; } = 1.0;

    /// <summary>雪花尺寸倍率。</summary>
    public double FlakeSize { get; set; } = 0.72;

    /// <summary>横向风力倍率。默认很小，重雪不怎么飘。</summary>
    public double Wind { get; set; } = 0.35;
    /// <summary>风吹向的角度：0 右，90 下，180 左，270 上。</summary>
    public double WindDirection { get; set; } = 90;

    /// <summary>鼠标划过时带起短暂的风，影响飘雪与积雪。默认关闭。</summary>
    public bool MouseInteraction { get; set; } = false;

    /// <summary>点击产生爆散。默认关闭。</summary>
    public bool ClickBurst { get; set; } = false;
    public bool SnowballPlay { get; set; }
    /// <summary>雪球直径上限，物理像素。</summary>
    public double SnowballMaxSize { get; set; } = 100;
    public int ArtworkResolution { get; set; } = 75;
    public bool VariableSnowfall { get; set; }
    public int SnowfallMinimum { get; set; } = 120;
    public int SnowfallMaximum { get; set; } = 600;

    public SnowStyle Style { get; set; } = SnowStyle.Grain;
    public SnowPreset Preset { get; set; } = SnowPreset.Balanced;
    /// <summary>自由飘雪：不受重力，撞到窗口或任务栏后反弹，不进入积雪。</summary>
    public bool FreeDriftMode { get; set; } = false;
    /// <summary>自由飘雪的发射边：1 左、2 上、4 右、8 下。</summary>
    public int FreeDriftSides { get; set; } = 15;
    /// <summary>手绘雪花与冰晶在混合样式中的占比。</summary>
    public double ShapeMixPercent { get; set; } = 35;
    /// <summary>雪花运动中的随机偏转比例。</summary>
    public double FallRandomness { get; set; } = 0.35;
    /// <summary>每片雪对雪堆高度的贡献倍率。</summary>
    public double DepositRate { get; set; } = 0.8;
    /// <summary>鼠标划过风力倍率。</summary>
    public double MouseWindStrength { get; set; } = 1.0;
    /// <summary>鼠标风影响半径倍率。</summary>
    public double MouseWindRadius { get; set; } = 1.0;
    /// <summary>鼠标风残留时间倍率。</summary>
    public double MouseWindDuration { get; set; } = 1.0;
    /// <summary>局部积雪厚度上限，单位为物理像素。</summary>
    public double SnowDepth { get; set; } = 14;

    /// <summary>雪停在窗口 / 任务栏上沿并堆积。</summary>
    public bool LandOnWindows { get; set; } = true;

    /// <summary>桌面图标名称文字的上沿接雪。</summary>
    public bool LandOnIcons { get; set; } = false;

    public bool LandOnTaskbar { get; set; } = true;
    public bool LandOnStatusBars { get; set; } = true;

    /// <summary>落在表面后停留多少秒再融化。</summary>
    public double MeltSeconds { get; set; } = 60.0;

    /// <summary>帧率。</summary>
    public int Fps { get; set; } = 50;

    /// <summary>全屏程序 / 演示 / 游戏时自动隐藏。</summary>
    public bool AutoHideFullscreen { get; set; } = true;

    /// <summary>开机自动启动。</summary>
    public bool StartWithWindows { get; set; } = false;

    /// <summary>雪花整体不透明度倍率。</summary>
    public double Opacity { get; set; } = 1.0;

    /// <summary>主配置位置：程序目录下的 data\settings.json。</summary>
    public static string ConfigPath =>
        Path.Combine(AppContext.BaseDirectory, "data", "settings.json");

    /// <summary>程序目录不可写时的回退位置，当前用户本地目录。</summary>
    public static string UserConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snowveil", "settings.json");

    private static string PreviousConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Snowveil", "settings.json");

    private static string LegacyConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ZenSnow", "settings.json");

    /// <summary>最近一次成功读取或写入的配置路径。</summary>
    public static string ActiveConfigPath { get; private set; } = ConfigPath;

    /// <summary>最近一次保存失败的原因；保存成功时为 null。</summary>
    public static string? LastSaveError { get; private set; }

    public static SnowSettings Load()
    {
        foreach (var path in new[] { ConfigPath, UserConfigPath, PreviousConfigPath, LegacyConfigPath })
        {
            try
            {
                if (!File.Exists(path)) continue;
                var json = File.ReadAllText(path);
                var loaded = JsonSerializer.Deserialize<SnowSettings>(json);
                if (loaded == null) continue;
                ActiveConfigPath = path;
                return loaded.Sanitized();
            }
            catch
            {
                // 这个位置读不出来就试下一个，全部失败时用默认值，不打断启动
            }
        }
        return new SnowSettings();
    }

    public static SnowSettings ForPreset(SnowPreset preset)
    {
        var s = new SnowSettings { Preset = preset };
        switch (preset)
        {
            case SnowPreset.Eco:
                s.Density = 160; s.FlakeSize = 0.65;
                s.Style = SnowStyle.Grain; s.SnowDepth = 12; s.MeltSeconds = 45;
                s.ShapeMixPercent = 10; s.DepositRate = 0.5; break;
            case SnowPreset.Lush:
                s.Density = 520; s.FlakeSize = 0.85;
                s.Style = SnowStyle.HandDrawn; s.SnowDepth = 36; s.MeltSeconds = 100;
                s.ShapeMixPercent = 40; s.DepositRate = 0.85; break;
            case SnowPreset.Blizzard:
                s.Density = 860; s.FlakeSize = 1.0;
                s.Style = SnowStyle.HandDrawn; s.SnowDepth = 60; s.MeltSeconds = 160;
                s.ShapeMixPercent = 60; s.DepositRate = 1.0; break;
            default:
                s.Density = 340; s.FlakeSize = 0.72;
                s.Style = SnowStyle.Mixed; s.SnowDepth = 24; s.MeltSeconds = 70;
                s.ShapeMixPercent = 25; s.DepositRate = 0.7; break;
        }
        return s;
    }

    /// <summary>
    /// 写入配置。先写程序目录；该目录不可写（例如装进 Program Files 后没有权限）时
    /// 退到当前用户本地目录。两处都写不进去才返回 false，原因留在 <see cref="LastSaveError"/>。
    /// </summary>
    public bool Save()
    {
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        string? failure = null;
        foreach (var path in new[] { ConfigPath, UserConfigPath })
        {
            try
            {
                var dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, json);
                ActiveConfigPath = path;
                LastSaveError = null;
                return true;
            }
            catch (Exception ex)
            {
                failure = $"{path}（{ex.Message}）";
            }
        }
        LastSaveError = failure;
        return false;
    }

    public SnowSettings Clone()
    {
        var json = JsonSerializer.Serialize(this);
        return JsonSerializer.Deserialize<SnowSettings>(json) ?? new SnowSettings();
    }

    private SnowSettings Sanitized()
    {
        Density = Math.Clamp(Density, 20, 1200);
        SnowfallMinimum = Math.Clamp(SnowfallMinimum, 20, 1200);
        SnowfallMaximum = Math.Clamp(SnowfallMaximum, SnowfallMinimum, 1200);
        ArtworkResolution = Math.Clamp(ArtworkResolution, 25, 100);
        SnowballMaxSize = double.IsFinite(SnowballMaxSize) ? Math.Clamp(SnowballMaxSize, 20, 240) : 100;
        Speed = Math.Clamp(Speed, 0.2, 4.0);
        FlakeSize = Math.Clamp(FlakeSize, 0.4, 5.0);
        ShapeMixPercent = double.IsFinite(ShapeMixPercent) ? Math.Clamp(ShapeMixPercent, 0, 100) : 35;
        FallRandomness = double.IsFinite(FallRandomness) ? Math.Clamp(FallRandomness, 0, 1) : 0.35;
        DepositRate = double.IsFinite(DepositRate) ? Math.Clamp(DepositRate, 0.2, 1.6) : 0.8;
        MouseWindStrength = double.IsFinite(MouseWindStrength) ? Math.Clamp(MouseWindStrength, 0, 3) : 1;
        MouseWindRadius = double.IsFinite(MouseWindRadius) ? Math.Clamp(MouseWindRadius, 0.5, 2) : 1;
        MouseWindDuration = double.IsFinite(MouseWindDuration) ? Math.Clamp(MouseWindDuration, 0.3, 2) : 1;
        Wind = Math.Clamp(Wind, 0.0, 4.0);
        Wind = double.IsFinite(Wind) ? Wind : 0.35;
        WindDirection = double.IsFinite(WindDirection) ? Math.Clamp(WindDirection, 0, 360) : 90;
        Opacity = Math.Clamp(Opacity, 0.1, 1.0);
        MeltSeconds = double.IsFinite(MeltSeconds) ? Math.Clamp(MeltSeconds, 1.0, 3600.0) : 60;
        SnowDepth = double.IsFinite(SnowDepth) ? Math.Clamp(SnowDepth, 1, 120) : 14;
        FreeDriftSides = (FreeDriftSides & 15) == 0 ? 15 : FreeDriftSides & 15;
        if (!Enum.IsDefined(Style)) Style = SnowStyle.Grain;
        if (!Enum.IsDefined(Preset)) Preset = SnowPreset.Balanced;
        if (Fps != 15 && Fps != 24 && Fps != 30 && Fps != 50 && Fps != 60) Fps = 50;
        return this;
    }
}
