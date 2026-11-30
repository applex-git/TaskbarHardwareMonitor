using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace TaskbarHardwareMonitor.Converters
{
    /// <summary>
    /// Преобразует числовой отступ датчика (<see cref="Models.SensorItem.MarginLeft"/>, тип double)
    /// в <see cref="Thickness"/>, требуемый свойством <c>Margin</c> элементов WPF.
    /// </summary>
    public sealed class LeftMarginConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            double left = value switch
            {
                double d => d,
                int i => i,
                float f => f,
                _ => 0d
            };
            return new Thickness(left, 0, 0, 0);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is Thickness t) return t.Left;
            return 0d;
        }
    }

    /// <summary>
    /// Преобразует произвольную ссылку в <see cref="Visibility"/>:
    /// null -> Collapsed (или Visible при ConverterParameter="Invert").
    /// </summary>
    public sealed class NullToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            bool isNull = value == null;
            bool invert = parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase);

            if (invert)
                return isNull ? Visibility.Visible : Visibility.Collapsed;

            return isNull ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            throw new NotSupportedException("Обратное преобразование Visibility -> объект не поддерживается.");
    }
}
