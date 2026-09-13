using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KmaoLink
{
    /// <summary>
    /// 单实例管理。
    /// 相比原实现：mutex 使用 Global\ 前缀（覆盖多用户会话），
    /// 并且第二个实例会通过广播消息唤起已有窗口，而不是只弹一个提示框。
    /// </summary>
    internal static class SingleInstance
    {
        public static event Action? ShowRequested;

        private const string GlobalName = @"Global\KmaoLink_SingleInstance";
        private const string LocalName = @"Local\KmaoLink_SingleInstance";

        private static Mutex? _mutex;
        private static readonly uint ShowMessageId = NativeMethods.RegisterWindowMessage("KmaoLink_ShowWindow");

        public static bool TryAcquire()
        {
            foreach (var name in new[] { GlobalName, LocalName })
            {
                try
                {
                    var m = new Mutex(true, name, out bool created);
                    if (created)
                    {
                        _mutex = m;
                        return true;
                    }
                    m.Dispose();
                }
                catch
                {
                    /* 该命名空间不可用时尝试下一个 */
                }
            }
            return false;
        }

        /// <summary>通知已经运行的实例显示窗口</summary>
        public static void SignalExistingInstance()
        {
            if (ShowMessageId != 0)
                NativeMethods.PostMessage(NativeMethods.HWND_BROADCAST, ShowMessageId, IntPtr.Zero, IntPtr.Zero);
        }

        /// <summary>在 UI 线程创建监听窗口，返回后需保留引用直到程序退出</summary>
        public static IDisposable StartListening() => new ListenerWindow(ShowMessageId);

        public static void Release()
        {
            _mutex?.ReleaseMutex();
            _mutex?.Dispose();
            _mutex = null;
        }

        private sealed class ListenerWindow : NativeWindow, IDisposable
        {
            private readonly uint _msgId;

            public ListenerWindow(uint msgId)
            {
                _msgId = msgId;
                CreateHandle(new CreateParams { Caption = "KmaoLink_SingleInstance" });

                // 允许低完整性级别（非管理员）进程向本进程投递该消息，
                // 否则程序以管理员运行后，普通权限的第二个实例无法唤起它。
                if (Handle != IntPtr.Zero && msgId != 0)
                    NativeMethods.ChangeWindowMessageFilterEx(Handle, msgId, NativeMethods.MSGFLT_ALLOW, IntPtr.Zero);
            }

            protected override void WndProc(ref Message m)
            {
                if (_msgId != 0 && unchecked((uint)m.Msg) == _msgId)
                {
                    ShowRequested?.Invoke();
                    m.Result = (IntPtr)1;
                    return;
                }
                base.WndProc(ref m);
            }

            public void Dispose()
            {
                if (Handle != IntPtr.Zero) DestroyHandle();
            }
        }

        private static class NativeMethods
        {
            public const uint MSGFLT_ALLOW = 1;
            public static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

            [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
            public static extern uint RegisterWindowMessage(string lpString);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

            [DllImport("user32.dll", SetLastError = true)]
            [return: MarshalAs(UnmanagedType.Bool)]
            public static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action,
                IntPtr changeFilterStruct);
        }
    }
}
