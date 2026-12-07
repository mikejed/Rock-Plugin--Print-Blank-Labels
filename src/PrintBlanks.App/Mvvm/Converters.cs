using System.Globalization;
using System.Windows;
using System.Windows.Data;
using Wpf.Ui.Controls;

namespace PrintBlanks.App;

/// <summary>Bool -> Visibility, with an optional Invert flag.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var b = value is bool bb && bb;
        if (Invert) b = !b;
        return b ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Count -> button appearance: Primary while the count is zero (empty, so it's the main call
/// to action), Secondary once there are items — so a load button stops competing with Next.
/// </summary>
public sealed class CountToAppearanceConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => (value is int n && n > 0) ? ControlAppearance.Secondary : ControlAppearance.Primary;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Shows an element on certain wizard steps. ConverterParameter is a comma/pipe list of step
/// numbers (e.g. "1,2"); prefix with "!" to invert (e.g. "!3" = every step except 3).
/// </summary>
public sealed class StepVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not int step || parameter is not string spec || spec.Length == 0)
            return Visibility.Collapsed;

        var invert = spec[0] == '!';
        var body = invert ? spec[1..] : spec;

        var match = body
            .Split(new[] { ',', '|' }, StringSplitOptions.RemoveEmptyEntries)
            .Any(p => int.TryParse(p.Trim(), out var n) && n == step);

        return (match ^ invert) ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
