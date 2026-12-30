using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Windows.Forms;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Win32;
using PlainCEETimer.Countdown;
using PlainCEETimer.Countdown.Immersive;
using PlainCEETimer.Interop;
using PlainCEETimer.Modules;
using PlainCEETimer.Modules.Annotations.Fody;
using PlainCEETimer.Modules.Annotations.SourceGenerators;
using PlainCEETimer.Modules.Configuration;
using PlainCEETimer.Modules.Extensions;
using PlainCEETimer.Modules.Linq;
using PlainCEETimer.Modules.Update;
using PlainCEETimer.UI;
using PlainCEETimer.UI.Core;
using PlainCEETimer.UI.Dialogs;
using PlainCEETimer.UI.Extensions;
using PlainCEETimer.UI.Forms;
using PlainCEETimer.WPF.Extensions;
using PlainCEETimer.WPF.Models;
using PlainCEETimer.WPF.Modules;
using Colors = PlainCEETimer.UI.Colors;
using Rect = System.Drawing.Rectangle;
using WFColor = System.Drawing.Color;

namespace PlainCEETimer.WPF.ViewModels;

[NoConstants]
public sealed partial class MainViewModel : ObservableObject, ISupportInitialize, IMainServiceHub, IConfirmClose
{
    [ObservableProperty]
    public partial Color Background { get; set; }

    [ObservableProperty]
    public partial Color Foreground { get; set; }

    [ObservableProperty]
    public partial Color BorderColor { get; set; }

    [ObservableProperty]
    public partial string Content { get; set; }

    [ObservableProperty]
    public partial FontModel Font { get; set; }

    [ObservableProperty]
    public partial double BackOpacity { get; set; }

    #region For MainForm
    [ObservableProperty]
    public partial CountdownBasicInfo Info { get; private set; }

    [ObservableProperty]
    public partial DipFont GdiFont { get; private set; }
    #endregion

    [BackingField(MemberNames.Countdown)]
    public required partial ICountdownService CountdownService { get; set; }

    [BackingField(MemberNames.MessageX)]
    public required partial IDialogService DialogService { get; set; }

    [BackingField(MemberNames.Initializer)]
    public required partial IWindowInitializer WindowInitializer { get; set; }

    [BackingField(MemberNames.DragService)]
    public required partial IWindowDragService WindowDragService { get; set; }

    [BackingField(MemberNames.ScreenChangeService)]
    public required partial IWindowScreenChangeService WindowScreenChangeService { get; set; }

    [BackingField(MemberNames.Bounds)]
    public required partial IWindowBounds WindowBounds { get; set; }

    [BackingField(MemberNames.Styles)]
    public required partial IWindowStyles WindowStyles { get; set; }

    [BackingField(MemberNames.TrayIcon)]
    public required partial ITrayIconLoader TrayIconLoader { get; set; }

    [BackingField(MemberNames.Screen)]
    public required partial IScreenService ScreenService { get; set; }

    [BackingField(MemberNames.FontService)]
    public required partial IUnifiedFontService UnifiedFontService { get; set; }

    [BackingField(MemberNames.WindowBorderColor)]
    public partial IBorderColorService BorderColorService { get; set; }

    private int ScreenIndex;
    private int ExamIndex;
    private bool IsTracking;
    private bool IsDraggable;
    private bool IsPPTService;
    private bool ShowTrayIcon;
    private bool ShowTrayText;
    private bool BorderUseAccentColor;
    private bool IsWpf;
    private string[] ExamItems;
    private AppConfig AppConfig;
    private DisplayObject Display;
    private GeneralObject General;
    private MenuItem MenuItemFontName;
    private PagedContextMenu MenuSwitchExams;
    private SettingsForm FormSettings;
    private AboutForm FormAbout;
    private HotKeyDialog DialogHotKey;
    private MenuItemBuilder ItemBuilder;
    private ContextMenu ContextMenuMain;
    private FullScreenTracker fullScreenTracker;
    private ImmersiveWindow ImmersiveWindow;
    private Exam[] Exams;
    private BorderColorObject BorderColorObj;
    private Rect ScreenRect;
    private SystemTheme CurrentTheme;
    private CountdownPosition CountdownPos;
    private IAppWindow Owner;
    private WindowVisibilityController WindowVisibility;
    private readonly App app = App.Current;

