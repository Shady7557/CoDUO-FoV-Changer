using ProcessExtensions;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CoDUO_FoV_Changer.Util
{
    internal static class GameWindowFixer
    {
        // The game's fullscreen window is created WS_EX_TOPMOST and without a minimize box, so anything you
        // alt-tab to gets drawn underneath it. Both are fixable from outside the process.

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;

        private const int WS_MINIMIZEBOX = 0x00020000;
        private const int WS_EX_TOPMOST = 0x00000008;

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;

        private static readonly IntPtr HWND_NOTOPMOST = new IntPtr(-2);

        // Style and exstyle stay 32-bit DWORDs on x64, so the int variants work no matter which bitness we run as.
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public static void Apply(Process process)
        {
            if (process == null)
                return;

            try
            {
                // Process.HasExited throws access denied when the game is elevated and we aren't. This just returns false,
                // which is the right answer anyway: UIPI blocks us from touching a higher integrity level's window.
                if (!ProcessExtension.IsProcessAlive(process.Id))
                    return;

                // MainWindowHandle is cached on the Process object, and a vid_restart recreates the game's window.
                process.Refresh();

                var hWnd = process.MainWindowHandle;

                if (hWnd == IntPtr.Zero)
                    return;

                if ((GetWindowLong(hWnd, GWL_EXSTYLE) & WS_EX_TOPMOST) != 0)
                    SetWindowPos(hWnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

                var style = GetWindowLong(hWnd, GWL_STYLE);

                // GetWindowLong hands back 0 on failure, and writing that back would strip every style the window has.
                if (style == 0 || (style & WS_MINIMIZEBOX) != 0)
                    return;

                SetWindowLong(hWnd, GWL_STYLE, style | WS_MINIMIZEBOX);
                SetWindowPos(hWnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOZORDER | SWP_FRAMECHANGED);
            }
            catch (Exception ex)
            {
                AppErrors.Log("Adjusting game window style", ex);
            }
        }
    }
}
