using System;
using System.Globalization;
using System.Windows.Data;

namespace AtlanBreaker.App.Converters
{
    // Width binding helper: result = value * parameter (both double).
    public class MultiplyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double a = value is double d ? d : 0;
            double b = parameter is double p ? p : (double.TryParse(parameter?.ToString(), out double q) ? q : 0);
            return a * b;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            throw new NotSupportedException();
        }
    }
}
