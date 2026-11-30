using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>Снимок одного датчика оборудования для отображения в дереве настроек и в рантайме.</summary>
    public sealed class SensorSnapshot
    {
        public string Identifier { get; init; } = string.Empty;
        public string HardwareName { get; init; } = string.Empty;
        public HardwareType HardwareType { get; init; }
        public string SensorName { get; init; } = string.Empty;
        public SensorType SensorType { get; init; }
        public float Value { get; init; }
    }

    /// <summary>
    /// Посетитель обхода дерева оборудования LibreHardwareMonitor.
    /// Рекурсивно вызывает Update() у каждого Hardware и его под-устройств (SubHardware).
    /// </summary>
    internal sealed class HardwareUpdateVisitor : IVisitor
    {
        public void VisitComputer(IComputer computer) => computer.Traverse(this);

        public void VisitHardware(IHardware hardware)
        {
            hardware.Update();
            foreach (IHardware sub in hardware.SubHardware)
                sub.Accept(this);
        }

        public void VisitSensor(ISensor sensor) { }
        public void VisitParameter(IParameter parameter) { }
    }

    /// <summary>
    /// Фоновый сервис опроса аппаратных датчиков через LibreHardwareMonitorLib
    /// и системных метрик Windows API (сеть, RAM, дисковая активность, реальная частота CPU).
    /// Оптимизирован для быстрого запуска: тяжёлая инициализация (_computer.Open, PerformanceCounter)
    /// выполняется асинхронно в фоновом потоке.
    /// </summary>
    public sealed class HardwareMonitorService : IDisposable
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private class MEMORYSTATUSEX
        {
            public uint dwLength;
            public uint dwMemoryLoad;
            public ulong ullTotalPhys;
            public ulong ullAvailPhys;
            public ulong ullTotalPageFile;
            public ulong ullAvailPageFile;
            public ulong ullTotalVirtual;
            public ulong ullAvailVirtual;
            public ulong ullAvailExtendedVirtual;

            public MEMORYSTATUSEX()
            {
                dwLength = (uint)Marshal.SizeOf(typeof(MEMORYSTATUSEX));
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MEMORYSTATUSEX lpBuffer);

        private readonly Computer _computer;
        private readonly HardwareUpdateVisitor _visitor = new();
        private CancellationTokenSource? _cts;
        private Task? _pollingTask;
        private int _intervalMs;
        private readonly object _sync = new();

        private PerformanceCounter? _diskReadCounter;
        private PerformanceCounter? _diskWriteCounter;
        private PerformanceCounter? _cpuPerfCounter;
        private double _cpuBaseMhz = 3800;

        private long _lastBytesReceived = -1;
        private long _lastBytesSent = -1;
        private DateTime _lastNetworkTime = DateTime.MinValue;
        private long _initialTotalBytes = -1;

        private bool _isInitialized;

        /// <summary>Срабатывает в фоновом потоке после каждого цикла опроса со свежими значениями всех датчиков.</summary>
        public event Action<IReadOnlyList<SensorSnapshot>>? SensorsUpdated;

        /// <summary>Срабатывает после завершения асинхронной инициализации (дерево оборудования готово).</summary>
        public event Action? InitializationCompleted;

        public HardwareMonitorService(int intervalMs = 1000)
        {
            _intervalMs = Math.Clamp(intervalMs, 500, 10_000);

            // Инициализация Computer без открытия драйверов — только конфигурация
            // IsBatteryEnabled = false: на настольном ПК драйвер ACPI-батареи тратит секунды на опрос отсутствующего устройства
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMotherboardEnabled = true,
                IsMemoryEnabled = true,
                IsStorageEnabled = true,
                IsNetworkEnabled = true,
                IsControllerEnabled = false, // Отключаем контроллеры — экономят ~20–40 МБ ОЗУ
                IsBatteryEnabled = false,    // Отключаем батарею — на ПК не нужна, экономит память
                IsPsuEnabled = false         // Отключаем PSU — редко используется, экономит память
            };

            SystemEvents.PowerModeChanged += OnPowerModeChanged;
        }

        /// <summary>
        /// Асинхронная инициализация: открытие драйверов LibreHardwareMonitor,
        /// инициализация PerformanceCounter и первичный прогрев.
        /// Выполняется в фоновом потоке, не блокируя UI.
        /// </summary>
        public async Task InitializeAsync()
        {
            if (_isInitialized) return;

            await Task.Run(() =>
            {
                lock (_sync)
                {
                    if (_isInitialized) return;

                    // Открываем драйверы LibreHardwareMonitor (может занять 200-800 мс)
                    try
                    {
                        _computer.Open();
                    }
                    catch { }

                    // Инициализируем PerformanceCounter (может занять 100-500 мс)
                    InitPerformanceCounters();

                    _isInitialized = true;
                }
            }).ConfigureAwait(false);

            // Уведомляем UI о завершении инициализации
            InitializationCompleted?.Invoke();
        }

        private void InitPerformanceCounters()
        {
            // Получаем базовую частоту процессора из реестра Windows
            try
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
                object? val = key?.GetValue("~MHz");
                if (val is int mhz && mhz > 0)
                    _cpuBaseMhz = mhz;
            }
            catch
            {
                _cpuBaseMhz = 3800;
            }

            // Инициализация счетчика производительности CPU
            try
            {
                _cpuPerfCounter = new PerformanceCounter("Processor Information", "% Processor Performance", "_Total", true);
                _cpuPerfCounter.NextValue();
            }
            catch
            {
                try
                {
                    _cpuPerfCounter = new PerformanceCounter("Processor", "% Processor Time", "_Total", true);
                    _cpuPerfCounter.NextValue();
                }
                catch
                {
                    _cpuPerfCounter = null;
                }
            }

            // Инициализация счетчиков дисковой активности
            try
            {
                _diskReadCounter = new PerformanceCounter("PhysicalDisk", "Disk Read Bytes/sec", "_Total", true);
                _diskWriteCounter = new PerformanceCounter("PhysicalDisk", "Disk Write Bytes/sec", "_Total", true);
                _diskReadCounter.NextValue();
                _diskWriteCounter.NextValue();
            }
            catch
            {
                _diskReadCounter = null;
                _diskWriteCounter = null;
            }
        }

        /// <summary>Запускает фоновый цикл опроса. Требует предварительного вызова InitializeAsync().</summary>
        public void Start()
        {
            lock (_sync)
            {
                if (_pollingTask != null) return;
                if (!_isInitialized)
                {
                    // Если инициализация ещё не завершена, открываем драйверы синхронно
                    // (на случай, если Start вызван до InitializeAsync)
                    try { _computer.Open(); } catch { }
                    InitPerformanceCounters();
                    _isInitialized = true;
                }
                _cts = new CancellationTokenSource();
                _pollingTask = Task.Run(() => PollingLoopAsync(_cts.Token));
            }
        }

        /// <summary>Останавливает опрос и закрывает драйвер (вызывать перед выходом из приложения).</summary>
        public void Stop()
        {
            lock (_sync)
            {
                _cts?.Cancel();
                try { _pollingTask?.Wait(2000); } catch { /* поток уже завершился */ }
                _pollingTask = null;
                try { _computer.Close(); } catch { /* драйвер мог быть выгружен */ }
                _isInitialized = false;
            }
        }

        /// <summary>Меняет интервал опроса "на лету", без пересоздания сессии и остановки потока.</summary>
        public void SetIntervalMs(int intervalMs) => _intervalMs = Math.Clamp(intervalMs, 500, 10_000);

        private async Task PollingLoopAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    _computer.Accept(_visitor);

                    var snapshot = new List<SensorSnapshot>(160);
                    foreach (IHardware hw in _computer.Hardware)
                        CollectRecursive(hw, snapshot);

                    CollectWindowsSystemMetrics(snapshot);

                    SensorsUpdated?.Invoke(snapshot);
                }
                catch (Exception)
                {
                    // Единичный сбой опроса не должен приводить к падению сервиса
                }

                try { await Task.Delay(_intervalMs, token).ConfigureAwait(false); }
                catch (TaskCanceledException) { break; }
            }
        }

        private static void CollectRecursive(IHardware hardware, List<SensorSnapshot> target)
        {
            foreach (ISensor sensor in hardware.Sensors)
            {
                target.Add(new SensorSnapshot
                {
                    Identifier = sensor.Identifier.ToString(),
                    HardwareName = hardware.Name,
                    HardwareType = hardware.HardwareType,
                    SensorName = sensor.Name,
                    SensorType = sensor.SensorType,
                    Value = sensor.Value ?? 0f
                });
            }

            foreach (IHardware sub in hardware.SubHardware)
                CollectRecursive(sub, target);
        }

        private void CollectWindowsSystemMetrics(List<SensorSnapshot> snapshot)
        {
            const string sysHwName = "Система (Windows API)";
            const HardwareType sysHwType = HardwareType.Motherboard;

            // 1. Реальная эффективная частота CPU (Registry ~MHz * % Processor Performance)
            try
            {
                double effectiveMhz = _cpuBaseMhz;
                if (_cpuPerfCounter != null)
                {
                    float perfPercent = _cpuPerfCounter.NextValue();
                    if (perfPercent > 0)
                    {
                        effectiveMhz = _cpuBaseMhz * (perfPercent / 100.0);
                    }
                }

                snapshot.Add(new SensorSnapshot
                {
                    Identifier = "/system/cpu/frequency",
                    HardwareName = sysHwName,
                    HardwareType = sysHwType,
                    SensorName = "CPU: Частота (МГц)",
                    SensorType = SensorType.Clock,
                    Value = (float)effectiveMhz
                });
            }
            catch { }

            // 2. Оперативная память (GlobalMemoryStatusEx)
            try
            {
                var memStatus = new MEMORYSTATUSEX();
                if (GlobalMemoryStatusEx(memStatus))
                {
                    double totalGB = memStatus.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
                    double availGB = memStatus.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
                    double usedGB = Math.Max(0, totalGB - availGB);
                    double loadPercent = memStatus.dwMemoryLoad;

                    snapshot.Add(new SensorSnapshot
                    {
                        Identifier = "/system/ram/used",
                        HardwareName = sysHwName,
                        HardwareType = sysHwType,
                        SensorName = "RAM: Занято (ГБ)",
                        SensorType = SensorType.Data,
                        Value = (float)usedGB
                    });

                    snapshot.Add(new SensorSnapshot
                    {
                        Identifier = "/system/ram/free",
                        HardwareName = sysHwName,
                        HardwareType = sysHwType,
                        SensorName = "RAM: Свободно (ГБ)",
                        SensorType = SensorType.Data,
                        Value = (float)availGB
                    });

                    snapshot.Add(new SensorSnapshot
                    {
                        Identifier = "/system/ram/load",
                        HardwareName = sysHwName,
                        HardwareType = sysHwType,
                        SensorName = "RAM: Загрузка (%)",
                        SensorType = SensorType.Load,
                        Value = (float)loadPercent
                    });
                }
            }
            catch { }

            // 3. Сеть (NetworkInterface)
            try
            {
                long currentBytesRecv = 0;
                long currentBytesSent = 0;

                NetworkInterface[] interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (NetworkInterface nic in interfaces)
                {
                    if (nic.OperationalStatus != OperationalStatus.Up ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                        continue;

                    IPInterfaceStatistics stats = nic.GetIPStatistics();
                    currentBytesRecv += stats.BytesReceived;
                    currentBytesSent += stats.BytesSent;
                }

                DateTime now = DateTime.UtcNow;

                if (_initialTotalBytes < 0)
                    _initialTotalBytes = currentBytesRecv + currentBytesSent;

                double sessionTrafficMB = Math.Max(0, (currentBytesRecv + currentBytesSent - _initialTotalBytes) / (1024.0 * 1024.0));

                double downloadKBps = 0;
                double uploadKBps = 0;

                if (_lastNetworkTime > DateTime.MinValue && _lastBytesReceived >= 0)
                {
                    double seconds = (now - _lastNetworkTime).TotalSeconds;
                    if (seconds > 0.05)
                    {
                        long deltaRecv = Math.Max(0, currentBytesRecv - _lastBytesReceived);
                        long deltaSent = Math.Max(0, currentBytesSent - _lastBytesSent);

                        downloadKBps = (deltaRecv / 1024.0) / seconds;
                        uploadKBps = (deltaSent / 1024.0) / seconds;
                    }
                }

                _lastBytesReceived = currentBytesRecv;
                _lastBytesSent = currentBytesSent;
                _lastNetworkTime = now;

                snapshot.Add(new SensorSnapshot
                {
                    Identifier = "/system/network/download",
                    HardwareName = sysHwName,
                    HardwareType = sysHwType,
                    SensorName = "Сеть: Скачивание (Download)",
                    SensorType = SensorType.Throughput,
                    Value = (float)downloadKBps
                });

                snapshot.Add(new SensorSnapshot
                {
                    Identifier = "/system/network/upload",
                    HardwareName = sysHwName,
                    HardwareType = sysHwType,
                    SensorName = "Сеть: Отдача (Upload)",
                    SensorType = SensorType.Throughput,
                    Value = (float)uploadKBps
                });

                snapshot.Add(new SensorSnapshot
                {
                    Identifier = "/system/network/session_traffic",
                    HardwareName = sysHwName,
                    HardwareType = sysHwType,
                    SensorName = "Сеть: Трафик за сессию",
                    SensorType = SensorType.SmallData,
                    Value = (float)sessionTrafficMB
                });
            }
            catch { }

            // 4. Дисковая активность (PerformanceCounter)
            try
            {
                if (_diskReadCounter != null && _diskWriteCounter != null)
                {
                    float readBytes = _diskReadCounter.NextValue();
                    float writeBytes = _diskWriteCounter.NextValue();

                    float readMBs = readBytes / (1024f * 1024f);
                    float writeMBs = writeBytes / (1024f * 1024f);

                    snapshot.Add(new SensorSnapshot
                    {
                        Identifier = "/system/disk/read",
                        HardwareName = sysHwName,
                        HardwareType = sysHwType,
                        SensorName = "Диск: Чтение (МБ/с)",
                        SensorType = SensorType.Throughput,
                        Value = readMBs
                    });

                    snapshot.Add(new SensorSnapshot
                    {
                        Identifier = "/system/disk/write",
                        HardwareName = sysHwName,
                        HardwareType = sysHwType,
                        SensorName = "Диск: Запись (МБ/с)",
                        SensorType = SensorType.Throughput,
                        Value = writeMBs
                    });
                }
            }
            catch { }
        }

        private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode != PowerModes.Resume) return;

            lock (_sync)
            {
                try { _computer.Close(); } catch { }
                try { _computer.Open(); } catch { }
                InitPerformanceCounters();
                _isInitialized = true;
            }
        }

        public void Dispose()
        {
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            Stop();
            _cpuPerfCounter?.Dispose();
            _diskReadCounter?.Dispose();
            _diskWriteCounter?.Dispose();
            _cts?.Dispose();
        }
    }
}
