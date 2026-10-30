using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Styling;

namespace MSG00.Translation.UI.Services;

/// <summary>
/// The color theme of the app (System, Light or Dark), kept in a small file in the user's local app data.
/// </summary>
public static class ThemeSettings
{
    public const string System = "System";
    public const string Light = "Light";
    public const string Dark = "Dark";

    public static IReadOnlyList<string> Themes { get; } = [System, Light, Dark];

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MSG00.Translation.Tool", "theme.txt");

    /// <summary>the saved theme, System when none was saved or the file cannot be read</summary>
    public static string Load()
    {
        try
        {
            var theme = File.Exists(FilePath) ? File.ReadAllText(FilePath).Trim() : System;
            return Themes.Contains(theme) ? theme : System;
        }
        catch (IOException)
        {
            return System;
        }
        catch (UnauthorizedAccessException)
        {
            return System;
        }
    }

    public static void Save(string theme)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, theme);
        }
        catch (IOException)
        {
            // the theme still applies until the app is closed
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    public static void Apply(string theme)
    {
        if (Avalonia.Application.Current is { } application)
        {
            application.RequestedThemeVariant = theme switch
            {
                Light => ThemeVariant.Light,
                Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default,
            };
        }
    }
}
