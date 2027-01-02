using System;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using PlainCEETimer.Interop;
using PlainCEETimer.Interop.Extensions;
using PlainCEETimer.Modules;
using PlainCEETimer.Modules.Annotations.Fody;
using PlainCEETimer.Modules.Annotations.SourceGenerators;
using PlainCEETimer.Modules.Extensions;
using PlainCEETimer.Modules.Reflection;
using PlainCEETimer.UI;
using PlainCEETimer.UI.Controls;
using PlainCEETimer.UI.Core;
using PlainCEETimer.WPF.Extensions;
using PlainCEETimer.WPF.Modules;
using WFContextMenu = System.Windows.Forms.ContextMenu;
using WFPoint = System.Drawing.Point;
using WFRectagle = System.Drawing.Rectangle;
using WFSize = System.Drawing.Size;

namespace PlainCEETimer.WPF.Controls;

[NoConstants]
public partial class AppWindow : Window, IAppWindow
{
    private sealed class AppNativeWindow : NativeWindow
    {
        internal AppWindow m_owner;

        protected override void WndProc(ref Message m)
        {
            m_owner.WndProc(ref m);
        }
    }

    public Point Location
    {
        get => new(Left, Top);
        set
        {
            Left = value.X;
            Top = value.Y;
        }
    }

    public Size Size
    {
        get => new(ActualWidth, ActualHeight);
        set
        {
            Width = value.Width;
            Height = value.Height;
        }
    }

    public IntPtr Handle => EnsureInteropHelper().EnsureHandle();

    public bool InvokeRequired => !Dispatcher.CheckAccess();

    public IDialogService MessageX { get; }

    public double SuggestedMaxWidth
    {
        get => (double)GetValue(SuggestedMaxWidthProperty);
        private set => SetValue(SuggestedMaxWidthProperty, value);
    }

    public bool Modal
    {
        get
        {
            if (s_fiShowingAsDialog == null)
            {
                typeof(Window).RevealMember(out s_fiShowingAsDialog, "_showingAsDialog");
            }

            if (get_showingAsDialog == null)
            {
                s_fiShowingAsDialog.CreateGetter(out get_showingAsDialog);
            }

            return get_showingAsDialog(this);
        }
    }

    public bool IsOpen => !IsClosed;

    [BackingField("_isFullScreen")]
    public partial bool FullScreen { get; }

    protected IScreenService ScreenService { get; }

    protected virtual AppWindowStyle Params => AppWindowStyle.None;

    [BackingField("m_DpiScale")]
    protected partial DpiScale DpiScale { get; }

    protected WindowManager WindowManager { get; } = WindowManager.Current;

    public static readonly DependencyProperty SuggestedMaxWidthProperty =
        DependencyProperty.Register(nameof(SuggestedMaxWidth), typeof(double), typeof(AppWindow),
            new FrameworkPropertyMetadata(double.PositiveInfinity, FrameworkPropertyMetadataOptions.AffectsMeasure));

    private bool IsClosed;
    private bool IsClosing;
    private IAppWindow _owner;
    private WNDINFO _fsInfo;
    private ThemeHelper themeHelper;
    private AppNativeWindow window;
    private WindowInteropHelper wih;
    private static FieldInfo s_fiShowingAsDialog;
    private static Func<Window, bool> get_showingAsDialog;
    private readonly bool SetRoundCorner;
    private readonly bool Special;
    private readonly bool suggestMaxWidth;
    private readonly bool NativeRoundCorner;
    private readonly AppWindowStyle ParamsInternal;

    private const double AutoWrapMargin = 10D;

    public AppWindow()
    {
        SetResourceReference(StyleProperty, typeof(Window));
        SetResourceReference(FontFamilyProperty, KnownResources.AppFontFamily);
        SetValue(SmoothScroll.EnabledProperty, true);
        ParamsInternal = Params;
        Special = CheckParam(AppWindowStyle.Special);
        SetRoundCorner = CheckParam(AppWindowStyle.RoundCorner);
        suggestMaxWidth = CheckParam(AppWindowStyle.SuggestMaxWidth);
        InitEvents();
        FontSize = 9D.Pt2Dip();
        ScreenService = new ScreenHelper(Special ? this : null);

        if (SetRoundCorner)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;

            if (SystemVersion.IsWindows11)
            {
                NativeRoundCorner = true;
            }
        }

