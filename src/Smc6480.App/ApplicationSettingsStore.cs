using System.Text.Json;
using Smc6480.Core;

namespace Smc6480.App;

internal sealed class ApplicationSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    public string SettingsDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Smc6480Control-English");

    public string SettingsPath => Path.Combine(SettingsDirectory, "settings.json");

    public ApplicationSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            var defaults = new ApplicationSettings();
            Normalize(defaults);
            return defaults;
        }

        try
        {
            var json = File.ReadAllText(SettingsPath);
            var settings = JsonSerializer.Deserialize<ApplicationSettings>(json, JsonOptions)
                ?? new ApplicationSettings();
            Normalize(settings);
            return settings;
        }
        catch
        {
            // 配置损坏时回退到安全的仿真模式，避免自动连接真机。
            var defaults = new ApplicationSettings();
            Normalize(defaults);
            return defaults;
        }
    }

    public void Save(ApplicationSettings settings)
    {
        Normalize(settings);
        Directory.CreateDirectory(SettingsDirectory);
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(SettingsPath, json);
    }

    private static void Normalize(ApplicationSettings settings)
    {
        settings.PollIntervalMilliseconds = Math.Clamp(settings.PollIntervalMilliseconds, 100, 2000);
        settings.Axes ??= ApplicationSettings.CreateDefaultAxes();

        var normalized = ApplicationSettings.CreateDefaultAxes();
        foreach (var candidate in settings.Axes.Where(axis => axis.Axis < normalized.Count))
        {
            // 旧版中速度单位为“用户单位/秒”，实际脉冲频率=速度×脉冲当量。
            // 新版固定脉冲当量为1，让速度直接代表脉冲/秒，从而获得1脉冲/秒的设置分辨率。
            var pulseFrequency = candidate.UnitPulses == 1
                ? candidate.Speed
                : (uint)Math.Clamp((ulong)candidate.Speed * candidate.UnitPulses, 1UL, uint.MaxValue);
            var acceleration = candidate.UnitPulses == 1
                ? candidate.Acceleration
                : (uint)Math.Clamp((ulong)candidate.Acceleration * candidate.UnitPulses, 1UL, uint.MaxValue);
            var deceleration = candidate.UnitPulses == 1
                ? candidate.Deceleration
                : (uint)Math.Clamp((ulong)candidate.Deceleration * candidate.UnitPulses, 1UL, uint.MaxValue);
            normalized[candidate.Axis] = new AxisSettings
            {
                Axis = candidate.Axis,
                // 三个现场轴名称固定，避免旧配置重新带回品牌或已停用的轴名。
                Name = normalized[candidate.Axis].Name,
                UnitPulses = 1,
                Speed = Math.Max(1, pulseFrequency),
                Acceleration = Math.Max(1, acceleration),
                Deceleration = Math.Max(1, deceleration),
                PositiveDirection = candidate.PositiveDirection,
                EnabledInGroupStart = candidate.EnabledInGroupStart,
                PulsesPerRevolution = Math.Max(1, candidate.PulsesPerRevolution),
            };
        }

        settings.Axes = normalized;
    }
}
