using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Показ системных Toast-уведомлений Windows через проекцию WinRT (Windows.UI.Notifications),
    /// доступную в .NET 8 напрямую благодаря TargetFramework net8.0-windows10.0.19041.0 —
    /// без подключения дополнительных NuGet-пакетов.
    /// </summary>
    public static class ToastNotificationHelper
    {
        // Должен совпадать с App.AppUserModelId, зарегистрированным в Win32Interop.RegisterAppUserModelId.
        private const string AppId = "TaskbarHardwareMonitor.Portable";

        public static void Show(string title, string message)
        {
            try
            {
                string safeTitle = System.Security.SecurityElement.Escape(title) ?? title;
                string safeMessage = System.Security.SecurityElement.Escape(message) ?? message;

                string xml =
                    "<toast>" +
                    "<visual><binding template=\"ToastGeneric\">" +
                    $"<text>{safeTitle}</text>" +
                    $"<text>{safeMessage}</text>" +
                    "</binding></visual>" +
                    "</toast>";

                var doc = new XmlDocument();
                doc.LoadXml(xml);

                var toast = new ToastNotification(doc);
                ToastNotificationManager.CreateToastNotifier(AppId).Show(toast);
            }
            catch
            {
                // На некоторых портативных развёртываниях (без ярлыка в Пуск с совпадающим AUMID)
                // показ системного Toast может быть недоступен — это ограничение ОС для unpackaged-
                // приложений без установки. Такой сбой не должен приводить к падению мониторинга:
                // пользователю рекомендуется продублировать реакцию через BlinkTaskbarIndicator/PlaySound.
            }
        }
    }
}
