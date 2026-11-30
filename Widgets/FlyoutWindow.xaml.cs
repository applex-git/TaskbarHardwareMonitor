using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media.Animation;
using TaskbarHardwareMonitor.Controls;
using TaskbarHardwareMonitor.Models;
using TaskbarHardwareMonitor.Services;

namespace TaskbarHardwareMonitor.Widgets
{
    /// <summary>Модель отображения одного датчика во Flyout — заголовок с актуальным значением + точки спарклайна.</summary>
    public sealed class FlyoutSensorRow
    {
        public string Label { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
        public string SparklinePoints { get; set; } = string.Empty;
    }

    /// <summary>
    /// Всплывающая карточка Windows 11 Flyout, показываемая при наведении курсора на виджет панели задач.
    /// Содержит графики истории за 60 секунд, топ-3 процесса по CPU/сети и быстрые кнопки управления.
    /// </summary>
    public partial class FlyoutWindow : Window
    {
        private readonly List<SensorItem> _sensors;
        private readonly ProcessRankingService? _rankingService;

        /// <summary>Событие для перепозиционирования карточки при изменении её размера.</summary>
        public event EventHandler? PositionNeedsUpdate;

        /// <summary>Запрос на сброс накопленного счётчика трафика — обрабатывается главным окном настроек.</summary>
        public static event Action? TrafficResetRequested;

        /// <summary>Переключение паузы опроса датчиков (true = приостановлено).</summary>
        public static event Action<bool>? PauseToggled;

        /// <summary>Запрос на открытие главного окна настроек.</summary>
        public static event Action? SettingsRequested;

        private bool _paused;

        public FlyoutWindow(List<SensorItem> sensors, ProcessRankingService? rankingService = null)
        {
            InitializeComponent();
            _sensors = sensors;
            _rankingService = rankingService;
            RefreshHistory();

            // Подписка на изменение размера для автоматического перепозиционирования
            SizeChanged += (_, _) => PositionNeedsUpdate?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Перестраивает спарклайны и топ-3 процессов по актуальным данным.</summary>
        public void RefreshHistory()
        {
            const double width = 85, height = 20;

            var rows = _sensors.Select(s =>
            {
                double[] values = s.History.ToArray();
                bool isPercentage = s.Unit == "%";
                string points = BuildSparklinePoints(values, width, height, isPercentage);
                double current = values.Length > 0 ? values.Last() : 0;
                string formattedValue = SensorDisplayControl.FormatSensorValue(current, s);
                
                // Формируем короткое имя: если есть CustomLabel — используем его,
                // иначе убираем длинные префиксы оборудования до слэша
                string label;
                if (!string.IsNullOrWhiteSpace(s.CustomLabel))
                {
                    label = s.CustomLabel;
                }
                else
                {
                    // Убираем префиксы типа "Система (Windows API) / ", "AMD Ryzen 7 9700X / " и т.д.
                    label = ShortenSensorName(s.OriginalName);
                }
                
                return new FlyoutSensorRow { Label = label, Value = $" — {formattedValue}", SparklinePoints = points };
            }).ToList();

            HistoryItemsControl.ItemsSource = rows;

            // Топ-3 процесса по CPU (если сервис доступен)
            List<string> topCpu;
            if (_rankingService != null)
            {
                topCpu = _rankingService.GetTopCpuProcesses()
                    .Select(p => $"{p.Name} — {p.CpuPercent:0.0}%").ToList();
            }
            else
            {
                topCpu = new List<string>();
            }
            string noDataText = LocalizationService.GetString("Flyout_NoData");
            TopCpuItemsControl.ItemsSource = topCpu.Count > 0 ? topCpu : new List<string> { noDataText };

            // Топ-3 процесса по сети (если сервис доступен)
            string connectionsLabel = LocalizationService.GetString("Flyout_Connections");
            List<string> topNet;
            if (_rankingService != null)
            {
                topNet = _rankingService.GetTopNetworkProcesses()
                    .Select(p => $"{p.Name} — {p.ActiveConnections} {connectionsLabel}").ToList();
            }
            else
            {
                topNet = new List<string>();
            }
            string noConnText = LocalizationService.GetString("Flyout_NoConnections");
            TopNetworkItemsControl.ItemsSource = topNet.Count > 0 ? topNet : new List<string> { noConnText };
        }

        /// <summary>
        /// Строит точки спарклайна с фиксированной шкалой в 60 тиков.
        /// Новые точки появляются справа, график плавно растёт влево по мере заполнения буфера.
        /// Для процентов используется фиксированная шкала 0-100, для остальных — адаптивный масштаб.
        /// </summary>
        private static string BuildSparklinePoints(IReadOnlyList<double> values, double width, double height, bool isPercentage)
        {
            if (values.Count < 2) return string.Empty;

            const int maxPoints = 60;
            const double padding = 2.0; // Внутренний отступ сверху и снизу в пикселях

            // Вычисляем диапазон значений
            double min, max, range;

            if (isPercentage)
            {
                // Для процентов используем фиксированную шкалу 0-100
                min = 0;
                max = 100;
                range = 100;
            }
            else
            {
                min = values.Min();
                max = values.Max();
                // Минимальный размах диапазона не меньше 15% от максимального значения
                double minSpan = Math.Max(1.0, max * 0.15);
                range = Math.Max(minSpan, max - min);
            }

            // Вычисляем смещение для привязки к фиксированной шкале в 60 тиков
            int offset = maxPoints - values.Count;

            var points = new List<string>(values.Count);
            for (int i = 0; i < values.Count; i++)
            {
                // Координата X: новые точки появляются справа, график растёт влево
                double x = (offset + i) / (double)(maxPoints - 1) * width;

                // Координата Y с учётом отступа padding
                double usableHeight = height - (padding * 2);
                double normalizedY = (values[i] - min) / range;
                double y = height - padding - normalizedY * usableHeight;

                points.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.##},{1:0.##}", x, y));
            }

            return string.Join(" ", points);
        }

        /// <summary>
        /// Сокращает техническое имя датчика, убирая длинные префиксы оборудования до слэша.
        /// Например: "AMD Ryzen 7 9700X / Temperature" → "Temperature",
        /// "NVIDIA GeForce RTX 5070 / GPU Core" → "GPU Core".
        /// </summary>
        private static string ShortenSensorName(string originalName)
        {
            if (string.IsNullOrWhiteSpace(originalName))
                return originalName;

            // Ищем последний слэш с пробелами вокруг — это разделитель "Оборудование / Датчик"
            int slashIndex = originalName.LastIndexOf(" / ", StringComparison.Ordinal);
            if (slashIndex >= 0 && slashIndex < originalName.Length - 3)
            {
                return originalName.Substring(slashIndex + 3).Trim();
            }

            return originalName;
        }

        public void ShowAnimated()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 0;
            Show();
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            BeginAnimation(OpacityProperty, fadeIn);
        }

        public void CancelHide()
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Show();
        }

        public void BeginHide()
        {
            var fadeOut = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(150));
            fadeOut.Completed += (_, _) => Hide();
            BeginAnimation(OpacityProperty, fadeOut);
        }

        private void OnResetTrafficClick(object sender, RoutedEventArgs e) => TrafficResetRequested?.Invoke();

        private void OnPauseClick(object sender, RoutedEventArgs e)
        {
            _paused = !_paused;
            PauseToggled?.Invoke(_paused);
        }

        private void OnOpenSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    }
}
