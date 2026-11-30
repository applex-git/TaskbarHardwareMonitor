# TaskbarHardwareMonitor

**A lightweight hardware monitor that lives on your Windows 11 taskbar.**

TaskbarHardwareMonitor displays real-time CPU, GPU, RAM and temperature metrics directly on the taskbar — no extra windows, no clutter. Hover over the icon to see a detailed flyout card with 60-second graphs and top processes.

---

## 🇬🇧 English

### ✨ Features

- **Taskbar placement** — sits neatly on the Windows 11 taskbar, or floats as a standalone widget
- **Customizable icons & colors** — pick what to show and match your accent color
- **Flyout card** — hover to reveal 60-second history graphs for CPU, GPU, RAM and temperatures
- **Top processes** — see which apps consume the most resources right inside the flyout
- **Portable & UAC-free** — runs from any folder, no admin rights required
- **Lightweight** — minimal CPU and memory footprint

### 📸 Screenshots

| Settings | Flyout card |
|----------|-------------|
| ![Settings](screenshots/settings.png) | ![Flyout](screenshots/flyout.png) |

### 📥 Installation

1. Go to the **[Releases](../../releases)** page.
2. Download the latest `TaskbarHardwareMonitor.zip`.
3. Extract it to any folder (e.g. `C:\Tools\TaskbarHardwareMonitor`).
4. Run `TaskbarHardwareMonitor.exe` — that's it!

> 💡 To start with Windows, add a shortcut to `shell:startup`.

### 🛠️ Building from source

```powershell
git clone https://github.com/Applex/TaskbarHardwareMonitor.git
cd TaskbarHardwareMonitor
dotnet publish -c Release -r win-x64 --self-contained false
```

### 🙏 Support the Project

If you find this tool useful, consider supporting its development:

- **Boosty**: <https://boosty.to/applex>
- **USDT (Polygon)**: `0x31D025be28B9C0b605F3E1EadBA22FAf8C2a84eB`

### 📄 License

This project is licensed under the [MIT License](LICENSE).

### 🧩 Third-party libraries

See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for details on the open-source libraries used:

- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) — MPL-2.0
- [WPF-UI](https://github.com/lepoco/wpfui) — MIT

---

## 🇷🇺 Русский

### ✨ Возможности

- **Размещение на панели задач** — работает прямо на панели задач Windows 11 или в плавающем режиме
- **Настройка иконок и цветов** — выбирайте, что показывать, и подстраивайте под тему системы
- **Всплывающая карточка** — при наведении отображаются графики загрузки за последние 60 секунд (ЦП, ГП, ОЗУ, температуры)
- **Топ процессов** — прямо в карточке видно, какие приложения потребляют больше всего ресурсов
- **Портативность без UAC** — запускается из любой папки, права администратора не требуются
- **Лёгкость** — минимальная нагрузка на процессор и память

### 📸 Скриншоты

| Настройки | Всплывающая карточка |
|-----------|----------------------|
| ![Настройки](screenshots/settings.png) | ![Карточка](screenshots/flyout.png) |

### 📥 Установка

1. Перейдите на страницу **[Releases](../../releases)**.
2. Скачайте архив `TaskbarHardwareMonitor.zip` последней версии.
3. Распакуйте в любую папку (например, `C:\Tools\TaskbarHardwareMonitor`).
4. Запустите `TaskbarHardwareMonitor.exe` — готово!

> 💡 Чтобы программа запускалась вместе с Windows, добавьте ярлык в `shell:startup`.

### 🛠️ Сборка из исходников

```powershell
git clone https://github.com/Applex/TaskbarHardwareMonitor.git
cd TaskbarHardwareMonitor
dotnet publish -c Release -r win-x64 --self-contained false
```

### 🙏 Поддержать разработку

Если программа оказалась полезной, вы можете поддержать её развитие:

- **Boosty**: <https://boosty.to/applex>
- **USDT (Polygon)**: `0x31D025be28B9C0b605F3E1EadBA22FAf8C2a84eB`

### 📄 Лицензия

Проект распространяется под лицензией [MIT](LICENSE).

### 🧩 Сторонние библиотеки

Подробности об используемых открытых библиотеках — в файле [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt):

- [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) — MPL-2.0
- [WPF-UI](https://github.com/lepoco/wpfui) — MIT
