using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace TaskbarHardwareMonitor.Models
{
    /// <summary>Режим визуализации одного датчика на панели задач.</summary>
    public enum SensorDisplayMode
    {
        /// <summary>Только текст, например "45°C".</summary>
        TextOnly,

        /// <summary>Текст + мини-график (спарклайн) в реальном времени.</summary>
        TextWithSparkline,

        /// <summary>Текст + компактный горизонтальный прогресс-бар.</summary>
        TextWithProgressBar
    }

    /// <summary>
    /// Настроенный пользователем датчик, выводимый в виджете на панели задач.
    /// Хранится в config.json и полностью описывает внешний вид элемента.
    /// Реализует <see cref="INotifyPropertyChanged"/>, чтобы правки в панели редактирования
    /// MainWindow мгновенно отражались в списке ConfiguredSensorsListBox без пересоздания элементов.
    /// </summary>
    public class SensorItem : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler? PropertyChanged;

        private void OnPropertyChanged([CallerMemberName] string? propertyName = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

        private string _sensorIdentifier = string.Empty;
        /// <summary>Уникальный идентификатор датчика из LibreHardwareMonitor (например "/amdcpu/0/temperature/2").</summary>
        public string SensorIdentifier
        {
            get => _sensorIdentifier;
            set { if (_sensorIdentifier == value) return; _sensorIdentifier = value; OnPropertyChanged(); }
        }

        private string _originalName = string.Empty;
        /// <summary>Системное имя датчика, как сообщает LibreHardwareMonitor (никогда не перезаписывается при смене CustomLabel).</summary>
        public string OriginalName
        {
            get => _originalName;
            set { if (_originalName == value) return; _originalName = value; OnPropertyChanged(); OnPropertyChanged(nameof(EffectiveName)); }
        }

        private string _hardwareName = string.Empty;
        /// <summary>Имя аппаратного устройства (например "AMD Ryzen 7 9700X").</summary>
        public string HardwareName
        {
            get => _hardwareName;
            set { if (_hardwareName == value) return; _hardwareName = value; OnPropertyChanged(); }
        }

        private string _customLabel = string.Empty;
        /// <summary>Кастомная короткая подпись на панели задач. Если пустая строка, выводится только значение.</summary>
        public string CustomLabel
        {
            get => _customLabel;
            set { if (_customLabel == value) return; _customLabel = value; OnPropertyChanged(); }
        }

        private string _displayName = string.Empty;
        /// <summary>Пользовательское название датчика для отображения во Flyout и списке. Если пустое — используется очищенное OriginalName.</summary>
        public string DisplayName
        {
            get => _displayName;
            set { if (_displayName == value) return; _displayName = value; OnPropertyChanged(); OnPropertyChanged(nameof(EffectiveName)); }
        }

        /// <summary>Эффективное имя датчика для отображения: если задан DisplayName — возвращает его, иначе — очищенное OriginalName (без префикса оборудования).</summary>
        public string EffectiveName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_displayName))
                    return _displayName;
                return ShortenSensorName(_originalName);
            }
        }

        /// <summary>
        /// Сокращает техническое имя датчика, убирая длинные префиксы оборудования до слэша.
        /// Например: "AMD Ryzen 7 9700X / Temperature" → "Temperature",
        /// "NVIDIA GeForce RTX 5070 / GPU Core" → "GPU Core".
        /// </summary>
        public static string ShortenSensorName(string originalName)
        {
            if (string.IsNullOrWhiteSpace(originalName))
                return originalName;

            // Ищем последний слэш с пробелами вокруг — это разделитель "Оборудование / Датчик"
            int slashIndex = originalName.LastIndexOf(" / ", System.StringComparison.Ordinal);
            if (slashIndex >= 0 && slashIndex < originalName.Length - 3)
            {
                return originalName.Substring(slashIndex + 3).Trim();
            }

            return originalName;
        }

        private int _order;
        /// <summary>Порядковый номер в строке вывода (управляется drag-and-drop сортировкой).</summary>
        public int Order
        {
            get => _order;
            set { if (_order == value) return; _order = value; OnPropertyChanged(); }
        }

        private int _row;
        /// <summary>Номер строки (0 — верхняя, 1 — нижняя) в компактном двухэтажном виде.</summary>
        public int Row
        {
            get => _row;
            set { if (_row == value) return; _row = value; OnPropertyChanged(); }
        }

        private SensorDisplayMode _displayMode = SensorDisplayMode.TextOnly;
        public SensorDisplayMode DisplayMode
        {
            get => _displayMode;
            set { if (_displayMode == value) return; _displayMode = value; OnPropertyChanged(); }
        }

        private string _unit = string.Empty;
        /// <summary>Единица измерения, выводимая после значения ("°C", "%", "МБ/с" и т.д.).</summary>
        public string Unit
        {
            get => _unit;
            set { if (_unit == value) return; _unit = value; OnPropertyChanged(); }
        }

        private bool _autoScaleUnits = true;
        /// <summary>Автоматически масштабировать единицы измерения (МГц -> ГГц, КБ/с -> МБ/с, МБ -> ГБ).</summary>
        public bool AutoScaleUnits
        {
            get => _autoScaleUnits;
            set { if (_autoScaleUnits == value) return; _autoScaleUnits = value; OnPropertyChanged(); }
        }

        private int _decimalPlaces = 1;
        /// <summary>Количество знаков после запятой.</summary>
        public int DecimalPlaces
        {
            get => _decimalPlaces;
            set { if (_decimalPlaces == value) return; _decimalPlaces = value; OnPropertyChanged(); }
        }

        private double _marginLeft = 6;
        /// <summary>Отступ в пикселях слева от предыдущего элемента в строке.</summary>
        public double MarginLeft
        {
            get => _marginLeft;
            set { if (_marginLeft.Equals(value)) return; _marginLeft = value; OnPropertyChanged(); }
        }

        private double _cellWidth = 0;
        /// <summary>
        /// Ширина ячейки датчика в пикселях: 0 = Автоматическая ширина по содержимому (с Tabular-цифрами),
        /// > 0 = фиксированная ширина столбца (например 52px для ватт/температуры, 76px для частоты/сети).
        /// </summary>
        public double CellWidth
        {
            get => _cellWidth;
            set { if (_cellWidth.Equals(value)) return; _cellWidth = value; OnPropertyChanged(); }
        }

        private double _warningThreshold = double.MaxValue;
        /// <summary>Порог, после превышения которого текст подсвечивается предупреждающим (оранжевым) цветом.</summary>
        public double WarningThreshold
        {
            get => _warningThreshold;
            set { if (_warningThreshold.Equals(value)) return; _warningThreshold = value; OnPropertyChanged(); }
        }

        private double _criticalThreshold = double.MaxValue;
        /// <summary>Порог критического значения — подсветка красным.</summary>
        public double CriticalThreshold
        {
            get => _criticalThreshold;
            set { if (_criticalThreshold.Equals(value)) return; _criticalThreshold = value; OnPropertyChanged(); }
        }

        private string _textColorHex = string.Empty;
        /// <summary>
        /// Индивидуальный HEX-цвет текста датчика на панели задач (например "#38BDF8").
        /// Пустая строка означает автоматический цвет в зависимости от темы панели задач.
        /// </summary>
        public string TextColorHex
        {
            get => _textColorHex;
            set { if (_textColorHex == value) return; _textColorHex = value; OnPropertyChanged(); }
        }

        private bool _useIcon;
        /// <summary>
        /// Показывать векторную иконку (глиф из Segoe Fluent Icons / Segoe MDL2 Assets) вместо текстовой подписи CustomLabel.
        /// </summary>
        public bool UseIcon
        {
            get => _useIcon;
            set
            {
                if (_useIcon == value) return;
                _useIcon = value;
                OnPropertyChanged();

                // При первом включении UseIcon автоматически подбираем подходящий глиф, если он ещё пуст
                if (_useIcon && string.IsNullOrWhiteSpace(_iconGlyph))
                {
                    _iconGlyph = GuessDefaultGlyph();
                    OnPropertyChanged(nameof(IconGlyph));
                }
            }
        }

        private string _iconGlyph = string.Empty;
        /// <summary>
        /// Глиф из системного шрифта Segoe Fluent Icons / Segoe MDL2 Assets для отображения вместо текстовой подписи.
        /// Например: "\uE950" (CPU), "\uF211" (GPU), "\uE9CA" (термометр).
        /// </summary>
        public string IconGlyph
        {
            get => _iconGlyph;
            set { if (_iconGlyph == value) return; _iconGlyph = value; OnPropertyChanged(); }
        }

        /// <summary>
        /// Автоматически подбирает подходящий глиф по типу и имени датчика,
        /// анализируя SensorIdentifier, HardwareName и OriginalName.
        /// </summary>
        private string GuessDefaultGlyph()
        {
            string id = (SensorIdentifier ?? string.Empty).ToLowerInvariant();
            string hw = (HardwareName ?? string.Empty).ToLowerInvariant();
            string name = (OriginalName ?? string.Empty).ToLowerInvariant();
            string combined = $"{id} {hw} {name}";

            // Сеть: Скачивание / Download
            if (combined.Contains("download") || combined.Contains("скачивание") ||
                (id.Contains("throughput") && combined.Contains("down")))
                return "\uE896";

            // Сеть: Отдача / Upload
            if (combined.Contains("upload") || combined.Contains("отдача") ||
                (id.Contains("throughput") && combined.Contains("up")))
                return "\uE898";

            // Видеокарта (GPU)
            if (combined.Contains("gpu") || hw.Contains("nvidia") || hw.Contains("geforce") ||
                hw.Contains("radeon") || hw.Contains("amd") && combined.Contains("gpu"))
                return "\uF211";

            // Оперативная память (RAM)
            if (combined.Contains("ram") || combined.Contains("memory") || combined.Contains("память") ||
                combined.Contains("озу") || combined.Contains("занято") && hw.Contains("memory"))
                return "\uE964";

            // Диск / Накопитель
            if (combined.Contains("disk") || combined.Contains("drive") || combined.Contains("диск") ||
                combined.Contains("накопитель") || id.Contains("hdd") || id.Contains("ssd") ||
                id.Contains("nvme"))
                return "\uEDA2";

            // Вентилятор / Обороты
            if (combined.Contains("fan") || combined.Contains("вентилятор") || id.Contains("fan"))
                return "\uE945";

            // Температура
            if (combined.Contains("temperature") || combined.Contains("температур") || id.Contains("temperature"))
                return "\uE9CA";

            // Процессор (CPU)
            if (combined.Contains("cpu") || hw.Contains("ryzen") || hw.Contains("intel") ||
                hw.Contains("core") && !combined.Contains("gpu") || id.Contains("cpu"))
                return "\uE950";

            // Питание / Частота (по умолчанию — молния/частота)
            if (combined.Contains("power") || combined.Contains("питан") || combined.Contains("power") ||
                combined.Contains("clock") || combined.Contains("частот") || id.Contains("power") || id.Contains("clock"))
                return "\uE945";

            // По умолчанию — чип CPU
            return "\uE950";
        }

        /// <summary>
        /// Кольцевой буфер последних 60 значений для спарклайна и графика истории во Flyout.
        /// Не сериализуется в config.json — это чисто рантайм-состояние.
        /// </summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public Queue<double> History { get; } = new Queue<double>(64);
    }
}
