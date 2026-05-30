using System.Globalization;
using System.Windows.Data;

namespace DesktopAiAssistant.Converters;

public sealed class PathToFileNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is string path && !string.IsNullOrWhiteSpace(path)
            ? Path.GetFileName(path)
            : string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
