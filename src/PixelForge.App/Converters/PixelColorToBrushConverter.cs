using System;
using System.Collections.Generic;
using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;
using PixelForge.Core.Models;

namespace PixelForge.App.Converters;

/// <summary>
/// Converts a <see cref="PixelColor"/> struct into a cached Avalonia <see cref="IBrush"/>.
/// </summary>
public class PixelColorToBrushConverter : IValueConverter
{
    public static readonly PixelColorToBrushConverter Instance = new();

    private const int MaxCacheSize = 512;

    private readonly object _cacheLock = new();
    private readonly Dictionary<uint, LinkedListNode<(uint Key, SolidColorBrush Brush)>> _cache = new(MaxCacheSize);
    private readonly LinkedList<(uint Key, SolidColorBrush Brush)> _lruOrder = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is PixelColor color)
        {
            uint packedKey = ((uint)color.A << 24) | ((uint)color.R << 16) | ((uint)color.G << 8) | color.B;
            return GetOrCreateBrush(packedKey, color);
        }

        return Brushes.Transparent;
    }

    private SolidColorBrush GetOrCreateBrush(uint key, PixelColor color)
    {
        lock (_cacheLock)
        {
            if (_cache.TryGetValue(key, out var existingNode))
            {
                _lruOrder.Remove(existingNode);
                _lruOrder.AddFirst(existingNode);
                return existingNode.Value.Brush;
            }

            if (_cache.Count >= MaxCacheSize && _lruOrder.Last is { } oldestNode)
            {
                _lruOrder.RemoveLast();
                _cache.Remove(oldestNode.Value.Key);
            }

            var brush = new SolidColorBrush(Color.FromArgb(color.A, color.R, color.G, color.B));
            var newNode = new LinkedListNode<(uint, SolidColorBrush)>((key, brush));
            _lruOrder.AddFirst(newNode);
            _cache[key] = newNode;
            return brush;
        }
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
