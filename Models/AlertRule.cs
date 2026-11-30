using System;

namespace TaskbarHardwareMonitor.Models
{
    public enum AlertComparison { Greater, GreaterOrEqual, Less, LessOrEqual, Equal }

    public enum AlertAction { ToastNotification, BlinkTaskbarIndicator, PlaySound, RunScript }

    /// <summary>Правило алерта для произвольного датчика, хранится в config.json.</summary>
    public class AlertRule
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>Идентификатор датчика LibreHardwareMonitor, к которому применяется правило.</summary>
        public string SensorIdentifier { get; set; } = string.Empty;

        /// <summary>Человекочитаемое имя для текста уведомления.</summary>
        public string DisplayName { get; set; } = string.Empty;

        public AlertComparison Comparison { get; set; } = AlertComparison.Greater;

        public double Threshold { get; set; }

        /// <summary>Условие должно выполняться непрерывно столько секунд, прежде чем сработает алерт.</summary>
        public double SustainedSeconds { get; set; } = 5;

        public AlertAction Action { get; set; } = AlertAction.ToastNotification;

        /// <summary>Путь к .wav/.mp3 файлу для AlertAction.PlaySound (относительно папки приложения).</summary>
        public string SoundFilePath { get; set; } = string.Empty;

        /// <summary>Путь к внешнему скрипту/exe для AlertAction.RunScript.</summary>
        public string ScriptPath { get; set; } = string.Empty;

        public bool Enabled { get; set; } = true;

        /// <summary>Момент (UTC), когда условие начало выполняться непрерывно. Рантайм-состояние, не сохраняется.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? ConditionStartedAtUtc { get; set; }

        /// <summary>Время последнего срабатывания — чтобы не спамить одно и то же уведомление.</summary>
        [System.Text.Json.Serialization.JsonIgnore]
        public DateTime? LastTriggeredAtUtc { get; set; }
    }
}
