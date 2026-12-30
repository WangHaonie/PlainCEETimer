using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;
using PlainCEETimer.Countdown.Console;
using PlainCEETimer.Interop;
using PlainCEETimer.Modules.Annotations.Fody;
using PlainCEETimer.Modules.Annotations.SourceGenerators;
using PlainCEETimer.Modules.Configuration;
using PlainCEETimer.Modules.Extensions;
using PlainCEETimer.Modules.Update;
using PlainCEETimer.UI;

namespace PlainCEETimer.Modules;

[NoConstants]
internal partial class App
{
#if DEBUG
    private unsafe static void DebugTest()
    {

    }
#endif

    public string ExecutableDir => field ??= AppDomain.CurrentDomain.BaseDirectory;

    public string ExecutablePath => field ??= Application.ExecutablePath;

    public string ConfigFilePath => field ??= $"{ExecutableDir}{AppConfigName}";

    public Version VersionObject => field ??= Version.Parse(AppInfo.Version);

    public Icon AppIcon => appIcon ??= Win32UI.ExtractIconFromFile(ExecutablePath).ToIcon();

    [BackingField("isExiting")]
    public partial bool IsExiting { get; }

    [BackingField("appConfig")]
    public partial AppConfig AppConfig { get; }

    [BackingField("mainWindow")]
    public partial IAppWindow MainWindow { get; }

    [BackingField("appInstance")]
    public static partial App Current { get; }

    internal event Action AppExit;

    public const string AppName = "高考倒计时 by WangHaonie";
    public const string AppNameEng = "PlainCEETimer";
    public const string AppNameEngOld = "CEETimerCSharpWinForms";
    public const string CopyrightInfo = "Copyright © 2023-2026 WangHaonie";
    public const string OriginalFileName = $"{AppNameEng}.exe";
    public const string NativesDll = "PlainCEETimer.Natives.dll";
    public const string CrtDll = "ucrtbase.dll";
    public const string User32Dll = "user32.dll";
    public const string UxThemeDll = "uxtheme.dll";
    public const string Shell32Dll = "shell32.dll";
    public const string ShcoreDll = "shcore.dll";
    public const string ShlwapiDll = "shlwapi.dll";
    public const string Gdi32Dll = "gdi32.dll";
    public const string Kernel32Dll = "kernel32.dll";
    public const string DateTimeFormat = "yyyyMMddHHmmss";
    public const string AppTitle = $"{AppNameEng} v{AppInfo.Version} ({AppInfo.BuildDate}, {AppInfo.CommitSHA})";
    public const string AppConfigName = $"{AppNameEng}.config";
    private const string UEFilePrefix = "UnhandledException_";

    private string AllArgs;
    private Icon appIcon;
    private Mutex MainMutex;
    private bool bExit = true;
    private readonly bool IsMainProcess;
    private readonly string ExecutableName;
    private readonly string PipeName;
    private readonly string MutexName;
    private readonly object syncLock1;
    private readonly object syncLock2;

#if DEBUG
    internal static readonly bool DebugShouldDumpToConsole = true;
#endif

    private App()
    {
        syncLock1 = new();
        syncLock2 = new();
        ExecutableName = Path.GetFileName(ExecutablePath);
        PipeName = $"{AppNameEngOld}_[34c14833-98da-49f7-a2ab-369e88e73b95]";
        MutexName = $"{AppNameEngOld}_MUTEX_61c0097d-3682-421c-84e6-70ca37dc31dd_[A3F8B92E6D14]";
        MainMutex = new(true, MutexName, out IsMainProcess);
        appInstance = this;
    }

    public void SetMainWindow(IAppWindow window)
    {
        mainWindow ??= window;
    }

    public void PopupAbortRetryIgnore(string message, string title)
    {
        var result = MessageBox.Show(message, title, MessageBoxButtons.AbortRetryIgnore, MessageBoxIcon.Error);

        if (result != DialogResult.Ignore)
        {
            Shutdown(result == DialogResult.Retry, true);
        }
    }

    public void PopupAndRestart(IDialogService d, string message)
    {
        d.Warn(message);
        Shutdown(true);
    }

    public string WriteException(Exception ex)
    {
        lock (syncLock1)
        {
            var now = DateTime.Now;
            var content = $"—————————————————— {AppTitle} - {now.Format()} ——————————————————\n{ex}";
            var exFileName = $"{UEFilePrefix}{now.ToString(DateTimeFormat)}.txt";
            var exFilePath = $"{ExecutableDir}{exFileName}";
            File.AppendAllText(exFilePath, content);
            return "安装目录：\n" + exFileName;
        }
    }

