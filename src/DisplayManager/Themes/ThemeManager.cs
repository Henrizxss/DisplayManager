using System.Windows;
using DisplayManager.Services;
using Microsoft.Win32;

namespace DisplayManager.Themes;

public static class ThemeManager
{
    private static readonly Uri DarkUri = new("pack://application:,,,/Themes/Dark.xaml", UriKind.Absolute);
    private static readonly Uri LightUri = new("pack://application:,,,/Themes/Light.xaml", UriKind.Absolute);

    public static ThemePreference Preference { get; private set; } = ThemePreference.System;

    public static bool IsDark { get; private set; } = true;

    public static event EventHandler? ThemeChanged;

    public static void Apply(ThemePreference preference)
    {
        Preference = preference;
        IsDark = preference switch
        {
            ThemePreference.Dark => true,
            ThemePreference.Light => false,
            _ => !SystemUsesLightTheme()
        };

        var dictionaries = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary { Source = IsDark ? DarkUri : LightUri };
        var existing = dictionaries.FirstOrDefault(d =>
            d.Source is not null && (d.Source.OriginalString.EndsWith("Dark.xaml") || d.Source.OriginalString.EndsWith("Light.xaml")));

        if (existing is null)
            dictionaries.Insert(0, palette);
        else
            dictionaries[dictionaries.IndexOf(existing)] = palette;

        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Reaplica o tema quando o usuário muda o tema do Windows e a preferência é "Sistema".</summary>
    public static void OnSystemThemeChanged()
    {
        if (Preference == ThemePreference.System)
            Apply(ThemePreference.System);
    }

    private static bool SystemUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value == 1;
        }
        catch
        {
            return false;
        }
    }
}
