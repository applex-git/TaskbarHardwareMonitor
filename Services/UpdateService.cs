using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Информация о доступной версии обновления.
    /// </summary>
    public class UpdateInfo
    {
        public Version Version { get; set; } = new(0, 0, 0);
        public string ReleaseNotes { get; set; } = string.Empty;
        public string DownloadUrl { get; set; } = string.Empty;
    }

    /// <summary>
    /// Сервис проверки и установки обновлений через GitHub Releases API.
    /// </summary>
    public class UpdateService
    {
        private const string GitHubApiUrl = "https://api.github.com/repos/applex-git/TaskbarHardwareMonitor/releases/latest";
        private const string UserAgent = "TaskbarHardwareMonitor";

        /// <summary>
        /// Проверяет наличие новой версии на GitHub Releases.
        /// </summary>
        /// <returns>Информация об обновлении или null, если обновление не требуется.</returns>
        public async Task<UpdateInfo?> CheckForUpdatesAsync()
        {
            try
            {
                using var httpClient = new HttpClient();
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                httpClient.Timeout = TimeSpan.FromSeconds(5);

                var response = await httpClient.GetStringAsync(GitHubApiUrl);
                using var document = JsonDocument.Parse(response);
                var root = document.RootElement;

                // Парсим tag_name (убираем префикс "v")
                var tagName = root.GetProperty("tag_name").GetString() ?? "0.0.0";
                if (tagName.StartsWith("v", StringComparison.OrdinalIgnoreCase))
                    tagName = tagName.Substring(1);

                if (!Version.TryParse(tagName, out var remoteVersion))
                    return null;

                // Получаем текущую версию сборки
                var currentVersion = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);

                // Сравниваем версии
                if (remoteVersion <= currentVersion)
                    return null;

                // Парсим описание релиза
                var releaseNotes = root.TryGetProperty("body", out var bodyElement)
                    ? bodyElement.GetString() ?? string.Empty
                    : string.Empty;

                // Ищем ссылку на .zip или .exe в assets
                var downloadUrl = string.Empty;
                if (root.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assetsElement.EnumerateArray())
                    {
                        if (asset.TryGetProperty("browser_download_url", out var urlElement))
                        {
                            var url = urlElement.GetString() ?? string.Empty;
                            if (url.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
                                url.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                            {
                                downloadUrl = url;
                                break;
                            }
                        }
                    }
                }

                if (string.IsNullOrEmpty(downloadUrl))
                    return null;

                return new UpdateInfo
                {
                    Version = remoteVersion,
                    ReleaseNotes = releaseNotes,
                    DownloadUrl = downloadUrl
                };
            }
            catch
            {
                // Ошибка проверки обновлений не должна мешать работе приложения
                return null;
            }
        }

        /// <summary>
        /// Скачивает и устанавливает обновление.
        /// </summary>
        /// <param name="updateInfo">Информация об обновлении.</param>
        /// <param name="progress">Прогресс скачивания (0.0 - 1.0).</param>
        public async Task DownloadAndInstallUpdateAsync(UpdateInfo updateInfo, IProgress<double>? progress = null)
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "TaskbarHardwareMonitor_Update");
            var zipPath = Path.Combine(tempDir, "update.zip");

            try
            {
                // Создаём временную директорию
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
                Directory.CreateDirectory(tempDir);

                // Скачиваем архив
                using var httpClient = new HttpClient();
                httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
                httpClient.Timeout = TimeSpan.FromMinutes(10);

                using var response = await httpClient.GetAsync(updateInfo.DownloadUrl, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                var totalBytes = response.Content.Headers.ContentLength ?? -1L;
                using var contentStream = await response.Content.ReadAsStreamAsync();
                using var fileStream = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 8192, true);

                var buffer = new byte[8192];
                var bytesRead = 0L;
                int read;

                while ((read = await contentStream.ReadAsync(buffer, 0, buffer.Length)) > 0)
                {
                    await fileStream.WriteAsync(buffer, 0, read);
                    bytesRead += read;

                    if (totalBytes > 0 && progress != null)
                    {
                        progress.Report((double)bytesRead / totalBytes);
                    }
                }

                fileStream.Close();
                contentStream.Close();

                // Распаковываем архив
                var extractDir = Path.Combine(tempDir, "extracted");
                ZipFile.ExtractToDirectory(zipPath, extractDir);

                // Ищем новый .exe
                var newExePath = Directory.GetFiles(extractDir, "TaskbarHardwareMonitor.exe", SearchOption.AllDirectories).FirstOrDefault();
                if (string.IsNullOrEmpty(newExePath))
                    throw new Exception("Не найден TaskbarHardwareMonitor.exe в архиве обновления");

                var currentExePath = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (string.IsNullOrEmpty(currentExePath))
                    throw new Exception("Не удалось определить путь к текущему исполняемому файлу");

                // Формируем однострочный PowerShell-скрипт самозамены
                var psScript = $"Start-Sleep -Seconds 2; Copy-Item -LiteralPath '{newExePath}' -Destination '{currentExePath}' -Force; Start-Process -LiteralPath '{currentExePath}'; Remove-Item -LiteralPath '{tempDir}' -Recurse -Force -ErrorAction SilentlyContinue";

                // Кодируем скрипт в Base64 (UTF-16LE) для -EncodedCommand
                var encodedCommand = Convert.ToBase64String(Encoding.Unicode.GetBytes(psScript));

                // Запускаем powershell.exe скрыто, без профиля и без окна
                var startInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -EncodedCommand {encodedCommand}",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };

                Process.Start(startInfo);

                // Завершаем текущее приложение
                System.Windows.Application.Current.Shutdown();
            }
            catch
            {
                // При ошибке пытаемся удалить временную директорию
                try
                {
                    if (Directory.Exists(tempDir))
                        Directory.Delete(tempDir, true);
                }
                catch { }

                throw;
            }
        }
    }
}
