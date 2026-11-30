using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace TaskbarHardwareMonitor.Native
{
    /// <summary>
    /// Низкоуровневые Win32 API, необходимые для позиционирования виджета над панелью задач,
    /// регистрации AppUserModelID (для Toast-уведомлений), эффекта Acrylic Blur и сопоставления TCP-соединений с PID.
    /// </summary>
    internal static class Win32Interop
    {
        #region Работа с окном панели задач (Shell_TrayWnd) и Topmost Z-порядком

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOACTIVATE = 0x0010;

        /// <summary>Возвращает хэндл главного окна панели задач Shell_TrayWnd.</summary>
        public static IntPtr FindTaskbarWindow() => FindWindow("Shell_TrayWnd", null);

        /// <summary>Возвращает экранные координаты панели задач (в физических пикселях текущего монитора).</summary>
        public static bool TryGetTaskbarRect(out RECT rect)
        {
            IntPtr taskbar = FindTaskbarWindow();
            if (taskbar == IntPtr.Zero) { rect = default; return false; }
            return GetWindowRect(taskbar, out rect);
        }

        /// <summary>
        /// Принудительно поднимает окно в самый верх Z-порядка поверх панели задач (HWND_TOPMOST | SWP_NOACTIVATE).
        /// </summary>
        public static void EnsureTopmost(IntPtr hwnd)
        {
            if (hwnd != IntPtr.Zero)
                SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }

        #endregion

        #region Acrylic / BlurBehind эффект подложки

        [DllImport("user32.dll")]
        private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

        private enum AccentState
        {
            ACCENT_DISABLED = 0,
            ACCENT_ENABLE_GRADIENT = 1,
            ACCENT_ENABLE_TRANSPARENTGRADIENT = 2,
            ACCENT_ENABLE_BLURBEHIND = 3,
            ACCENT_ENABLE_ACRYLICBLURBEHIND = 4,
            ACCENT_INVALID_STATE = 5
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            public AccentState AccentState;
            public int AccentFlags;
            public int GradientColor;
            public int AnimationId;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WindowCompositionAttributeData
        {
            public int Attribute;
            public IntPtr Data;
            public int SizeOfData;
        }

        private const int WCA_ACCENT_POLICY = 19;

        /// <summary>
        /// Включает или отключает аппаратный эффект размытия подложки (Acrylic / BlurBehind) для HWND.
        /// </summary>
        public static void SetAcrylicBlur(IntPtr hwnd, bool enable, uint gradientColor = 0x99181818)
        {
            if (hwnd == IntPtr.Zero) return;

            var accent = new AccentPolicy
            {
                AccentState = enable ? AccentState.ACCENT_ENABLE_ACRYLICBLURBEHIND : AccentState.ACCENT_DISABLED,
                AccentFlags = enable ? 2 : 0,
                GradientColor = enable ? unchecked((int)gradientColor) : 0
            };

            int sizeOfAccent = Marshal.SizeOf(accent);
            IntPtr accentPtr = Marshal.AllocHGlobal(sizeOfAccent);
            try
            {
                Marshal.StructureToPtr(accent, accentPtr, false);
                var data = new WindowCompositionAttributeData
                {
                    Attribute = WCA_ACCENT_POLICY,
                    Data = accentPtr,
                    SizeOfData = sizeOfAccent
                };
                SetWindowCompositionAttribute(hwnd, ref data);
            }
            catch
            {
                // Если API недоступно на конкретной сборке ОС, остаётся WPF-подложка
            }
            finally
            {
                Marshal.FreeHGlobal(accentPtr);
            }
        }

        #endregion

        #region AppUserModelID для системных Toast-уведомлений

        [DllImport("shell32.dll", SetLastError = true)]
        private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

        /// <summary>
        /// Регистрирует AppUserModelID текущего процесса.
        /// </summary>
        public static void RegisterAppUserModelId(string appId) => SetCurrentProcessExplicitAppUserModelID(appId);

        #endregion

        #region Сопоставление TCP-соединений с PID (для топ-3 процессов по сети во Flyout)

        [DllImport("iphlpapi.dll", SetLastError = true)]
        private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int dwOutBufLen, bool sort, int ipVersion, int tblClass, int reserved);

        private const int AF_INET = 2;
        private const int TCP_TABLE_OWNER_PID_ALL = 5;

        /// <summary>Состояние TCP-соединения ESTABLISHED согласно MIB-II (RFC 1213).</summary>
        public const int MIB_TCP_STATE_ESTAB = 5;

        [StructLayout(LayoutKind.Sequential)]
        private struct MIB_TCPROW_OWNER_PID
        {
            public uint state;
            public uint localAddr;
            public uint localPort;
            public uint remoteAddr;
            public uint remotePort;
            public uint owningPid;
        }

        public readonly record struct TcpConnectionOwner(int Pid, int State);

        /// <summary>
        /// Возвращает список всех текущих TCP-соединений (IPv4) с владеющим PID и состоянием.
        /// </summary>
        public static List<TcpConnectionOwner> GetTcpConnectionsWithOwnerPid()
        {
            var result = new List<TcpConnectionOwner>();
            int bufferSize = 0;

            GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
            if (bufferSize <= 0) return result;

            IntPtr buffer = Marshal.AllocHGlobal(bufferSize);
            try
            {
                uint ret = GetExtendedTcpTable(buffer, ref bufferSize, true, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
                if (ret != 0) return result;

                int numEntries = Marshal.ReadInt32(buffer);
                IntPtr rowPtr = IntPtr.Add(buffer, sizeof(int));
                int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

                for (int i = 0; i < numEntries; i++)
                {
                    var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(IntPtr.Add(rowPtr, i * rowSize));
                    result.Add(new TcpConnectionOwner((int)row.owningPid, (int)row.state));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }

            return result;
        }

        #endregion
    }
}
