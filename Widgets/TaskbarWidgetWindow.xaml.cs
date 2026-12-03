using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using System.Threading.Tasks;
using TaskbarHardwareMonitor.Models;
using TaskbarHardwareMonitor.Native;
using TaskbarHardwareMonitor.Services;

namespace TaskbarHardwareMonitor.Widgets
{
    /// <summary>
    /// Окно виджета с поддержкой двух режимов размещения:
    /// 1. «Taskbar» — нативное встраивание внутрь панели задач через Win32 SetParent.
    ///    Виджет становится физически дочерним окном Shell_TrayWnd и никогда
    ///    не перекрывается при нажатии на «Пуск» или клике по трею.
    /// 2. «Floating» — плавающее Topmost-окно с перетаскиванием и удержанием
    ///    Z-порядка через WinEvent-хук + таймер (страховка от подъёма панели задач).
    ///
    /// При переключении режима окно на лету привязывается/отвязывается от панели задач:
    ///   Taskbar  → SetParent(hwnd, taskbarHwnd), стиль WS_CHILD, координаты локальные.
    ///   Floating → SetParent(hwnd, IntPtr.Zero), стиль WS_POPUP, Topmost = true.
    ///
    /// FlyoutWindow всегда открывается как отдельное Topmost-окно; в режиме Taskbar
    /// экранные координаты виджета считываются через Win32 GetWindowRect с переводом в DIP.
    /// </summary>
    public partial class TaskbarWidgetWindow : Window
    {
        #region Win32 API — P/Invoke и константы

        /// <summary>Делегат callback для SetWinEventHook.</summary>
        private delegate void WinEventDelegate(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        /// <summary>Устанавливает хук на события доступности (в т.ч. смену foreground-окна).</summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWinEventHook(
            uint eventMin, uint eventMax, IntPtr hmodWinEventProc,
            WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        /// <summary>Освобождает ранее установленный WinEvent-хук.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        /// <summary>Изменяет размер, положение или Z-order окна.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(
            IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        /// <summary>Делает указанное окно дочерним по отношению к hWndNewParent (или отвязывает, если IntPtr.Zero).</summary>
        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetParent(IntPtr hWndChild, IntPtr hWndNewParent);

        /// <summary>Изменяет атрибут стиля окна (64-битная версия, EntryPoint = SetWindowLongPtrW).</summary>
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        /// <summary>Возвращает атрибут стиля окна (64-битная версия, EntryPoint = GetWindowLongPtrW).</summary>
        [DllImport("user32.dll", SetLastError = true, EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        /// <summary>Возвращает экранные координаты курсора в физических пикселях.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        /// <summary>Возвращает экранный прямоугольник окна в физических пикселях.</summary>
        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        // --- Константы Win32 ---

        /// <summary>EVENT_SYSTEM_FOREGROUND — смена активного (foreground) окна.</summary>
        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;

        /// <summary>WINEVENT_OUTOFCONTEXT — callback вызывается из очереди сообщений (без injected DLL).</summary>
        private const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        /// <summary>HWND_TOPMOST — вставить окно поверх всех не-Topmost и Topmost-окон.</summary>
        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);

        /// <summary>Флаги SetWindowPos.</summary>
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_FRAMECHANGED = 0x0020;

        /// <summary>Индекс стиля окна в массиве extra window bytes.</summary>
        private const int GWL_STYLE = -16;

        /// <summary>WS_POPUP — top-level окно без рамки (используется в Floating-режиме).</summary>
        private const long WS_POPUP = 0x80000000L;

        /// <summary>WS_CHILD — дочернее окно внутри родителя (используется в Taskbar-режиме).</summary>
        private const long WS_CHILD = 0x40000000L;

        /// <summary>WS_VISIBLE — окно видимо на экране.</summary>
        private const long WS_VISIBLE = 0x10000000L;

        #endregion

        #region Win32 структуры

        /// <summary>Точка в экранных координатах (физические пиксели).</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        /// <summary>Прямоугольник в экранных координатах (физические пиксели).</summary>
        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        #endregion

        #region Поля

        private AppConfig _config;
        private readonly TaskbarThemeWatcherService _themeWatcher;
        private readonly ObservableCollection<SensorItem> _topRow = new();
        private readonly ObservableCollection<SensorItem> _bottomRow = new();
        private readonly ProcessRankingService? _processRankingService;

        /// <summary>Событие вызывается после перетаскивания плавающего виджета для автосохранения позиции.</summary>
        public event Action? PositionChanged;

        public static readonly DependencyProperty CellHorizontalAlignmentProperty = DependencyProperty.Register(
            nameof(CellHorizontalAlignment), typeof(HorizontalAlignment), typeof(TaskbarWidgetWindow),
            new PropertyMetadata(HorizontalAlignment.Left));

        public HorizontalAlignment CellHorizontalAlignment
        {
            get => (HorizontalAlignment)GetValue(CellHorizontalAlignmentProperty);
            set => SetValue(CellHorizontalAlignmentProperty, value);
        }

        private readonly DispatcherTimer _topmostTimer;
        
        /// <summary>Таймер проверки позиции курсора (раз в 150 мс) для надёжного обнаружения hover.</summary>
        private DispatcherTimer? _hoverCheckTimer;
        
        private FlyoutWindow? _flyout;
        private List<SensorItem> _allSensors = new();
        private bool _isDragging;

        /// <summary>true, если окно сейчас привязано как дочернее к Shell_TrayWnd через SetParent.</summary>
        private bool _isAttachedToTaskbar;

        /// <summary>Время, когда курсор вошёл в прямоугольник виджета (для задержки 250 мс перед открытием).</summary>
        private DateTime? _hoverStartTime;
        
        /// <summary>Время, когда курсор покинул прямоугольник виджета и flyout (для задержки 300 мс перед закрытием).</summary>
        private DateTime? _leaveStartTime;
        
        /// <summary>true, если FlyoutWindow сейчас открыт.</summary>
        private bool _isFlyoutOpen;

        #endregion

        #region WinEvent-хук для мгновенного восстановления Topmost (только для Floating-режима)

        /// <summary>Хэндл WinEvent-хука (SetWinEventHook). Освобождается при закрытии окна.</summary>
        private IntPtr _winEventHookHandle = IntPtr.Zero;

        /// <summary>
        /// Делегат callback для WinEvent-хука. Хранится в поле, чтобы GC не собрал его
        /// (иначе SetWinEventHook упадёт с AccessViolation).
        /// </summary>
        private WinEventDelegate? _winEventCallback;

        /// <summary>
        /// Устанавливает хук на EVENT_SYSTEM_FOREGROUND для мгновенного восстановления
        /// Z-order виджета при любом переключении фокуса (в т.ч. клике по панели задач).
        /// Используется только в Floating-режиме; в Taskbar-режиме не нужен, потому что
        /// виджет физически является частью панели задач.
        /// </summary>
        private void InstallForegroundHook()
        {
            var helper = new WindowInteropHelper(this);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero) return;

            // Сохраняем делегат в поле, чтобы GC не собрал его
            _winEventCallback = OnForegroundWindowChanged;

            // Хук на все потоки текущего процесса (idProcess = 0, idThread = 0)
            _winEventHookHandle = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventCallback,
                0, 0, WINEVENT_OUTOFCONTEXT);
        }

