<#
    New-Project.ps1
    Разворачивает структуру solution "с нуля" средствами dotnet CLI и подключает
    все необходимые NuGet-пакеты. После выполнения скрипта скопируйте поверх
    сгенерированных файлов исходники из этого проекта (App.xaml, MainWindow.xaml,
    папки Models/Services/Native/Widgets/Controls) — они уже содержат рабочую логику.
#>

$projectName = "TaskbarHardwareMonitor"

Write-Host "=== Создание проекта $projectName (.NET 8, WPF) ===" -ForegroundColor Cyan

# 1. Базовый шаблон WPF-приложения
dotnet new wpf -n $projectName -o $projectName --framework net8.0

Set-Location $projectName

# 2. Переключаем TargetFramework на конкретную версию Windows SDK (10.0.19041.0) —
#    это даёт прямой доступ к проекциям WinRT (Windows.UI.Notifications) для Toast-уведомлений
#    без установки дополнительных NuGet-пакетов.
(Get-Content "$projectName.csproj") -replace "net8.0-windows", "net8.0-windows10.0.19041.0" |
    Set-Content "$projectName.csproj"

# 3. NuGet-пакеты: чтение датчиков оборудования + современный Fluent UI
dotnet add package LibreHardwareMonitorLib --version 0.9.4
dotnet add package WPF-UI --version 3.0.5

Write-Host "Проект создан в папке .\$projectName" -ForegroundColor Green
Write-Host "Теперь скопируйте файлы исходников поверх сгенерированных (App.xaml/.cs, MainWindow.xaml/.cs," -ForegroundColor Yellow
Write-Host "app.manifest и папки Models/Services/Native/Widgets/Controls)." -ForegroundColor Yellow
