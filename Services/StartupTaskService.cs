using System;
using System.Diagnostics;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Управляет задачей автозапуска в Планировщике заданий Windows через <c>schtasks.exe</c>.
    /// Задача создаётся с триггером "при входе пользователя" и флагом наивысших прав (<c>/RL HIGHEST</c>),
    /// благодаря чему портативное приложение стартует от имени администратора БЕЗ всплывающего окна UAC —
    /// в отличие от классического ярлыка в папке автозагрузки, Планировщик заданий умеет запускать
    /// процесс с повышением прав без интерактивного подтверждения пользователем.
    /// </summary>
    public static class StartupTaskService
    {
        private const string TaskName = "TaskbarHardwareMonitor_AutoStart";

        /// <summary>Создаёт (или обновляет, если уже существует) задачу автозапуска для текущего .exe.</summary>
        public static bool Enable()
        {
            string? exePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(exePath))
                return false; // не удалось определить путь к текущему портативному исполняемому файлу

            // /Create — создать задачу; /F — перезаписать без подтверждения, если задача уже существует
            //            (например, после переноса портативной папки в другое место путь к .exe обновится).
            // /SC ONLOGON — запуск при входе текущего пользователя Windows в систему.
            // /RL HIGHEST — наивысший уровень прав (администратор) без диалога UAC при срабатывании задачи.
            string arguments =
                $"/Create /TN \"{TaskName}\" /TR \"\\\"{exePath}\\\"\" /SC ONLOGON /RL HIGHEST /F";

            return RunSchtasks(arguments);
        }

        /// <summary>Удаляет задачу автозапуска, если она существует.</summary>
        public static bool Disable()
        {
            if (!IsRegistered())
                return true; // задачи и так нет — считаем операцию успешной

            string arguments = $"/Delete /TN \"{TaskName}\" /F";
            return RunSchtasks(arguments);
        }

        /// <summary>Проверяет, зарегистрирована ли задача автозапуска в Планировщике заданий прямо сейчас.</summary>
        public static bool IsRegistered()
        {
            string arguments = $"/Query /TN \"{TaskName}\"";
            return RunSchtasks(arguments);
        }

        private static bool RunSchtasks(string arguments)
        {
            try
            {
                var startInfo = new ProcessStartInfo("schtasks.exe", arguments)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using Process? process = Process.Start(startInfo);
                if (process == null) return false;

                process.WaitForExit(5000);
                return process.ExitCode == 0;
            }
            catch (Exception)
            {
                // Отсутствие прав администратора, блокировка политиками безопасности или недоступность
                // schtasks.exe не должны ронять приложение — вызывающий код трактует false как "не удалось"
                // и откатывает состояние переключателя в UI.
                return false;
            }
        }
    }
}
