using Avalonia;
using Avalonia.Styling;

namespace AppKit.Avalonia.Windowing;

/// <summary>User theme preference shared across desktop apps.</summary>
public enum ThemePreference
{
    System,
    Light,
    Dark,
}

/// <summary>Maps <see cref="ThemePreference"/> to Avalonia's <see cref="ThemeVariant"/> and applies it.</summary>
public static class AppTheme
{
    public static ThemeVariant VariantFor(ThemePreference preference) => preference switch
    {
        ThemePreference.Light => ThemeVariant.Light,
        ThemePreference.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };

    public static void Apply(ThemePreference preference)
    {
        if (Application.Current is { } app)
        {
            app.RequestedThemeVariant = VariantFor(preference);
        }
    }

    public static ThemePreference Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ThemePreference.System;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "light" => ThemePreference.Light,
            "dark" => ThemePreference.Dark,
            _ => ThemePreference.System,
        };
    }
}
