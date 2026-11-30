using System;
using System.Globalization;
using System.Windows.Data;

namespace TaskbarHardwareMonitor.Converters
{
    /// <summary>
    /// Двусторонний конвертер порога (double ↔ string) для текстового поля.
    /// При <see cref="double.MaxValue"/> (неактивный порог) возвращает пустую строку,
    /// чтобы TextBox показывал placeholder «Не задан».
    /// При вводе числа парсит его обратно в double; при пустой строке — возвращает double.MaxValue.
    /// </summary>
    public sealed class ThresholdStringConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && !double.IsNaN(d) && d < double.MaxValue)
                return d.ToString("0.##", CultureInfo.CurrentCulture);
            return string.Empty;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is string s && double.TryParse(s.Trim().Replace(',', '.'), NumberStyles.Any, CultureInfo.InvariantCulture, out double result))
                return result;
            if (value is string s2 && double.TryParse(s2.Trim(), NumberStyles.Any, CultureInfo.CurrentCulture, out double result2))
                return result2;
            return double.MaxValue;
        }
    }
}
