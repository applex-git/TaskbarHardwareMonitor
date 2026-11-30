using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TaskbarHardwareMonitor.Models;

namespace TaskbarHardwareMonitor.Controls
{
    /// <summary>
    /// UserControl для отображения одного датчика на панели задач (и в интерактивном превью настроек):
    /// только текст, текст+спарклайн или текст+прогресс-бар, с динамической сменой цвета по порогам.
    /// </summary>
    public partial class SensorDisplayControl : UserControl
    {
        public static readonly DependencyProperty SensorProperty = DependencyProperty.Register(
            nameof(Sensor), typeof(SensorItem), typeof(SensorDisplayControl),
            new PropertyMetadata(null, OnSensorChanged));

        public SensorItem? Sensor
        {
            get => (SensorItem?)GetValue(SensorProperty);
            set => SetValue(SensorProperty, value);
        }

        public SensorDisplayControl()
        {
            InitializeComponent();

            Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
            Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
        }

        private void OnRendering(object? sender, EventArgs e) => Render();

        private static void OnSensorChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((SensorDisplayControl)d).Render();

        /// <summary>
        /// Возвращает кисть для текста датчика: если задан валидный TextColorHex — использует его,
        /// иначе берёт стандартный цвет из ресурса TaskbarWidgetForeground.
        /// </summary>
        private Brush ResolveDefaultBrush()
        {
            if (Sensor != null && !string.IsNullOrWhiteSpace(Sensor.TextColorHex))
            {
                try
                {
                    var color = (Color)ColorConverter.ConvertFromString(Sensor.TextColorHex);
                    return new SolidColorBrush(color);
                }
                catch { }
            }

            try
            {
                return (Brush)FindResource("TaskbarWidgetForeground");
            }
            catch
            {
                return Brushes.White;
            }
        }

