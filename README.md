# TaskbarHardwareMonitor

**A lightweight hardware monitor that lives on your Windows 11 taskbar.**

TaskbarHardwareMonitor displays real-time CPU, GPU, RAM, network, and temperature metrics directly on the taskbar — no extra windows, no clutter. Hover over the widget to see a detailed flyout card with 60-second graphs, top processes, and active network connections.

---

## 🇬🇧 English

### ✨ Features

- **Taskbar & Floating placement** — sits neatly on the Windows 11 taskbar (left or right side), or floats anywhere on the screen with position lock
- **Customizable icons & colors** — choose vector icons instead of text labels, set per-sensor colors, and match your system theme (Dark, Light, or System)
- **Flyout card** — hover to reveal 60-second sparkline history graphs for CPU, GPU, RAM, and temperatures
- **Top processes & network** — see which apps consume the most CPU resources and track active connections right inside the flyout
- **Portable & UAC-free** — runs from any folder as a single executable, no installation required
- **Bilingual UI** — instant switching between English and Russian

### 📸 Screenshots

| Settings & Widget | Taskbar Widget | Flyout Card |
| :---: | :---: | :---: |
| ![Settings](screenshots/1.png) | ![Widget](screenshots/2.png) | ![Flyout](screenshots/3.png) |

### 📥 Installation

1. Go to the **[Releases](../../releases)** page.
2. Download the latest `TaskbarHardwareMonitor-v1.0.0-win-x64.zip`.
3. Extract it to any folder (e.g. `C:\Tools\TaskbarHardwareMonitor`).
4. Run `TaskbarHardwareMonitor.exe` — that's it!

> 💡 To start with Windows automatically without UAC prompts, enable the autostart toggle inside the app settings.

### 🛠️ Building from source

```powershell
git clone https://github.com
cd TaskbarHardwareMonitor
dotnet publish .\TaskbarHardwareMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:PublishTrimmed=false -o .\publish
```

### 🙏 Support the Project

If you find this tool useful, consider supporting its development:

- **Boosty**: <https://boosty.to>
- **USDT (Polygon)**: `0x31D025be28B9C0b605F3E1EadBA22FAf8C2a84eB`

### 📄 License

This project is licensed under the [MIT License](LICENSE).

### 🧩 Third-party libraries

See [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for details on the open-source libraries used:

- [LibreHardwareMonitorLib](https://github.com) — MPL-2.0
- [WPF-UI](https://github.com) — MIT

---

## 🇷🇺 Русский

### ✨ Возможности

- **Размещение на панели задач и плавающий режим** — работает прямо на панели задач Windows 11 (слева или справа возле трея) или в любой точке экрана с фиксацией позиции
- **Настройка иконок и цветов** — векторные иконки вместо текстовых подписей, индивидуальные цвета датчиков и поддержка тёмной, светлой и системной тем
- **Всплывающая карточка (Flyout)** — при наведении отображаются графики истории за последние 60 секунд (ЦП, ГП, ОЗУ, температуры)
- **Топ процессов и сеть** — прямо в карточке видно, какие приложения нагружают процессор и какие сетевые соединения активны
- **Портативность без UAC** — запускается из любой папки одним файлом без установки
- **Двуязычный интерфейс** — мгновенное переключение между русским и английским языками

### 📸 Скриншоты

| Настройки и виджет | Виджет на панели задач | Всплывающая карточка |
| :---: | :---: | :---: |
| ![Настройки](screenshots/1.png) | ![Виджет](screenshots/2.png) | ![Карточка](screenshots/3.png) |

### 📥 Установка

1. Перейдите на страницу **[Releases](../../releases)**.
2. Скачайте архив `TaskbarHardwareMonitor-v1.0.0-win-x64.zip` последней версии.
3. Распакуйте в любую папку (например, `C:\Tools\TaskbarHardwareMonitor`).
4. Запустите `TaskbarHardwareMonitor.exe` — готово!

> 💡 Чтобы программа запускалась вместе с Windows без окон UAC, включите переключатель автозапуска в настройках приложения.

### 🛠️ Сборка из исходников

```powershell
git clone https://github.com
cd TaskbarHardwareMonitor
dotnet publish .\TaskbarHardwareMonitor.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:PublishReadyToRun=true -p:PublishTrimmed=false -o .\publish
```

### 🙏 Поддержать разработку

Если программа оказалась полезной, вы можете поддержать её развитие:

- **Boosty**: <https://boosty.to>
- **USDT (Polygon)**: `0x31D025be28B9C0b605F3E1EadBA22FAf8C2a84eB`

### 📄 Лицензия

Проект распространяется под лицензией [MIT](LICENSE).

### 🧩 Сторонние библиотеки

Подробности об используемых открытых библиотеках — в файле [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt):

- [LibreHardwareMonitorLib](https://github.com) — MPL-2.0
- [WPF-UI](https://github.com) — MIT
