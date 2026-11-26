using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace WinTvClient.Services;

public class DeadColorConverter : IValueConverter
{
    static readonly SolidColorBrush _live = new(Color.FromRgb(0xE0, 0xE0, 0xE0));
    static readonly SolidColorBrush _dead = new(Color.FromRgb(0x55, 0x55, 0x55));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? _dead : _live;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        DependencyProperty.UnsetValue;
}
