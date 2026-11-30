using System;
using System.Linq;
using System.Windows;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Сервис динамической локализации: переключает словарь ресурсов (Strings.ru.xaml / Strings.en.xaml)
    /// без перезапуска приложения. Все привязки через DynamicResource обновляются мгновенно.
    /// </summary>
    public static class LocalizationService
    {
        /// <summary>Текущий язык интерфейса ("ru" или "en").</summary>
        public static string CurrentLanguage { get; private set; } = "ru";

        /// <summary>Применяет словарь ресурсов для указанного языка.</summary>
        public static void ApplyLanguage(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
                language = "ru";

            string normalized = language.ToLowerInvariant() switch
            {
                "en" => "en",
                _ => "ru"
            };

            if (normalized == CurrentLanguage)
                return;

            var resources = Application.Current.Resources;

            // Удаляем все ранее добавленные словари локализации (по URI-паттерну Strings.*.xaml)
            var toRemove = resources.MergedDictionaries
                .Where(d => d.Source != null && d.Source.OriginalString.Contains("Strings."))
                .ToList();

            foreach (var dict in toRemove)
            {
                resources.MergedDictionaries.Remove(dict);
            }

            // Загружаем новый словарь
            var uri = new Uri($"Resources/Strings.{normalized}.xaml", UriKind.Relative);
            var newDict = new ResourceDictionary { Source = uri };
            resources.MergedDictionaries.Add(newDict);

            CurrentLanguage = normalized;
        }

        /// <summary>Возвращает локализованную строку по ключу или сам ключ, если строка не найдена.</summary>
        public static string GetString(string key)
        {
            if (Application.Current.Resources[key] is string value)
                return value;
            return key;
        }
    }
}
