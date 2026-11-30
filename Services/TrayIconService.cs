using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using Application = System.Windows.Application;

namespace TaskbarHardwareMonitor.Services
{
    /// <summary>
    /// Сервис управления иконкой в системном трее Windows (NotifyIcon).
    /// Гарантирует наличие фирменной иконки (Fluent Design «Пульс и чип»),
    /// показ контекстного меню и восстановление окна по двойному клику.
    /// </summary>
    public sealed class TrayIconService : IDisposable
    {
        private NotifyIcon? _notifyIcon;
        private ToolStripMenuItem? _pauseMenuItem;
        private readonly Action _onOpenSettings;
        private readonly Action<bool> _onTogglePause;
        private readonly Action _onExit;
        private bool _isPaused;

        public TrayIconService(Action onOpenSettings, Action<bool> onTogglePause, Action onExit)
        {
            _onOpenSettings = onOpenSettings;
            _onTogglePause = onTogglePause;
            _onExit = onExit;

            InitializeTrayIcon();
        }

        private void InitializeTrayIcon()
        {
            Icon icon = LoadOrGenerateAppIcon();

            // Формируем текст подсказки с версией
            string tooltipText = "Taskbar Hardware Monitor";
            try
            {
                var version = Assembly.GetExecutingAssembly().GetName().Version;
                if (version != null)
                {
                    tooltipText = $"Taskbar Hardware Monitor v{version.Major}.{version.Minor}.{version.Build}";
                }
            }
            catch { /* игнорируем ошибки получения версии */ }

            _notifyIcon = new NotifyIcon
            {
                Icon = icon,
                Text = tooltipText,
                Visible = true
            };

            // Двойной клик левой кнопкой мыши открывает окно настроек
            _notifyIcon.DoubleClick += (_, _) => _onOpenSettings?.Invoke();

            // Одиночный левый клик тоже открывает окно настроек
            _notifyIcon.MouseClick += (_, args) =>
            {
                if (args.Button == MouseButtons.Left)
                    _onOpenSettings?.Invoke();
            };

            // Контекстное меню по правому клику
            var menu = new ContextMenuStrip();

            var openSettingsItem = new ToolStripMenuItem(LocalizationService.GetString("Tray_OpenSettings"), null, (_, _) => _onOpenSettings?.Invoke())
            {
                Font = new Font(menu.Font, FontStyle.Bold)
            };

            _pauseMenuItem = new ToolStripMenuItem(LocalizationService.GetString("Tray_PauseMonitoring"), null, (_, _) =>
            {
                _isPaused = !_isPaused;
                UpdatePauseState(_isPaused);
                _onTogglePause?.Invoke(_isPaused);
            });

            var exitItem = new ToolStripMenuItem(LocalizationService.GetString("Tray_Exit"), null, (_, _) => _onExit?.Invoke());

            menu.Items.Add(openSettingsItem);
            menu.Items.Add(_pauseMenuItem);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(exitItem);

            _notifyIcon.ContextMenuStrip = menu;
        }

        public void UpdatePauseState(bool isPaused)
        {
            _isPaused = isPaused;
            if (_pauseMenuItem != null)
            {
                _pauseMenuItem.Text = isPaused
                    ? LocalizationService.GetString("Tray_ResumeMonitoring")
                    : LocalizationService.GetString("Tray_PauseMonitoring");
            }
        }

        public static Icon LoadOrGenerateAppIcon()
        {
            // 1. Попытка загрузить из встроенного WPF-ресурса pack://application:,,,/Resources/app.ico
            try
            {
                var uri = new Uri("pack://application:,,,/Resources/app.ico", UriKind.Absolute);
                var streamInfo = Application.GetResourceStream(uri);
                if (streamInfo?.Stream != null)
                {
                    using (streamInfo.Stream)
                    {
                        return new Icon(streamInfo.Stream);
                    }
                }
            }
            catch { }

            // 2. Попытка загрузить напрямую из файла Resources/app.ico
            string localPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Resources", "app.ico");
            try
            {
                if (File.Exists(localPath))
                {
                    return new Icon(localPath);
                }
            }
            catch { }

            // 3. Создание и сохранение иконки на диск, если отсутствует
            try
            {
                string dir = Path.GetDirectoryName(localPath)!;
                if (!Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                GenerateMultiResIcoFile(localPath);
                if (File.Exists(localPath))
                    return new Icon(localPath);
            }
            catch { }

            // 4. Резервная программная отрисовка 16x16 в памяти через GetHicon()
            return CreateInMemoryFallbackIcon(16);
        }

        public static Icon CreateInMemoryFallbackIcon(int size = 16)
        {
            using Bitmap bmp = DrawIconBitmap(size);
            IntPtr hIcon = bmp.GetHicon();
            return Icon.FromHandle(hIcon);
        }

        public static void GenerateMultiResIcoFile(string targetIcoPath)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 256 };
            var pngBytesList = new List<byte[]>();

