using System;
using System.IO;
using System.Text.Json;
using TaskbarHardwareMonitor.Models;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Загрузка и сохранение config.json строго рядом с исполняемым файлом —
    /// никаких записей в реестр или AppData, полностью переносимый (Portable) режим работы.
    /// </summary>
    public static class ConfigService
    {
        private static readonly string ConfigPath = Path.Combine(AppContext.BaseDirectory, "config.json");

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static AppConfig Load()
        {
            try
            {
                if (!File.Exists(ConfigPath))
                    return CreateDefault();

                string json = File.ReadAllText(ConfigPath);
                AppConfig? config = JsonSerializer.Deserialize<AppConfig>(json, JsonOptions);
                return config ?? CreateDefault();
            }
            catch (Exception)
            {
                // Повреждённый config.json (например, после сбоя записи на флешке) не должен
                // блокировать запуск приложения — откатываемся к настройкам по умолчанию.
                return CreateDefault();
            }
        }

        public static void Save(AppConfig config)
        {
            string json = JsonSerializer.Serialize(config, JsonOptions);
            string tempPath = ConfigPath + ".tmp";

            // Атомарная запись через временный файл: при сбое записи (например, отключение
            // питания или извлечение USB-накопителя) исходный config.json не повреждается.
            File.WriteAllText(tempPath, json);
            File.Copy(tempPath, ConfigPath, overwrite: true);
            File.Delete(tempPath);
        }

        private static AppConfig CreateDefault()
        {
            var config = new AppConfig();

            // Набор датчиков по умолчанию для первого запуска: загрузка CPU со спарклайном.
            // Идентификатор ориентировочный — пользователь выбирает реальные датчики своей
            // системы через дерево оборудования в окне настроек.
            config.Sensors.Add(new SensorItem
            {
                SensorIdentifier = "/intelcpu/0/load/0",
                OriginalName = "CPU Total",
                CustomLabel = "CPU",
                Order = 0,
                Row = 0,
                Unit = "%",
                DecimalPlaces = 0,
                DisplayMode = SensorDisplayMode.TextWithSparkline,
                WarningThreshold = 80,
                CriticalThreshold = 95
            });

            return config;
        }
    }
}
