using System.Collections.Generic;
using System.Windows;

namespace TaskbarHardwareMonitor.Models
{
    /// <summary>Корневой объект конфигурации, сохраняемый в config.json строго рядом с .exe.</summary>
    public class AppConfig
    {
        /// <summary>Интервал опроса датчиков в миллисекундах (допустимый диапазон 500–10000).</summary>
        public int PollingIntervalMs { get; set; } = 1000;

        /// <summary>Список датчиков, настроенных для вывода на панель задач.</summary>
        public List<SensorItem> Sensors { get; set; } = new();

        /// <summary>Правила уведомлений/алертов для произвольных датчиков.</summary>
        public List<AlertRule> Alerts { get; set; } = new();

        /// <summary>Задержка перед показом Flyout-карточки при наведении курсора, мс.</summary>
        public int FlyoutHoverDelayMs { get; set; } = 400;

        /// <summary>Добавлять приложение в автозапуск через Планировщик заданий с наивысшими правами (обход UAC).</summary>
        public bool RunAtStartupViaTaskScheduler { get; set; } = false;

        /// <summary>Принудительно прижимать виджет к левому краю панели задач (рядом с кнопкой «Пуск»).</summary>
        public bool PinToLeftEdge { get; set; } = true;

        /// <summary>Суммарный накопленный сетевой трафик (байт) с момента последнего сброса счётчика.</summary>
        public long AccumulatedNetworkBytes { get; set; } = 0;

        /// <summary>Тема оформления главного окна: "System", "Dark" или "Light".</summary>
        public string AppTheme { get; set; } = "System";

        /// <summary>Язык интерфейса: "ru" (русский) или "en" (English).</summary>
        public string Language { get; set; } = "ru";

        #region Внешний вид виджета на панели задач (шрифты, затенение, сетка)

        /// <summary>Включить полупрозрачную подложку-затенение вокруг виджета.</summary>
        public bool EnableBackground { get; set; } = true;

        /// <summary>Прозрачность подложки (от 0.0 до 1.0, по умолчанию 0.65).</summary>
        public double BackgroundOpacity { get; set; } = 0.65;

        /// <summary>Скругление углов подложки виджета (px, по умолчанию 8.0).</summary>
        public double BackgroundCornerRadius { get; set; } = 8.0;

        /// <summary>Включить аппаратный эффект размытия подложки (Acrylic / BlurBehind).</summary>
        public bool EnableAcrylicBlur { get; set; } = true;

        /// <summary>Семейство шрифта для виджета.</summary>
        public string WidgetFontFamily { get; set; } = "Segoe UI Variable Text";

        /// <summary>Размер шрифта виджета (pt, по умолчанию 12.0).</summary>
        public double WidgetFontSize { get; set; } = 12.0;

        /// <summary>Полужирное начертание шрифта.</summary>
        public bool WidgetFontBold { get; set; } = false;

        /// <summary>Прозрачность шрифта/текста виджета (от 0.0 до 1.0, по умолчанию 1.0 = 100%).</summary>
        public double WidgetFontOpacity { get; set; } = 1.0;

        /// <summary>Выравнивание текста внутри ячейки (Left, Center, Right).</summary>
        public TextAlignment CellTextAlignment { get; set; } = TextAlignment.Left;

        /// <summary>Внутренний отступ подложки по горизонтали (px, по умолчанию 10.0).</summary>
        public double PaddingHorizontal { get; set; } = 10.0;

        /// <summary>Внутренний отступ подложки по вертикали (px, по умолчанию 4.0).</summary>
        public double PaddingVertical { get; set; } = 4.0;

        /// <summary>Смещение виджета от левого края панели задач (px, по умолчанию 12.0).</summary>
        public double HorizontalOffset { get; set; } = 12.0;

        /// <summary>Интервал между строками в двухэтажном виде (px, по умолчанию 2.0).</summary>
        public double RowSpacing { get; set; } = 2.0;

        /// <summary>Интервал между колонками датчиков по умолчанию (px, по умолчанию 12.0).</summary>
        public double ColumnSpacing { get; set; } = 12.0;

        #endregion

        #region Режим размещения виджета (панель задач / плавающий)

        /// <summary>Режим размещения виджета: "Taskbar" (на панели задач) или "Floating" (плавающий на экране).</summary>
        public string WidgetPlacementMode { get; set; } = "Taskbar";

        /// <summary>Сторона панели задач для размещения виджета: "Left" (слева, у кнопки «Пуск») или "Right" (справа, у системного трея).</summary>
        public string TaskbarAlignment { get; set; } = "Left";

        /// <summary>Координата Left плавающего виджета (px, по умолчанию 100).</summary>
        public double FloatingLeft { get; set; } = 100;

        /// <summary>Координата Top плавающего виджета (px, по умолчанию 100).</summary>
        public double FloatingTop { get; set; } = 100;

        /// <summary>Закрепить позицию плавающего виджета (запретить перетаскивание мышью).</summary>
        public bool LockFloatingPosition { get; set; } = false;

        #endregion
    }
}