            foreach (int sz in sizes)
            {
                using Bitmap bmp = DrawIconBitmap(sz);
                using var ms = new MemoryStream();
                bmp.Save(ms, ImageFormat.Png);
                pngBytesList.Add(ms.ToArray());
            }

            using var fs = File.Create(targetIcoPath);
            using var bw = new BinaryWriter(fs);

            // ICONDIR
            bw.Write((ushort)0); // Reserved
            bw.Write((ushort)1); // Type = ICO
            bw.Write((ushort)sizes.Length); // Image count

            int headerSize = 6 + (16 * sizes.Length);
            int offset = headerSize;

            for (int i = 0; i < sizes.Length; i++)
            {
                int sz = sizes[i];
                byte[] data = pngBytesList[i];

                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Width
                bw.Write((byte)(sz >= 256 ? 0 : sz)); // Height
                bw.Write((byte)0);                    // Color count
                bw.Write((byte)0);                    // Reserved
                bw.Write((ushort)1);                  // Planes
                bw.Write((ushort)32);                 // BitCount
                bw.Write((uint)data.Length);          // Bytes in res
                bw.Write((uint)offset);               // Image offset

                offset += data.Length;
            }

            for (int i = 0; i < sizes.Length; i++)
            {
                bw.Write(pngBytesList[i]);
            }

            bw.Flush();
        }

        private static Bitmap DrawIconBitmap(int size)
        {
            var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);

            // Базовая сетка: все координаты в долях от size
            float s = size;
            
            // Отступ от краёв холста (8% от размера)
            float pad = s * 0.08f;
            
            // Размер скруглённого квадрата (squircle)
            float box = s - pad * 2;
            var rect = new RectangleF(pad, pad, box, box);
            
            // Радиус скругления (~18% от размера)
            float radius = s * 0.18f;

            // Путь скруглённого квадрата
            using var path = new GraphicsPath();
            float d = radius * 2f;
            path.AddArc(rect.X, rect.Y, d, d, 180, 90);
            path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
            path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
            path.CloseFigure();

            // Плотный тёмно-синий градиент (#1E3A8A → #0F172A)
            using var gradientBrush = new LinearGradientBrush(
                rect, Color.FromArgb(255, 30, 58, 138), Color.FromArgb(255, 15, 23, 42),
                LinearGradientMode.Vertical);
            g.FillPath(gradientBrush, path);

            // Яркая голубая обводка (#38BDF8): толщина 6% от размера, минимум 1.5px
            float borderWidth = Math.Max(1.5f, s * 0.06f);
            using var borderPen = new Pen(Color.FromArgb(255, 56, 189, 248), borderWidth);
            g.DrawPath(borderPen, path);

            // Белая линия пульса (#FFFFFF) по центру
            // Область пульса: от pad + box * 0.2 до pad + box * 0.8
            float pulseLeft = pad + box * 0.2f;
            float pulseRight = pad + box * 0.8f;
            float pulseCenterY = s * 0.5f;
            
            // Толщина линии пульса: 9% от размера, минимум 2px
            float pulseWidth = Math.Max(2f, s * 0.09f);
            
            using var pulsePen = new Pen(Color.FromArgb(255, 255, 255, 255), pulseWidth)
            {
                StartCap = LineCap.Round,
                EndCap = LineCap.Round,
                LineJoin = LineJoin.Round
            };

            // 6 точек спарклайна пульса
            float pulseHeight = box * 0.3f; // Амплитуда пульса
            var pulsePts = new[]
            {
                new PointF(pulseLeft, pulseCenterY),
                new PointF(pulseLeft + (pulseRight - pulseLeft) * 0.2f, pulseCenterY),
                new PointF(pulseLeft + (pulseRight - pulseLeft) * 0.35f, pulseCenterY - pulseHeight),
                new PointF(pulseLeft + (pulseRight - pulseLeft) * 0.5f, pulseCenterY + pulseHeight),
                new PointF(pulseLeft + (pulseRight - pulseLeft) * 0.65f, pulseCenterY - pulseHeight * 0.5f),
                new PointF(pulseRight, pulseCenterY)
            };

            g.DrawLines(pulsePen, pulsePts);

            return bmp;
        }

        public void Dispose()
        {
            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }
        }
    }
}