        private void Render()
        {
            if (Sensor == null) return;

            // Настройка ширины ячейки: 0 = авто по содержимому, > 0 = фиксированная
            if (Sensor.CellWidth > 0)
            {
                RootGrid.Width = Sensor.CellWidth;
                RootGrid.MinWidth = Sensor.CellWidth;
            }
            else
            {
                RootGrid.Width = double.NaN;
                RootGrid.MinWidth = 0;
            }

            if (string.IsNullOrWhiteSpace(Sensor.CustomLabel))
            {
                LabelText.Text = string.Empty;
                LabelText.Visibility = Visibility.Collapsed;
            }
            else
            {
                LabelText.Text = Sensor.CustomLabel + ":";
                LabelText.Visibility = Visibility.Visible;
            }

            // Отображение иконки вместо текстовой подписи
            if (Sensor.UseIcon && !string.IsNullOrWhiteSpace(Sensor.IconGlyph))
            {
                if (Sensor.IconGlyph == "FAN")
                {
                    // Векторный вентилятор вместо текстового глифа
                    IconText.Visibility = Visibility.Collapsed;
                    FanIconPath.Visibility = Visibility.Visible;
                    LabelText.Visibility = Visibility.Collapsed;
                }
                else
                {
                    IconText.Text = Sensor.IconGlyph;
                    IconText.Visibility = Visibility.Visible;
                    FanIconPath.Visibility = Visibility.Collapsed;
                    LabelText.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                IconText.Visibility = Visibility.Collapsed;
                FanIconPath.Visibility = Visibility.Collapsed;
            }

            double current = Sensor.History.Count > 0 ? Sensor.History.Last() : 0;
            ValueText.Text = FormatSensorValue(current, Sensor);

            // Динамическая смена цвета при превышении предупреждающего/критического порога
            // Если задан индивидуальный TextColorHex — используем его вместо цвета по умолчанию
            Brush defaultBrush = ResolveDefaultBrush();
            ValueText.Foreground = current >= Sensor.CriticalThreshold ? Brushes.Red
                : current >= Sensor.WarningThreshold ? Brushes.Orange
                : defaultBrush;
            LabelText.Foreground = defaultBrush;
            IconText.Foreground = defaultBrush;
            FanIconPath.Fill = defaultBrush;
            SparklinePolyline.Stroke = defaultBrush;

            switch (Sensor.DisplayMode)
            {
                case SensorDisplayMode.TextWithSparkline:
                    SparklinePolyline.Visibility = Visibility.Visible;
                    ValueProgressBar.Visibility = Visibility.Collapsed;
                    UpdateSparkline();
                    break;

                case SensorDisplayMode.TextWithProgressBar:
                    SparklinePolyline.Visibility = Visibility.Collapsed;
                    ValueProgressBar.Visibility = Visibility.Visible;
                    ValueProgressBar.Value = Math.Clamp(current, 0, 100);
                    break;

                default:
                    SparklinePolyline.Visibility = Visibility.Collapsed;
                    ValueProgressBar.Visibility = Visibility.Collapsed;
                    break;
            }
        }

        public static string FormatSensorValue(double value, SensorItem sensor)
        {
            int decimals = Math.Max(0, sensor.DecimalPlaces);
            string unit = sensor.Unit;

            if (!sensor.AutoScaleUnits || string.IsNullOrWhiteSpace(unit))
                return $"{value.ToString("F" + decimals)}{unit}";

            string trimmedUnit = unit.Trim();

            // Частота: МГц -> ГГц
            if (trimmedUnit.Equals("МГц", StringComparison.OrdinalIgnoreCase) ||
                trimmedUnit.Equals("MHz", StringComparison.OrdinalIgnoreCase))
            {
                if (value >= 1000)
                    return $"{(value / 1000.0).ToString("F2")} ГГц";
                return $"{value.ToString("F0")} МГц";
            }

            // Скорость: КБ/с -> МБ/с / ГБ/с
            if (trimmedUnit.Equals("КБ/с", StringComparison.OrdinalIgnoreCase) ||
                trimmedUnit.Equals("KB/s", StringComparison.OrdinalIgnoreCase))
            {
                if (value >= 1024 * 1024)
                    return $"{(value / (1024.0 * 1024.0)).ToString("F" + decimals)} ГБ/с";
                if (value >= 1024)
                    return $"{(value / 1024.0).ToString("F" + decimals)} МБ/с";
                return $"{value.ToString("F" + decimals)} КБ/с";
            }

            if (trimmedUnit.Equals("МБ/с", StringComparison.OrdinalIgnoreCase) ||
                trimmedUnit.Equals("MB/s", StringComparison.OrdinalIgnoreCase))
            {
                if (value >= 1024)
                    return $"{(value / 1024.0).ToString("F" + decimals)} ГБ/с";
                if (value < 1.0 && value > 0)
                    return $"{(value * 1024.0).ToString("F0")} КБ/с";
                return $"{value.ToString("F" + decimals)} МБ/с";
            }

            // Данные: МБ -> ГБ
            if (trimmedUnit.Equals("МБ", StringComparison.OrdinalIgnoreCase) ||
                trimmedUnit.Equals("MB", StringComparison.OrdinalIgnoreCase))
            {
                if (value >= 1024)
                    return $"{(value / 1024.0).ToString("F" + decimals)} ГБ";
                return $"{value.ToString("F" + decimals)} МБ";
            }

            return $"{value.ToString("F" + decimals)}{unit}";
        }

        private void UpdateSparkline()
        {
            if (Sensor == null) return;
            double[] values = Sensor.History.ToArray();
            if (values.Length < 2) return;

            double min = values.Min(), max = values.Max();
            double range = Math.Max(0.0001, max - min);
            const double w = 40, h = 16;

            var points = new PointCollection();
            for (int i = 0; i < values.Length; i++)
            {
                double x = i / (double)(values.Length - 1) * w;
                double y = h - (values[i] - min) / range * h;
                points.Add(new Point(x, y));
            }
            SparklinePolyline.Points = points;
        }
    }
}
