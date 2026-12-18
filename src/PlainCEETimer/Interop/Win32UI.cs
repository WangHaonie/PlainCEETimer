using System;
using System.Buffers;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Security;
using System.Threading;
using System.Windows.Forms;
using PlainCEETimer.Modules;
using PlainCEETimer.Modules.Annotations.Fody;
using PlainCEETimer.Modules.Extensions;
using PlainCEETimer.UI;

namespace PlainCEETimer.Interop;

[NoConstants]
[SuppressUnmanagedCodeSecurity]
internal unsafe static class Win32UI
{
    private static List<IntPtr> UnmanagedWindows;
    private static readonly ThreadLocal<char[]> s_bufferClassName = new(() => ArrayPool<char>.Shared.Rent(s_cchBufferClassName), true);

    private const int s_cchBufferClassName = 32;

    static Win32UI()
    {
        App.Current.AppExit += static () =>
        {
            var values = s_bufferClassName.Values;

            if (values is { Count: var length } && length > 0)
            {
                for (int i = 0; i < length; i++)
                {
                    ArrayPool<char>.Shared.Return(values[i]);
                }
            }

            s_bufferClassName.Dispose();
        };
    }

    [DllImport(App.Gdi32Dll)]
    public static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport(App.Gdi32Dll)]
    public static extern bool DeleteObject(IntPtr hObject);

    [DllImport(App.Gdi32Dll)]
    public static extern COLORREF SetBkColor(IntPtr hdc, COLORREF color);

    [DllImport(App.Gdi32Dll)]
    public static extern COLORREF SetTextColor(IntPtr hdc, COLORREF color);

    [DllImport(App.Gdi32Dll)]
    public static extern IntPtr CreateSolidBrush(COLORREF color);

    [DllImport(App.Gdi32Dll)]
    public static extern int GetDeviceCaps(IntPtr hdc, int index);

    [DllImport(App.User32Dll)]
    public static extern void MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);

    [DllImport(App.User32Dll)]
    public static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    [DllImport(App.User32Dll)]
    public static extern bool RedrawWindow(IntPtr hWnd, IntPtr lprcUpdate, IntPtr hrgnUpdate, uint flags);

    [DllImport(App.User32Dll)]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport(App.User32Dll)]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport(App.User32Dll)]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport(App.User32Dll)]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);

    [DllImport(App.User32Dll)]
    public static extern bool SetWindowPos(IntPtr hWnd, nint hWndInsertAfter, int X, int Y, int cx, int cy, int uFlags);

    [DllImport(App.User32Dll, CharSet = CharSet.Unicode)]
    public static extern bool SetWindowText(IntPtr hWnd, string lpString);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetDlgItem(IntPtr hDlg, int nIDDlgItem);

    [DllImport(App.User32Dll)]
    public static extern bool SetDlgItemInt(IntPtr hDlg, int nIDDlgItem, int uValue, bool bSigned);

    [DllImport(App.User32Dll)]
    public static extern int GetDlgItemInt(IntPtr hDlg, int nIDDlgItem, ref bool lpTranslated, bool bSigned);

    [DllImport(App.User32Dll)]
    public static extern nint SendMessage(IntPtr hWnd, int msg, nint wParam, nint lParam);

    [DllImport(App.User32Dll)]
    public static extern bool DestroyIcon(HICON hIcon);

    [DllImport(App.User32Dll)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, Keys vk);

    [DllImport(App.User32Dll)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    [DllImport(App.User32Dll, CharSet = CharSet.Unicode)]
    public static extern uint RegisterWindowMessage(string lpString);

    [DllImport(App.User32Dll)]
    public static extern int FillRect(IntPtr hDC, ref RECT lprc, IntPtr hbr);

    [DllImport(App.User32Dll)]
    public static extern bool IsMenu(IntPtr hMenu);

    [DllImport(App.User32Dll)]
    public static extern bool IsWindow(IntPtr hWnd);

    [DllImport(App.User32Dll)]
    public static extern bool TrackPopupMenuEx(IntPtr hMenu, int uFlags, int x, int y, IntPtr hwnd, IntPtr lptpm);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetForegroundWindow();

    [DllImport(App.User32Dll)]
    public static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    [DllImport(App.User32Dll)]
    public static extern nint GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport(App.User32Dll, CharSet = CharSet.Unicode)]
    public static extern int GetClassName(IntPtr hWnd, char* lpClassName, int nMaxCount);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetShellWindow();

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetSystemMenu(IntPtr hWnd, bool bRevert);

    [DllImport(App.User32Dll)]
    public static extern bool EnableMenuItem(IntPtr hMenu, int uIDEnableItem, int uEnable);

    [DllImport(App.User32Dll)]
    public static extern int GetMenuItemCount(IntPtr hMenu);

    [DllImport(App.User32Dll)]
    public static extern bool CheckMenuRadioItem(IntPtr hmenu, int first, int last, int check, int flags);

    [DllImport(App.User32Dll, CharSet = CharSet.Unicode)]
    public static extern bool InsertMenu(IntPtr hMenu, int uPosition, int uFlags, long uIDNewItem, string lpNewItem);

    [DllImport(App.User32Dll)]
    public static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport(App.User32Dll)]
    public static extern int GetSystemMetricsForDpi(int nIndex, uint dpi);

    [DllImport(App.User32Dll)]
    public static extern int GetSystemMetrics(int nIndex);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetThreadDpiAwarenessContext();

    [DllImport(App.User32Dll)]
    public static extern IntPtr SetThreadDpiAwarenessContext(DpiAwarenessContext dpiContext);

    [DllImport(App.User32Dll)]
    public static extern bool AreDpiAwarenessContextsEqual(DpiAwarenessContext dpiContextA, IntPtr dpiContextB);

    [DllImport(App.User32Dll)]
    public static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport(App.User32Dll)]
    public static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport(App.User32Dll)]
    public static extern bool IsProcessDPIAware();

    [DllImport(App.User32Dll)]
    public static extern bool SetProcessDPIAware();

    [DllImport(App.ShcoreDll)]
    public static extern HRESULT GetProcessDpiAwareness(IntPtr hProcess, out int value);

    [DllImport(App.ShcoreDll)]
    public static extern HRESULT SetProcessDpiAwareness(int value);

    [DllImport(App.ShcoreDll)]
    public static extern HRESULT GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport(App.UxThemeDll, CharSet = CharSet.Unicode, ExactSpelling = true)]
    public static extern HRESULT SetWindowTheme(IntPtr hWnd, string pszSubAppName, string pszSubIdList);

    /*

    提取 DLL 里的图标参考:

    How can I use the images within shell32.dll in my C# project? - Stack Overflow
    https://stackoverflow.com/a/6873026/21094697

    */

    [DllImport(App.Shell32Dll, CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, out HICON phiconLarge, HICON* phiconSmall, int nIcons);

    [DllImport(App.NativesDll, EntryPoint = "#2")]
    public static extern bool PnRunColorDialog(IntPtr hWndOwner, WNDPROC lpfnHookProc, COLORREF* lpColor, COLORREF* lpCustomColors);

    [DllImport(App.NativesDll, EntryPoint = "#3")]
    public static extern bool PnRunFontDialog(IntPtr hWndOwner, WNDPROC lpfnHookProc, ref LOGFONT lpLogFont, int nSizeLimit);

    [DllImport(App.NativesDll, EntryPoint = "#20")]
    public static extern void PnSetRoundCorner(IntPtr hWnd, int width, int height, int radius);

    [DllImport(App.NativesDll, EntryPoint = "#21")]
    public static extern void PnSetRoundCornerEx(IntPtr hWnd, bool smallCorner);

    [DllImport(App.NativesDll, EntryPoint = "#37")]
    public static extern void PnEnableDarkModeForApp(bool enabled);

    [DllImport(App.NativesDll, EntryPoint = "#48")]
    public static extern void PnEnableDarkModeForWindowFrame(IntPtr hWnd, bool after20h1, bool enabled);

    [DllImport(App.NativesDll, EntryPoint = "#49")]
    public static extern void SetBorderColor(IntPtr hWnd, COLORREF color, bool enabled);

    [DllImport(App.NativesDll, EntryPoint = "#50")]
    public static extern int PnGetSystemAccentColor();

    [DllImport(App.NativesDll, EntryPoint = "#4")]
    public static extern void PnListViewSelectAllItems(IntPtr hLV, bool selected);

    [DllImport(App.NativesDll, EntryPoint = "#44")]
    public static extern void PnHookSysColorBrush();

    [DllImport(App.NativesDll, EntryPoint = "#45")]
    public static extern void PnUnhookSysColorBrush();

    [DllImport(App.NativesDll, EntryPoint = "#40")]
    public static extern void PnHookOpenTheme();

    [DllImport(App.NativesDll, EntryPoint = "#41")]
    public static extern void PnUnhookOpenTheme();

    [DllImport(App.NativesDll, EntryPoint = "#42")]
    public static extern void PnHookThemedPaint();

    [DllImport(App.NativesDll, EntryPoint = "#43")]
    public static extern void PnUnhookThemedPaint();

    [DllImport(App.NativesDll, EntryPoint = "#73")]
    public static extern void PnHookThemeColor();

    [DllImport(App.NativesDll, EntryPoint = "#74")]
    public static extern void PnUnhookThemeColor();

    [DllImport(App.NativesDll, EntryPoint = "#46")]
    public static extern void PnHookClassicEdge(nint lpData);

    [DllImport(App.NativesDll, EntryPoint = "#47")]
    public static extern void PnUnhookClassicEdge();

    [DllImport(App.NativesDll, EntryPoint = "#76")]
    public static extern void PnHookThemeData();

    [DllImport(App.NativesDll, EntryPoint = "#5")]
    public static extern void PnSetTopMostWindow(IntPtr hWnd);

    [DllImport(App.NativesDll, EntryPoint = "#6")]
    public static extern bool PnMenuGetItemCheckState(IntPtr hMenu, int item, bool bByPos);

    [DllImport(App.NativesDll, EntryPoint = "#7")]
    public static extern bool PnMenuUncheckItem(IntPtr hMenu, int item, bool bByPos);

    [DllImport(App.NativesDll, EntryPoint = "#8", CharSet = CharSet.Unicode)]
    public static extern string PnGetWindowText(IntPtr hWnd);

    [DllImport(App.NativesDll, EntryPoint = "#38")]
    public static extern void PnHookSysColor();

    [DllImport(App.NativesDll, EntryPoint = "#39")]
    public static extern void PnUnhookSysColor();

    [DllImport(App.NativesDll, EntryPoint = "#9")]
    public static extern void PnRemoveWindowExStyle(IntPtr hWnd, long dwExStyle);

    [DllImport(App.NativesDll, EntryPoint = "#10")]
    public static extern bool PnCheckWindowExStyle(IntPtr hWnd, long dwExStyle);

    [DllImport(App.NativesDll, EntryPoint = "#11")]
    public static extern void PnHookMessageBox(HOOKPROC lpfnCbtProc, FnMessageBoxW lpfnMessageBoxW, int dwHookFlag);

    [DllImport(App.NativesDll, EntryPoint = "#12")]
    public static extern void PnUnhookMessageBox();

    [DllImport(App.NativesDll, EntryPoint = "#13")]
    public static extern bool PnIsDialog(IntPtr lpCreateStruct);

    [DllImport(App.NativesDll, EntryPoint = "#14")]
    public static extern void PnRemoveWindowIcon(IntPtr hWnd);

    [DllImport(App.NativesDll, EntryPoint = "#15")]
    public static extern void PnHookGetMessage(WHGETMESSAGE lpfnGetMsgProc, int dwThreadId);

    [DllImport(App.NativesDll, EntryPoint = "#16")]
    public static extern void PnUnhookGetMessage();

    [DllImport(App.NativesDll, EntryPoint = "#51")]
    public static extern bool PnApplySystemBackdrop(IntPtr hWnd, int dwFlags, void* pvData);

    [DllImport(App.NativesDll, EntryPoint = "#68")]
    public static extern bool PnToggleFullScreen(IntPtr hWnd, ref WNDINFO lpWndInfo);

    [DllImport(App.NativesDll, EntryPoint = "#69")]
    public static extern bool PnPtInWindowClient(IntPtr hWnd, int x, int y);

    [DllImport(App.NativesDll, EntryPoint = "#70")]
    public static extern bool PnTryGetTabUpDown(IntPtr hTab, out IntPtr phUpDown);

    [DllImport(App.NativesDll, EntryPoint = "#75")]
    public static extern void PnSetWindowPeekStyle(IntPtr hWnd, int dwStyle);

    public unsafe static HICON ExtractIconFromFile(string file, int index = 0)
    {
        ExtractIconEx(file, index, out var hi, null, 1);
        return hi;
    }

    public static nint SendMessage(IntPtr hWnd, int msg, int wParam, int lParam)
    {
        return SendMessage(hWnd, msg, wParam, (nint)lParam);
    }

    public static nint SendMessage(IntPtr hWnd, int msg, int wParam, void* lParam)
    {
        return SendMessage(hWnd, msg, wParam, (nint)lParam);
    }

    public static nint SendMessage(IntPtr hWnd, int msg, int wParam, string lParam)
    {
        fixed (char* ptr = lParam)
        {
            return SendMessage(hWnd, msg, wParam, ptr);
        }
    }

    public static NativeStringUni GetWindowClassName(IntPtr hWnd)
    {
        var buffer = s_bufferClassName.Value;

        fixed (char* ptr = buffer)
        {
            var length = GetClassName(hWnd, ptr, s_cchBufferClassName);
            return new(buffer, length);
        }
    }

    public static void MakeCenter(Rectangle target, Rectangle parent, out Rectangle targetNew)
    {
        var screen = Screen.GetWorkingArea(target);
        var w = target.Width;
        var h = target.Height;
        var x = parent.Left + (parent.Width / 2) - (w / 2);
        var y = parent.Top + (parent.Height / 2) - (h / 2);
        x = x.ClampSafe(screen.X, screen.Right - w);
        y = y.ClampSafe(screen.Y, screen.Bottom - h);
        targetNew = new(x, y, w, h);
    }

    public static void RegisterUnmanagedWindow(IntPtr hWnd)
    {
        (UnmanagedWindows ??= []).Add(hWnd);
    }

    public static void UnregisterUnmanagedWindow(IntPtr hWnd)
    {
        UnmanagedWindows?.Remove(hWnd);
    }

    public static void ActivateUnmanagedWindows()
    {
        if (UnmanagedWindows != null)
        {
            var count = UnmanagedWindows.Count;

            for (int i = 0; i < count; i++)
            {
                var hWnd = UnmanagedWindows[i];

                if (GetWindowRect(hWnd, out var rc))
                {
                    Rectangle rcWnd = rc;
                    var rcScreen = Screen.GetWorkingArea(rcWnd);
                    var x = rcWnd.X.ClampSafe(rcScreen.X, rcScreen.Right - rcWnd.Width);
                    var y = rcWnd.Y.ClampSafe(rcScreen.Y, rcScreen.Bottom - rcWnd.Height);
                    MoveWindow(hWnd, x, y, rcWnd.Width, rcWnd.Height, false);
                }
            }
        }
    }

    public static void SetWindowPeekStyle(IAppWindow window, int dwStyle)
    {
        if (window != null)
        {
            PnSetWindowPeekStyle(window.Handle, dwStyle);
        }
    }
}
