using System;
using System.IO;
using System.Text.Json;

namespace Sahran.Services;

internal static class AppPaths
{
    public static string DataDir { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Sahran");
}

internal sealed class AppSettings
{
    public bool KeepSystem { get; set; } = true;
    public bool BlockHibernate { get; set; }
    public bool KeepDisplay { get; set; }
    public bool BlockShutdown { get; set; } = true;
    public bool OverrideButtons { get; set; }

    /// <summary>0 means "until I stop it"; -1 means the typed custom time.</summary>
    public int DurationMinutes { get; set; } = 60;

    public CustomMode CustomMode { get; set; } = CustomMode.For;
    public string CustomText { get; set; } = "";

    public EndAction EndAction { get; set; } = EndAction.None;

    private static string FilePath => Path.Combine(AppPaths.DataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.DataDir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
