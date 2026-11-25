using System.Windows;
using Microsoft.Win32;

namespace AccessionCapture;

/// <summary>System / Light / Dark, Precipio's only palette. No colour themes.</summary>
public static class Appearance
{
    public static void Apply(string mode)
    {
        var dark = mode switch
        {
            "dark" => true,
            "light" => false,
            _ => SystemPrefersDark(),
        };
        var dicts = Application.Current.Resources.MergedDictionaries;
        var palette = new ResourceDictionary { Source = new Uri($"Themes/{(dark ? "Dark" : "Light")}.xaml", UriKind.Relative) };
        if (dicts.Count > 0) dicts[0] = palette; else dicts.Insert(0, palette);
    }

    public static bool SystemPrefersDark()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return k?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (Exception) { return false; }
    }
}
