using CoDUO_FoV_Changer.Util;
using CurtLog;
using Localization;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoDUO_FoV_Changer
{
    internal static class Program
    {
        private const string MUTEX_NAME = nameof(CoDUO_FoV_Changer) + "_SingleInstanceMutex";

        /// <summary>
        /// Named event a second instance raises to ask the running one to show itself.
        /// </summary>
        /// <remarks>
        /// This replaced a shared memory byte that the running instance polled four times a second for its whole
        /// life. An auto-reset event wakes the listener the moment it is set and costs nothing while idle.
        /// </remarks>
        public const string MAXIMIZE_SIGNAL_NAME = nameof(CoDUO_FoV_Changer) + "_MaximizeSignal";

        private static bool? _isElevated;
        public static bool IsElevated
        {
            get
            {
                if (!_isElevated.HasValue)
                {
                    try
                    {
                        _isElevated = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
                    } //unclear if this will ever throw an exception, but it's better to be safe, aye?
                    catch (Exception ex)
                    {
                        // Cleared before the log write so a failing logger cannot leave a stale value cached.
                        _isElevated = null;

                        AppErrors.Log("Reading the elevation state of the current process", ex);
                    }
                }
                return _isElevated ?? false;
            }
        }

        private static string _currentUserSID = string.Empty;
        public static string CurrentUserSID
        {
            get
            {
                try
                {
                    if (string.IsNullOrEmpty(_currentUserSID))
                        _currentUserSID = WindowsIdentity.GetCurrent().User.Value;
                }
                catch (Exception ex)
                {
                    AppErrors.Log("Reading the SID of the current user", ex);
                }

                return _currentUserSID;
            }
        }

        private static void InitLog()
        {

            try
            {


                Log.Settings.CustomLogHeader = StringBuilderCache.GetStringAndRelease(StringBuilderCache.Acquire(360)
                    .Append("===========")
                    .Append(Application.ProductName)
                    .Append(" Log File==========="));

                Log.Settings.PerformanceOptions = Log.Performance.StandardPerformance;
                Log.Settings.LogHeaderOptions = Log.LogHeader.CustomHeader;

                var logLocation = StringBuilderCache.GetStringAndRelease(StringBuilderCache.Acquire(360)
                    .Append(PathInfos.LogsPath)
                    .Append(@"\CFC_")
                    .Append(DateTime.Now.ToString("d")).Replace("/", "-")
                    .Append(".log"));

                Log.InitializeLogger(logLocation);

                var settings = Settings.Instance;


                if (settings.LastLogFile != logLocation)
                {
                    try { if (File.Exists(settings.LastLogFile)) File.Delete(settings.LastLogFile); }
                    catch (Exception ex)
                    {
                        Log.WriteLine(StringBuilderCache.GetStringAndRelease(StringBuilderCache.Acquire(360)
                            .Append("Failed to delete: ")
                            .Append(settings.LastLogFile)
                            .Append(Environment.NewLine)
                            .Append(ex.ToString())));
                    }
                }

                settings.LastLogFile = logLocation;
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                EmergencyLogger.WriteException(ex);
            }
        }
        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        private static void Main(string[] args)
        {
            AppDomain.CurrentDomain.AssemblyResolve += new ResolveEventHandler(AssemblyResolve);

            var isMultiInstance = false;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i].Equals("-multi", StringComparison.OrdinalIgnoreCase))
                {
                    isMultiInstance = true;
                    break;
                }
            }

            using (var mutex = new Mutex(true, MUTEX_NAME, out var createdNew))
            {

                if (createdNew || isMultiInstance)
                {
                    // No other instance is running, start the application
                    ServicePointManager.Expect100Continue = true;
                    ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls | SecurityProtocolType.Tls11 | SecurityProtocolType.Tls12 | SecurityProtocolType.Ssl3;

                    var logInit = false;
                    try
                    {
                        InitLog();
                        logInit = true;
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(ex.ToString());
                        EmergencyLogger.WriteException(ex);
                        Application.Exit();
                    }

                    if (!logInit)
                        return;

                    InstallGlobalExceptionLogging();

                    var lm = LocalizationManager.CreateInstance();

                    lm.EnsureDefaultLocalizationFiles();

                    var cultureCode = Settings.Instance.SelectedCultureCode ?? CultureInfo.CurrentCulture.Name;

                    lm.LoadLocalization(cultureCode, false);

                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.Run(new MainForm());
                }
                else
                    BringRunningInstanceToFront();


            }


        }

        /// <summary>
        /// Sends exceptions that no local catch handled to the log.
        /// </summary>
        /// <remarks>
        /// Both sinks only write; neither changes what the app does after a throw. A throw on a
        /// ThreadPool.QueueUserWorkItem thread, such as the one ListenForMaximizeSignal holds open, ends the
        /// process with nothing written down. A throw inside a Task that nobody awaits is dropped just as
        /// quietly. UI thread throws still reach the WinForms dialog, since Application.ThreadException is left
        /// unhooked on purpose; hooking it would replace that dialog and hide the failure from the user.
        /// </remarks>
        private static void InstallGlobalExceptionLogging()
        {
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
                LogUnhandled(nameof(AppDomain.UnhandledException), e.ExceptionObject as Exception);

            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                LogUnhandled(nameof(TaskScheduler.UnobservedTaskException), e.Exception);
                e.SetObserved();
            };
        }

        private static void LogUnhandled(string source, Exception ex)
        {
            var text = source + ": " + (ex?.ToString() ?? "no exception object was supplied");

            Console.WriteLine(text);

            try { Log.WriteLine(text); }
            catch
            {
                // Reaching here usually means the logger is the thing that broke.
                if (ex != null)
                    EmergencyLogger.WriteException(ex);
            }
        }

        // The code below is used to try and resolve assemblies from the app's 'Resources' if necessary.
        private static Assembly AssemblyResolve(object sender, ResolveEventArgs e)
        {
            try
            {
                // Debug info about which assembly is trying to be resolved:

                Console.WriteLine($"Attempting to resolve assembly: {e.Name}");
                Console.WriteLine($"Requesting assembly: {e.RequestingAssembly?.FullName}");

                if (sender == null || e == null)
                {
                    Console.WriteLine("!! returning null for sender or e null!!");
                    return null;
                }


                var name = StringBuilderCache.GetStringAndRelease(StringBuilderCache.Acquire(360)
                      .Append(typeof(Program).Namespace)
                      .Append(".Resources.")
                      .Append(new AssemblyName(e.Name).Name)
                      .Append(".dll"));

                var appPath = AppDomain.CurrentDomain.BaseDirectory;

                var resName = StringBuilderCache.GetStringAndRelease(
                    StringBuilderCache.Acquire(360)
                    .Append(e.Name.Split(',')[0]).Append(".dll"));


                using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                {
                    try
                    {
                        if (stream == null)
                            throw new FileLoadException(name);

                        var data = new byte[stream.Length];
                        stream.Read(data, 0, data.Length);

                        try
                        {
                            var fileNamePath = StringBuilderCache.GetStringAndRelease(
                                StringBuilderCache.Acquire(360)
                                .Append(appPath).Append("\\").Append(resName));

                            File.WriteAllBytes(fileNamePath, data);
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine(ex.ToString());
                            EmergencyLogger.WriteException(ex);
                        }

                        return Assembly.Load(data);
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(ex.ToString());
                        EmergencyLogger.WriteException(ex);
                    }
                }

            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                EmergencyLogger.WriteException(ex);
            }

            return null;
        }

        //this is wild.
        private static void BringRunningInstanceToFront()
        {
            try
            {
                // TryOpenExisting rather than a plain open: the running instance owns the event, and if it has
                // already gone away there is nothing to raise and nothing worth logging.
                if (EventWaitHandle.TryOpenExisting(MAXIMIZE_SIGNAL_NAME, out var signal))
                    using (signal)
                        signal.Set();
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                EmergencyLogger.WriteException(ex);
            }

            try
            {
                var currentProcess = Process.GetCurrentProcess();

                var runningProcesses = Process.GetProcessesByName(currentProcess.ProcessName);

                for (int i = 0; i < runningProcesses.Length; i++)
                {
                    var process = runningProcesses[i];

                    try
                    {
                        if (process.Id == currentProcess.Id)
                            continue;

                        var hWnd = process.MainWindowHandle;

                        if (hWnd == IntPtr.Zero)
                            continue;

                        ShowWindow(hWnd, SW_SHOW);
                        ShowWindow(hWnd, SW_SHOWNORMAL);
                        ShowWindow(hWnd, SW_RESTORE);

                        SetWindowLong(hWnd, GWL_EXSTYLE, GetWindowLong(hWnd, GWL_EXSTYLE) & ~WS_EX_TOOLWINDOW);

                        SetForegroundWindow(hWnd);

                        break;

                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine(ex.ToString());
                        EmergencyLogger.WriteException(ex);
                    }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine(ex.ToString());
                EmergencyLogger.WriteException(ex);
            }


        }

        // Windows API constants and functions
        private const int SW_RESTORE = 9;
        private const int SW_SHOWNORMAL = 1;
        private const int SW_SHOW = 5;

        // Constants for window styles
        private const int GWL_EXSTYLE = -20;
        private const int WS_EX_TOOLWINDOW = 0x00000080;

        // Import the necessary WinAPI functions
        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

    }
}
