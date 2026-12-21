using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Figma2Pdl
{
    /// <summary>Captures the real Graphics Designer rendering (physical pixels) for visual verification.</summary>
    public static class ScreenCapture
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hwnd, int cmd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);

        static bool dpiSet;
        public static string EnsureDpiAware()
        {
            if (dpiSet) return "already";
            dpiSet = true;
            try { if (SetProcessDpiAwarenessContext(new IntPtr(-4))) return "per-monitor-v2"; } catch (EntryPointNotFoundException) { }
            return SetProcessDPIAware() ? "system" : "failed";
        }

        public static IntPtr DesignerWindow()
        {
            foreach (var p in Process.GetProcessesByName("Grafexe"))
            {
                p.Refresh();
                if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
            }
            return IntPtr.Zero;
        }

        public static Bitmap CaptureWindow(IntPtr hwnd)
        {
            if (IsIconic(hwnd)) ShowWindow(hwnd, 3);
            RECT r; GetWindowRect(hwnd, out r);
            int w = Math.Max(1, r.Right - r.Left), h = Math.Max(1, r.Bottom - r.Top);
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(bmp))
            {
                IntPtr hdc = g.GetHdc();
                try { PrintWindow(hwnd, hdc, 2); } finally { g.ReleaseHdc(hdc); }
            }
            return bmp;
        }

        /// <summary>Finds the picture area by two pure-magenta markers placed at the top-left and bottom-right picture corners.</summary>
        public static Rectangle FindMarkers(Bitmap bmp, out int count)
        {
            int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1; count = 0;
            var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try
            {
                int stride = data.Stride; byte[] row = new byte[stride];
                for (int y = 0; y < bmp.Height; y++)
                {
                    Marshal.Copy(new IntPtr(data.Scan0.ToInt64() + (long)y * stride), row, 0, stride);
                    for (int x = 0; x < bmp.Width; x++)
                    {
                        int i = x * 4; // BGRA
                        if (row[i] >= 245 && row[i + 1] <= 10 && row[i + 2] >= 245)
                        {
                            count++;
                            if (x < minX) minX = x; if (y < minY) minY = y; if (x > maxX) maxX = x; if (y > maxY) maxY = y;
                        }
                    }
                }
            }
            finally { bmp.UnlockBits(data); }
            return count == 0 ? Rectangle.Empty : Rectangle.FromLTRB(minX, minY, maxX + 1, maxY + 1);
        }
    }
}