    private const int PptsvcThreshold = 1;

    public void BeginInit()
    {
        return;
    }

    public void EndInit()
    {
        Initialize();
    }

    public void Cleanup()
    {
        SystemSettings.EnableTransparency.Changed -= SystemSettings_EnableTransparencyChanged;
        if (Countdown.ShouldDispose) Countdown.Destroy();
        ScreenChangeService.Destroy();
    }

    public bool CanClose()
    {
        return false;
    }

    internal bool WindowProc(ref Message m)
    {
        if (m.Msg == WinUser.WM_DWMCOLORIZATIONCOLORCHANGED && BorderUseAccentColor)
        {
            SetBorderColor(true, ThemeManager.GetAccentColor(m.WParam));
            m.Result = NInt.Zero;
            return true;
        }

        return false;
    }

    private void Initialize()
    {
        Owner = MessageX.Owner;
        WindowVisibility = new(Styles, SetCountdownRecipient);
        WindowManager.Current.ActivateRequested += (_, _) => WindowVisibility.Show(true);

        var g = app.AppConfig.General;
        Styles.ShowInTaskbar = GetShowInTaskbar(g.TopMost, g.TrayIcon);

        SystemSettings.EnableTransparency.Changed += SystemSettings_EnableTransparencyChanged;

        Initializer.Initialize += (_, _) =>
        {
            RefreshSettings();
            RegisterHotKeys();
            ConfigValidator.ValidateNeeded = false;

            if (AppConfig.Immersive?.AutoStart == true)
            {
                StartImmersive();
            }

            new Action(() =>
            {
                Startup.Initialize();
                Startup.RefreshTaskState();
            }).Start();

            _ = Updater.Instance.CheckForUpdateAsync(false, Owner);

            SystemEvents.DisplaySettingsChanged += (_, _) =>
            {
                RefreshScreen();
                SetCountdownAutoWrap();
                ApplyLocation();
            };
        };

        Bounds.SizeChanged += (_, _) =>
        {
            VerifyLocation();
        };

        DragService.DragRequest += (_, e) =>
        {
            e.Cancel = !IsDraggable;
        };

        DragService.DragEnd += (_, e) =>
        {
            if (e.LocationChanged)
            {
                Bounds.KeepOnScreen();
                CompatibleWithPPTService();
                SetCountdownAutoWrap();
                SaveLocation();
            }
        };

        ItemBuilder ??= b =>
        [
            b.Item("切换(&Q)"),

            b.Menu("字体(&F)",
            [
                b.Item(null).Disable(),
                b.Separator(),

                b.Item("更改字体(&C)", (_, _) =>
                {
                    var font = new UnifiedFont()
                    {
                        DxFont = Font,
                        GdiFont = GdiFont.Value
                    };

                    if (FontService.ShowFontDialog(font) == true)
                    {
                        font.Sync(!IsWpf);
                        ChangeCountdownFont(font);
                    }
                }),

                b.Item("恢复默认(&R)", (_, _) => ChangeCountdownFont(AppConfig.GetDefaultFont()))
            ]),

            b.Separator(),
            b.Item("沉浸模式(&I)", (_, _) => StartImmersive()).AsDefault(),
            b.Separator(),

            b.Item("设置(&S)", (_, _) =>
            {
                if (FormSettings == null || FormSettings.IsDisposed)
                {
                    FormSettings = new();

                    FormSettings.WhenEnd(e =>
                    {
                        if (e.Result == true)
                        {
                            RefreshSettingsAsync();
                        }
                    });
                }

                FormSettings.ReActivate();
            }),

            b.Item("关于(&A)", (_, _) =>
            {
                if (FormAbout == null || FormAbout.IsDisposed)
                {
                    FormAbout = new();
                }

                FormAbout.ReActivate();
            }),

            b.Separator(),

            b.Item("快捷键(&K)", (_, _) =>
            {
                if (DialogHotKey == null)
                {
                    DialogHotKey = new();
                    DialogHotKey.ShowDialog(Owner);
                    DialogHotKey = null;
                }
                else
                {
                    DialogHotKey.ReActivate();
                }
            }),

            b.Separator(),
            b.Item("安装目录(&D)", (_, _) => Process.Start(app.ExecutableDir))
        ];

        Countdown.ExamSwitched += (_, e) =>
        {
            SwitchToExam(e.Index, true);
        };

        Countdown.CountdownUpdated += (_, e) =>
        {
            var fore = e.ForeColor;
            var back = e.BackColor;
            var content = e.Content;
            Info = e;
            Content = content;
            Foreground = fore.ToColor();
            Background = back.ToColor();
            UpdateTrayText(content);
            UpdateBorderColor(fore, back);
        };
    }