    public void Shutdown(bool restart = false, bool useArgs = false)
    {
        lock (syncLock2)
        {
            if (!isExiting)
            {
                isExiting = true;
                AppExit?.Invoke();
                appIcon.Destroy();

                if (MainMutex != null)
                {
                    if (IsMainProcess)
                    {
                        MainMutex.ReleaseMutex();
                    }

                    MainMutex.Destroy();
                    MainMutex = null;
                }

                if (restart)
                {
                    ProcessHelper.Run(ExecutablePath, useArgs ? AllArgs : null);
                }

                if (bExit)
                {
                    750.AsDelay(_ => Win32.ExitProcess(0));
                    WindowManager.EndUI();
                    Environment.Exit(0);
                }

                appInstance = null;
            }
        }
    }

    internal void HandleException(Exception ex)
    {
#if DEBUG
        if (Debugger.IsAttached)
        {
            WriteException(ex);
            throw ex;
        }
#endif

        if (!IsExiting && ex != null)
        {
            PopupAbortRetryIgnore($"程序出现意外错误，非常抱歉给您带来不便！\n\n个别常见错误可能收录于用户手册中，请到仓库首页访问并查询可能的解决办法。若无则建议您及时将相关内容提交到 Issues 以帮助我们定位并解决问题。\n\n错误信息：\n{ex.Message}\n\n详细错误信息已保存至{WriteException(ex)}\n\n现在您可以点击【中止】关闭应用程序，【重试】重启应用程序，【忽略】忽略本次错误。", "意外错误 - 高考倒计时");
        }
    }

    private void Run(string[] args)
    {
        AllArgs = string.Join(" ", args);
        var parsed = Arguments.Parse(args);
        var argc = parsed.DefinedAny == true ? args.Length : 0;

        InternalInit();

        if (!StartProgram(argc, parsed))
        {
            StartPipeClient();
        }

        bExit = false;
        Shutdown();
    }

    private bool StartProgram(int argc, Arguments args)
    {
        if (IsMainProcess)
        {
            if (ExecutableName.Equals(OriginalFileName, StringComparison.OrdinalIgnoreCase))
            {
                if (argc == 0)
                {
                    new Action(UacHelper.CheckAdmin).Start();
                    Win32TaskScheduler.Initialize();
                    WindowManager.RunMainUI();
                }
                else
                {
                    switch (args.FirstOption)
                    {
                        case "?":
                        case "h":
                            PrintHelp();
                            break;
                        case "ac":
                            UacHelper.PrintReport();
                            break;
                        case "cli":
                            new ConsoleCountdown().Launch();
                            break;
                        case "fr":
                            Updater.Instance.InteractiveDownload(args.GetFirst(), args.Get("src"));
                            break;
                        case "op":
                            UacHelper.CheckAdmin();
                            new OptimizationHelper(args.Defined("auto")).Optimize();
                            break;
                        case "lnk":
                            ShellLink.CreateAppShortcut(args.Defined("custom"));
                            break;
                        case "uninst":
                            Startup.DeleteAll();
                            DeleteExtraFiles();
                            break;
                        default:
                            PlainConsole.Instance
                                .WriteLine("无法解析的命令行参数:", ConsoleColor.White)
                                .WriteLine(AllArgs, ConsoleColor.Red)
                                .Timeout(3);
                            break;
                    }
                }
            }
            else
            {
                AppMessageBox.Instance.Error($"为了您的使用体验，请不要更改程序文件名! \n\n当前文件名: {ExecutableName}\n原始文件名: {OriginalFileName}\n\n程序将在该消息框自动关闭后尝试自动恢复到原文件名，若自动恢复失败请手动改回。", autoClose: true);
                RenameAndRestart();
            }

            return true;
        }

        if (argc != 0 && !TryRunRedirector(args))
        {
            PlainConsole.Instance
                .WriteLine("请先退出已打开的实例再使用命令行功能。", ConsoleColor.Red)
                .Timeout(3);
        }

        return false;
    }

    private void DeleteExtraFiles()
    {
        try
        {
            foreach (var uefile in Directory.GetFiles(ExecutableDir, $"{UEFilePrefix}*.txt"))
            {
                File.Delete(uefile);
            }
        }
        catch { }
    }

    private void StartPipeServer()
    {
        try
        {
            while (true)
            {
                using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                server.WaitForConnection();
                WindowManager.Current.OnActivateRequested();
            }
        }
        catch { }
    }

    private bool TryRunRedirector(Arguments args)
    {
        if (args.FirstOption == "run")
        {
            var exe = args.Get("exe");
            var arg_ = args.Get("args");

            if (exe != null && arg_ != null)
            {
                return StartPipeClient(args.GetFirst(), exe, arg_);
            }
        }

        return false;
    }

