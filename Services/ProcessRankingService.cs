using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TaskbarHardwareMonitor.Native;

namespace TaskbarHardwareMonitor.Services
{
    public sealed class ProcessCpuInfo
    {
        public int Pid { get; init; }
        public string Name { get; init; } = string.Empty;
        public double CpuPercent { get; init; }
    }

    public sealed class ProcessNetworkInfo
    {
        public int Pid { get; init; }
        public string Name { get; init; } = string.Empty;
        public int ActiveConnections { get; init; }
    }

    /// <summary>
    /// Вычисляет топ-3 процесса по загрузке CPU через дельту Process.TotalProcessorTime
    /// между двумя последовательными опросами (без PerformanceCounter).
    /// Хранит кэш предыдущих замеров для точного расчёта процента загрузки.
    /// Метод UpdateCpuSamples() вызывается из фонового цикла MainWindow каждые 1–2 секунды,
    /// чтобы при открытии карточки сразу отображались актуальные процессы с процентами.
    /// </summary>
    public sealed class ProcessRankingService : IDisposable
    {
        /// <summary>Кэш предыдущих замеров: ключ — process.Id, значение — (CpuTime, Timestamp).</summary>
        private Dictionary<int, (TimeSpan CpuTime, DateTime Timestamp)> _prevSamples = new();

        /// <summary>Блокировка для потокобезопасности при обновлении кэша.</summary>
        private readonly object _lock = new();

        /// <summary>Флаг для предотвращения повторного вызова Dispose.</summary>
        private bool _disposed;

        /// <summary>
        /// Конструктор: выполняет синхронный базовый замер для инициализации кэша.
        /// </summary>
        public ProcessRankingService()
        {
            UpdateCpuSamples();
        }

        /// <summary>
        /// Выполняет снимок текущих значений TotalProcessorTime для всех доступных процессов
        /// и сохраняет его в кэше. Вызывается из фонового цикла MainWindow каждые 1–2 секунды.
        /// </summary>
        public void UpdateCpuSamples()
        {
            DateTime now = DateTime.UtcNow;
            var snapshot = new Dictionary<int, (TimeSpan CpuTime, DateTime Timestamp)>();

            foreach (Process p in Process.GetProcesses())
            {
                if (p.Id == 0 || p.Id == 4)
                {
                    p.Dispose();
                    continue;
                }

                try
                {
                    TimeSpan cpuTime = p.TotalProcessorTime;
                    snapshot[p.Id] = (cpuTime, now);
                }
                catch
                {
                    // Пропускаем процессы без доступа
                }
                finally
                {
                    p.Dispose();
                }
            }

            lock (_lock)
            {
                _prevSamples = snapshot;
            }
        }

        /// <summary>
        /// Возвращает топ-N процессов по загрузке CPU.
        /// Сравнивает текущие значения TotalProcessorTime с кэшированным снимком
        /// и вычисляет процент загрузки с учётом количества ядер.
        /// </summary>
        public IReadOnlyList<ProcessCpuInfo> GetTopCpuProcesses(int count = 3)
        {
            DateTime now = DateTime.UtcNow;
            var results = new List<ProcessCpuInfo>();
            var currentSamples = new Dictionary<int, (TimeSpan CpuTime, DateTime Timestamp)>();

            lock (_lock)
            {
                foreach (Process p in Process.GetProcesses())
                {
                    // Исключаем Idle (Id=0) и System (Id=4)
                    if (p.Id == 0 || p.Id == 4)
                    {
                        p.Dispose();
                        continue;
                    }

                    try
                    {
                        TimeSpan cpuTime = p.TotalProcessorTime;
                        currentSamples[p.Id] = (cpuTime, now);

                        // Если есть предыдущий замер — вычисляем процент загрузки
                        if (_prevSamples.TryGetValue(p.Id, out var prev))
                        {
                            double cpuUsedMs = (cpuTime - prev.CpuTime).TotalMilliseconds;
                            double elapsedMs = (now - prev.Timestamp).TotalMilliseconds;

                            if (elapsedMs > 50) // Игнорируем слишком короткие интервалы
                            {
                                double cpuPercent = (cpuUsedMs / (elapsedMs * Environment.ProcessorCount)) * 100.0;

                                // Фильтруем процессы с загрузкой <= 0.1%
                                if (cpuPercent > 0.1)
                                {
                                    results.Add(new ProcessCpuInfo
                                    {
                                        Pid = p.Id,
                                        Name = p.ProcessName,
                                        CpuPercent = cpuPercent
                                    });
                                }
                            }
                        }
                    }
                    catch
                    {
                        // Доступ к некоторым системным процессам может быть ограничен — пропускаем
                    }
                    finally
                    {
                        p.Dispose();
                    }
                }

                // Обновляем кэш актуальными значениями для следующего вызова
                _prevSamples = currentSamples;
            }

            return results.OrderByDescending(r => r.CpuPercent).Take(count).ToList();
        }

        /// <summary>
        /// Асинхронно выполняет предварительный замер с задержкой.
        /// Обновляет базовый снимок после паузы, чтобы следующий вызов GetTopCpuProcesses
        /// имел более свежую точку отсчёта и дал точные значения.
        /// </summary>
        public async Task WarmupAsync(int delayMs = 500)
        {
            await Task.Delay(delayMs);
            UpdateCpuSamples();
        }

        /// <summary>
        /// Инициализирует замеры для всех текущих процессов (публичный вариант для обратной совместимости).
        /// </summary>
        public void InitializeSamples(DateTime? timestamp = null)
        {
            UpdateCpuSamples();
        }

        /// <summary>
        /// Возвращает топ-N процессов по количеству активных TCP-соединений.
        /// Группирует соединения по имени процесса, чтобы одинаковые процессы не дублировались.
        /// </summary>
        public IReadOnlyList<ProcessNetworkInfo> GetTopNetworkProcesses(int count = 3)
        {
            try
            {
                var connections = Win32Interop.GetTcpConnectionsWithOwnerPid();

                var grouped = connections
                    .Where(c => c.State == Win32Interop.MIB_TCP_STATE_ESTAB)
                    .GroupBy(c => c.Pid)
                    .Select(g =>
                    {
                        string name = "PID " + g.Key;
                        try
                        {
                            using var proc = Process.GetProcessById(g.Key);
                            name = proc.ProcessName;
                        }
                        catch { /* процесс мог завершиться между опросом таблицы TCP и этим вызовом */ }

                        return new { Pid = g.Key, Name = name, Count = g.Count() };
                    })
                    .GroupBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new ProcessNetworkInfo
                    {
                        Pid = g.First().Pid,
                        Name = g.Key,
                        ActiveConnections = g.Sum(x => x.Count)
                    })
                    .OrderByDescending(x => x.ActiveConnections)
                    .Take(count)
                    .ToList();

                return grouped;
            }
            catch
            {
                return Array.Empty<ProcessNetworkInfo>();
            }
        }

        /// <summary>
        /// Освобождает ресурсы сервиса.
        /// </summary>
        public void Dispose()
        {
            _disposed = true;
        }
    }
}