        /// <summary>
        /// Callback WinEvent-хука: вызывается при каждом переключении foreground-окна.
        /// Мгновенно возвращает виджет поверх панели задач через SetWindowPos(HWND_TOPMOST).
        /// Запускает серию подъёмов для перебития анимации меню «Пуск» Windows 11.
        /// </summary>
        private void OnForegroundWindowChanged(
            IntPtr hWinEventHook, uint eventType, IntPtr hwnd,
            int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            // Не вызываем SetWindowPos для самого себя (бесконечный цикл)
            var helper = new WindowInteropHelper(this);
            IntPtr widgetHwnd = helper.Handle;
            if (widgetHwnd == IntPtr.Zero || hwnd == widgetHwnd) return;

            // Немедленный подъём (0 мс)
            EnsureTopmostViaSetWindowPos(widgetHwnd);

            // Серия асинхронных подъёмов для перебития анимации меню «Пуск» Windows 11
            ScheduleTopmostBurst(widgetHwnd);
        }

        /// <summary>
        /// Запускает серию асинхронных подъёмов окна поверх всех окон через 60 мс и 160 мс
        /// после немедленного подъёма, чтобы гарантированно перебить анимацию открытия
        /// меню «Пуск» Windows 11 (система поднимает панель задач с задержкой).
        /// </summary>
        private async void ScheduleTopmostBurst(IntPtr hwnd)
        {
            try
            {
                // Второй подъём через 60 мс
                await Task.Delay(60);
                Dispatcher.InvokeAsync(() => EnsureTopmostViaSetWindowPos(hwnd));

                // Третий подъём через 160 мс (100 мс после второго)
                await Task.Delay(100);
                Dispatcher.InvokeAsync(() => EnsureTopmostViaSetWindowPos(hwnd));
            }
            catch
            {
                // Игнорируем — окно могло быть уже закрыто
            }
        }

        /// <summary>
        /// Вызывает SetWindowPos с HWND_TOPMOST для указанного HWND.
        /// Не меняет позицию, размер и не активирует окно.
        /// </summary>
        private static void EnsureTopmostViaSetWindowPos(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
            catch
            {
                // Игнорируем ошибки — окно могло быть уже закрыто
            }
        }

        /// <summary>Освобождает WinEvent-хук при закрытии окна или переключении в Taskbar-режим.</summary>
        private void UninstallForegroundHook()
        {
            if (_winEventHookHandle != IntPtr.Zero)
            {
                UnhookWinEvent(_winEventHookHandle);
                _winEventHookHandle = IntPtr.Zero;
            }
            _winEventCallback = null;
        }

        #endregion

        #region Встраивание в панель задач (SetParent) и отвязка от неё

