using System;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;

namespace SplitWireNative {
    public static class ClientIdentity {
        public static void SaveTextAtomic(string path, string text) {
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.WriteAllText(temporary, text, new UTF8Encoding(false));
                // Literal C# null avoids PowerShell 5.1's null-to-empty coercion.
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            } finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
        // Query-only access also works for this user's elevated engine without
        // requesting module-memory access or running the GUI as administrator.
        public static string GetPath(int processId) {
            IntPtr handle = OpenProcess(0x1000, false, processId);
            if (handle == IntPtr.Zero) return null;
            try {
                uint length = 32768;
                var path = new StringBuilder((int)length);
                return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
            } finally { CloseHandle(handle); }
        }
    }
}
