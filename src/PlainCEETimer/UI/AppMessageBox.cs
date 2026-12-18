using System;
using System.Drawing;
using System.Media;
using System.Windows.Forms;
using PlainCEETimer.Interop;
using PlainCEETimer.Modules;
using PlainCEETimer.Modules.Extensions;
using PlainCEETimer.UI.Controls;
using PlainCEETimer.UI.Extensions;

namespace PlainCEETimer.UI;

public class AppMessageBox(IAppWindow parent = null) : IDialogService
{
    private sealed class MessageBox(IAppWindow owner, MessageLevel level, string message, MessageButtons buttons, bool autoClose) : AppDialog
    {
        protected override AppWindowStyle Params => AppWindowStyle.KeyPreview | AppWindowStyle.OnEscClosing;

        private bool? Result;
        private PlainLabel LabelMessage;
        private PictureBox ImageIcon;
        private static readonly ActionInvoker ClearParkingWindowsAction;

        static MessageBox()
        {
            ClearParkingWindowsAction = new(ClearParkingWindowsImpl);
        }

        protected override void OnInitializing()
        {
            Text = level.Description;

            this.AddControls(b =>
            [
                ImageIcon = b.Image(level.Icon),
                LabelMessage = b.Label(message)
            ]);

            base.OnInitializing();
            ButtonA.Enabled = true;
        }

        protected override void RunLayout(bool init, bool isHighDpi)
        {
            ArrangeControlXT(LabelMessage, ImageIcon, 2);
            SetLabelAutoWrap(LabelMessage, false);
            ArrangeCommonButtonsR(ButtonA, ButtonB, LabelMessage, -3, 3);

            if (ButtonA.Left < ImageIcon.Right)
            {
                AlignControlXL(ButtonA, LabelMessage, 3);
                ArrangeControlXT(ButtonB, ButtonA, 3);
            }

            if (ButtonA.Top < ImageIcon.Bottom)
            {
                CompactControlY(ButtonA, ImageIcon);
                ArrangeControlXT(ButtonB, ButtonA, 3);
            }

            switch (buttons)
            {
                case MessageButtons.YesNo:
                    ButtonA.Text = "是(&Y)";
                    ButtonB.Text = "否(&N)";
                    break;
                case MessageButtons.OK:
                    ButtonA.Delete();
                    ButtonB.Text = "确定(&O)";
                    break;
            }

            InitWindowSize(ButtonB, 6, 6);
        }

        protected override void OnShown()
        {
            level.Sound.Play();

            if (autoClose)
            {
                3200.AsDelay(new Action(Close).SafeExecute());
            }
        }

        protected override bool OnClickButtonA()
        {
            Result = buttons == MessageButtons.YesNo;
            Close();
            return true;
        }

        protected override void OnClickButtonB()
        {
            Result = buttons != MessageButtons.YesNo;
            Close();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (Owner == null)
            {
                SafeExecutionContext.Send(ClearParkingWindowsAction);
            }

            base.OnHandleDestroyed(e);
        }

        public bool? ShowCore()
        {
            ShowDialog(owner);
            return Result;
        }

        private static void ClearParkingWindowsImpl()
        {
            var pws = ApplicationInternals.ThreadContext.Instance.parkingWindows;

            if (pws != null)
            {
                foreach (var pw in pws)
                {
                    pw.Dispose();
                }

                ((System.Collections.IList)pws).Clear();
            }
        }
    }

    private class MessageLevel
    {
        public static MessageLevel Info => field ??= new("提示 - 高考倒计时", ref InfoIcon, 76, SystemSounds.Asterisk);
        public static MessageLevel Warning => field ??= new("警告 - 高考倒计时", ref WarningIcon, 79, SystemSounds.Exclamation);
        public static MessageLevel Error => field ??= new("错误 - 高考倒计时", ref ErrorIcon, 93, SystemSounds.Hand);