        /// <summary>
        /// Проверяет текущий режим размещения (_config.WidgetPlacementMode) и при необходимости
        /// привязывает или отвязывает окно от панели задач. Вызывается при каждом пересчёте позиции
        /// и при применении новой конфигурации.
        /// </summary>
        private void EnsureCorrectParent()
        {
            var helper = new WindowInteropHelper(this);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero) return;

            bool shouldBeAttached = _config.WidgetPlacementMode == "Taskbar";

            if (shouldBeAttached && !_isAttachedToTaskbar)
                AttachToTaskbar(hwnd);
            else if (!shouldBeAttached && _isAttachedToTaskbar)
                DetachFromTaskbar(hwnd);
        }

        /// <summary>
        /// Привязывает окно виджета как дочернее к панели задач (Shell_TrayWnd) через SetParent.
        /// <para>
        /// Шаги:
        /// 1. Находит дескриптор панели задач через FindWindow("Shell_TrayWnd", null).
        /// 2. Вызывает SetParent(hwnd, taskbarHwnd) — окно становится физически частью панели задач.
        /// 3. Меняет стиль окна: убирает WS_POPUP, добавляет WS_CHILD | WS_VISIBLE через SetWindowLongPtr.
        /// 4. Вызывает SetWindowPos с SWP_FRAMECHANGED для пересчёта non-client area.
        /// 5. Останавливает таймер Topmost и WinEvent-хук (не нужны — виджет часть панели задач).
        /// 6. Позиционирует окно в локальных координатах панели задач.
        /// </para>
        /// <para>
        /// После этого виджет никогда не перекрывается при нажатии на «Пуск» или клике по трею,
        /// потому что система не может перекрыть собственную часть панели задач.
        /// </para>
        /// </summary>
        private void AttachToTaskbar(IntPtr hwnd)
        {
            IntPtr taskbarHwnd = Win32Interop.FindTaskbarWindow();
            if (taskbarHwnd == IntPtr.Zero) return; // Панель задач не найдена — остаёмся в Floating

            // Делаем окно дочерним по отношению к панели задач
            SetParent(hwnd, taskbarHwnd);

            // Меняем стиль: убираем WS_POPUP, добавляет WS_CHILD | WS_VISIBLE
            IntPtr stylePtr = GetWindowLongPtr(hwnd, GWL_STYLE);
            long style = stylePtr.ToInt64();
            style = (style & ~WS_POPUP) | WS_CHILD | WS_VISIBLE;
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

            // Принудительно пересчитываем non-client area после смены стиля
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOZORDER | SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_NOACTIVATE);

            _isAttachedToTaskbar = true;

            // Topmost не имеет эффекта для дочерних окон — сбрасываем
            Topmost = false;

            // Останавливаем таймер и хук — они нужны только для Floating-режима
            _topmostTimer.Stop();
            UninstallForegroundHook();