    private void RefreshSettings()
    {
        LoadConfig();
        ApplyLocation();
        CompatibleWithPPTService();
        LoadContextMenu();
        LoadTrayIcon();
        SetCountdownAutoWrap();
        ApplyStyle();
        RunFullScreenTracker();
        EnsureCountdown();
        SetCountdownRecipient();
        SyncToImmersive();
    }

    private void LoadConfig()
    {
        AppConfig = app.AppConfig;
        General = AppConfig.General;
        Display = AppConfig.Display;

        IsDraggable = Display.Drag;
        IsPPTService = Display.SeewoPptsvc;
        ScreenIndex = Display.Screen;
        CountdownPos = Display.Position;
        ShowTrayIcon = General.TrayIcon;
        ShowTrayText = General.TrayText;

        Exams = AppConfig.Exams.ArrayWhere(e => !e.Excluded).ArrayOrder();
        ExamIndex = AppConfig.Exam;

        if (IsDraggable)
        {
            Bounds.Location = AppConfig.Location;
        }
        else
        {
            RefreshScreen();
        }

        MemoryCleaner.Instance.Enabled = General.MemClean;
    }

    private void LoadContextMenu()
    {
        Owner.AttachContextMenuEx(ItemBuilder, out ContextMenuMain);
        MenuItemFontName = ContextMenuMain.MenuItems[1].MenuItems[0];
        ChangeCountdownFont(AppConfig.GetFont());

        if (MenuSwitchExams == null)
        {
            MenuSwitchExams = new();

            MenuSwitchExams.ItemClick += (_, _) =>
            {
                var index = MenuSwitchExams.SelectedIndex;
                Countdown.SwitchTo(SwitchOption.ByIndex, index);
                SwitchToExam(index, false);
            };
        }

        MenuSwitchExams.Parent = ContextMenuMain.MenuItems[0];
        MenuSwitchExams.DefaultText = "请先添加考试";
        MenuSwitchExams.SelectedIndex = ExamIndex;
        MenuSwitchExams.CountPerPage = General.CountPerPage;

        if (Exams.IsNullOrEmpty())
        {
            ExamItems = [];
        }
        else
        {
            var length = Exams.Length;
            ExamItems = new string[length];
            var max = General.Truncate;
            var no = General.No;
            var sb = new StringBuilder(32);

            for (int i = 0; i < length; i++)
            {
                var e = Exams[i];
                sb.Clear();

                if (no)
                {
                    sb.Append(i + 1).Append(". ");
                }

                ExamItems[i] = sb.Append(e.Name.Truncate(max))
                    .Append('\t')
                    .Append(e.Start.Format())
                    .ToString();
            }
        }

        MenuSwitchExams.Items = ExamItems;
        MenuSwitchExams.Build();
    }