        private static Bitmap InfoIcon;
        private static Bitmap WarningIcon;
        private static Bitmap ErrorIcon;

        public readonly string Description;
        public readonly Bitmap Icon;
        public readonly SystemSound Sound;

        /*

        获取 imageres.dll 里的 Info、Warning、Error 图标的索引参考:

        Icons in imageres.dll
        https://renenyffenegger.ch/development/Windows/PowerShell/examples/WinAPI/ExtractIconEx/imageres.html


        播放与 MessageBox 同款音效参考:

        c# - Selecting sounds from Windows and playing them - Stack Overflow
        https://stackoverflow.com/a/5194223/21094697

        */

        private MessageLevel(string description, ref Bitmap icon, int iconIndex, SystemSound sound)
        {
            Description = description;
            icon ??= Win32UI.ExtractIconFromFile("imageres.dll", iconIndex).ToIcon().ToBitmap();
            Icon = icon;
            Sound = sound;
        }
    }

    /// <summary>
    /// 获取不指定父窗体的消息框实例
    /// </summary>
    public static AppMessageBox Instance { get; } = new();

    public IAppWindow Owner => parent;

    public bool? Info(string message, MessageButtons buttons = MessageButtons.OK, bool autoClose = false)
    {
        return Popup(message, MessageLevel.Info, buttons, autoClose);
    }

    public bool? Warn(string message, MessageButtons buttons = MessageButtons.OK, bool autoClose = false)
    {
        return Popup(message, MessageLevel.Warning, buttons, autoClose);
    }

    public bool? Error(string message, Exception ex = null, MessageButtons buttons = MessageButtons.OK, bool autoClose = false)
    {
        return Popup(GetExMessage(message, ex), MessageLevel.Error, buttons, autoClose);
    }

    public int Popup(int uType, string message)
    {
        return ParseFromWin32AndPopup(uType, message);
    }

    private int ParseFromWin32AndPopup(int uType, string message)
    {
        const int MB_TYPEMASK = 0x0000000F;
        const int MB_ICONMASK = 0x000000F0;

        const int MB_YESNO = 0x00000004;

        const int MB_ICONEXCLAMATION = 0x00000030;
        const int MB_ICONHAND = 0x00000010;

        var buttons = ((uType & MB_TYPEMASK) == MB_YESNO) ? MessageButtons.YesNo : MessageButtons.OK;

        var level = (uType & MB_ICONMASK) switch
        {
            MB_ICONEXCLAMATION => MessageLevel.Warning,
            MB_ICONHAND => MessageLevel.Error,
            _ => MessageLevel.Info
        };

        return ToDialogResult(Popup(message, level, buttons, false), buttons);
    }

    private bool? Popup(string message, MessageLevel level, MessageButtons buttons, bool autoClose)
    {
        if (parent != null)
        {
            if (parent.InvokeRequired)
            {
                /*

                在 Invoke 方法内部获取到 DialogResult 返回值 参考:

                c# - Return Ivoke message DialogResult - Stack Overflow
                https://stackoverflow.com/a/29256646/21094697

                */

                return (bool?)parent.Invoke(new Func<string, MessageLevel, MessageButtons, bool, bool?>(Popup), message, level, buttons, autoClose);
            }

            parent.ReActivate();
        }

        return new MessageBox(parent, level, message, buttons, autoClose).ShowCore();
    }

    private static int ToDialogResult(bool? result, MessageButtons buttons)
    {
        DialogResult dr = DialogResult.None;

        switch (buttons)
        {
            case MessageButtons.OK:
                if (result == true) dr = DialogResult.OK;
                break;
            case MessageButtons.YesNo:
                dr = result == true ? DialogResult.Yes : DialogResult.No;
                break;
        }

        return (int)dr;
    }

    private static string GetExMessage(string msg, Exception ex)
    {
        return ex == null ? msg : $"{msg}\n\n错误信息: \n{ex.Message}\n\n错误详情: \n{ex}";
    }
}