            // Позиционируем внутри панели задач в локальных координатах
            PositionChildInTaskbar(hwnd);
        }

        /// <summary>
        /// Отвязывает окно от панели задач (SetParent → IntPtr.Zero), возвращает стиль WS_POPUP,
        /// восстанавливает Topmost = true, запускает таймер и WinEvent-хук для удержания Z-порядка.
        /// <para>
        /// Шаги:
        /// 1. Вызывает SetParent(hwnd, IntPtr.Zero) — окно снова становится top-level.
        /// 2. Меняет стиль: убирает WS_CHILD, добавляет WS_POPUP | WS_VISIBLE.
        /// 3. Вызывает SetWindowPos с SWP_FRAMECHANGED.
        /// 4. Восстанавливает Topmost = true, запускает таймер и WinEvent-хук.
        /// 5. Позиционирует окно по сохранённым координатам FloatingLeft / FloatingTop.
        /// </para>
        /// </summary>
        private void DetachFromTaskbar(IntPtr hwnd)
        {
            // Отвязываем от панели задач → окно становится top-level
            SetParent(hwnd, IntPtr.Zero);

            // Меняем стиль: убираем WS_CHILD, добавляет WS_POPUP | WS_VISIBLE
            IntPtr stylePtr = GetWindowLongPtr(hwnd, GWL_STYLE);
            long style = stylePtr.ToInt64();
            style = (style & ~WS_CHILD) | WS_POPUP | WS_VISIBLE;
            SetWindowLongPtr(hwnd, GWL_STYLE, new IntPtr(style));

            // Принудительно пересчитываем frame после смены стиля
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                SWP_NOZORDER | SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED | SWP_NOACTIVATE);

            _isAttachedToTaskbar = false;

            // Восстанавливаем Topmost-поведение
            Topmost = true;

            // Запускаем таймер и хук для удержания Z-порядка поверх панели задач
            _topmostTimer.Start();
            InstallForegroundHook();

            // Поднимаем окно сразу
            EnsureTopmostViaSetWindowPos(hwnd);
        }

        /// <summary>
        /// Позиционирует дочернее окно внутри панели задач в локальных координатах Shell_TrayWnd.
        /// <para>
        /// Если TaskbarAlignment == "Left": Left = HorizontalOffset (от левого края панели задач).
        /// Если TaskbarAlignment == "Right": Left = taskbarWidth − widgetWidth − HorizontalOffset
        /// (от правого края панели задач влево, чтобы виджет стоял у системного трея).
        /// Top = (taskbarHeight − ActualHeight) / 2 (вертикальное центрирование).
        /// Все вычисления в физических пикселях, потому что SetWindowPos для child window
        /// работает в координатах клиента родителя (физические пиксели).
        /// </para>
        /// </summary>
        private void PositionChildInTaskbar(IntPtr hwnd)
        {
            if (!_config.PinToLeftEdge) return;
            if (!Win32Interop.TryGetTaskbarRect(out Win32Interop.RECT taskbarRect)) return;

            // Не позиционируем, если размер ещё не рассчитан (будет вызвано повторно из SizeChanged)
            if (ActualWidth <= 0 || ActualHeight <= 0) return;

            var source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            // Размеры панели задач и виджета в физических пикселях
            int taskbarWidthPx = taskbarRect.Right - taskbarRect.Left;
            int taskbarHeightPx = taskbarRect.Bottom - taskbarRect.Top;
            int widgetWidthPx = Math.Max(1, (int)(ActualWidth * dpiX));
            int widgetHeightPx = Math.Max(1, (int)(ActualHeight * dpiY));

            // Локальные координаты внутри панели задач
            int xOffsetPx;
            if (_config.TaskbarAlignment == "Right")
            {
                // От правого края панели задач влево: taskbarWidth - widgetWidth - offset
                xOffsetPx = taskbarWidthPx - widgetWidthPx - (int)(_config.HorizontalOffset * dpiX);
            }
            else
            {
                // От левого края панели задач вправо
                xOffsetPx = (int)(_config.HorizontalOffset * dpiX);
            }
            int yOffsetPx = Math.Max(0, (taskbarHeightPx - widgetHeightPx) / 2);

            SetWindowPos(hwnd, IntPtr.Zero, xOffsetPx, yOffsetPx, widgetWidthPx, widgetHeightPx,
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        /// <summary>
        /// Перегрузка PositionChildInTaskbar для вызова из обработчиков, где HWND ещё не получен.
        /// </summary>
        private void PositionChildInTaskbar()
        {
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
                PositionChildInTaskbar(helper.Handle);
        }

        #endregion

        #region Конструктор и инициализация

        public TaskbarWidgetWindow(AppConfig config, ProcessRankingService? processRankingService = null)
        {
            InitializeComponent();
            _config = config;
            _processRankingService = processRankingService;

            TopRowItemsControl.ItemsSource = _topRow;
            BottomRowItemsControl.ItemsSource = _bottomRow;

            _themeWatcher = new TaskbarThemeWatcherService();
            _themeWatcher.ThemeChanged += OnTaskbarThemeChanged;

            // Таймер удержания Z-порядка Topmost над панелью задач раз в 150 мс.
            // Запускается только в Floating-режиме; в Taskbar-режиме виджет физически
            // часть панели задач и не нуждается в удержании Z-порядка.
            _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _topmostTimer.Tick += (_, _) =>
            {
                if (_isAttachedToTaskbar) return; // В Taskbar-режиме не нужен
                var helper = new WindowInteropHelper(this);
                if (helper.Handle != IntPtr.Zero)
                    EnsureTopmostViaSetWindowPos(helper.Handle);
            };

            // Таймер проверки позиции курсора (раз в 150 мс) для надёжного обнаружения hover.
            // Работает в обоих режимах (Taskbar и Floating), не полагается на WPF MouseEnter/MouseLeave,
            // которые могут не срабатывать для WS_CHILD-окон в некоторых сборках Windows 11.
            _hoverCheckTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _hoverCheckTimer.Tick += HoverCheckTimer_Tick;

            SourceInitialized += OnSourceInitialized;
            Closed += (_, _) =>
            {
                _topmostTimer.Stop();
                _hoverCheckTimer?.Stop();
                _themeWatcher.Dispose();
                UninstallForegroundHook();
            };

            SystemParameters.StaticPropertyChanged += (_, _) =>
            {
                if (_config.WidgetPlacementMode == "Taskbar")
                    PositionNearStartButton();
            };

            // Подписка на перетаскивание для плавающего режима
            MouseLeftButtonDown += OnMouseLeftButtonDown;
            MouseLeftButtonUp += OnMouseLeftButtonUp;
        }

        private void OnSourceInitialized(object? sender, EventArgs e)
        {
            ApplyVisualConfig();

            SizeChanged += (_, _) =>
            {
                if (_config.WidgetPlacementMode == "Taskbar")
                    PositionNearStartButton();
            };

            // Привязываем к панели задач или оставляем top-level в зависимости от режима
            EnsureCorrectParent();

            if (_isAttachedToTaskbar)
            {
                // Taskbar-режим: виджет уже позиционирован в AttachToTaskbar → PositionChildInTaskbar.
                // Topmost, хук и таймер не нужны — виджет физически часть панели задач.
            }
            else
            {
                // Floating-режим: Topmost + хук + таймер для удержания Z-порядка
                Topmost = true;
                InstallForegroundHook();
                _topmostTimer.Start();
                PositionFloating();
            }

            // Запускаем таймер проверки позиции курсора (работает в обоих режимах)
            _hoverCheckTimer?.Start();
        }

        #endregion

        #region Позиционирование

        /// <summary>Позиционирует виджет согласно текущему режиму размещения.</summary>
        private void PositionWidget()
        {
            EnsureCorrectParent();

            if (_config.WidgetPlacementMode == "Floating")
            {
                PositionFloating();
            }
            else if (_isAttachedToTaskbar)
            {
                PositionChildInTaskbar();
            }
            else
            {
                // Fallback: режим Taskbar, но панель задач не найдена — позиционируем как Topmost
                PositionNearStartButton();
            }
        }

        /// <summary>
        /// Позиционирует виджет в режиме «На панели задач» (fallback без SetParent).
        /// Если окно привязано к панели задач (SetParent), использует локальные координаты
        /// через PositionChildInTaskbar. Иначе — экранные координаты (Topmost-окно).
        /// Учитывает TaskbarAlignment: Left (от левого края) или Right (от правого края).
        /// </summary>
        public void PositionNearStartButton()
        {
            if (_isAttachedToTaskbar)
            {
                PositionChildInTaskbar();
                return;
            }

            // Fallback: панель задач не найдена или режим ещё не переключился
            if (!_config.PinToLeftEdge) return;
            if (!Win32Interop.TryGetTaskbarRect(out Win32Interop.RECT rect)) return;

            var source = PresentationSource.FromVisual(this);
            double dpiX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
            double dpiY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

            double taskbarLeft = rect.Left / dpiX;
            double taskbarTop = rect.Top / dpiY;
            double taskbarHeight = (rect.Bottom - rect.Top) / dpiY;
            double taskbarWidth = (rect.Right - rect.Left) / dpiX;

            if (_config.TaskbarAlignment == "Right")
            {
                // От правого края панели задач влево
                Left = taskbarLeft + taskbarWidth - ActualWidth - _config.HorizontalOffset;
            }
            else
            {
                // От левого края панели задач вправо
                Left = taskbarLeft + _config.HorizontalOffset;
            }
            Top = taskbarTop + Math.Max(0, (taskbarHeight - ActualHeight) / 2);
            Topmost = true;

            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
                EnsureTopmostViaSetWindowPos(helper.Handle);
        }

        /// <summary>Размещает плавающий виджет по сохранённым координатам с проверкой границ экрана.</summary>
        private void PositionFloating()
        {
            // ВСЕГДА используем сохранённые координаты FloatingLeft/FloatingTop,
            // никогда не применяем расчёт координат панели задач.
            // Это гарантирует, что виджет не перескакивает при включении «Закрепить позицию».
            double left = _config.FloatingLeft;
            double top = _config.FloatingTop;

            // Проверка границ виртуального экрана (все мониторы)
            double virtualWidth = SystemParameters.VirtualScreenWidth;
            double virtualHeight = SystemParameters.VirtualScreenHeight;
            double virtualLeft = SystemParameters.VirtualScreenLeft;
            double virtualTop = SystemParameters.VirtualScreenTop;

            // Если координаты уводят окно за пределы всех экранов, возвращаем в рабочую область
            if (left < virtualLeft - ActualWidth + 20 || left > virtualLeft + virtualWidth - 20)
                left = (virtualLeft + virtualLeft + virtualWidth - ActualWidth) / 2;
            if (top < virtualTop - ActualHeight + 20 || top > virtualTop + virtualHeight - 20)
                top = (virtualTop + virtualTop + virtualHeight - ActualHeight) / 2;

            Left = left;
            Top = top;
            Topmost = true;

            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
                EnsureTopmostViaSetWindowPos(helper.Handle);
        }

        #endregion

        #region Применение конфигурации и визуальных настроек

        /// <summary>Применяет настройки шрифта, подложки, Acrylic Blur и отступов из конфигурации.</summary>
        public void ApplyVisualConfig()
        {
            // Шрифт
            try
            {
                if (!string.IsNullOrWhiteSpace(_config.WidgetFontFamily))
                    FontFamily = new FontFamily(_config.WidgetFontFamily);
            }
            catch { }

            FontSize = Math.Max(8, Math.Min(32, _config.WidgetFontSize));
            FontWeight = _config.WidgetFontBold ? FontWeights.Bold : FontWeights.Normal;

            // Скругление и внутренние отступы подложки
            WidgetBackgroundBorder.CornerRadius = new CornerRadius(Math.Max(0, _config.BackgroundCornerRadius));
            WidgetBackgroundBorder.Padding = new Thickness(
                Math.Max(0, _config.PaddingHorizontal),
                Math.Max(0, _config.PaddingVertical),
                Math.Max(0, _config.PaddingHorizontal),
                Math.Max(0, _config.PaddingVertical));

            // Выравнивание внутри ячеек
            CellHorizontalAlignment = _config.CellTextAlignment switch
            {
                TextAlignment.Center => HorizontalAlignment.Center,
                TextAlignment.Right => HorizontalAlignment.Right,
                _ => HorizontalAlignment.Left
            };

            // Межстрочный интервал
            BottomRowItemsControl.Margin = new Thickness(0, Math.Max(0, _config.RowSpacing), 0, 0);

            // Видимость строк: скрываем пустую строку, если в ней нет датчиков
            TopRowItemsControl.Visibility = _topRow.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            BottomRowItemsControl.Visibility = _bottomRow.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

            // Цвета и прозрачность подложки и шрифта
            bool isLight = _themeWatcher.IsLightTaskbar;
            ApplyTaskbarColors(isLight);

            // Аппаратный эффект Acrylic Blur
            var helper = new WindowInteropHelper(this);
            if (helper.Handle != IntPtr.Zero)
            {
                uint blurColor = isLight ? 0x99F5F5F5 : 0x99181818;
                Win32Interop.SetAcrylicBlur(helper.Handle, _config.EnableBackground && _config.EnableAcrylicBlur, blurColor);
            }

            Dispatcher.InvokeAsync(PositionWidget, DispatcherPriority.Background);
        }

        private void ApplyTaskbarColors(bool isLightTaskbar)
        {
            // Цвет и прозрачность текста датчиков
            byte textAlpha = (byte)Math.Clamp((int)(_config.WidgetFontOpacity * 255), 0, 255);
            Color textBase = isLightTaskbar ? Colors.Black : Colors.White;
            Color finalTextColor = Color.FromArgb(textAlpha, textBase.R, textBase.G, textBase.B);

            Resources["TaskbarWidgetForeground"] = new SolidColorBrush(finalTextColor);

            if (_config.EnableBackground)
            {
                byte alpha = (byte)Math.Clamp((int)(_config.BackgroundOpacity * 255), 0, 255);
                Color bgColor = isLightTaskbar
                    ? Color.FromArgb(alpha, 245, 245, 245)
                    : Color.FromArgb(alpha, 24, 24, 24);

                byte borderAlpha = (byte)Math.Clamp((int)(_config.BackgroundOpacity * 120), 0, 255);
                Color borderColor = isLightTaskbar
                    ? Color.FromArgb(borderAlpha, 0, 0, 0)
                    : Color.FromArgb(borderAlpha, 255, 255, 255);

                WidgetBackgroundBorder.Background = new SolidColorBrush(bgColor);
                WidgetBackgroundBorder.BorderBrush = new SolidColorBrush(borderColor);
            }
            else
            {
                WidgetBackgroundBorder.Background = Brushes.Transparent;
                WidgetBackgroundBorder.BorderBrush = Brushes.Transparent;
            }
        }

        public void ApplyConfiguredSensors(IEnumerable<SensorItem> sensors)
        {
            _allSensors = sensors.OrderBy(s => s.Order).ToList();

            _topRow.Clear();
            _bottomRow.Clear();
            foreach (SensorItem s in _allSensors)
            {
                if (s.Row == 0) _topRow.Add(s); else _bottomRow.Add(s);
            }

            ApplyVisualConfig();
        }

        public void ApplyConfig(AppConfig config)
        {
            _config = config;
            ApplyVisualConfig();
            PositionWidget();
        }

        #endregion

        #region Перетаскивание (только Floating-режим)

        /// <summary>Обработчик нажатия левой кнопки мыши — начало перетаскивания плавающего виджета.</summary>
        private void OnMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_config.WidgetPlacementMode != "Floating") return;
            if (_config.LockFloatingPosition) return;

            _isDragging = true;
            DragMove();
            // DragMove() блокирует выполнение до отпускания кнопки мыши.
            // После возврата — сразу сохраняем актуальные координаты.
            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                _config.FloatingLeft = Left;
                _config.FloatingTop = Top;
                PositionChanged?.Invoke();
                // Сразу сохраняем конфиг на диск, чтобы позиция не потерялась
                ConfigService.Save(_config);
            }
            _isDragging = false;
        }

        /// <summary>Обработчик отпускания левой кнопки мыши (резервный, если DragMove не сработал).</summary>
        private void OnMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isDragging) return;
            _isDragging = false;

            if (!double.IsNaN(Left) && !double.IsNaN(Top))
            {
                _config.FloatingLeft = Left;
                _config.FloatingTop = Top;
                PositionChanged?.Invoke();
            }
        }

        #endregion

        #region Обновление значений датчиков

        public void RefreshValues(IReadOnlyDictionary<string, double> valuesByIdentifier)
        {
            foreach (SensorItem item in _allSensors)
            {
                if (!valuesByIdentifier.TryGetValue(item.SensorIdentifier, out double value)) continue;

                if (item.History.Count >= 60) item.History.Dequeue();
                item.History.Enqueue(value);
            }

            _flyout?.RefreshHistory();
        }

        #endregion

        #region Тема панели задач

        private void OnTaskbarThemeChanged(bool isLight) => Dispatcher.Invoke(ApplyVisualConfig);

        #endregion

        #region Flyout (всплывающая карточка с подробными данными)

        /// <summary>
        /// Обработчик MouseEnter (no-op). Вся логика hover detection перенесена в HoverCheckTimer_Tick,
        /// чтобы надёжно работать даже для WS_CHILD-окон в некоторых сборках Windows 11,
        /// где Shell_TrayWnd перехватывает события мыши.
        /// </summary>
        private void OnMouseEnter(object sender, EventArgs e)
        {
            // No-op: вся логика в HoverCheckTimer_Tick
        }

        /// <summary>
        /// Обработчик MouseLeave (no-op). Вся логика hover detection перенесена в HoverCheckTimer_Tick,
        /// чтобы надёжно работать даже для WS_CHILD-окон в некоторых сборках Windows 11,
        /// где Shell_TrayWnd перехватывает события мыши.
        /// </summary>
        private void OnMouseLeave(object sender, EventArgs e)
        {
            // No-op: вся логика в HoverCheckTimer_Tick
        }

        /// <summary>
        /// Таймер проверки позиции курсора (раз в 150 мс).
        /// Использует Win32 GetCursorPos и GetWindowRect для надёжного обнаружения hover,
        /// не полагаясь на WPF MouseEnter/MouseLeave.
        /// <para>
        /// Если курсор находится внутри прямоугольника виджета дольше 250 мс — открывает FlyoutWindow.
        /// Если курсор ушёл за пределы прямоугольника виджета И за пределы FlyoutWindow — закрывает с задержкой 300 мс.
        /// </para>
        /// </summary>
        private void HoverCheckTimer_Tick(object? sender, EventArgs e)
        {
            var helper = new WindowInteropHelper(this);
            IntPtr widgetHwnd = helper.Handle;
            if (widgetHwnd == IntPtr.Zero) return;

            // Получаем позицию курсора в физических пикселях
            if (!GetCursorPos(out POINT cursor)) return;

            // Получаем прямоугольник виджета в физических пикселях
            if (!GetWindowRect(widgetHwnd, out RECT widgetRect)) return;

            // Проверяем, находится ли курсор внутри прямоугольника виджета
            bool inWidget = cursor.X >= widgetRect.Left && cursor.X <= widgetRect.Right &&
                            cursor.Y >= widgetRect.Top && cursor.Y <= widgetRect.Bottom;

            // Проверяем, находится ли курсор внутри прямоугольника FlyoutWindow (если открыт)
            bool inFlyout = false;
            if (_flyout != null && _flyout.IsVisible)
            {
                var flyoutHelper = new WindowInteropHelper(_flyout);
                IntPtr flyoutHwnd = flyoutHelper.Handle;
                if (flyoutHwnd != IntPtr.Zero && GetWindowRect(flyoutHwnd, out RECT flyoutRect))
                {
                    inFlyout = cursor.X >= flyoutRect.Left && cursor.X <= flyoutRect.Right &&
                               cursor.Y >= flyoutRect.Top && cursor.Y <= flyoutRect.Bottom;
                }
            }

            // Если курсор внутри виджета или flyout
            if (inWidget || inFlyout)
            {
                _leaveStartTime = null; // Сбрасываем таймер закрытия

                // Если курсор внутри виджета и flyout ещё не открыт
                if (inWidget && !_isFlyoutOpen)
                {
                    // Запоминаем время входа курсора в виджет
                    if (_hoverStartTime == null)
                        _hoverStartTime = DateTime.UtcNow;

                    // Если курсор внутри виджета дольше 250 мс — открываем flyout
                    if ((DateTime.UtcNow - _hoverStartTime.Value).TotalMilliseconds >= 250)
                    {
                        ShowFlyout();
                        _isFlyoutOpen = true;
                    }
                }
            }
            else
            {
                // Курсор ушёл за пределы виджета и flyout
                _hoverStartTime = null; // Сбрасываем таймер открытия

                // Если flyout открыт — запускаем таймер закрытия
                if (_isFlyoutOpen)
                {
                    if (_leaveStartTime == null)
                        _leaveStartTime = DateTime.UtcNow;

                    // Если курсор вне виджета и flyout дольше 300 мс — закрываем flyout
                    if ((DateTime.UtcNow - _leaveStartTime.Value).TotalMilliseconds >= 300)
                    {
                        _flyout?.BeginHide();
                        _isFlyoutOpen = false;
                        _leaveStartTime = null;
                    }
                }
            }
        }

        /// <summary>
        /// Создаёт FlyoutWindow (если ещё не создан) и показывает его с анимацией.
        /// Позиция вычисляется в зависимости от режима размещения (Taskbar или Floating).
        /// </summary>
        private void ShowFlyout()
        {
            if (_flyout == null)
            {
                _flyout = new FlyoutWindow(_allSensors, _processRankingService);
                _flyout.PositionNeedsUpdate += (_, _) => RepositionFlyout();
            }

            // Принудительно измеряем реальный размер карточки
            _flyout.UpdateLayout();
            double popupHeight = _flyout.ActualHeight > 0 ? _flyout.ActualHeight : _flyout.DesiredSize.Height;

            if (_config.WidgetPlacementMode == "Floating")
            {
                PositionFlyoutForFloating(popupHeight);
            }
            else
            {
                PositionFlyoutForTaskbar(popupHeight);
            }
            _flyout.ShowAnimated();
        }

        /// <summary>
        /// Позиционирует Flyout для режима «На панели задач» — строго над виджетом.
        /// Использует Win32 GetWindowRect для получения экранных координат виджета в физических пикселях,
        /// затем переводит их в DIP (логические единицы WPF) с учётом DPI текущего монитора.
        /// Получает WorkingArea текущего монитора через System.Windows.Forms.Screen.FromHandle
        /// и размещает Flyout строго внутри WorkingArea с защитой от выхода за края экрана.
        /// </summary>
        private void PositionFlyoutForTaskbar(double popupHeight)
        {
            if (_flyout == null) return;

            var helper = new WindowInteropHelper(this);
            IntPtr widgetHwnd = helper.Handle;
            if (widgetHwnd == IntPtr.Zero) return;

            // Получаем экранный прямоугольник виджета в физических пикселях
            if (!GetWindowRect(widgetHwnd, out RECT widgetRect)) return;

            // Переводим физические пиксели в DIP (логические единицы WPF)
            var source = PresentationSource.FromVisual(this);
            if (source?.CompositionTarget == null) return;

            var transform = source.CompositionTarget.TransformFromDevice;

            // Переводим координаты виджета в DIP
            var widgetTopLeftDip = transform.Transform(new Point(widgetRect.Left, widgetRect.Top));

            // Получаем WorkingArea текущего монитора (в физических пикселях)
            var screen = System.Windows.Forms.Screen.FromHandle(widgetHwnd);
            var workAreaPhys = screen.WorkingArea;

            // Переводим WorkingArea в DIP
            var workAreaTopLeftDip = transform.Transform(new Point(workAreaPhys.Left, workAreaPhys.Top));
            var workAreaBottomRightDip = transform.Transform(new Point(workAreaPhys.Right, workAreaPhys.Bottom));

            // Позиция Flyout: над виджетом (с отступом 8 DIP)
            double flyoutLeft = widgetTopLeftDip.X;
            double flyoutTop = widgetTopLeftDip.Y - popupHeight - 8;

            // Защита от выхода за левый край WorkingArea
            if (flyoutLeft < workAreaTopLeftDip.X)
                flyoutLeft = workAreaTopLeftDip.X;

            // Защита от выхода за правый край WorkingArea
            _flyout.UpdateLayout();
            double flyoutWidth = _flyout.ActualWidth > 0 ? _flyout.ActualWidth : 340; // 340 = ширина из XAML
            if (flyoutLeft + flyoutWidth > workAreaBottomRightDip.X)
                flyoutLeft = workAreaBottomRightDip.X - flyoutWidth;

            // Защита от выхода за верхний край WorkingArea
            if (flyoutTop < workAreaTopLeftDip.Y)
                flyoutTop = workAreaTopLeftDip.Y;

            _flyout.Left = flyoutLeft;
            _flyout.Top = flyoutTop;
        }

        /// <summary>
        /// Позиционирует Flyout для плавающего режима — под или над виджетом в зависимости от его положения на экране.
        /// Использует SystemParameters.WorkArea (в DIP) для проверки границ экрана.
        /// </summary>
        private void PositionFlyoutForFloating(double popupHeight)
        {
            if (_flyout == null) return;

            var workArea = SystemParameters.WorkArea;
            double widgetLeft = double.IsNaN(Left) ? 0 : Left;
            double widgetTop = double.IsNaN(Top) ? 0 : Top;
            double widgetCenterY = widgetTop + ActualHeight / 2;
            double screenCenterY = (workArea.Top + workArea.Bottom) / 2;

            _flyout.Left = widgetLeft;

            if (widgetCenterY < screenCenterY)
            {
                // Виджет в верхней половине экрана — Flyout открывается ПОД виджетом
                _flyout.Top = widgetTop + ActualHeight + 4;
            }
            else
            {
                // Виджет в нижней половине экрана — Flyout открывается НАД виджетом
                _flyout.Top = widgetTop - popupHeight - 4;
            }

            // Проверка выхода за границы экрана
            if (_flyout.Top < workArea.Top)
                _flyout.Top = workArea.Top + 4;
            if (_flyout.Top + popupHeight > workArea.Bottom)
                _flyout.Top = workArea.Bottom - popupHeight - 4;
        }

        /// <summary>Пересчитывает позицию карточки при динамическом изменении её размера.</summary>
        private void RepositionFlyout()
        {
            if (_flyout == null) return;

            _flyout.UpdateLayout();
            double popupHeight = _flyout.ActualHeight > 0 ? _flyout.ActualHeight : _flyout.DesiredSize.Height;

            if (_config.WidgetPlacementMode == "Floating")
                PositionFlyoutForFloating(popupHeight);
            else
                PositionFlyoutForTaskbar(popupHeight);
        }

        #endregion
    }
}
