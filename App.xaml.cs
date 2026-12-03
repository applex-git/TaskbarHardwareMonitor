using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using TaskbarHardwareMonitor.Models;
using TaskbarHardwareMonitor.Native;
using TaskbarHardwareMonitor.Services;
using TaskbarHardwareMonitor.Widgets;
using Wpf.Ui.Appearance;

namespace TaskbarHardwareMonitor
{
    /// <summary>Точка входа приложения: регистрация AUMID для Toast, иконка и тема.</summary>
    /// <remarks>
    /// Оптимизировано для минимального потребления ОЗУ: MainWindow создаётся лениво
    /// только при открытии настроек, а при его закрытии рабочий набор памяти сбрасывается
    /// через EmptyWorkingSet. При обычном запуске (в т.ч. из автозапуска) создаются только
    /// лёгкий TaskbarWidgetWindow и TrayIconService.
    /// </remarks>
    public partial class App : Application
    {
        #region Win32 API

        /// <summary>
        /// Win32 API: сбрасывает неиспользуемые страницы памяти процесса из рабочего набора.
        /// Снижает потребление ОЗУ в Диспетчере задач с ~280 МБ до ~45–65 МБ.
        /// </summary>
        [DllImport("psapi.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        #endregion

        #region Константы и single-instance

        /// <summary>
        /// Единый AppUserModelID приложения — используется для атрибуции Toast-уведомлений
        /// и для задачи в Планировщике заданий при автозапуске.
        /// </summary>
        public const string AppUserModelId = "TaskbarHardwareMonitor.Portable";

        /// <summary>
        /// Mutex для защиты от запуска второй копии программы.
        /// Если приложение уже запущено, вторая копия сигнализирует первой и завершается.
        /// </summary>
        private static Mutex? _singleInstanceMutex;

        /// <summary>
        /// Именованный Event для сигнала от второго экземпляра первому:
        /// второй процесс вызывает Set(), первый — разворачивает окно настроек.
        /// </summary>
        private static EventWaitHandle? _showWindowEvent;

        /// <summary>Имя именованного Event для межпроцессного взаимодействия.</summary>
        private const string ShowWindowEventName = "TaskbarHardwareMonitor_ShowWindow_Event";

        #endregion

        #region Сервисы (статические поля — единая точка управления)

        private static HardwareMonitorService? _hardwareService;
        private static TrayIconService? _trayService;
        private static TaskbarWidgetWindow? _widgetWindow;
        private static ProcessRankingService? _processRankingService;
        private static MainWindow? _mainWindow;
        private static AppConfig? _config;
        private static AlertService? _alertService;
        private static CancellationTokenSource? _cpuSamplingCts;

        #endregion

        #region Публичные свойства для доступа из MainWindow

        /// <summary>Сервис опроса аппаратных датчиков (LibreHardwareMonitor + Windows API).</summary>
        public static HardwareMonitorService? HardwareService => _hardwareService;

        /// <summary>Окно виджета на панели задач (создаётся при запуске, живёт всё время работы приложения).</summary>
        public static TaskbarWidgetWindow? WidgetWindow => _widgetWindow;

        /// <summary>Сервис мониторинга топ-процессов по CPU и сети.</summary>
        public static ProcessRankingService? ProcessRankingServiceInstance => _processRankingService;

        /// <summary>Конфигурация приложения (загружается один раз при старте).</summary>
        public static AppConfig? Config => _config;

        /// <summary>Сервис оценки алертов по пороговым значениям датчиков.</summary>
        public static AlertService? AlertServiceInstance => _alertService;

        /// <summary>Текущий экземпляр MainWindow (null, если окно настроек не открыто).</summary>
        public static MainWindow? MainWindowInstance => _mainWindow;

        #endregion

        #region OnStartup / OnExit

        protected override void OnStartup(StartupEventArgs e)
        {
            // ===== Защита от запуска двух экземпляров =====
            _singleInstanceMutex = new Mutex(true, "TaskbarHardwareMonitor_SingleInstance_Mutex", out bool isNewInstance);
            if (!isNewInstance)
            {
                // Приложение уже запущено — сигнализируем первому экземпляру и завершаемся
                _singleInstanceMutex.Dispose();
                _singleInstanceMutex = null;

                try
                {
                    var ewh = EventWaitHandle.OpenExisting(ShowWindowEventName);
                    ewh.Set();
                    ewh.Dispose();
                }
                catch { }

                Shutdown();
                return;
            }

            base.OnStartup(e);

            // Создаём именованный Event для приёма сигналов от повторных запусков
            _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);

            // Фоновый поток: слушаем сигнал от второго экземпляра и разворачиваем окно
            var waitThread = new Thread(() =>
            {
                while (_showWindowEvent != null && _showWindowEvent.WaitOne())
                {
                    Dispatcher.Invoke(() =>
                    {
                        ShowMainWindow();
                    }, DispatcherPriority.Normal);
                }
            })
            {
                IsBackground = true,
                Name = "ShowWindowEventWaiter"
            };
            waitThread.Start();

            // Обработка параметра /generate-icon: генерация иконки и выход
            if (e.Args.Length > 0 && e.Args[0].Equals("/generate-icon", System.StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string icoPath = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
                    string dir = Path.GetDirectoryName(icoPath)!;
                    if (!Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    TrayIconService.GenerateMultiResIcoFile(icoPath);
                    System.Console.WriteLine($"Иконка успешно сгенерирована: {icoPath}");
                }
                catch (System.Exception ex)
                {
                    System.Console.WriteLine($"Ошибка генерации иконки: {ex.Message}");
                }
                Shutdown();
                return;
            }

            // Гарантируем наличие файла Resources/app.ico на диске (всегда перезаписываем)
            try
            {
                string icoPath = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
                string dir = Path.GetDirectoryName(icoPath)!;
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                // Всегда перезаписываем иконку актуальной версией
                TrayIconService.GenerateMultiResIcoFile(icoPath);
            }
            catch { }

            // Регистрируем AUMID до создания каких-либо окон для Toast-уведомлений
            Win32Interop.RegisterAppUserModelId(AppUserModelId);

            // Загружаем конфигурацию
            _config = ConfigService.Load();

            // Применяем тему из конфигурации (System/Dark/Light)
            ApplyTheme(_config.AppTheme);

            // Применяем язык из конфигурации
            LocalizationService.ApplyLanguage(_config.Language);

            DispatcherUnhandledException += (_, args) =>
            {
                System.Windows.MessageBox.Show(args.Exception.ToString(), "Ошибка запуска");
                args.Handled = true;
            };

            // ===== Инициализация лёгких сервисов БЕЗ создания MainWindow =====
            InitializeCoreServices();

            // ===== Фоновая проверка обновлений через 5 секунд после запуска =====
            _ = CheckForUpdatesInBackgroundAsync();
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // Останавливаем поток ожидания сигнала
            _showWindowEvent?.Set(); // разбудить поток, чтобы он вышел из WaitOne
            _showWindowEvent?.Dispose();
            _showWindowEvent = null;

            _singleInstanceMutex?.ReleaseMutex();
            _singleInstanceMutex?.Dispose();
            _singleInstanceMutex = null;
            base.OnExit(e);
        }

        #endregion

        #region Инициализация сервисов

        /// <summary>
        /// Создаёт все базовые сервисы приложения БЕЗ MainWindow:
        /// ProcessRankingService, HardwareMonitorService, AlertService,
        /// TaskbarWidgetWindow, TrayIconService.
        /// MainWindow создаётся лениво при вызове ShowMainWindow().
        /// </summary>
        private void InitializeCoreServices()
        {
            // 1. Сервис мониторинга топ-процессов (CPU, сеть)
            _processRankingService = new ProcessRankingService();

            // 2. Сервис опроса аппаратных датчиков
            _hardwareService = new HardwareMonitorService(_config!.PollingIntervalMs);
            _hardwareService.SensorsUpdated += OnSensorsUpdated;

            // 3. Сервис алертов
            _alertService = new AlertService(_config.Alerts);

            // 4. Окно виджета на панели задач (создаётся сразу — лёгкое)
            _widgetWindow = new TaskbarWidgetWindow(_config, _processRankingService);
            _widgetWindow.PositionChanged += () => ConfigService.Save(_config!);

            // Передаём начальный список датчиков из конфигурации
            var initialSensors = _config.Sensors
                .Where(s => !string.IsNullOrWhiteSpace(s.SensorIdentifier))
                .OrderBy(s => s.Row)
                .ThenBy(s => s.Order)
                .ToList();
            _widgetWindow.ApplyConfiguredSensors(initialSensors);
            _widgetWindow.Show();

            // 5. Иконка в системном трее
            _trayService = new TrayIconService(
                onOpenSettings: () => Dispatcher.InvokeAsync(ShowMainWindow),
                onTogglePause: isPaused =>
                {
                    if (isPaused)
                        _hardwareService?.Stop();
                    else
                        _hardwareService?.Start();
                },
                onExit: () => Dispatcher.InvokeAsync(ExitApp));

            // 6. Подписка на статические события FlyoutWindow
            //    (FlyoutWindow создаётся лениво в TaskbarWidgetWindow при наведении мыши)
            FlyoutWindow.SettingsRequested += () => Dispatcher.InvokeAsync(ShowMainWindow);
            FlyoutWindow.PauseToggled += paused =>
            {
                _trayService?.UpdatePauseState(paused);
                if (paused)
                    _hardwareService?.Stop();
                else
                    _hardwareService?.Start();
            };
            FlyoutWindow.TrafficResetRequested += () =>
            {
                _config!.AccumulatedNetworkBytes = 0;
                ConfigService.Save(_config);
            };

            // 7. Асинхронная инициализация HardwareMonitorService в фоне
            //    (открытие драйверов, PerformanceCounter — не блокирует UI)
            _ = InitializeHardwareMonitorAsync();

            // 8. Фоновый цикл обновления замеров CPU для топ-3 процессов
            StartCpuSamplingLoop();
        }

        /// <summary>
        /// Асинхронная инициализация HardwareMonitorService: открытие драйверов и
        /// инициализация PerformanceCounter в фоновом потоке, затем запуск опроса.
        /// После завершения — сбрасываем рабочий набор памяти.
        /// </summary>
        private async Task InitializeHardwareMonitorAsync()
        {
            try
            {
                await _hardwareService!.InitializeAsync().ConfigureAwait(true);
                _hardwareService.Start();

                // После завершения инициализации железа — сбрасываем рабочий набор памяти
                TrimMemory();
            }
            catch (Exception)
            {
                // Ошибка инициализации не должна приводить к падению приложения
            }
        }

        /// <summary>
        /// Запускает фоновый цикл обновления замеров CPU каждые 2 секунды.
        /// Это обеспечивает актуальные данные для топ-3 процессов в всплывающей карточке.
        /// </summary>
        private void StartCpuSamplingLoop()
        {
            _cpuSamplingCts = new CancellationTokenSource();
            var token = _cpuSamplingCts.Token;

            _ = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
                {
                    try
                    {
                        _processRankingService?.UpdateCpuSamples();
                        await Task.Delay(2000, token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                    catch
                    {
                        // Игнорируем ошибки опроса — попробуем снова через 2 секунды
                        try { await Task.Delay(2000, token).ConfigureAwait(false); }
                        catch (OperationCanceledException) { break; }
                    }
                }
            });
        }

        /// <summary>
        /// Обработчик обновления датчиков: передаём данные в виджет и сервис алертов.
        /// Вызывается в фоновом потоке HardwareMonitorService, маршалим в UI-поток.
        /// </summary>
        private void OnSensorsUpdated(IReadOnlyList<SensorSnapshot> snapshot)
        {
            Dispatcher.InvokeAsync(() =>
            {
                try
                {
                    var valuesByIdentifier = new Dictionary<string, double>(snapshot.Count);
                    foreach (var s in snapshot)
                        valuesByIdentifier[s.Identifier] = s.Value;

                    _alertService?.Evaluate(valuesByIdentifier);
                    _widgetWindow?.RefreshValues(valuesByIdentifier);
                }
                catch
                {
                    // Единичный сбой не должен приводить к падению
                }
            });
        }

        #endregion

        #region Управление MainWindow (ленивое создание / закрытие)

        /// <summary>
        /// Показывает главное окно настроек. Если MainWindow ещё не создан — создаёт его.
        /// Вызывается из трея (двойной клик, контекстное меню), из FlyoutWindow
        /// и при сигнале от второго экземпляра приложения.
        /// </summary>
        public static void ShowMainWindow()
        {
            if (_mainWindow == null)
            {
                _mainWindow = new MainWindow();
            }
            _mainWindow.ShowMainWindow();
        }

        /// <summary>
        /// Вызывается из MainWindow при его закрытии (Closed event).
        /// Обнуляет ссылку на MainWindow, освобождая дерево оборудования TreeView
        /// и визуальные ресурсы WPF-UI, затем сбрасывает рабочий набор памяти.
        /// </summary>
        public static void NotifyMainWindowClosed()
        {
            _mainWindow = null;
            TrimMemory();
        }

        /// <summary>
        /// Полный выход из приложения: освобождает все ресурсы и завершает процесс.
        /// Вызывается из контекстного меню трея («Выход»).
        /// </summary>
        private void ExitApp()
        {
            // Помечаем MainWindow как закрывающийся (если открыто)
            _mainWindow?.MarkAsExiting();

            // Останавливаем фоновый цикл опроса CPU
            _cpuSamplingCts?.Cancel();
            _cpuSamplingCts?.Dispose();
            _cpuSamplingCts = null;

            // Освобождаем сервисы
            _processRankingService?.Dispose();
            _processRankingService = null;

            _hardwareService?.Stop();
            _hardwareService?.Dispose();
            _hardwareService = null;

            _trayService?.Dispose();
            _trayService = null;

            _widgetWindow?.Close();
            _widgetWindow = null;

            _alertService = null;
            _mainWindow = null;
            _config = null;

            Shutdown();
        }

        #endregion

        #region Фоновая проверка обновлений

        /// <summary>
        /// Фоновая проверка наличия новой версии через 5 секунд после запуска.
        /// При обнаружении обновления показывает уведомление с предложением обновиться.
        /// </summary>
        private async Task CheckForUpdatesInBackgroundAsync()
        {
            try
            {
                await Task.Delay(5000);

                var updateService = new UpdateService();
                var updateInfo = await updateService.CheckForUpdatesAsync();

                if (updateInfo == null)
                    return;

                // Показываем уведомление в UI-потоке
                await Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        var content = new System.Windows.Controls.StackPanel { Margin = new System.Windows.Thickness(0, 4, 0, 0) };

                        content.Children.Add(new System.Windows.Controls.TextBlock
                        {
                            Text = string.Format(LocalizationService.GetString("Update_NewVersionAvailable"), updateInfo.Version),
                            FontWeight = System.Windows.FontWeights.SemiBold,
                            FontSize = 14,
                            Margin = new System.Windows.Thickness(0, 0, 0, 12),
                            TextWrapping = System.Windows.TextWrapping.Wrap
                        });

                        if (!string.IsNullOrWhiteSpace(updateInfo.ReleaseNotes))
                        {
                            content.Children.Add(new System.Windows.Controls.TextBlock
                            {
                                Text = LocalizationService.GetString("Update_ReleaseNotes"),
                                FontWeight = System.Windows.FontWeights.SemiBold,
                                Margin = new System.Windows.Thickness(0, 0, 0, 4)
                            });

                            content.Children.Add(new System.Windows.Controls.TextBlock
                            {
                                Text = updateInfo.ReleaseNotes,
                                TextWrapping = System.Windows.TextWrapping.Wrap,
                                Margin = new System.Windows.Thickness(0, 0, 0, 12)
                            });
                        }

                        var progressBar = new System.Windows.Controls.ProgressBar
                        {
                            Height = 4,
                            IsIndeterminate = true,
                            Visibility = System.Windows.Visibility.Collapsed,
                            Margin = new System.Windows.Thickness(0, 8, 0, 0)
                        };
                        content.Children.Add(progressBar);

                        var messageBox = new Wpf.Ui.Controls.MessageBox
                        {
                            Title = LocalizationService.GetString("Update_Title"),
                            Content = content,
                            Width = 500
                        };

                        messageBox.PrimaryButtonText = LocalizationService.GetString("Update_UpdateNow");
                        messageBox.IsPrimaryButtonEnabled = true;
                        messageBox.SecondaryButtonText = null;
                        messageBox.IsSecondaryButtonEnabled = false;
                        messageBox.CloseButtonText = LocalizationService.GetString("Update_Later");

                        var result = await messageBox.ShowDialogAsync();
                        if (result == Wpf.Ui.Controls.MessageBoxResult.Primary)
                        {
                            progressBar.Visibility = System.Windows.Visibility.Visible;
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
                                progressBar.Visibility = System.Windows.Visibility.Collapsed;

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
                    catch
                    {
                        // Ошибка показа уведомления не должна мешать работе приложения
                    }
                });
            }
            catch
            {
                // Ошибка проверки обновлений не должна мешать работе приложения
            }
        }

        #endregion

        #region TrimMemory — сброс рабочего набора

        /// <summary>
        /// Сбрасывает неиспользуемые страницы памяти из рабочего набора процесса.
        /// Вызывается после завершения инициализации железа и при закрытии MainWindow.
        /// Снижает потребление ОЗУ в Диспетчере задач с ~280 МБ до ~45–65 МБ.
        /// </summary>
        public static void TrimMemory()
        {
            try
            {
                // Собираем мусор 2-го поколения (оптимизированно, не принудительно)
                GC.Collect(2, GCCollectionMode.Optimized, false);

                // Сбрасываем рабочий набор — Windows выгружает неиспользуемые страницы из ОЗУ
                using var process = Process.GetCurrentProcess();
                EmptyWorkingSet(process.Handle);
            }
            catch
            {
                // Игнорируем ошибки — TrimMemory не критичен
            }
        }

        #endregion

        #region Тема

        /// <summary>Применяет тему оформления через WPF-UI ApplicationThemeManager.</summary>
        public static void ApplyTheme(string theme)
        {
            switch (theme?.ToLowerInvariant())
            {
                case "dark":
                    ApplicationThemeManager.Apply(ApplicationTheme.Dark);
                    break;
                case "light":
                    ApplicationThemeManager.Apply(ApplicationTheme.Light);
                    break;
                default:
                    ApplicationThemeManager.ApplySystemTheme();
                    break;
            }
        }

        #endregion
    }
}
