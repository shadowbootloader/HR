using System.Globalization;
using System.Windows.Data;
using HR.Services.Data;

namespace HR.Pages
{
    public sealed class CareerShownTextConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => CareerCardFill.HasShownText(value as string) ? new[] { (string)value! } : Array.Empty<string>();

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
