<#
    Publish-Portable.ps1
    Собирает полностью портативный однофайловый .exe TaskbarHardwareMonitor.
    Запускать из папки, содержащей TaskbarHardwareMonitor.csproj.

    Пример запуска:
        .\Scripts\Publish-Portable.ps1
        .\Scripts\Publish-Portable.ps1 -Configuration Release -OutputDir .\publish
#>

param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [string]$OutputDir = ".\publish"
)

Write-Host "=== Сборка портативной версии Taskbar Hardware Monitor ===" -ForegroundColor Cyan

# 1. Восстановление NuGet-пакетов (LibreHardwareMonitorLib, WPF-UI)
dotnet restore

# 2. Публикация в один исполняемый файл: Self-Contained + SingleFile + сжатие нативных библиотек.
#    Все параметры дублируют то, что уже прописано в TaskbarHardwareMonitor.csproj —
#    указаны явно, чтобы команда работала и без изменения .csproj.
dotnet publish .\TaskbarHardwareMonitor.csproj `
    -c $Configuration `
    -r $Runtime `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:PublishTrimmed=false `
    -o $OutputDir

if ($LASTEXITCODE -ne 0) {
    Write-Host "Сборка завершилась с ошибкой (код $LASTEXITCODE)." -ForegroundColor Red
    exit $LASTEXITCODE
}

Write-Host "Готово! Портативный .exe находится в: $OutputDir" -ForegroundColor Green
Write-Host "Папку можно скопировать на любой ПК с Windows 10/11 x64 — установка не требуется." -ForegroundColor Green
Write-Host "При первом запуске потребуется подтверждение UAC (требуются права администратора для WinRing0)." -ForegroundColor Yellow
