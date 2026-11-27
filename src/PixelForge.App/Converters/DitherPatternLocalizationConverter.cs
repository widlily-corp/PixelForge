using System;
using System.Globalization;
using Avalonia.Data.Converters;
using PixelForge.Core.Localization;
using PixelForge.Core.Models;

namespace PixelForge.App.Converters;

/// <summary>
/// Value converter translating <see cref="DitherPattern"/> enum values to localized human-readable display names.
/// </summary>
public class DitherPatternLocalizationConverter : IValueConverter
{
    /// <summary>
    /// Static shared singleton instance for XAML bindings.
    /// </summary>
    public static readonly DitherPatternLocalizationConverter Instance = new();

    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        DitherPattern? pattern = value switch
        {
            DitherPattern p => p,
            string str when Enum.TryParse<DitherPattern>(str, ignoreCase: true, out var parsed) => parsed,
            int intVal when Enum.IsDefined(typeof(DitherPattern), intVal) => (DitherPattern)intVal,
            _ => null
        };

        if (pattern.HasValue)
        {
            string enumName = pattern.Value.ToString();
            string key = "Dither_" + enumName;
            string localized = LocalizationService.Instance[key];
            return string.IsNullOrEmpty(localized) || string.Equals(localized, key, StringComparison.OrdinalIgnoreCase)
                ? enumName
                : localized;
        }

        return value?.ToString() ?? string.Empty;
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
