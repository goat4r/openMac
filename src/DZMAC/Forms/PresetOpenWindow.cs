using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows.Forms;

namespace Dzmac.Forms
{
    internal sealed class PresetOpenWindow : NativeWindow, IDisposable
    {
        private const int CopyDataMessage = 0x004A;
        private const int MaximumPathLength = 32_767;
        private const uint AbortIfHung = 0x0002;
        private static readonly IntPtr MessageOnlyWindow = new IntPtr(-3);
        private static readonly UIntPtr PresetOpenTag = new UIntPtr(0x4F4D5450u);
        private readonly Func<string?, bool> _acceptRequest;

        public PresetOpenWindow(string name, Func<string?, bool> acceptRequest)
        {
            _acceptRequest = acceptRequest;
            CreateHandle(new CreateParams { Caption = name, Parent = MessageOnlyWindow });
        }

        public static IntPtr Find(string name) => FindWindowEx(MessageOnlyWindow, IntPtr.Zero, null, name);

        public static bool TrySend(IntPtr window, string? path)
        {
            if (path?.Length > MaximumPathLength)
            {
                return false;
            }

            var buffer = path is null ? IntPtr.Zero : Marshal.StringToHGlobalUni(path);
            try
            {
                var data = new CopyData
                {
                    Tag = PresetOpenTag,
                    ByteCount = (path?.Length ?? 0) * sizeof(char),
                    Buffer = buffer,
                };
                if (GetWindowThreadProcessId(window, out var processId) != 0)
                {
                    _ = AllowSetForegroundWindow(processId);
                }

                return SendMessageTimeout(window, CopyDataMessage, IntPtr.Zero, ref data, AbortIfHung, 2000, out var accepted) != IntPtr.Zero
                    && accepted == new UIntPtr(1u);
            }
            finally
            {
                if (buffer != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
        }

        public static bool TryNormalizePath(string input, out string? path)
        {
            path = null;
            try
            {
                var fullPath = Path.GetFullPath(input);
                if (fullPath.Length > MaximumPathLength
                    || !string.Equals(Path.GetExtension(fullPath), ".tpf", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                path = fullPath;
                return true;
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException
                || ex is PathTooLongException || ex is SecurityException)
            {
                return false;
            }
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == CopyDataMessage && message.LParam != IntPtr.Zero)
            {
                var data = Marshal.PtrToStructure<CopyData>(message.LParam);
                if (data.Tag == PresetOpenTag)
                {
                    message.Result = TryReceive(data) ? new IntPtr(1) : IntPtr.Zero;
                    return;
                }
            }

            base.WndProc(ref message);
        }

        private bool TryReceive(CopyData data)
        {
            if (data.ByteCount == 0)
            {
                return _acceptRequest(null);
            }

            if (data.Buffer == IntPtr.Zero || data.ByteCount < 0 || (data.ByteCount & 1) != 0
                || data.ByteCount > MaximumPathLength * sizeof(char))
            {
                return false;
            }

            var value = Marshal.PtrToStringUni(data.Buffer, data.ByteCount / sizeof(char));
            return value is not null && TryNormalizePath(value, out var path)
                && string.Equals(value, path, StringComparison.OrdinalIgnoreCase) && _acceptRequest(path);
        }

        public void Dispose() => DestroyHandle();

        [StructLayout(LayoutKind.Sequential)]
        private struct CopyData
        {
            public UIntPtr Tag;
            public int ByteCount;
            public IntPtr Buffer;
        }

        [DllImport("user32.dll", EntryPoint = "FindWindowExW", ExactSpelling = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string? className, string name);

        [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", ExactSpelling = true)]
        private static extern IntPtr SendMessageTimeout(IntPtr window, int message, IntPtr wParam, ref CopyData data,
            uint flags, uint timeout, out UIntPtr result);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(uint processId);
    }
}