        MessageX = new AppMessageBox(this);
        UpdateDpiScale(VisualTreeHelper.GetDpi(this));
        Loaded += (_, e) => OnLoaded(e);
        App.Current.SetMainWindow(this);
    }

    public object Invoke(Delegate method, params object[] args)
    {
        return Dispatcher.Invoke(method, args);
    }

    public IAsyncResult BeginInvoke(Delegate method, params object[] args)
    {
        return Dispatcher.BeginInvoke(method, args).Task;
    }

    public void ReActivate()
    {
        if (!IsClosed)
        {
            var tmp = Topmost;
            RestoreWindow();
            Topmost = true;
            Show();
            Activate();
            Topmost = tmp;
            KeepOnScreen();
        }
    }

    public bool? ShowDialog(IAppWindow owner)
    {
        SetOwner(owner);
        return ShowDialog();
    }

    public void Show(IAppWindow owner)
    {
        SetOwner(owner);
        Show();
    }

    public new void Close()
    {
        if (!IsClosing)
        {
            base.Close();
        }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        var hwnd = Handle;
        NativeWindowHelper.Attach(hwnd, ref window);
        window.m_owner = this;

        if (_owner != null)
        {
            EnsureInteropHelper().Owner = _owner.Handle;
        }

        if (NativeRoundCorner)
        {
            Win32UI.PnSetRoundCornerEx(hwnd, false);
        }
        else if (SetRoundCorner)
        {
            WindowChrome.SetWindowChrome(this, new()
            {
                CaptionHeight = 0D,
                CornerRadius = this.GetResource<CornerRadius>(KnownResources.WindowBorderCornerRadius),
                GlassFrameThickness = default
            });
        }

        if (WindowStyle != WindowStyle.None)
        {
            Win32UI.PnRemoveWindowIcon(hwnd);
        }

        var canResize = ResizeMode is ResizeMode.CanResize or ResizeMode.CanResizeWithGrip;
        var canMinimize = ResizeMode != ResizeMode.NoResize;

        SystemMenu.FromHwnd(hwnd)
            .SetEnabled(WinUser.SC_RESTORE, !Modal)
            .SetEnabled(WinUser.SC_SIZE, canResize)
            .SetEnabled(WinUser.SC_MINIMIZE, canMinimize)
            .SetEnabled(WinUser.SC_MAXIMIZE, canResize);

        ThemeHelper.Attach(this, ref themeHelper);
        RefreshSuggestedMaxWidth();

        if (App.Current.MainWindow is AppForm)
        {
            ElementHost.EnableModelessKeyboardInterop(this);
        }

        base.OnSourceInitialized(e);
    }

    protected sealed override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        UpdateDpiScale(newDpi);
        RefreshSuggestedMaxWidth();
        base.OnDpiChanged(oldDpi, newDpi);
        DpiHelperEx.GlobalUpdateDeviceDpi();
        OnDpiChanged();
    }

    protected sealed override void OnClosed(EventArgs e)
    {
        OnClosed();
        ClearEvents();
        base.OnClosed(e);
        IsClosed = true;
    }

    protected virtual void OnLoaded(RoutedEventArgs e)
    {
        return;
    }

    protected virtual void OnDpiChanged()
    {
        return;
    }

    protected virtual bool OnClosing()
    {
        return false;
    }

    protected virtual void OnClosed()
    {
        return;
    }

    protected virtual void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WinUser.WM_CLOSE:
                WmClose(ref m);
                return;
            case WinUser.WM_CONTEXTMENU:
                WmContextMenu(ref m);
                return;
            case WinUser.WM_COMMAND:
                WmCommand(ref m);
                return;
            case WinUser.WM_SYSCOMMAND:
                WmSysCommand(ref m);
                return;
            case WinUser.WM_NCCALCSIZE:
            case WinUser.WM_NCPAINT:
                HandleFullScreen(ref m, IntPtr.Zero);
                return;
            case WinUser.WM_NCHITTEST:
            case WinUser.WM_NCACTIVATE:
                HandleFullScreen(ref m, NInt.One);
                return;
        }

        DefWndProc(ref m);
    }

    protected virtual void DefWndProc(ref Message m)
    {
        window.DefWndProc(ref m);
    }

    protected void SetLocation(int x, int y)
    {
        Left = Px2DipX(x);
        Top = Px2DipY(y);
    }

    internal protected void ToggleFullScreen()
    {
        _isFullScreen = !_isFullScreen;
        Win32UI.PnToggleFullScreen(Handle, ref _fsInfo);
    }

    internal protected Point KeepOnScreen()
    {
        var screen = GetCurrentScreenRect();
        var x = Dip2PxX(Left).ClampSafe(screen.X, screen.Right - Dip2PxY(ActualWidth));
        var y = Dip2PxY(Top).ClampSafe(screen.Y, screen.Bottom - Dip2PxY(ActualHeight));
        SetLocation(x, y);
        return Location;
    }

    internal protected void RefreshSuggestedMaxWidth()
    {
        if (suggestMaxWidth)
        {
            SuggestedMaxWidth = Math.Max(0D,
                Px2DipX(ScreenService.WorkingArea.Width)
                - AutoWrapMargin
                - SystemParameters.WindowResizeBorderThickness.Left * 2);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal protected double Px2DipX(int px)
    {
        return px / m_DpiScale.DpiScaleX;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal protected double Px2DipY(int px)
    {
        return px / m_DpiScale.DpiScaleY;
    }

    internal protected Point Px2Dip(WFPoint p)
    {
        return new(Px2DipX(p.X), Px2DipY(p.Y));
    }

    internal protected WFPoint Dip2Px(Point p)
    {
        return new(Dip2PxX(p.X), Dip2PxY(p.Y));
    }

    internal protected Size Px2Dip(WFSize p)
    {
        return new(Px2DipX(p.Width), Px2DipY(p.Height));
    }

    internal protected WFSize Dip2Px(Size p)
    {
        return new(Dip2PxX(p.Width), Dip2PxY(p.Width));
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal protected int Dip2PxX(double dip)
    {
        return (int)(dip * m_DpiScale.DpiScaleX);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal protected int Dip2PxY(double dip)
    {
        return (int)(dip * m_DpiScale.DpiScaleY);
    }

    protected WFRectagle GetCurrentScreenRect()
    {
        return ScreenService.WorkingArea;
    }

    private void InitEvents()
    {
        WindowManager.ActivateRequested += WindowManager_ActivateRequested;

        if (!Special)
        {
            WindowManager.TopMostChanged += WindowManager_TopMostChanged;
            Topmost = WindowManager.TopMost;
        }
    }

    private void ClearEvents()
    {
        WindowManager.ActivateRequested -= WindowManager_ActivateRequested;

        if (!Special)
        {
            WindowManager.TopMostChanged -= WindowManager_TopMostChanged;
        }

        ThemeHelper.Detach(ref themeHelper);
    }

    private void WindowManager_TopMostChanged(object sender, TopMostStateChangedEventArgs e)
    {
        Topmost = e.IsTopMost;
    }

    private void WindowManager_ActivateRequested(object sender, EventArgs e)
    {
        ReActivate();
    }

    private void WmClose(ref Message m)
    {
        if (FireOnClosing())
        {
            return;
        }

        DefWndProc(ref m);
    }

    private void HandleFullScreen(ref Message m, IntPtr value)
    {
        if (_isFullScreen)
        {
            m.Result = value;
            return;
        }

        DefWndProc(ref m);
    }

    private unsafe void WmContextMenu(ref Message m)
    {
        var pos = m.LParam.AsMenuLocation();
        var x = pos.X;
        var y = pos.Y;

        if (Win32UI.PnPtInWindowClient(m.HWnd, x, y))
        {
            var owner = default(DependencyObject);
            var rp = PointFromScreen(new(x, y));

            VisualTreeHelper.HitTest(this, null, r =>
            {
                owner = r.VisualHit;
                return HitTestResultBehavior.Stop;
            }, new PointHitTestParameters(rp));

            if (owner != null && Win32ContextMenu.TryFindContextMenu(owner, this, out var menu) && menu != null)
            {
                Win32UI.TrackPopupMenuEx(menu.Handle, TrackPopupMenu.Default, x, y, m.HWnd, IntPtr.Zero);
                return;
            }
        }

        DefWndProc(ref m);
    }

    private void WmCommand(ref Message m)
    {
        if (m.LParam == IntPtr.Zero && Command.DispatchID(m.WParam.LoWord))
        {
            return;
        }

        DefWndProc(ref m);
    }

    private void WmSysCommand(ref Message m)
    {
        if ((((nint)m.WParam) & 0xFFF0) == WinUser.SC_CLOSE && FireOnClosing())
        {
            return;
        }

        DefWndProc(ref m);
    }

    private bool FireOnClosing()
    {
        IsClosing = true;
        var result = !WPFApp.IsSystemClosing && OnClosing();
        IsClosing = false;
        return result;
    }

    private void SetOwner(IAppWindow owner)
    {
        if (owner is AppWindow wnd)
        {
            Owner = wnd;
        }
        else
        {
            _owner = owner;
        }
    }

    private WindowInteropHelper EnsureInteropHelper()
    {
        wih ??= new(this);
        return wih;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool CheckParam(AppWindowStyle param)
    {
        return (ParamsInternal & param) == param;
    }

    private void UpdateDpiScale(DpiScale dpiScale)
    {
        m_DpiScale = dpiScale;
    }

    private void RestoreWindow()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = WindowState.Normal;
        }
    }

    void IThemeAware.UpdateTheme(bool useDark, bool init)
    {
        ThemeManager.EnableDarkModeForWindow(Handle, useDark);
    }

    WFContextMenu IHasContextMenu.ContextMenu
    {
        get => Win32ContextMenu.GetContextMenu(this);
        set => Win32ContextMenu.SetContextMenu(this, value);
    }
}