    private bool StartPipeClient(string pipe = null, string path = null, string args = null)
    {
        var isRedirector = !string.IsNullOrEmpty(pipe);

        try
        {
            using var client = new NamedPipeClientStream(".", isRedirector ? pipe : PipeName, PipeDirection.Out);
            client.Connect(isRedirector ? 500 : 1000);
            using var w = new StreamWriter(client);

            if (isRedirector)
            {
                ProcessHelper.RunRedirector(w, path, args);
            }

            return true;
        }
        catch
        {
            return false;
        }
    }

    private void InternalInit()
    {
        AppMessageFilter.Initialize();
        SystemSettings.Initialize();
        appConfig = ConfigValidator.ReadConfig();
        DpiHelperEx.Initialize();
        ThemeManager.Initialize();
        Application.EnableVisualStyles();
        DefaultValues.InitEssentials();
        ConfigValidator.Validate();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        SystemEvents.SessionEnding += (_, _) => Shutdown();
        Application.ApplicationExit += (_, _) => Shutdown();
        Application.ThreadException += (_, e) => HandleException(e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => HandleException((Exception)e.ExceptionObject);
#if DEBUG
        AppDomain.CurrentDomain.FirstChanceException += (_, e) => HandleFirstChanceException(e.Exception);
        DebugTest();
#endif

        if (IsMainProcess)
        {
            new Action(StartPipeServer).Start();
        }
    }

    private void RenameAndRestart()
    {
        ProcessHelper.Run("cmd", new Arguments(ArgumentType.System)
            .Add("/c")
            .Add("ren").Add(ExecutablePath).Add(OriginalFileName)
            .Add("&&").Add("start").Add("").Add(ExecutableDir + OriginalFileName).Add(AllArgs)
            .ToArgs());
    }

    [STAThread]
    private static void Main(string[] args)
    {
        SetCultureInfo("zh-CN");
        new App().Run(args);
    }

    private static void PrintHelp()
    {
        PlainConsole.Instance
            .WriteLine(AppTitle, ConsoleColor.White)
            .WriteLine(AppName, ConsoleColor.White)
            .WriteLine()
            .WriteLine("用法:")
            .WriteLine($"{AppNameEng} [options]", ConsoleColor.White)
            .WriteLine()
            .WriteLine("命令行选项:")
            .WriteLine("/?, /h", ConsoleColor.White)
                .WriteLine("\t显示此帮助信息.")
            .WriteLine("/ac", ConsoleColor.White)
                .WriteLine("\t检测当前用户是否具有管理员权限.")
            .WriteLine("/cli", ConsoleColor.White)
                .WriteLine("\t在终端中运行倒计时.")
            .WriteLine("/fr [<版本号>] [/src <UpdateSource>]", ConsoleColor.White)
                .WriteLine("\t强制下载并安装指定的版本, 留空则当前版本, 推荐在特殊情况下使用, 不支持老版本.")
                .WriteLine($"\t可用的更新源: [ {nameof(UpdateSource.GiteeStable)},0 | {nameof(UpdateSource.GitHubStable)},1 | {nameof(UpdateSource.GiteeCI)},2 | {nameof(UpdateSource.GitHubCI)},3 ]")
                .WriteLine($"\t默认 {nameof(UpdateSource.GiteeStable)},0")
            .WriteLine("/lnk [/custom]", ConsoleColor.White)
                .WriteLine("\t向开始菜单文件夹和桌面创建指向本程序的快捷方式. /custom 表示自行选择保存快捷方式的文件夹.")
            .WriteLine("/op", ConsoleColor.White)
                .WriteLine("\t优化当前程序集, 提升运行速度.");
    }

    private static void SetCultureInfo(string sci)
    {
        var ci = new CultureInfo(sci);
        Thread.CurrentThread.CurrentCulture = ci;
        Thread.CurrentThread.CurrentUICulture = ci;
        CultureInfo.DefaultThreadCurrentCulture = ci;
        CultureInfo.DefaultThreadCurrentUICulture = ci;
        Win32.SetThreadPreferredUILanguages(WinNls.MUI_LANGUAGE_NAME, sci, IntPtr.Zero);
    }

#if DEBUG
    internal static void HandleFirstChanceException(Exception ex)
    {
        PlainConsole.Instance.Color(ConsoleColor.Yellow)
            .Write(DateTime.Now.LogFormat()).Write(" [").Write(nameof(AppDomain.CurrentDomain.FirstChanceException)).Write("] ").WriteLine()
            .WriteLine(ex.ToString()).ResetColor();
    }
#endif

    ~App()
    {
        AppExit = null;
    }
}
