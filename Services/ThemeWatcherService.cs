using System;
using Microsoft.Win32;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Отслеживает текущую тему панели задач Windows (светлая/тёмная) через параметр реестра
    /// HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\SystemUsesLightTheme
    /// и системное событие SystemEvents.UserPreferenceChanged, чтобы прозрачный виджет на панели
    /// задач вовремя менял цвет текста и контрастность графиков.
    /// </summary>
    public sealed class TaskbarThemeWatcherService : IDisposable
    {
        private const string KeyPath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
        private const string ValueName = "SystemUsesLightTheme";

        public bool IsLightTaskbar { get; private set; }

        /// <summary>Срабатывает при фактическом изменении темы панели задач (true = светлая).</summary>
        public event Action<bool>? ThemeChanged;

        public TaskbarThemeWatcherService()
        {
            IsLightTaskbar = ReadIsLightTheme();
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
        {
            // Смена темы в разных версиях Windows репортуется под разными категориями
            // (General/Color/Policy) — поэтому вместо фильтрации по категории просто
            // перечитываем значение реестра при любом изменении пользовательских настроек.
            bool nowLight = ReadIsLightTheme();
            if (nowLight != IsLightTaskbar)
            {
                IsLightTaskbar = nowLight;
                ThemeChanged?.Invoke(IsLightTaskbar);
            }
        }

        private static bool ReadIsLightTheme()
        {
            try
            {
                using RegistryKey? key = Registry.CurrentUser.OpenSubKey(KeyPath);
                object? value = key?.GetValue(ValueName);

                // SystemUsesLightTheme относится именно к панели задач/проводнику
                // (в отличие от AppsUseLightTheme, который переключает тему приложений).
                return value is int i && i != 0;
            }
            catch
            {
                return true; // при недоступности ключа реестра по умолчанию считаем тему светлой
            }
        }

        public void Dispose() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }
}
