using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using TaskbarHardwareMonitor.Models;
using TaskbarHardwareMonitor.Services;
using TaskbarHardwareMonitor.Widgets;
using Wpf.Ui.Appearance;

namespace TaskbarHardwareMonitor
{
    /// <summary>
    /// Узел дерева оборудования для TreeView: либо группа (CPU/GPU/...), либо конечный датчик.
    /// Реализует <see cref="INotifyPropertyChanged"/>, чтобы значения датчиков (DisplayText)
    /// обновлялись "на месте" без пересоздания узла.
    /// </summary>
    public sealed class HardwareNode : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        public string Key { get; init; } = string.Empty;

        private string _displayText = string.Empty;
        public string DisplayText
        {
            get => _displayText;
            set { if (_displayText == value) return; _displayText = value; OnPropertyChanged(); }
        }

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set { if (_isExpanded == value) return; _isExpanded = value; OnPropertyChanged(); }
        }

        public ObservableCollection<HardwareNode> Children { get; } = new();

        public SensorSnapshot? Sensor { get; set; }
    }

    /// <summary>
    /// Главное окно настроек: дерево оборудования, конструктор датчиков,
    /// управление внешним видом виджета (шрифт, прозрачность, подложка, Acrylic, сетка),
    /// системный трей и автозапуск.
    /// 
    /// Оптимизировано для минимального потребления ОЗУ:
    /// - Создаётся лениво (только при нажатии «Настройки» в трее или Flyout).
    /// - При закрытии полностью уничтожается (Close() вместо Hide()), освобождая
    ///   дерево оборудования TreeView и визуальные ресурсы WPF-UI.
    /// - Сервисы (HardwareMonitorService, TrayIconService, TaskbarWidgetWindow)
    ///   создаются и живут в App.xaml.cs, а не здесь.
    /// </summary>
    public partial class MainWindow : Wpf.Ui.Controls.FluentWindow, INotifyPropertyChanged
    {
        public ObservableCollection<HardwareNode> HardwareRoots { get; } = new();
        public ObservableCollection<SensorItem> ConfiguredSensors { get; } = new();

        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private SensorItem? _selectedConfiguredSensor;
        public SensorItem? SelectedConfiguredSensor
        {
            get => _selectedConfiguredSensor;
            set
            {
                if (ReferenceEquals(_selectedConfiguredSensor, value)) return;
                _selectedConfiguredSensor = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedSensorTextColorHex));
                OnPropertyChanged(nameof(SelectedSensorIconGlyph));
                OnPropertyChanged(nameof(SelectedDisplayModeString));
            }
        }

        /// <summary>
        /// Прокси-свойство для привязки текстового поля HEX-цвета выбранного датчика.
        /// Синхронизирует SensorItem.TextColorHex с TextBox через MainWindow.
        /// </summary>
        public string SelectedSensorTextColorHex
        {
            get => SelectedConfiguredSensor?.TextColorHex ?? string.Empty;
            set
            {
                if (SelectedConfiguredSensor == null) return;
                if (SelectedConfiguredSensor.TextColorHex == value) return;
                SelectedConfiguredSensor.TextColorHex = value;
                OnPropertyChanged();
                App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
            }
        }

        /// <summary>
        /// Прокси-свойство для привязки текстового поля пользовательского глифа иконки выбранного датчика.
        /// </summary>
        public string SelectedSensorIconGlyph
        {
            get => SelectedConfiguredSensor?.IconGlyph ?? string.Empty;
            set
            {
                if (SelectedConfiguredSensor == null) return;
                if (SelectedConfiguredSensor.IconGlyph == value) return;
                SelectedConfiguredSensor.IconGlyph = value;
                OnPropertyChanged();
                App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
            }
        }

        #region Тема и язык

        /// <summary>Индекс выбранной темы: 0 = System, 1 = Dark, 2 = Light.</summary>
        public int SelectedAppThemeIndex
        {
            get => _config.AppTheme?.ToLowerInvariant() switch
            {
                "dark" => 1,
                "light" => 2,
                _ => 0
            };
            set
            {
                string theme = value switch
                {
                    1 => "Dark",
                    2 => "Light",
                    _ => "System"
                };
                if (_config.AppTheme == theme) return;
                _config.AppTheme = theme;
                OnPropertyChanged();
            }
        }

        /// <summary>Индекс выбранного языка: 0 = Русский, 1 = English.</summary>
        public int SelectedLanguageIndex
        {
            get => _config.Language == "en" ? 1 : 0;
            set
            {
                string lang = value == 1 ? "en" : "ru";
                if (_config.Language == lang) return;
                _config.Language = lang;
                OnPropertyChanged();
            }
        }

        #endregion

        #region Свойства внешнего вида виджета (привязка к UI)

        private IReadOnlyList<string>? _availableFontFamilies;
        private bool _fontFamiliesLoading;

        /// <summary>
        /// Список системных шрифтов. Загружается лениво при первом обращении,
        /// чтобы не блокировать запуск приложения.
        /// </summary>
        public IReadOnlyList<string> AvailableFontFamilies
        {
            get
            {
                if (_availableFontFamilies == null && !_fontFamiliesLoading)
                {
                    // Запускаем асинхронную загрузку шрифтов
                    _fontFamiliesLoading = true;
                    _ = LoadFontFamiliesAsync();
                    // Возвращаем пустой список временно
                    return Array.Empty<string>();
                }
                return _availableFontFamilies ?? Array.Empty<string>();
            }
        }

        private async Task LoadFontFamiliesAsync()
        {
            var fonts = await Task.Run(() =>
            {
                return Fonts.SystemFontFamilies
                    .Select(f => f.Source)
                    .OrderBy(s => s)
                    .ToList();
            }).ConfigureAwait(false);

            await Dispatcher.InvokeAsync(() =>
            {
                _availableFontFamilies = fonts;
                _fontFamiliesLoading = false;
                OnPropertyChanged(nameof(AvailableFontFamilies));
            });
        }

        public string SelectedWidgetFontFamily
        {
            get => _config.WidgetFontFamily;
            set { if (_config.WidgetFontFamily == value) return; _config.WidgetFontFamily = value; OnVisualConfigChanged(); }
        }

        public double WidgetFontSize
        {
            get => _config.WidgetFontSize;
            set { if (Math.Abs(_config.WidgetFontSize - value) < 0.01) return; _config.WidgetFontSize = value; OnVisualConfigChanged(); }
        }

        public bool WidgetFontBold
        {
            get => _config.WidgetFontBold;
            set { if (_config.WidgetFontBold == value) return; _config.WidgetFontBold = value; OnVisualConfigChanged(); }
        }

        public double WidgetFontOpacityPercent
        {
            get => _config.WidgetFontOpacity * 100.0;
            set
            {
                double opacity = Math.Clamp(value / 100.0, 0.05, 1.0);
                if (Math.Abs(_config.WidgetFontOpacity - opacity) < 0.005) return;
                _config.WidgetFontOpacity = opacity;
                OnVisualConfigChanged();
            }
        }

        public bool EnableWidgetBackground
        {
            get => _config.EnableBackground;
            set { if (_config.EnableBackground == value) return; _config.EnableBackground = value; OnVisualConfigChanged(); }
        }

        public double BackgroundOpacityPercent
        {
            get => _config.BackgroundOpacity * 100.0;
            set
            {
                double opacity = Math.Clamp(value / 100.0, 0.0, 1.0);
                if (Math.Abs(_config.BackgroundOpacity - opacity) < 0.005) return;
                _config.BackgroundOpacity = opacity;
                OnVisualConfigChanged();
            }
        }

        public double BackgroundCornerRadius
        {
            get => _config.BackgroundCornerRadius;
            set { if (Math.Abs(_config.BackgroundCornerRadius - value) < 0.1) return; _config.BackgroundCornerRadius = value; OnVisualConfigChanged(); }
        }

        public bool EnableAcrylicBlur
        {
            get => _config.EnableAcrylicBlur;
            set { if (_config.EnableAcrylicBlur == value) return; _config.EnableAcrylicBlur = value; OnVisualConfigChanged(); }
        }

        public double RowSpacing
        {
            get => _config.RowSpacing;
            set { if (Math.Abs(_config.RowSpacing - value) < 0.1) return; _config.RowSpacing = value; OnVisualConfigChanged(); }
        }

        public double ColumnSpacing
        {
            get => _config.ColumnSpacing;
            set { if (Math.Abs(_config.ColumnSpacing - value) < 0.1) return; _config.ColumnSpacing = value; OnVisualConfigChanged(); }
        }

        public double PaddingHorizontal
        {
            get => _config.PaddingHorizontal;
            set
            {
                if (Math.Abs(_config.PaddingHorizontal - value) < 0.1) return;
                _config.PaddingHorizontal = value;
                OnVisualConfigChanged();
                OnPropertyChanged(nameof(WidgetPadding));
            }
        }

        public double PaddingVertical
        {
            get => _config.PaddingVertical;
            set
            {
                if (Math.Abs(_config.PaddingVertical - value) < 0.1) return;
                _config.PaddingVertical = value;
                OnVisualConfigChanged();
                OnPropertyChanged(nameof(WidgetPadding));
            }
        }

        public double HorizontalOffset
        {
            get => _config.HorizontalOffset;
            set
            {
                if (Math.Abs(_config.HorizontalOffset - value) < 0.1) return;
                _config.HorizontalOffset = value;
                OnVisualConfigChanged();
            }
        }

        public int SelectedCellTextAlignmentIndex
        {
            get => _config.CellTextAlignment switch
            {
                TextAlignment.Center => 1,
                TextAlignment.Right => 2,
                _ => 0
            };
            set
            {
                var align = value switch
                {
                    1 => TextAlignment.Center,
                    2 => TextAlignment.Right,
                    _ => TextAlignment.Left
                };
                if (_config.CellTextAlignment == align) return;
                _config.CellTextAlignment = align;
                OnVisualConfigChanged();
                OnPropertyChanged(nameof(CellHorizontalAlignment));
            }
        }

        public HorizontalAlignment CellHorizontalAlignment => _config.CellTextAlignment switch
        {
            TextAlignment.Center => HorizontalAlignment.Center,
            TextAlignment.Right => HorizontalAlignment.Right,
            _ => HorizontalAlignment.Left
        };

        /// <summary>Индекс режима отображения датчика: 0 = TextOnly, 1 = TextWithSparkline, 2 = TextWithProgressBar.</summary>
        public int SelectedDisplayModeIndex
        {
            get => SelectedConfiguredSensor?.DisplayMode switch
            {
                SensorDisplayMode.TextWithSparkline => 1,
                SensorDisplayMode.TextWithProgressBar => 2,
                _ => 0
            };
            set
            {
                if (SelectedConfiguredSensor == null) return;
                var mode = value switch
                {
                    1 => SensorDisplayMode.TextWithSparkline,
                    2 => SensorDisplayMode.TextWithProgressBar,
                    _ => SensorDisplayMode.TextOnly
                };
                if (SelectedConfiguredSensor.DisplayMode == mode) return;
                SelectedConfiguredSensor.DisplayMode = mode;
                OnPropertyChanged();
                App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
            }
        }

        /// <summary>Строковое представление режима отображения для привязки через SelectedValue/Tag.</summary>
        public string SelectedDisplayModeString
        {
            get => SelectedConfiguredSensor?.DisplayMode.ToString() ?? nameof(SensorDisplayMode.TextOnly);
            set
            {
                if (SelectedConfiguredSensor == null) return;
                if (!Enum.TryParse<SensorDisplayMode>(value, out var mode)) return;
                if (SelectedConfiguredSensor.DisplayMode == mode) return;
                SelectedConfiguredSensor.DisplayMode = mode;
                OnPropertyChanged();
                App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
            }
        }

        public Thickness WidgetPadding => new Thickness(
            _config.PaddingHorizontal,
            _config.PaddingVertical,
            _config.PaddingHorizontal,
            _config.PaddingVertical);

        /// <summary>Индекс режима размещения: 0 = На панели задач, 1 = Плавающий на экране.</summary>
        public int SelectedPlacementModeIndex
        {
            get => _config.WidgetPlacementMode == "Floating" ? 1 : 0;
            set
            {
                string mode = value == 1 ? "Floating" : "Taskbar";
                if (_config.WidgetPlacementMode == mode) return;
                _config.WidgetPlacementMode = mode;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFloatingMode));
                OnPropertyChanged(nameof(IsTaskbarMode));
                OnVisualConfigChanged();
            }
        }

        /// <summary>Строковое представление режима размещения для привязки через SelectedValue/Tag.</summary>
        public string SelectedPlacementModeString
        {
            get => _config.WidgetPlacementMode;
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (_config.WidgetPlacementMode == value) return;
                _config.WidgetPlacementMode = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsFloatingMode));
                OnPropertyChanged(nameof(IsTaskbarMode));
                OnVisualConfigChanged();
            }
        }

        /// <summary>True, если выбран плавающий режим размещения виджета.</summary>
        public bool IsFloatingMode => _config.WidgetPlacementMode == "Floating";

        /// <summary>True, если выбран режим размещения на панели задач.</summary>
        public bool IsTaskbarMode => _config.WidgetPlacementMode == "Taskbar";

        /// <summary>Строковое представление стороны панели задач для привязки через SelectedValue/Tag.</summary>
        public string SelectedTaskbarAlignmentString
        {
            get => _config.TaskbarAlignment;
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (_config.TaskbarAlignment == value) return;
                _config.TaskbarAlignment = value;
                OnPropertyChanged();
                OnVisualConfigChanged();
            }
        }

        /// <summary>Закрепить позицию плавающего виджета (запретить перетаскивание).</summary>
        public bool LockFloatingPosition
        {
            get => _config.LockFloatingPosition;
            set
            {
                if (_config.LockFloatingPosition == value) return;
                _config.LockFloatingPosition = value;
                OnPropertyChanged();
                App.WidgetWindow?.ApplyConfig(_config);
            }
        }

        private void OnVisualConfigChanged([CallerMemberName] string? propertyName = null)
        {
            OnPropertyChanged(propertyName);
            App.WidgetWindow?.ApplyConfig(_config);
        }

        #endregion

        // ===== Ссылки на сервисы (получаем из App, не создаём сами) =====
        private readonly HardwareMonitorService _hardwareService;
        private readonly AppConfig _config;

        /// <summary>
        /// Флаг, разрешает ли закрытие окна. Устанавливается в true при выходе через трей
        /// (App.ExitApp → MarkAsExiting). Если false, крестик окна просто закрывает
        /// MainWindow полностью (Close), а App.NotifyMainWindowClosed() обнуляет ссылку
        /// и сбрасывает рабочий набор памяти.
        /// </summary>
        private bool _isExiting;

        public MainWindow()
        {
            InitializeComponent();
            DataContext = this;

            // Получаем ссылки на сервисы из App (созданы при запуске приложения)
            _config = App.Config!;
            _hardwareService = App.HardwareService!;

            // Подписываемся на обновления датчиков — для заполнения дерева оборудования
            _hardwareService.SensorsUpdated += OnSensorsUpdated;

            // Установка версии приложения в заголовок окна
            try
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                if (version != null)
                {
                    Title = $"Taskbar Hardware Monitor v{version.Major}.{version.Minor}.{version.Build}";
                }
            }
            catch { /* игнорируем ошибки получения версии */ }

            // Безопасная установка иконки окна без риска XamlParseException
            try
            {
                var icon = TrayIconService.LoadOrGenerateAppIcon();
                if (icon != null)
                {
                    Icon = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions());
                }
            }
            catch { }

            // Заполняем список настроенных датчиков из конфигурации
            foreach (SensorItem s in _config.Sensors.OrderBy(s => s.Row).ThenBy(s => s.Order))
            {
                if (string.IsNullOrWhiteSpace(s.OriginalName) && !string.IsNullOrWhiteSpace(s.CustomLabel))
                    s.OriginalName = s.CustomLabel;
                ConfiguredSensors.Add(s);
            }

            SelectedConfiguredSensor = ConfiguredSensors.FirstOrDefault();

            IntervalSlider.Value = _config.PollingIntervalMs;

            // Автозапуск
            _suppressAutoStartEvents = true;
            AutoStartToggle.IsChecked = StartupTaskService.IsRegistered();
            _config.RunAtStartupViaTaskScheduler = AutoStartToggle.IsChecked == true;
            _suppressAutoStartEvents = false;

            // Обработчики жизненного цикла окна
            Loaded += OnWindowLoaded;
            Closing += OnMainWindowClosing;
            Closed += OnMainWindowClosed;
        }

        /// <summary>
        /// Помечает окно как закрывающееся при выходе из приложения.
        /// Вызывается из App.ExitApp() перед Shutdown().
        /// </summary>
        public void MarkAsExiting()
        {
            _isExiting = true;
        }

        /// <summary>
        /// Обработчик закрытия главного окна.
        /// При обычном закрытии (крестик) — разрешает закрытие.
        /// App.NotifyMainWindowClosed() обнулит ссылку и сбросит память.
        /// При выходе из приложения (_isExiting = true) — просто разрешает закрытие.
        /// </summary>
        private void OnMainWindowClosing(object? sender, CancelEventArgs e)
        {
            // Отписываемся от событий hardware service, чтобы избежать утечки
            _hardwareService.SensorsUpdated -= OnSensorsUpdated;

            // При выходе из приложения — освобождаем дополнительные ресурсы
            if (_isExiting)
            {
                // Ничего дополнительного не нужно — сервисы освобождаются в App.ExitApp()
                return;
            }

            // Просто разрешаем закрытие — не сворачиваем в трей.
            // MainWindow будет уничтожен, а App.NotifyMainWindowClosed() обнулит ссылку
            // и вызовет TrimMemory для сброса рабочего набора.
        }

        /// <summary>
        /// Обработчик события Closed: уведомляем App о закрытии MainWindow.
        /// App обнуляет ссылку и вызывает TrimMemory.
        /// </summary>
        private void OnMainWindowClosed(object? sender, EventArgs e)
        {
            App.NotifyMainWindowClosed();
        }

        /// <summary>
        /// Разворачивает и показывает главное окно настроек на передний план.
        /// Вызывается из App.ShowMainWindow() — из трея, FlyoutWindow, второго экземпляра.
        /// </summary>
        public void ShowMainWindow()
        {
            ShowInTaskbar = true;
            Show();
            WindowState = WindowState.Normal;
            Activate();
        }

        /// <summary>
        /// Обработчик события Loaded: синхронизируем виджет с текущим списком датчиков.
        /// Сервисы уже запущены в App.xaml.cs — здесь только обновляем UI.
        /// </summary>
        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            // Передаём актуальный список датчиков в виджет
            // (виджет уже создан в App, но мог потерять ссылку на наш ConfiguredSensors)
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private void OnSensorsUpdated(IReadOnlyList<SensorSnapshot> snapshot)
        {
            Dispatcher.InvokeAsync(() =>
            {
                UpdateHardwareTree(snapshot);
                UpdateConfiguredValues(snapshot);
            });
        }

        private void UpdateHardwareTree(IReadOnlyList<SensorSnapshot> snapshot)
        {
            var groups = snapshot
                .GroupBy(s => $"{s.HardwareType} / {s.HardwareName}")
                .OrderBy(g => g.Key)
                .ToList();

            var seenRootKeys = new HashSet<string>();

            foreach (var group in groups)
            {
                seenRootKeys.Add(group.Key);

                HardwareNode? root = HardwareRoots.FirstOrDefault(r => r.Key == group.Key);
                if (root == null)
                {
                    root = new HardwareNode { Key = group.Key, DisplayText = group.Key };
                    InsertSorted(HardwareRoots, root);
                }

                var seenChildKeys = new HashSet<string>();
                foreach (SensorSnapshot sensor in group.OrderBy(s => s.SensorType).ThenBy(s => s.SensorName))
                {
                    seenChildKeys.Add(sensor.Identifier);
                    string text = $"{sensor.SensorName}: {sensor.Value:0.##} ({sensor.SensorType})";

                    HardwareNode? child = root.Children.FirstOrDefault(c => c.Key == sensor.Identifier);
                    if (child == null)
                    {
                        root.Children.Add(new HardwareNode { Key = sensor.Identifier, DisplayText = text, Sensor = sensor });
                    }
                    else
                    {
                        child.DisplayText = text;
                        child.Sensor = sensor;
                    }
                }

                for (int i = root.Children.Count - 1; i >= 0; i--)
                {
                    if (!seenChildKeys.Contains(root.Children[i].Key))
                        root.Children.RemoveAt(i);
                }
            }

            for (int i = HardwareRoots.Count - 1; i >= 0; i--)
            {
                if (!seenRootKeys.Contains(HardwareRoots[i].Key))
                    HardwareRoots.RemoveAt(i);
            }
        }

        private static void InsertSorted(ObservableCollection<HardwareNode> collection, HardwareNode node)
        {
            int index = 0;
            while (index < collection.Count && string.Compare(collection[index].Key, node.Key, StringComparison.Ordinal) < 0)
                index++;
            collection.Insert(index, node);
        }

        private void UpdateConfiguredValues(IReadOnlyList<SensorSnapshot> snapshot)
        {
            foreach (SensorItem item in ConfiguredSensors)
            {
                SensorSnapshot? match = snapshot.FirstOrDefault(s => s.Identifier == item.SensorIdentifier);
                if (match == null) continue;

                if (item.History.Count >= 60) item.History.Dequeue();
                item.History.Enqueue(match.Value);
            }
        }

        private void OnAddSensorClick(object sender, RoutedEventArgs e)
        {
            if (HardwareTreeView.SelectedItem is not HardwareNode node || node.Sensor == null)
                return;

            SensorSnapshot sensor = node.Sensor;
            var item = new SensorItem
            {
                SensorIdentifier = sensor.Identifier,
                OriginalName = $"{sensor.HardwareName} / {sensor.SensorName}",
                HardwareName = sensor.HardwareName,
                CustomLabel = sensor.SensorName,
                Order = ConfiguredSensors.Count,
                Row = 0,
                Unit = GuessUnit(sensor.SensorType, sensor.SensorName),
                DecimalPlaces = 1,
                MarginLeft = _config.ColumnSpacing > 0 ? _config.ColumnSpacing : 6,
                AutoScaleUnits = true,
                DisplayMode = SensorDisplayMode.TextOnly
            };

            ConfiguredSensors.Add(item);
            SelectedConfiguredSensor = item;
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private static string GuessUnit(LibreHardwareMonitor.Hardware.SensorType type, string? sensorName = null)
        {
            if (sensorName != null)
            {
                if (sensorName.Contains("Download") || sensorName.Contains("Upload") || sensorName.Contains("Скачивание") || sensorName.Contains("Отдача"))
                    return "КБ/с";
                if (sensorName.Contains("Диск"))
                    return "МБ/с";
                if (sensorName.Contains("Трафик"))
                    return "МБ";
                if (sensorName.Contains("RAM") && sensorName.Contains("Занято"))
                    return "ГБ";
                if (sensorName.Contains("RAM") && sensorName.Contains("Свободно"))
                    return "ГБ";
                if (sensorName.Contains("Частота"))
                    return "МГц";
            }

            return type switch
            {
                LibreHardwareMonitor.Hardware.SensorType.Temperature => "°C",
                LibreHardwareMonitor.Hardware.SensorType.Load => "%",
                LibreHardwareMonitor.Hardware.SensorType.Fan => "об/мин",
                LibreHardwareMonitor.Hardware.SensorType.Power => "Вт",
                LibreHardwareMonitor.Hardware.SensorType.Voltage => "В",
                LibreHardwareMonitor.Hardware.SensorType.Clock => "МГц",
                LibreHardwareMonitor.Hardware.SensorType.Data => "ГБ",
                LibreHardwareMonitor.Hardware.SensorType.SmallData => "МБ",
                LibreHardwareMonitor.Hardware.SensorType.Throughput => "КБ/с",
                _ => string.Empty
            };
        }

        private void OnRemoveSensorClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not SensorItem item) return;

            ConfiguredSensors.Remove(item);
            if (ReferenceEquals(SelectedConfiguredSensor, item))
                SelectedConfiguredSensor = ConfiguredSensors.FirstOrDefault();

            RenumberOrders();
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private void OnMoveSensorUpClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not SensorItem item) return;
            int index = ConfiguredSensors.IndexOf(item);
            if (index <= 0) return;

            ConfiguredSensors.Move(index, index - 1);
            RenumberOrders();
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private void OnMoveSensorDownClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not SensorItem item) return;
            int index = ConfiguredSensors.IndexOf(item);
            if (index < 0 || index >= ConfiguredSensors.Count - 1) return;

            ConfiguredSensors.Move(index, index + 1);
            RenumberOrders();
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private void RenumberOrders()
        {
            for (int i = 0; i < ConfiguredSensors.Count; i++)
                ConfiguredSensors[i].Order = i;
        }

        private void OnSensorItemMouseDown(object sender, MouseButtonEventArgs e)
        {
            // Проверяем, был ли клик по кнопке управления (▲, ▼, ✕)
            DependencyObject? source = e.OriginalSource as DependencyObject;
            while (source != null)
            {
                if (source is System.Windows.Controls.Primitives.ButtonBase)
                    return; // Клик по кнопке — не начинаем drag-drop
                if (source is ListBoxItem)
                    break;
                source = VisualTreeHelper.GetParent(source);
            }

            if (e.OriginalSource is FrameworkElement fe && fe.DataContext is SensorItem item)
                _dragStartIndex = ConfiguredSensors.IndexOf(item);

            if (_dragStartIndex >= 0)
                DragDrop.DoDragDrop(ConfiguredSensorsListBox, ConfiguredSensors[_dragStartIndex], DragDropEffects.Move);
        }

        private void OnSensorItemDrop(object sender, DragEventArgs e)
        {
            if (_dragStartIndex < 0) return;

            var targetElement = (DependencyObject)e.OriginalSource;
            while (targetElement != null && targetElement is not ListBoxItem)
                targetElement = VisualTreeHelper.GetParent(targetElement);

            int targetIndex = targetElement is ListBoxItem lbi
                ? ConfiguredSensorsListBox.ItemContainerGenerator.IndexFromContainer(lbi)
                : ConfiguredSensors.Count - 1;


            if (targetIndex < 0 || targetIndex == _dragStartIndex)
            {
                _dragStartIndex = -1;
                return;
            }

            ConfiguredSensors.Move(_dragStartIndex, targetIndex);
            RenumberOrders();

            _dragStartIndex = -1;
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        private void OnIntervalChanged(object sender, RoutedPropertyChangedEventArgs<double> e) =>
            _hardwareService?.SetIntervalMs((int)e.NewValue);

        #region Тема, язык и цвет датчика

        private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            string theme = SelectedAppThemeIndex switch
            {
                1 => "Dark",
                2 => "Light",
                _ => "System"
            };
            App.ApplyTheme(theme);
        }

        private void OnLanguageChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            string lang = SelectedLanguageIndex == 1 ? "en" : "ru";
            LocalizationService.ApplyLanguage(lang);
        }

        /// <summary>
        /// Обработчик клика по кнопке-пресету цвета для выбранного датчика.
        /// Tag содержит HEX-строку (пустая строка = Авто).
        /// </summary>
        private void OnSensorColorPresetClick(object sender, RoutedEventArgs e)
        {
            if (sender is not Button btn || SelectedConfiguredSensor == null) return;
            string hex = btn.Tag as string ?? string.Empty;
            SelectedConfiguredSensor.TextColorHex = hex;
            OnPropertyChanged(nameof(SelectedSensorTextColorHex));
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        #endregion

        private void OnSaveClick(object sender, RoutedEventArgs e)
        {
            _config.PollingIntervalMs = (int)IntervalSlider.Value;
            _config.Sensors = ConfiguredSensors.ToList();
            ConfigService.Save(_config);

            App.WidgetWindow?.ApplyConfig(_config);
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);

            _ = new Wpf.Ui.Controls.MessageBox
            {
                Title = LocalizationService.GetString("Msg_SavedTitle"),
                Content = LocalizationService.GetString("Msg_SavedContent"),
                IsPrimaryButtonEnabled = false,
                IsSecondaryButtonEnabled = false,
                CloseButtonText = "OK"
            }.ShowDialogAsync();
        }

        private void OnHideClick(object sender, RoutedEventArgs e) => Close();

        private void OnExportClick(object sender, RoutedEventArgs e)
        {
            var dialog = new SaveFileDialog
            {
                Title = LocalizationService.GetString("Msg_ExportTitle"),
                Filter = "JSON-файлы (*.json)|*.json|Все файлы (*.*)|*.*",
                DefaultExt = ".json",
                FileName = "taskbar-monitor-config.json"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                // Собираем актуальный снимок конфигурации
                _config.PollingIntervalMs = (int)IntervalSlider.Value;
                _config.Sensors = ConfiguredSensors.ToList();

                var options = new JsonSerializerOptions
                {
                    WriteIndented = true,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };
                string json = JsonSerializer.Serialize(_config, options);
                File.WriteAllText(dialog.FileName, json, System.Text.Encoding.UTF8);

                _ = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Msg_ExportSuccessTitle"),
                    Content = string.Format(LocalizationService.GetString("Msg_ExportSuccessContent"), dialog.FileName),
                    IsPrimaryButtonEnabled = false,
                    IsSecondaryButtonEnabled = false,
                    CloseButtonText = "OK"
                }.ShowDialogAsync();
            }
            catch (Exception ex)
            {
                _ = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Msg_ExportErrorTitle"),
                    Content = string.Format(LocalizationService.GetString("Msg_ExportErrorContent"), ex.Message),
                    IsPrimaryButtonEnabled = false,
                    IsSecondaryButtonEnabled = false,
                    CloseButtonText = "OK"
                }.ShowDialogAsync();
            }
        }

        private void OnImportClick(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = LocalizationService.GetString("Msg_ImportTitle"),
                Filter = "JSON-файлы (*.json)|*.json|Все файлы (*.*)|*.*",
                DefaultExt = ".json"
            };

            if (dialog.ShowDialog() != true) return;

            try
            {
                string json = File.ReadAllText(dialog.FileName, System.Text.Encoding.UTF8);
                var imported = JsonSerializer.Deserialize<AppConfig>(json);
                if (imported == null)
                {
                    _ = new Wpf.Ui.Controls.MessageBox
                    {
                        Title = LocalizationService.GetString("Msg_ImportErrorTitle"),
                        Content = LocalizationService.GetString("Msg_ImportErrorContent"),
                        IsPrimaryButtonEnabled = false,
                        IsSecondaryButtonEnabled = false,
                        CloseButtonText = "OK"
                    }.ShowDialogAsync();
                    return;
                }

                // Применяем импортированные настройки виджета
                _config.WidgetFontFamily = imported.WidgetFontFamily;
                _config.WidgetFontSize = imported.WidgetFontSize;
                _config.WidgetFontBold = imported.WidgetFontBold;
                _config.WidgetFontOpacity = imported.WidgetFontOpacity;
                _config.EnableBackground = imported.EnableBackground;
                _config.BackgroundOpacity = imported.BackgroundOpacity;
                _config.BackgroundCornerRadius = imported.BackgroundCornerRadius;
                _config.EnableAcrylicBlur = imported.EnableAcrylicBlur;
                _config.CellTextAlignment = imported.CellTextAlignment;
                _config.PaddingHorizontal = imported.PaddingHorizontal;
                _config.PaddingVertical = imported.PaddingVertical;
                _config.HorizontalOffset = imported.HorizontalOffset;
                _config.RowSpacing = imported.RowSpacing;
                _config.ColumnSpacing = imported.ColumnSpacing;
                _config.PollingIntervalMs = imported.PollingIntervalMs;

                // Режим размещения виджета и позиция плавающего окна
                if (!string.IsNullOrWhiteSpace(imported.WidgetPlacementMode))
                    _config.WidgetPlacementMode = imported.WidgetPlacementMode;
                if (!string.IsNullOrWhiteSpace(imported.TaskbarAlignment))
                    _config.TaskbarAlignment = imported.TaskbarAlignment;
                _config.FloatingLeft = imported.FloatingLeft;
                _config.FloatingTop = imported.FloatingTop;
                _config.LockFloatingPosition = imported.LockFloatingPosition;

                // Применяем тему и язык, если заданы
                if (!string.IsNullOrWhiteSpace(imported.AppTheme))
                {
                    _config.AppTheme = imported.AppTheme;
                    App.ApplyTheme(_config.AppTheme);
                    OnPropertyChanged(nameof(SelectedAppThemeIndex));
                }
                if (!string.IsNullOrWhiteSpace(imported.Language))
                {
                    _config.Language = imported.Language;
                    LocalizationService.ApplyLanguage(_config.Language);
                    OnPropertyChanged(nameof(SelectedLanguageIndex));
                }

                // Заменяем список датчиков
                ConfiguredSensors.Clear();
                foreach (var s in imported.Sensors.OrderBy(s => s.Row).ThenBy(s => s.Order))
                    ConfiguredSensors.Add(s);

                SelectedConfiguredSensor = ConfiguredSensors.FirstOrDefault();
                IntervalSlider.Value = _config.PollingIntervalMs;

                // Обновляем UI и виджет
                OnPropertyChanged(string.Empty); // полный рефреш всех свойств
                App.WidgetWindow?.ApplyConfig(_config);
                App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);

                _ = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Msg_ImportSuccessTitle"),
                    Content = string.Format(LocalizationService.GetString("Msg_ImportSuccessContent"), dialog.FileName),
                    IsPrimaryButtonEnabled = false,
                    IsSecondaryButtonEnabled = false,
                    CloseButtonText = "OK"
                }.ShowDialogAsync();
            }
            catch (Exception ex)
            {
                _ = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Msg_ImportErrorTitle"),
                    Content = string.Format(LocalizationService.GetString("Msg_ImportErrorContent"), ex.Message),
                    IsPrimaryButtonEnabled = false,
                    IsSecondaryButtonEnabled = false,
                    CloseButtonText = "OK"
                }.ShowDialogAsync();
            }
        }

        private void OnAutoStartToggled(object sender, RoutedEventArgs e)
        {
            if (_suppressAutoStartEvents) return;

            bool enable = AutoStartToggle.IsChecked == true;
            bool success = enable ? StartupTaskService.Enable() : StartupTaskService.Disable();

            if (!success)
            {
                _suppressAutoStartEvents = true;
                AutoStartToggle.IsChecked = !enable;
                _suppressAutoStartEvents = false;

                _ = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Msg_AutoStartErrorTitle"),
                    Content = LocalizationService.GetString("Msg_AutoStartErrorContent"),
                    IsPrimaryButtonEnabled = false,
                    IsSecondaryButtonEnabled = false,
                    CloseButtonText = "OK"
                }.ShowDialogAsync();
                return;
            }

            _config.RunAtStartupViaTaskScheduler = enable;
            ConfigService.Save(_config);
        }

        /// <summary>Обработчик клика по кнопке «−» для уменьшения значения числового поля на 1.</summary>
        private void OnSpinDownClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string propertyName) return;
            if (SelectedConfiguredSensor == null) return;

            switch (propertyName)
            {
                case "DecimalPlaces":
                    if (SelectedConfiguredSensor.DecimalPlaces > 0)
                        SelectedConfiguredSensor.DecimalPlaces--;
                    break;
                case "MarginLeft":
                    if (SelectedConfiguredSensor.MarginLeft > 0)
                        SelectedConfiguredSensor.MarginLeft--;
                    break;
                case "CellWidth":
                    if (SelectedConfiguredSensor.CellWidth > 0)
                        SelectedConfiguredSensor.CellWidth--;
                    break;
            }
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        /// <summary>Обработчик клика по кнопке «+» для увеличения значения числового поля на 1.</summary>
        private void OnSpinUpClick(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement fe || fe.Tag is not string propertyName) return;
            if (SelectedConfiguredSensor == null) return;

            switch (propertyName)
            {
                case "DecimalPlaces":
                    if (SelectedConfiguredSensor.DecimalPlaces < 6)
                        SelectedConfiguredSensor.DecimalPlaces++;
                    break;
                case "MarginLeft":
                    if (SelectedConfiguredSensor.MarginLeft < 200)
                        SelectedConfiguredSensor.MarginLeft++;
                    break;
                case "CellWidth":
                    if (SelectedConfiguredSensor.CellWidth < 150)
                        SelectedConfiguredSensor.CellWidth++;
                    break;
            }
            App.WidgetWindow?.ApplyConfiguredSensors(ConfiguredSensors);
        }

        /// <summary>Обработчик изменения режима размещения виджета (панель задач / плавающий).</summary>
        private void OnPlacementModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            OnPropertyChanged(nameof(IsFloatingMode));

            // При переключении на плавающий режим с дефолтными координатами —
            // берём текущую позицию виджета, чтобы окно не прыгало в угол экрана
            if (_config.WidgetPlacementMode == "Floating" && App.WidgetWindow != null)
            {
                double currentLeft = App.WidgetWindow.Left;
                double currentTop = App.WidgetWindow.Top;
                if (!double.IsNaN(currentLeft) && !double.IsNaN(currentTop))
                {
                    // Если координаты ещё дефолтные (100, 100) — используем текущую позицию окна
                    if (Math.Abs(_config.FloatingLeft - 100) < 1 && Math.Abs(_config.FloatingTop - 100) < 1)
                    {
                        _config.FloatingLeft = currentLeft;
                        _config.FloatingTop = currentTop;
                    }
                }
            }

            App.WidgetWindow?.ApplyConfig(_config);
        }

        /// <summary>Сбросить позицию плавающего виджета в центр экрана.</summary>
        private void OnResetFloatingPositionClick(object sender, RoutedEventArgs e)
        {
            var screen = SystemParameters.WorkArea;
            _config.FloatingLeft = (screen.Width - 200) / 2 + screen.Left;
            _config.FloatingTop = (screen.Height - 40) / 2 + screen.Top;
            OnPropertyChanged(nameof(IsFloatingMode));
            App.WidgetWindow?.ApplyConfig(_config);
        }

        /// <summary>
        /// Обработчик нажатия кнопки «Поддержать»: показывает диалог с двумя способами поддержки проекта.
        /// </summary>
        private async void OnDonateClick(object sender, RoutedEventArgs e)
        {
            const string usdtAddress = "0x31D025be28B9C0b605F3E1EadBA22FAf8C2a84eB";

            // Кнопка копирования адреса USDT
            var copyButton = new Wpf.Ui.Controls.Button
            {
                Content = LocalizationService.GetString("Donate_CopyUsdt"),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary
            };
            copyButton.Click += (_, _) =>
            {
                Clipboard.SetText(usdtAddress);
                copyButton.Content = LocalizationService.GetString("Donate_Copied");
            };

            // Кнопка открытия Boosty
            var boostyButton = new Wpf.Ui.Controls.Button
            {
                Content = LocalizationService.GetString("Donate_BoostyButton"),
                Appearance = Wpf.Ui.Controls.ControlAppearance.Primary
            };
            boostyButton.Click += (_, _) =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo("https://boosty.to/applex") { UseShellExecute = true });
                }
                catch { /* игнорируем ошибки открытия браузера */ }
            };

            // Адрес USDT моноширинным шрифтом
            var addressText = new System.Windows.Controls.TextBox
            {
                Text = usdtAddress,
                IsReadOnly = true,
                FontFamily = new FontFamily("Consolas"),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                Margin = new Thickness(0, 2, 0, 8)
            };
            addressText.SelectAll();

            // Собираем содержимое диалога
            var content = new StackPanel
            {
                Margin = new Thickness(0, 4, 0, 0)
            };
            content.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = LocalizationService.GetString("Donate_Thanks"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

            // Boosty
            content.Children.Add(boostyButton);

            // Разделитель
            content.Children.Add(new System.Windows.Controls.Border
            {
                Height = 1,
                Background = (System.Windows.Media.Brush)FindResource("CardStrokeColorDefaultBrush"),
                Margin = new Thickness(0, 12, 0, 12)
            });

            // USDT (Polygon)
            content.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = LocalizationService.GetString("Donate_UsdtLabel"),
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 2)
            });
            content.Children.Add(addressText);
            content.Children.Add(copyButton);

            var messageBox = new Wpf.Ui.Controls.MessageBox
            {
                Title = LocalizationService.GetString("Donate_Title"),
                Content = content,
                Width = 460
            };
            messageBox.PrimaryButtonText = null;
            messageBox.SecondaryButtonText = null;
            messageBox.IsPrimaryButtonEnabled = false;
            messageBox.IsSecondaryButtonEnabled = false;
            messageBox.CloseButtonText = "OK";

            await messageBox.ShowDialogAsync();
        }

        /// <summary>
        /// Обработчик нажатия кнопки проверки обновлений.
        /// </summary>
        private async void OnCheckUpdatesClick(object sender, RoutedEventArgs e)
        {
            var updateService = new UpdateService();
            var updateInfo = await updateService.CheckForUpdatesAsync();

            if (updateInfo == null)
            {
                // Установлена последняя версия
                var messageBox = new Wpf.Ui.Controls.MessageBox
                {
                    Title = LocalizationService.GetString("Update_Title"),
                    Content = LocalizationService.GetString("Update_AlreadyLatest"),
                    Width = 400
                };
                messageBox.PrimaryButtonText = null;
                messageBox.SecondaryButtonText = null;
                messageBox.IsPrimaryButtonEnabled = false;
                messageBox.IsSecondaryButtonEnabled = false;
                messageBox.CloseButtonText = "OK";
                await messageBox.ShowDialogAsync();
                return;
            }

            // Есть новая версия — показываем диалог
            var content = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
            
            content.Children.Add(new System.Windows.Controls.TextBlock
            {
                Text = string.Format(LocalizationService.GetString("Update_NewVersionAvailable"), updateInfo.Version),
                FontWeight = FontWeights.SemiBold,
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 12)
            });

            if (!string.IsNullOrWhiteSpace(updateInfo.ReleaseNotes))
            {
                content.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = LocalizationService.GetString("Update_ReleaseNotes"),
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 0, 0, 4)
                });

                content.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = updateInfo.ReleaseNotes,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 0, 0, 12)
                });
            }

            // Прогресс-бар для скачивания
            var progressBar = new System.Windows.Controls.ProgressBar
            {
                Height = 4,
                IsIndeterminate = true,
                Visibility = Visibility.Collapsed,
                Margin = new Thickness(0, 8, 0, 0)
            };
            content.Children.Add(progressBar);

            var updateBox = new Wpf.Ui.Controls.MessageBox
            {
                Title = LocalizationService.GetString("Update_Title"),
                Content = content,
                Width = 500
            };

            updateBox.PrimaryButtonText = LocalizationService.GetString("Update_UpdateNow");
            updateBox.IsPrimaryButtonEnabled = true;
            updateBox.SecondaryButtonText = null;
            updateBox.IsSecondaryButtonEnabled = false;
            updateBox.CloseButtonText = LocalizationService.GetString("Update_Later");

            var result = await updateBox.ShowDialogAsync();

            if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
            {
                progressBar.Visibility = Visibility.Visible;
                progressBar.IsIndeterminate = false;

                try
                {
                    var progress = new Progress<double>(value =>
                    {
                        progressBar.Value = value * 100;
                    });

                    await updateService.DownloadAndInstallUpdateAsync(updateInfo, progress);
                }
                catch (Exception ex)
                {
                    var errorBox = new Wpf.Ui.Controls.MessageBox
                    {
                        Title = LocalizationService.GetString("Update_ErrorTitle"),
                        Content = string.Format(LocalizationService.GetString("Update_ErrorContent"), ex.Message),
                        Width = 400
                    };
                    errorBox.PrimaryButtonText = null;
                    errorBox.SecondaryButtonText = null;
                    errorBox.IsPrimaryButtonEnabled = false;
                    errorBox.IsSecondaryButtonEnabled = false;
                    errorBox.CloseButtonText = "OK";
                    await errorBox.ShowDialogAsync();
                }
            }
        }

        // ===== Приватные поля =====
        private int _dragStartIndex = -1;
        private bool _suppressAutoStartEvents;
    }
}