    private void LoadTrayIcon()
    {
        TrayIcon.Visible = ShowTrayIcon;

        TrayIcon.ContextMenu ??= ItemBuilder.Build()
            .RemoveRange(0, 5)
            .AddItems(b =>
            [
                b.Separator(),
                b.Item("显示界面(&X)", (_, _) => WindowManager.Current.OnActivateRequested()).AsDefault(),

                b.Menu("关闭(&C)",
                [
                    b.Item("重启(&R)", (_, _) => app.Shutdown(true)),
                    b.Item("退出(&Q)", (_, _) => app.Shutdown())
                ])
            ]);

        TrayIcon.Text = App.AppName;
        TrayIcon.Icon = app.AppIcon;
    }

    private void ApplyStyle()
    {
        var topmost = General.TopMost;
        Styles.TopMost = !topmost;
        Styles.TopMost = topmost;
        BorderColorObj = General.BorderColor;
        WindowManager.Current.OnTopMostChanged(General.UniTopMost);
        Styles.Opacity = General.Opacity / 100D;
        ApplyBackdropStyle();
        Styles.SetPeekStyle(General.Peek);

        if (BorderColorObj.Enabled)
        {
            switch (BorderColorObj.Type)
            {
                case 0:
                    SetBorderColor(true, BorderColorObj.Color);
                    break;
                case 3:
                    BorderUseAccentColor = true;
                    SetBorderColor(true, ThemeManager.GetAccentColor());
                    break;
            }
        }
        else
        {
            SetBorderColor(false, default);
        }

        if (ThemeManager.IsDarkModeSupported)
        {
            var newTheme = AppConfig.Theme;
            ThemeManager.UpdateThemeForUserChoice();

            if (!ConfigValidator.ValidateNeeded && ThemeManager.IsThemeChanged(CurrentTheme, newTheme))
            {
                ThemeManager.OnThemeChanged(newTheme);
            }

            CurrentTheme = newTheme;
        }

        var newIsWpf = Display.UseWPF;

        if (!ConfigValidator.ValidateNeeded && IsWpf != newIsWpf)
        {
            app.PopupAndRestart(MessageX, "需要重启程序以更换主窗口渲染方式！");
            return;
        }

        IsWpf = newIsWpf;

        var newstb = GetShowInTaskbar(topmost, ShowTrayIcon);

        if (Styles.ShowInTaskbar != newstb)
        {
            if (IsWpf)
            {
                Styles.ShowInTaskbar = newstb;
            }
            else if (!ConfigValidator.ValidateNeeded)
            {
                app.PopupAndRestart(MessageX, "需要重启程序以应用任务栏图标设置！");
                return;
            }
        }
    }

    private void ApplyBackdropStyle()
    {
        var backdrop = AppParams.MainBackdropAcrylic && SystemSettings.EnableTransparency.Value;
        BackOpacity = backdrop ? 0.01D : 1D;
        Styles.ApplyBackdrop(backdrop, SystemBackdrop.SuggestedBackdrop);
    }

    private void RegisterHotKeys()
    {
        HotKeyManager.SetHandlers(
            ToggleVisibilityHotKeyHandler,
            SwitchToPreviousExamHotKeyHandler,
            SwitchToNextExamHotKeyHandler,
            StartImmersiveHotKeyHandler
        );

        var hks = AppConfig.HotKeys;

        if (!hks.IsNullOrEmpty())
        {
            HotKeyManager.ValidateHotKeys(hks).PopupIfFailed(MessageX);
        }
    }

