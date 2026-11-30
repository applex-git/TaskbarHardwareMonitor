@echo off
chcp 65001 >nul
echo ========================================
echo  Генерация иконки приложения
echo ========================================
echo.

cd /d "%~dp0..\bin\Debug\win-x64"

if not exist TaskbarHardwareMonitor.exe (
    echo Ошибка: TaskbarHardwareMonitor.exe не найден
    echo Сначала соберите проект: dotnet build
    pause
    exit /b 1
)

echo Запуск генерации иконки...
echo.

TaskbarHardwareMonitor.exe /generate-icon

echo.
echo ========================================
echo  Готово!
echo ========================================
echo.
echo Иконка сохранена в: ..\..\..\Resources\app.ico
echo.
pause
