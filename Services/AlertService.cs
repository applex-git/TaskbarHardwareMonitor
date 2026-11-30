using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using TaskbarHardwareMonitor.Models;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Проверяет значения датчиков на соответствие правилам <see cref="AlertRule"/> и выполняет реакцию:
    /// Toast-уведомление, мигание индикатора на виджете, воспроизведение звука или запуск внешнего скрипта.
    /// </summary>
    public sealed class AlertService
    {
        private readonly List<AlertRule> _rules;

        /// <summary>Срабатывает, когда правило реально выстрелило (после выдержки SustainedSeconds).</summary>
        public event Action<AlertRule>? AlertTriggered;

        /// <summary>
        /// Срабатывает при каждом изменении состояния условия (true/false), ещё до истечения SustainedSeconds —
        /// используется, например, виджетом для немедленного мигания индикатора.
        /// </summary>
        public event Action<AlertRule, bool>? ConditionStateChanged;

        public AlertService(List<AlertRule> rules) => _rules = rules;

        /// <summary>Вызывается на каждом цикле опроса датчиков с актуальными значениями по идентификатору.</summary>
        public void Evaluate(IReadOnlyDictionary<string, double> currentValues)
        {
            DateTime now = DateTime.UtcNow;

            foreach (AlertRule rule in _rules)
            {
                if (!rule.Enabled) continue;
                if (!currentValues.TryGetValue(rule.SensorIdentifier, out double value)) continue;

                bool conditionMet = rule.Comparison switch
                {
                    AlertComparison.Greater => value > rule.Threshold,
                    AlertComparison.GreaterOrEqual => value >= rule.Threshold,
                    AlertComparison.Less => value < rule.Threshold,
                    AlertComparison.LessOrEqual => value <= rule.Threshold,
                    AlertComparison.Equal => Math.Abs(value - rule.Threshold) < 0.0001,
                    _ => false
                };

                if (conditionMet)
                {
                    rule.ConditionStartedAtUtc ??= now;
                    ConditionStateChanged?.Invoke(rule, true);

                    double elapsed = (now - rule.ConditionStartedAtUtc.Value).TotalSeconds;
                    bool recentlyTriggered = rule.LastTriggeredAtUtc.HasValue &&
                                              (now - rule.LastTriggeredAtUtc.Value).TotalSeconds < rule.SustainedSeconds;

                    if (elapsed >= rule.SustainedSeconds && !recentlyTriggered)
                    {
                        rule.LastTriggeredAtUtc = now;
                        Execute(rule, value);
                        AlertTriggered?.Invoke(rule);
                    }
                }
                else
                {
                    rule.ConditionStartedAtUtc = null;
                    ConditionStateChanged?.Invoke(rule, false);
                }
            }
        }

        private static void Execute(AlertRule rule, double value)
        {
            switch (rule.Action)
            {
                case AlertAction.ToastNotification:
                    ToastNotificationHelper.Show(
                        title: "Превышен порог датчика",
                        message: $"{rule.DisplayName}: {value:0.##} (порог {rule.Threshold:0.##})");
                    break;

                case AlertAction.PlaySound:
                    PlaySoundSafe(rule.SoundFilePath);
                    break;

                case AlertAction.RunScript:
                    RunScriptSafe(rule.ScriptPath);
                    break;

                case AlertAction.BlinkTaskbarIndicator:
                    // Фактическое мигание обрабатывается подпиской на событие ConditionStateChanged
                    // внутри TaskbarWidgetWindow — здесь дополнительных действий не требуется.
                    break;
            }
        }

        private static void PlaySoundSafe(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string fullPath = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
                if (!File.Exists(fullPath)) return;

                using var player = new SoundPlayer(fullPath);
                player.Play(); // воспроизведение асинхронно, не блокирует поток опроса датчиков
            }
            catch { /* отсутствие звуковых кодеков или битый файл не должны ронять мониторинг */ }
        }

        private static void RunScriptSafe(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return;
                string fullPath = Path.IsPathRooted(path) ? path : Path.Combine(AppContext.BaseDirectory, path);
                if (!File.Exists(fullPath)) return;

                Process.Start(new ProcessStartInfo(fullPath) { UseShellExecute = true });
            }
            catch { /* некорректный путь скрипта не должен ронять мониторинг */ }
        }
    }
}