    private void RunFullScreenTracker()
    {
        var mode = Display.FSTMode;
        var shouldTrack = mode != FullScreenTrackingMode.None && General.TopMost;

        if (!shouldTrack)
        {
            if (IsTracking)
            {
                ScreenChangeService.ScreenChanged -= ScreenChangeService_ScreenChanged;
                fullScreenTracker.FullScreenEntered -= FullScreenTracker_FullScreenEntered;
                fullScreenTracker.FullScreenExited -= FullScreenTracker_FullScreenExited;
                fullScreenTracker.Stop();
                IsTracking = false;
            }

            return;
        }

        fullScreenTracker ??= FullScreenTracker.Instance;
        fullScreenTracker.TrackingMode = mode;

        if (IsTracking)
        {
            fullScreenTracker.SetScreen(ScreenChangeService.Current);
            return;
        }

        ScreenChangeService.ScreenChanged += ScreenChangeService_ScreenChanged;
        fullScreenTracker.FullScreenEntered += FullScreenTracker_FullScreenEntered;
        fullScreenTracker.FullScreenExited += FullScreenTracker_FullScreenExited;
        fullScreenTracker.SetScreen(ScreenChangeService.Current);
        fullScreenTracker.Start();
        IsTracking = true;
    }

    private void StartImmersive()
    {
        if (ImmersiveWindow == null || !ImmersiveWindow.IsOpen)
        {
            WPFApp.EnsureAlive();
            ImmersiveWindow = new();
        }

        ImmersiveWindow.ReActivate();
    }

    private void VerifyLocation()
    {
        if (!ConfigValidator.ValidateNeeded && !DragService.IsDragging)
        {
            ApplyLocation();
            var p = Bounds.Location;

            if (Bounds.KeepOnScreen() != p)
            {
                SaveLocation();
            }
        }
    }

    private void SyncToImmersive()
    {
        if (ImmersiveWindow is { IsOpen: true } i)
        {
            i.ReloadConfig();
        }
    }

    private void SaveLocation()
    {
        AppConfig.Location = Bounds.Location;
        ConfigValidator.DemandConfig();
    }

    private void SwitchToExam(int index, bool sw)
    {
        if (index >= 0 && index != ExamIndex)
        {
            if (sw)
            {
                MenuSwitchExams.SelectedIndex = index;
            }

            ExamIndex = index;
            AppConfig.Exam = index;
            ConfigValidator.DemandConfig();
        }
    }

    private void ApplyLocation()
    {
        if (!IsDraggable)
        {
            Bounds.Location = CountdownPos switch
            {
                CountdownPosition.LeftCenter
                    => new(ScreenRect.X, ScreenRect.Y + (ScreenRect.Height - Bounds.Height) / 2),
                CountdownPosition.BottomLeft
                    => new(ScreenRect.X, ScreenRect.Bottom - Bounds.Height),
                CountdownPosition.TopCenter
                    => new(ScreenRect.X + (ScreenRect.Width - Bounds.Width) / 2, ScreenRect.Y),
                CountdownPosition.Center
                    => new(ScreenRect.X + (ScreenRect.Width - Bounds.Width) / 2, ScreenRect.Y + (ScreenRect.Height - Bounds.Height) / 2),
                CountdownPosition.BottomCenter
                    => new(ScreenRect.X + (ScreenRect.Width - Bounds.Width) / 2, ScreenRect.Bottom - Bounds.Height),
                CountdownPosition.TopRight
                    => new(ScreenRect.Right - Bounds.Width, ScreenRect.Y),
                CountdownPosition.RightCenter
                    => new(ScreenRect.Right - Bounds.Width, ScreenRect.Y + (ScreenRect.Height - Bounds.Height) / 2),
                CountdownPosition.BottomRight
                    => new(ScreenRect.Right - Bounds.Width, ScreenRect.Bottom - Bounds.Height),
                _
                    => new(IsPPTService ? ScreenRect.X + PptsvcThreshold : ScreenRect.X, ScreenRect.Y)
            };
        }
    }

    private void CompatibleWithPPTService()
    {
        if (IsPPTService)
        {
            var screenRect = ScreenRect;
            var screenRectX = screenRect.X;

            if (Bounds.Y == screenRect.Y && Bounds.X == screenRectX)
            {
                Bounds.X = screenRectX + PptsvcThreshold;
            }
        }
    }

