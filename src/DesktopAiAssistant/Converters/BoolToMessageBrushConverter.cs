using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace DesktopAiAssistant.Converters;

public sealed class BoolToMessageBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush AssistantBrush = new(Color.FromRgb(242, 243, 245));
    private static readonly SolidColorBrush UserBrush = new(Color.FromRgb(224, 232, 245));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is true ? AssistantBrush : UserBrush;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
}