    private void RefreshScreen()
    {
        var screens = Screen.AllScreens;

        if (ScreenIndex < 0 || ScreenIndex >= screens.Length)
        {
            ScreenIndex = 0;
            Display.Screen = 0;
            ConfigValidator.DemandConfig();
        }

        ScreenRect = screens[ScreenIndex].WorkingArea;
    }

    private void ChangeCountdownFont(UnifiedFont font)
    {
        Font = font.DxFont;
        GdiFont = new(font.GdiFont);
        CountdownManager.Instance.SetCountdownFont(Font);
        UpdateFontNameItem(font);

        if (!ConfigValidator.ValidateNeeded)
        {
            Countdown.ForceRefresh();
            Display.Font = font.DxFont;
            AppConfig.Font = font.GdiFont;
            ConfigValidator.DemandConfig();
        }
    }

    private void UpdateFontNameItem(UnifiedFont font)
    {
        MenuItemFontName.Text = FontService.GetFontDesc(font).Truncate(ConfigValidator.MaxFontName);
    }

    private void SetCountdownAutoWrap()
    {
        Bounds.RefreshMaxWidth();
    }

    private void UpdateTrayText(string content)
    {
        if (ShowTrayText)
        {
            try
            {
                TrayIcon.Text = content.Truncate(60);
            }
            catch { }
        }
    }

    private void UpdateBorderColor(WFColor fore, WFColor back)
    {
        var type = BorderColorObj.Type;

        if (type is 1 or 2)
        {
            SetBorderColor(true, type == 1 ? fore : back);
        }
    }

    private void SetBorderColor(bool enabled, WFColor color)
    {
        if (WindowBorderColor?.SetBorderColor(enabled, color) != true)
        {
            BorderColor = (BorderColorObj.Enabled && enabled ? color : Colors.WindowBorder).ToColor();
        }
    }

    private void RefreshSettingsAsync()
    {
        Owner.BeginInvoke(new Action(RefreshSettings));
    }

    private void SystemSettings_EnableTransparencyChanged(object sender, SystemSettingChangedEventArgs<bool> e)
    {
        ApplyBackdropStyle();
    }

    private void ScreenChangeService_ScreenChanged(object sender, ScreenChangedEventArgs e)
    {
        fullScreenTracker.SetScreen(e.ScreenNew);
    }

    private void FullScreenTracker_FullScreenEntered(object sender, FullScreenWindowEventArgs e)
    {
        WindowVisibility.Hide();
    }

    private void FullScreenTracker_FullScreenExited(object sender, FullScreenWindowEventArgs e)
    {
        WindowVisibility.Show(false);
    }

    private void ToggleVisibilityHotKeyHandler(object sender, HotKeyPressEventArgs e)
    {
        WindowVisibility.Toggle();
    }

    private void SwitchToPreviousExamHotKeyHandler(object sender, HotKeyPressEventArgs e)
    {
        Countdown.SwitchTo(SwitchOption.Previous);
    }

    private void SwitchToNextExamHotKeyHandler(object sender, HotKeyPressEventArgs e)
    {
        Countdown.SwitchTo(SwitchOption.Next);
    }

    private void StartImmersiveHotKeyHandler(object sender, HotKeyPressEventArgs e)
    {
        StartImmersive();
    }

    private void SetCountdownRecipient()
    {
        Countdown.SetRecipient(CountdownRecipient.MainWindow, !WindowVisibility.Hidden);
        Countdown.SetRecipient(CountdownRecipient.TrayText, ShowTrayText);
    }

    partial void OnBackgroundChanged(Color value)
    {
        if (Styles != null)
        {
            Styles.SetBackdropTint(MakeTint(value));
        }
    }

    private static void EnsureCountdown()
    {
        CountdownManager.EnsureService();
    }

    private static bool GetShowInTaskbar(bool tm, bool icon)
    {
        return !(tm || icon);
    }

    private static uint MakeTint(Color c)
    {
        return SystemBackdrop.TintAlpha | (uint)((c.B << 16) | (c.G << 8) | c.R);
    }
}
