using System;
using System.Drawing;
using System.Text;
using CurtLog;
using System.Windows.Forms;
using System.IO;
using System.Diagnostics;
using System.Net;
using System.Threading.Tasks;
using HotkeyHandling;
using SessionHandling;
using System.Collections.Generic;
using ShadyPool;
using ProcessExtensions;
using TimerExtensions;
using System.Threading;
using System.Runtime.InteropServices;
using CoDUO_FoV_Changer.Util;
using StringExtension;
using System.Net.Http;
using Localization;
using ControlExtensions;
using CoDUO_FoV_Changer.Forms;

namespace CoDUO_FoV_Changer
{
    public partial class MainForm : ExtendedForm
    {
        public static bool IsDev { get; private set; } = Debugger.IsAttached;

        private readonly Settings settings = Settings.Instance;

        public SessionHandler CurrentSession { get; private set; } = new SessionHandler();

        public Memory MemorySelection { get; private set; }

        private TimeSpan _lastGameTimeSpan;

        // GameTracker_Tick accrues on a threadpool thread and the close path accrues on the UI thread, so the
        // read of _lastGameTimeSpan and the write that follows it have to be one step.
        private readonly object _gameTimeLock = new object();

        // TimerEx.Every hands back a handle. Drop it and the timer keeps firing until the process dies.
        private TimerEx.RepeatingTimer _memoryTimer;

        // Wakes the maximize listener so it can leave its wait when the form closes.
        private readonly ManualResetEvent _maximizeListenerShutdown = new ManualResetEvent(false);

        private DateTime _lastHotkey;
        private DateTime _lastUpdateCheck;

        private bool _needsUpdate = false;

        private const string LATEST_DOWNLOAD_URI = @"https://github.com/Shady7557/CoDUO-FoV-Changer/releases/latest/download/CoDUO.FoV.Changer.exe";
        private const string UPDATE_URI = @"https://raw.githubusercontent.com/Shady7557/CoDUO-FoV-Changer/master/HOTFIX";

        private const string GITHUB_RELEASES_URI = @"https://github.com/Shady7557/CoDUO-FoV-Changer/releases";

        private const string GITHUB_MAP_ARCHIVE_URI = @"https://github.com/Shady7557/CoDUO-Map-Archive";
        public float CgFov
        {
            get;
            private set;
        }

        public decimal RealFov => FoVNumeric.Value;

        // Scaled in every mode, unlike CgFov, which carries the raw value once the plugin owns the correction.
        public float ScaledCgFov => (float)FovCalculator.CalculateCgFov((double)RealFov, GetGameAspectRatio());

        private int DesktopHeight => ScreenUtil.GetPrimaryDisplayResolution().Height;
        private int DesktopWidth => ScreenUtil.GetPrimaryDisplayResolution().Width;

        public bool IsCheckingForUpdates { get; private set; } = false;

        public bool IsYAPDetected { get; private set; } = false;

        public MainForm()
        {
            InitializeComponent();

            ListenForMaximizeSignal();
        }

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

        private const int SW_HIDE = 0;
        private const int SW_SHOWNORMAL = 1;
        private const int SW_SHOW = 5;

        //I don't like this.
        //But it works perfectly.
        private void ListenForMaximizeSignal()
        {
            // A dedicated thread, not the threadpool: this one blocks for the life of the app, and a pool thread
            // that never returns forces the pool to grow a replacement. IsBackground keeps it from holding up exit.
            var listener = new Thread(() =>
            {
                try
                {
                    using (var signal = new EventWaitHandle(false, EventResetMode.AutoReset, Program.MAXIMIZE_SIGNAL_NAME))
                    {
                        // Index 0 is a second instance asking for the window; index 1 is this form closing.
                        var handles = new WaitHandle[] { signal, _maximizeListenerShutdown };

                        while (WaitHandle.WaitAny(handles) == 0)
                        {
                            if (IsDisposed || Disposing || !IsHandleCreated)
                                return;

                            BeginInvoke((MethodInvoker)delegate { UnminimizeFromTray(); });
                        }
                    }
                }
                catch (Exception ex)
                {
                    // Nothing outside this catches, and an escaping exception on a background thread ends the process.
                    AppErrors.Log("Watching for a second instance asking for this window", ex);
                }
            })
            {
                IsBackground = true,
                Name = "MaximizeSignalListener"
            };

            listener.Start();
        }

        private void UpdateStartGameButtonText(string gameProcName)
        {
            var sb = Pool.Get<StringBuilder>();
            try
            {
                var newText = LocalizationManager.Instance.GetLocalizedString(StartGameButton);

               // var gameName = string.IsNullOrWhiteSpace(gameProcName) ? string.Empty : sb.Clear().Append(" (").Append(gameProcName).Append(")").ToString();
                var newSb = sb.Clear().Append(newText).Replace("{LAST_GAME}", gameProcName.Replace(".exe", string.Empty));

                // Truncate if too long

                if (newSb.Length > 21)
                {
                    newSb.Length = 21;
                    newSb.Append("...");
                }

                StartGameButton.Text = newSb.ToString();

            }
            finally { Pool.Free(ref sb); }
        }

        public void UpdateStartGameButtonContextOptions()
        {
            startGameStrip.Items.Clear();

            Icon icon = null;
            for (int i = 0; i < settings.GameExes.Count; i++)
            {
                var exe = settings.GameExes[i];

                if (exe.Contains("sp.exe", StringComparison.OrdinalIgnoreCase)) // Skip single player
                    continue;

                var exePath = Path.Combine(settings.BaseGamePath, exe);

                if (!File.Exists(exePath))
                    continue;

                try { icon = Icon.ExtractAssociatedIcon(exePath); }
                catch (Exception ex)
                {
                    AppErrors.Log($"Reading the icon out of {exePath} for the start game menu", ex);
                }

                var image = icon != null ? icon.ToBitmap() : Properties.Resources.CoD1_UO_icon;

                startGameStrip.Items.Add(exe, image).Click += (s, e) =>
                {
                    settings.SelectedExecutable = exe;
                    settings.SelectedFavoriteServer = string.Empty;

                    UpdateStartGameButtonText(exe);

                    if (settings.LaunchWhenSelectedExeChanged)
                        StartGame();
                };

            }

            var favorites = settings?.FavoriteServers;

            if (favorites is null)
                return;

            

            for (int i = 0; i < Math.Min(5, favorites.Count); i++)
            {
                var favorite = favorites[i];

                var displayName = favorite?.Hostname ?? favorite?.IpAndPort ?? string.Empty;

                if (string.IsNullOrWhiteSpace(displayName))
                    continue;

                var desiredExe = favorite.GameType == GameConfig.GameType.CoDMP ? "CoDMP.exe" : favorite.GameType == GameConfig.GameType.CoDUOMP ? "CoDUOMP.exe" : string.Empty;

                if (string.IsNullOrWhiteSpace(desiredExe))
                    continue;

                var exePath = Path.Combine(settings.BaseGamePath, desiredExe);

                if (!File.Exists(exePath))
                    continue;

                try { icon = Icon.ExtractAssociatedIcon(exePath); }
                catch (Exception ex)
                {
                    AppErrors.Log($"Reading the icon out of {exePath} for the favorite server {displayName}", ex);
                }

                var image = icon != null ? icon.ToBitmap() : Properties.Resources.CoD1_UO_icon;

                startGameStrip.Items.Add(displayName, image).Click += (s, e) =>
                {
                    settings.SelectedExecutable = desiredExe;
                    settings.SelectedFavoriteServer = favorite.IpAndPort;

                    var buttonTxt = favorite.Hostname;

                    UpdateStartGameButtonText(buttonTxt);

                    if (settings.LaunchWhenSelectedExeChanged)
                        StartGame();
                };

            }

            //startGameStrip.Update();
        }

        // Move:
        private void ToggleGameTracking(bool desired)
        {
            GameTimeLabel.Visible = desired;
            SessionLabel.Visible = desired;
            GameTracker.Enabled = desired;
            GameTimeCountLabel.Visible = desired;
            SessionTimeLabel.Visible = desired;
        }

        private void MainForm_Load(object sender, EventArgs e)
        {
            var watch = Pool.Get<Stopwatch>();

            try
            {
                watch.Restart();

                // First thing in Load: background work below can fail and try to raise a dialog, and the hop has
                // to be ready before it does.
                LocalizedMessageBox.CaptureUIContext();

                Text = Application.ProductName;
                LaunchParametersTB.Text = settings.CommandLine;
                checkBoxDesktopRes.Checked = settings.UseDesktopRes;

                var basePathExists = !string.IsNullOrWhiteSpace(settings?.BaseGamePath) && Directory.Exists(settings.BaseGamePath);

                if (basePathExists)
                {
                    // Update list of game exes from base path
                    UpdateGameExes(settings.BaseGamePath);


                    // Set the initial exe if one was not already selected.

                    if (settings?.GameExes != null && settings.GameExes.Count > 0
                  && (string.IsNullOrWhiteSpace(settings.SelectedExecutablePath) || !File.Exists(settings.SelectedExecutablePath)))
                    {
                        var firstExe = settings.GameExes[0];

                        var exePath = Path.Combine(settings.BaseGamePath, firstExe);

                        if (File.Exists(exePath))
                            settings.SelectedExecutable = settings.GameExes[0];
                    }
                }

                if (basePathExists)
                {
                    IsYAPDetected = DetectYAP();
                    ApplyYAPMode(GetEffectiveMode() == null);
                }

                // Set the button to launch the last selected favorite server, if one was selected.
                // Else, set it to the selected executable.
                if (!string.IsNullOrWhiteSpace(settings?.SelectedFavoriteServer))
                {
                    var hostName = string.Empty;

                    for (int i = 0; i < settings.FavoriteServers.Count; i++)
                    {
                        var favorite = settings.FavoriteServers[i];

                        if (favorite.IpAndPort.Equals(settings.SelectedFavoriteServer, StringComparison.OrdinalIgnoreCase))
                        {
                            hostName = favorite.Hostname;
                            break;
                        }

                    }

                    if (!string.IsNullOrWhiteSpace(hostName))
                        UpdateStartGameButtonText(hostName);

                }
                else
                    UpdateStartGameButtonText(settings?.SelectedExecutable);

                UpdateStartGameButtonContextOptions();

                BitmapHelper.ScalePictureBox(CoDPictureBox, Properties.Resources.CoD1_UO_icon);

                AdminLaunchButton.Visible = false;

               if (!Program.IsElevated)
                  AdminLaunchButton.Image = BitmapHelper.ResizeImage(SystemIcons.Shield.ToBitmap(), new Size(16, 16));

                var argsSB = Pool.Get<StringBuilder>();
                try
                {
                    argsSB.Clear();

                    var cmdArgs = Environment.GetCommandLineArgs();
                    for (int i = 0; i < cmdArgs.Length; i++)
                    {
                        var arg = cmdArgs[i];
                        if (arg.Contains(Application.ProductName, StringComparison.OrdinalIgnoreCase) || arg.Contains(Application.StartupPath, StringComparison.OrdinalIgnoreCase)) 
                            continue;

                        if (arg.Equals("-launch", StringComparison.OrdinalIgnoreCase))
                            StartGame();

                        if (arg.Equals("-debug", StringComparison.OrdinalIgnoreCase)) 
                            IsDev = true;

                        if (Program.IsElevated) //ensure elevation before checking these args, otherwise a user could potentially make these forms appear without being elevated & cause an exception
                        {
                            if (arg.Equals("-hotkeys", StringComparison.OrdinalIgnoreCase)) 
                                new HotkeysForm() { Owner = this, AttachToOwner = true }.Show();

                            if (arg.Equals("-cdkeymanager", StringComparison.OrdinalIgnoreCase))
                            {
                                var form = new CDKeyManagerForm { Owner = this, AttachToOwner = true };
                                form.Show();
                                form.BeginInvoke((MethodInvoker)delegate
                                {
                                    form.UnminimizeAndSelect();
                                });
                            }
                        }



                        if (arg.Contains("-fov=", StringComparison.OrdinalIgnoreCase) && decimal.TryParse(arg.Split('=')[1], out decimal FoV))
                            SetFoVNumeric(FoV);

                        argsSB.Append(arg).Append(" ");
                    }

                    if (argsSB.Length > 1)
                        argsSB.Length--;

                    var argStr = argsSB.ToString();

                    argsSB.Clear().Append("Launched program");

                    if (!string.IsNullOrWhiteSpace(argStr))
                        argsSB.Append(" with args: ").Append(argStr);

                    Log.WriteLine(argsSB.ToString());
                }
                finally { Pool.Free(ref argsSB); }

                if (!basePathExists)
                {

                    Task.Run(() =>
                    {
                        try
                        {
                            var scannedPath = string.Empty;

                            try { scannedPath = PathScanner.ScanForGamePath(); }
                            catch (Exception ex)
                            {
                                AppErrors.Log("Scanning the disk for the game install path", ex);
                            }

                            var finalPath = string.Empty;

                            if (!string.IsNullOrEmpty(scannedPath))
                            {


                                finalPath = File.Exists(scannedPath) ? Path.GetDirectoryName(scannedPath) : scannedPath;
                                BeginInvoke((MethodInvoker)delegate
                                {
                                    LocalizedMessageBox.ShowInfo(StringKeys.InfoAutoDetectedPath, finalPath);
                                });
                            }
                            else
                            {
                                // FolderBrowserDialog is COM backed and this body runs on a threadpool thread, which
                                // is MTA. Opening it there builds COM wrappers owned by an apartment that ends with
                                // the task, which is the same class of failure that the WMI query used to cause.
                                var cancelled = false;

                                Invoke((MethodInvoker)delegate
                                {
                                    ipDialog.Description = LocalizationManager.L(StringKeys.UILocateInstallDir);
                                    cancelled = ipDialog.ShowDialog() == DialogResult.Cancel;
                                });

                                if (cancelled)
                                {
                                    BeginInvoke((MethodInvoker)delegate { Application.Exit(); });
                                    return;
                                }

                                finalPath = Path.GetDirectoryName(scannedPath);


                                LocalizedMessageBox.ShowInfo(StringKeys.InfoSetInstallPath, finalPath);
                            }

                            UpdateGameExes(finalPath);
                            settings.BaseGamePath = finalPath;

                            BeginInvoke((MethodInvoker)delegate
                            {
                                UpdateStartGameButtonContextOptions();
                            });

                            // from here to above the catch,
                            // we need to consolidate code. this is repeated, this is copied from code above and should be used
                            // temporarily only.
                            var firstExe = settings.GameExes[0];

                            var exePath = Path.Combine(settings.BaseGamePath, firstExe);

                            // this should always select UO first.
                            if (File.Exists(exePath))
                                settings.SelectedExecutable = settings.GameExes[0];

                            BeginInvoke((MethodInvoker)delegate
                            {
                                UpdateStartGameButtonText(settings.SelectedExecutable);
                            });

                            IsYAPDetected = DetectYAP();
                            ApplyYAPMode(GetEffectiveMode() == null);
                        }
                        catch (Exception ex)
                        {
                            AppErrors.Report(StringKeys.ErrorGenericError, "Setting up the game install path on first run", ex, ex.Message);
                        }
                    });
                }

                Task.Run(() => StartUpdateChecking());

                UpdateProcessBox();

                AdminLaunchButton.Visible = !Program.IsElevated && (MemorySelection?.ProcMemory?.RequiresElevation() ?? false);

                SetFoVNumeric(settings.FoV);

                MinimizeCheckBox.Checked = settings.MinimizeToTray;

                SyncWidescreenRadios();
                ApplyWidescreenGating(IsUOContext()); //ProccessChecker would otherwise leave the radios enabled for its first 1.5s

                if (settings.TrackGameTime) AccessGameTimeLabel();
                else ToggleGameTracking(false);

                _memoryTimer = TimerEx.Every(3f, MemoryTimer_Tick);

                UpdateButton.Visible = IsDev;

                PopulateLanguageMenu();

            }
            finally
            {
                watch.Stop();

                var sb = Pool.Get<StringBuilder>();
                try
                {
                    Log.WriteLine(sb
                        .Clear()
                        .Append("Successfully started application in ")
                        .Append(watch.Elapsed.TotalMilliseconds.ToString("0.00")).Replace(".00", string.Empty)
                        .Append("ms, version ")
                        .Append(Application.ProductVersion)
                        .ToString());
                }
                finally { Pool.Free(ref sb); }

            }
        }

        // Move this:

        private void UpdateGameExes(string basePath)
        {
            if (string.IsNullOrWhiteSpace(basePath))
                throw new ArgumentNullException(nameof(basePath));

            if (settings == null)
                throw new Exception("Settings is null");

            var files = Directory.GetFiles(basePath, "*.exe", SearchOption.TopDirectoryOnly);
            for (int i = 0; i < files.Length; i++)
            {
                var file = files[i];
                var fileName = Path.GetFileName(file);
                var fileNameNoExt = Path.GetFileNameWithoutExtension(file);

                foreach (var codName in PathInfos.GAME_PROCESS_NAMES)
                {
                    if (codName.Equals(fileNameNoExt, StringComparison.OrdinalIgnoreCase) && !settings.GameExes.Contains(fileName))
                    {
                        settings.GameExes.Add(fileName);
                        break;
                    }
                }
            }
        }
     

        public async void StartGame(bool forceSelectionDialog = false, string additionalArgs = "")
        {
            var shiftMod = ModifierKeys == Keys.Shift;

            if (string.IsNullOrEmpty(settings.SelectedExecutable) || shiftMod || forceSelectionDialog)
            {
                ipFDialog.InitialDirectory = settings.BaseGamePath;
                ipFDialog.DefaultExt = ".exe";
                ipFDialog.Filter = "|*.exe";

                if (!shiftMod && !forceSelectionDialog)
                    LocalizedMessageBox.ShowInfo(StringKeys.InfoSelectExePrompt);

                if (ipFDialog.ShowDialog() != DialogResult.OK)
                    return;

                if (!ipFDialog.FileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    LocalizedMessageBox.ShowError(StringKeys.ErrorSelectedNotExecutable);
                    return;
                }

                var filePath = Path.GetDirectoryName(ipFDialog.FileName);

                settings.BaseGamePath = filePath;
                settings.SelectedExecutable = ipFDialog.SafeFileName;

                UpdateStartGameButtonText(settings.SelectedExecutable);

                LocalizedMessageBox.ShowInfo(StringKeys.InfoSelectedExecutable, settings.SelectedExecutable);
            }

            settings.CommandLine = LaunchParametersTB.Text;

            await Task.Run(async () =>
            {
                var forceStartArgs = string.Empty;

                // YAP only ships for UO, and Unset means the user never chose a mode: neither case gets cvars.
                // Without the plugin in the folder nothing reads these, so a plain FOV-only user gets no dead seta lines or args.
                var seedWidescreenCvars = settings.WidescreenMode != WidescreenMode.Unset
                    && settings.SelectedExecutable.Contains("coduo", StringComparison.OrdinalIgnoreCase)
                    && YAPDeployer.IsInstalled(settings.BaseGamePath);

                var sb = Pool.Get<StringBuilder>();

                try
                {
                    sb.Clear();

                    if (checkBoxDesktopRes.Checked)
                        sb
                           .Append("+set r_mode -1 +set r_customwidth ")
                           .Append(DesktopWidth)
                           .Append(" +set r_customheight ")
                           .Append(DesktopHeight);

                    // A config that has never seen these cvars gets them off the command line instead.
                    if (seedWidescreenCvars)
                        sb
                           .Append(" +set cg_fixedAspectFOV ")
                           .Append(settings.WidescreenMode == WidescreenMode.FovOnly ? "0" : "1")
                           .Append(" +set cg_fixedAspectFOV_fixads ")
                           .Append(settings.WidescreenMode == WidescreenMode.FovOnly ? "0" : "1")
                           .Append(" +set cg_fixedAspect ")
                           .Append(settings.WidescreenMode == WidescreenMode.FullWidescreen ? "1" : "0");


                    if (!string.IsNullOrWhiteSpace(settings.SelectedFavoriteServer))
                        sb.Append(" +connect ").Append(settings.SelectedFavoriteServer);

                    if (!string.IsNullOrWhiteSpace(additionalArgs))
                        sb.Append(" ").Append(additionalArgs);

                    forceStartArgs = sb.ToString();

                }
                finally { Pool.Free(ref sb); }

                // The game rewrites its configs on exit, so the chosen mode is stamped back in on every launch.
                if (seedWidescreenCvars)
                    GameConfig.WriteWidescreenCvars(settings.WidescreenMode);

                var startGameLog = "Calling " + nameof(GameStarter.StartGame) + " with args: " + settings.SelectedExecutablePath + Environment.NewLine + LaunchParametersTB.Text + Environment.NewLine + forceStartArgs;

                Log.WriteLine(startGameLog);
                Console.WriteLine(startGameLog);

                var startStatus = await GameStarter.StartGame(settings.SelectedExecutablePath, LaunchParametersTB.Text, forceStartArgs);

                if (startStatus is GameStarter.StartStatus.SteamNotRunning)
                {
                    string msgKey;

                    if (SteamUtil.TryGetSteamExecutablePath(out var steamExe, settings.BaseGamePath))
                    {
                        msgKey = StringKeys.ErrorSteamNotRunningStartAttempt;
                        Process.Start(steamExe);
                    }
                    else
                    {
                        msgKey = StringKeys.ErrorSteamNotRunningPleaseStart;
                    }

                    LocalizedMessageBox.ShowError(msgKey);
                }

            });

           
        }

        /// <summary>
        /// Stops the designer timers so none of them ticks against controls that are already being disposed.
        /// </summary>
        /// <remarks>
        /// This runs from FormClosed, not FormClosing, because FormClosing can be cancelled; Windows raises it on
        /// WM_QUERYENDSESSION before a session end is certain, and a blocked shutdown leaves the app running.
        /// Nothing re-enables these timers: ProccessChecker and GameTimeLabelTimer have no Start() call anywhere,
        /// ToggleGameTracking is only ever passed false, and the one HotKeyHandler re-enable lives in ApplyYAPMode,
        /// which ProccessChecker_Tick drives. Stopping them on a close that gets called off would kill game
        /// detection, hotkeys and time tracking for the rest of the process, with no error and no way back.
        /// _memoryTimer runs on a threadpool thread and calls BeginInvoke on controls, so it has to stop here too.
        /// </remarks>
        private void StopPollingTimers()
        {
            try
            {
                ProccessChecker.Stop();
                GameTracker.Stop();
                HotKeyHandler.Stop();
                GameTimeLabelTimer.Stop();

                _memoryTimer?.Stop();

                // Releases the maximize listener from its wait so the thread can end.
                _maximizeListenerShutdown.Set();
            }
            catch (Exception ex)
            {
                AppErrors.Log("Stopping the polling timers as the form closes", ex);
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            StopPollingTimers();

            base.OnFormClosed(e);
        }

        private void MainForm_FormClosing(object sender, FormClosingEventArgs e)
        {
            // Ahead of the HasChanged test below, because accruing sets it.
            try { AccrueGameTime(); }
            catch (Exception ex)
            {
                AppErrors.Log("Accruing the last of the session play time before close", ex);
            }

            try
            {
                if (LaunchParametersTB.Text != settings.CommandLine) settings.CommandLine = LaunchParametersTB.Text;

                if (settings.HasChanged)
                {
                    Log.WriteLine(nameof(settings.HasChanged) + ", so writing to disk");

                    Settings.SaveInstanceToDisk();

                    Log.WriteLine("Wrote settings to disk");
                }
                else
                    Log.WriteLine("Settings did not change, no need to save to disk.");
            }
            catch(Exception ex)
            {
                AppErrors.Log("Saving settings to disk on close", ex);
            }


            try { CodMapImage.SaveNoImgCacheToDisk(); }
            catch(Exception ex)
            {
                AppErrors.Log("Saving the missing map image cache on close", ex);
            }
        }

        private void FoVNumeric_ValueChanged(object sender, EventArgs e)
        {
            FoVNumeric.DecimalPlaces = FoVNumeric.Value != (int)FoVNumeric.Value ? 1 : 0; //decimal places if the value isn't an int

            Task.Run(() =>
            {
                var desiredCgFov = FovCalculator.CalculateCgFov((double)FoVNumeric.Value, GetGameAspectRatio());

                CgFov = Convert.ToSingle(desiredCgFov);
                settings.FoV = FoVNumeric.Value;
                DoFoV();
            });
        }

        private void MinimizeCheckBox_CheckedChanged(object sender, EventArgs e) => settings.MinimizeToTray = MinimizeCheckBox.Checked;

        private void MainForm_Resize(object sender, EventArgs e)
        {
            if (MinimizeCheckBox.Checked && WindowState == FormWindowState.Minimized)
                MinimizeToTray();
        }

        private void MinimizeIcon_MouseClick(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                UnminimizeFromTray();
        }


        private void MinimizeToTray()
        {
            ShowWindow(Handle, SW_HIDE);
            SetWindowLong(Handle, GWL_EXSTYLE, GetWindowLong(Handle, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);

            MinimizeIcon.Visible = true;
            MinimizeIcon.BalloonTipIcon = ToolTipIcon.Info;
            var trayTitle = LocalizationManager.L(StringKeys.UIMinimizedToTrayTitle);
            var trayMessage = LocalizationManager.L(StringKeys.UIMinimizedToTrayMessage, Application.ProductName);
            MinimizeIcon.BalloonTipText = trayMessage;
            MinimizeIcon.BalloonTipTitle = trayTitle;
            MinimizeIcon.ShowBalloonTip(4300, trayTitle, trayMessage, ToolTipIcon.Info);
        }

        private void UnminimizeFromTray()
        {
            ShowWindow(Handle, SW_SHOW);
            ShowWindow(Handle, SW_SHOWNORMAL);
            SetWindowLong(Handle, GWL_EXSTYLE, GetWindowLong(Handle, GWL_EXSTYLE) & ~WS_EX_TOOLWINDOW);
            MinimizeIcon.Visible = false;
        }

        private void MemoryTimer_Tick()
        {
            // Runs on a threadpool thread, and the body below reaches into controls. RepeatingTimer.Stop cannot
            // cancel a callback that already started, so a tick can still arrive while the form goes away. The
            // check is re-done inside the task, because the handle can die between the two points.
            if (IsDisposed || Disposing || !IsHandleCreated)
                return;

            var deferToYAP = GetEffectiveMode() == null; //computed fresh per tick so a settings.json edit takes effect without a restart

            Task.Run(() =>
            {
                if (IsDisposed || Disposing || !IsHandleCreated)
                    return;

                var wantedButtonState = false;

                if (MemorySelection == null || !(MemorySelection?.ProcMemory?.RequiresElevation() ?? false) && !MemorySelection.IsRunning())
                {
                    if (deferToYAP)
                        return; //defer: leave the YAP Active status alone

                    StatusLabel.ApplyLocalization(StatusLabelState.NotRunning);
                    StatusLabel.BeginInvoke((MethodInvoker)delegate
                    {
                        toolTip1.SetToolTip(StatusLabel, LocalizationManager.L(StringKeys.TooltipStatusNotFound));
                        StatusLabel.ForeColor = Color.Orange;
                    });
                }
                else
                {
                    wantedButtonState = !Program.IsElevated && (MemorySelection?.ProcMemory?.RequiresElevation() ?? false);

                    if (settings.AltTabFix)
                        GameWindowFixer.Apply(MemorySelection?.ProcMemory?.Process);

                    if (deferToYAP)
                        return; //defer: the alt-tab fix above is native-side and harmless alongside YAP; FoV itself is YAP's job

                    DoRAChecks();
                    DoFoV();
                }

                if (AdminLaunchButton.Visible != wantedButtonState)
                    AdminLaunchButton.BeginInvoke((MethodInvoker)delegate { AdminLaunchButton.Visible = wantedButtonState; });
                
            });
        }

        private void ExitToolStripMenuItem_Click(object sender, EventArgs e) => Close();

        private void HotKeyHandler_Tick(object sender, EventArgs e)
        {
            if (GetEffectiveMode() == null) return; //defer only; hotkeys work in every chosen mode

            Task.Run(() =>
            {
                var now = DateTime.UtcNow;

                //we can be super responsive when someone is tapping +- while not accidentally moving it up or down twice by doing manual checks while having the timer at ~5-10ms
                if (_lastHotkey == null) _lastHotkey = now;
                else if ((now - _lastHotkey).TotalMilliseconds < 75) return;

                TryParseKeys(settings.HotKeyModifier, out var modifier);

                TryParseKeys(settings.HotKeyUp, out var up);
                TryParseKeys(settings.HotKeyDown, out var down);

                if (!HotkeyHandler.IsKeyPushedDown(modifier))
                    return;

                if (HotkeyHandler.IsKeyPushedDown(up))
                {
                    SetFoVNumeric(FoVNumeric.Value + 1);
                    _lastHotkey = now;
                }
                if (HotkeyHandler.IsKeyPushedDown(down))
                {
                    SetFoVNumeric(FoVNumeric.Value - 1);
                    _lastHotkey = now;
                }
            });
        }

        #region Util

        public bool IsUOMemory()
        {
            if (MemorySelection?.ProcMemory?.Process == null || !ProcessExtension.IsProcessAlive(MemorySelection.ProcMemory.ProcessPID))
                return false;
            
            var gameType = GameConfig.GetGameTypeFromProcess(MemorySelection?.ProcMemory?.Process);

            return gameType == GameConfig.GameType.CoDUOMP || gameType == GameConfig.GameType.CoDUOSP;
        }

        // null = legacy defer: YAP present but user never chose a mode; app stands aside.
        private WidescreenMode? GetEffectiveMode()
        {
            if (settings.WidescreenMode == WidescreenMode.Unset)
                return IsYAPDetected ? (WidescreenMode?)null : WidescreenMode.FovOnly;
            //No plugin files means no in-game corrector, so the picked mode cannot be honoured. Detection reruns every 1.5s, so an antivirus
            //that eats ddraw.dll drops us to the scaled pipeline and restoring the file puts the mode back without a restart.
            if (!IsYAPDetected)
                return WidescreenMode.FovOnly;
            if (!IsUOMemory())
                return WidescreenMode.FovOnly; //YAP only supports UO, so its modes only apply there
            return settings.WidescreenMode;
        }

        private void GetAllGameProcessesNoAlloc(ref List<Process> list)
        {
            if (list == null)
                throw new ArgumentNullException(nameof(list));

            var allProcs = Process.GetProcesses();

            for (int i = 0; i < allProcs.Length; i++)
            {
                var proc = allProcs[i];
                if (ProcessExtension.IsCoDMPProcess(proc))
                    list.Add(proc);
            }
        }

        private async void StartUpdateChecking()
        {
            _needsUpdate = await CheckUpdates();

            if (!IsDev)
            {
                if (UpdateButton.InvokeRequired) UpdateButton.BeginInvoke((MethodInvoker)delegate { UpdateButton.Visible = _needsUpdate; });
                else UpdateButton.Visible = _needsUpdate;
            }

            CheckUpdatesLabel.ApplyLocalization(_needsUpdate ? CheckUpdatesLabelState.UpdatesAvailable : CheckUpdatesLabelState.NoUpdatesFound);
        }

        private async Task<bool> CheckUpdates()
        {
            try
            {
                IsCheckingForUpdates = true;
                string version;

                var sb = Pool.Get<StringBuilder>();

                try
                {

                    using (var httpClient = new HttpClient())
                    {
                        httpClient.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent.UserAgentString);
                        version = await httpClient.GetStringAsync(UPDATE_URI);
                    }
                }
                finally { Pool.Free(ref sb); }

                if (!decimal.TryParse(version, out decimal hfDec))
                {
                    Log.WriteLine("Failed to parse: " + version + " (version) as decimal.");
                    return !version.Contains(HotfixVersion.HOTFIX.ToString());
                }

                return hfDec > HotfixVersion.HOTFIX;
            }
            catch (Exception ex)
            {
                AppErrors.Log("Checking the hotfix file for a newer version", ex);
                return false;
            }
            finally { IsCheckingForUpdates = false; }
        }



        private bool TryParseKeys(string text, out Keys value) => Enum.TryParse(text, out value);

        private void SetFoVNumeric(decimal fov)
        {
            ClampEx.Clamp(ref fov, FoVNumeric.Minimum, FoVNumeric.Maximum);
            if (FoVNumeric.InvokeRequired) FoVNumeric.BeginInvoke((MethodInvoker)delegate () { FoVNumeric.Value = fov; });
            else FoVNumeric.Value = fov;
        }

        #endregion

        #region Memory

       


        // move:

        private double GetGameAspectRatio()
        {
            if (MemorySelection is null || !MemorySelection.IsRunning() || MemorySelection.ProcMemory.RequiresElevation())
                return 0;

            var mode = MemorySelection.ReadIntAddress(MemoryAddresses.UO_R_MODE_ADDRESS, 0x20);

            var width = 0;
            var height = 0;

            if (mode < 0)
            {
                width = MemorySelection.ReadIntAddress(MemoryAddresses.UO_R_WIDTH_ADDRESS, 0x20);
                height = MemorySelection.ReadIntAddress(MemoryAddresses.UO_R_HEIGHT_ADDRESS, 0x20);
            }
            else if (mode >= 3 && mode <= 10)
            {
                var res = RModeToResolutionMapping.GetResolutionFromMode(mode);
                width = res.Width;
                height = res.Height;
            }


            if (width <= 0 || height <= 0)
            {
                Log.WriteLine("Got bad width/height: " + width + ", " + height);
                return 0;
            }

            return width / (double)height;
        }

        private void DoRAChecks() //this is where we do aspect ratio checks to ensure we limit FoV at non-widescreen values to reduce potential for any 'cheating' (this affects only non-widescreen resolutions & the advantage gained from significantly higher FoV is *incredibly* minor, but we still do not want to encourage this)
        {
            var mode = GetEffectiveMode();

            if (mode == null) return; //defer: YAP owns FoV
            if (MemorySelection == null || !MemorySelection.IsRunning() || MemorySelection.ProcMemory.RequiresElevation() || CurrentSession == null) return;

            try
            {


                var ratio = GetGameAspectRatio();

                if (ratio <= 0)
                {
                    Log.WriteLine($"!! Ratio was <= 0: {ratio}");
                    return;
                }


                var maxFoV = ratio >= 2.3 ? 100 : 95; // allow 100 fov for ultra wide, 95 for "regular" wide/anything below ultra wide.
                var minFoV = mode == WidescreenMode.FovOnly
                    ? (int)Math.Round(FovCalculator.NormalizeCgFov(80, ratio), MidpointRounding.AwayFromZero)
                    : 80; //raw pipeline: the sub-80 normalized minimum only makes sense when pre-scaling


                if (FoVNumeric.InvokeRequired)
                {
                    FoVNumeric.Invoke((MethodInvoker)delegate () 
                    { 
                        FoVNumeric.Maximum = maxFoV;
                        FoVNumeric.Minimum = minFoV;
                    });
                }
                else
                {
                    FoVNumeric.Maximum = maxFoV;
                    FoVNumeric.Minimum = minFoV;
                }
                SetFoVNumeric(FoVNumeric.Value); //will set it to the value if it can, if not, falls back on maximum
            }
            catch (Exception ex) { AppErrors.Log("Reading the game resolution to clamp the FoV range", ex); }
        }

        private void DoFoV()
        {
            var mode = GetEffectiveMode();

            if (mode == null) return; //defer: YAP owns FoV and the status label stays on YAP Active

            //The game running when the mode changed still holds the cvars it launched with, so raw and scaled would both land wrong.
            if (IsRestartPending())
            {
                ApplyRestartRequiredStatus();
                return;
            }

            try
            {
                var isRunning = MemorySelection?.IsRunning() ?? false;

                if (MemorySelection?.ProcMemory?.RequiresElevation() ?? false)
                {
                    StatusLabel.ApplyLocalization(StatusLabelState.RequiresElevation);

                    StatusLabel.BeginInvoke((MethodInvoker)delegate
                    {
                        toolTip1.SetToolTip(StatusLabel, LocalizationManager.L(StringKeys.TooltipStatusRequiresElevation));
                        StatusLabel.ForeColor = Color.Orange;
                    });

                    return;
                }

                var address = !isRunning ? -1 : !IsUOMemory() ? MemoryAddresses.COD_FOV_ADDRESS : (isRunning ? (MemorySelection.ProcMemory.DllImageAddress(MemoryAddresses.UO_CGAME_MP_DLL) + MemoryAddresses.UO_FOV_OFFSET) : -1);
                if (!isRunning || address <= 0)
                {
                    StatusLabel.ApplyLocalization(StatusLabelState.NotRunning);
                    StatusLabel.BeginInvoke((MethodInvoker)delegate
                    {
                        toolTip1.SetToolTip(StatusLabel, LocalizationManager.L(StringKeys.TooltipStatusFailedWrite));
                        StatusLabel.ForeColor = Color.Orange;
                    });
                }
                else
                {
                    float fovToUse;

                    if (mode == WidescreenMode.FovOnly)
                    {
                        var desiredCgFov = FovCalculator.CalculateCgFov((double)FoVNumeric.Value, GetGameAspectRatio());

                        CgFov = (float)desiredCgFov;

                            // Ensure internal cg_fov variable (not the scaled number!) is never more than 140 and never less than 80.
                        fovToUse = ClampEx.Clamp(CgFov, 80, 140);
                    }
                    else
                    {
                        //FovAds/FullWidescreen: YAP's CG_GetViewFov hook aspect-corrects in-game, so pre-scaling here would double-correct into fisheye. Write the raw value.
                        fovToUse = ClampEx.Clamp((float)FoVNumeric.Value, 80f, 140f);
                        CgFov = fovToUse;
                    }

                    MemorySelection.ProcMemory.WriteFloat(address, fovToUse);
                    StatusLabel.ApplyLocalization(StatusLabelState.Success);
                    StatusLabel.BeginInvoke((MethodInvoker)delegate ()
                    {
                        toolTip1.SetToolTip(StatusLabel, string.Empty);
                        StatusLabel.ForeColor = Color.DarkGreen;
                    });
                }
            }
            catch (Exception ex)
            {
                AppErrors.Log("Reading and writing the FoV addresses in game memory", ex);
            }
        }
        #endregion

        private void CheckUpdatesLabel_Click(object sender, EventArgs e)
        {
            if (IsCheckingForUpdates)
                return;

            var now = DateTime.UtcNow;

            if (_lastUpdateCheck == null) _lastUpdateCheck = now;
            else
            {
                var time = now - _lastUpdateCheck;
                if (time.TotalSeconds < 30)
                {
                    LocalizedMessageBox.ShowInfo(StringKeys.InfoCheckingTooQuickly);
                    return;
                }
            }

            CheckUpdatesLabel.ApplyLocalization(CheckUpdatesLabelState.Checking);
            Task.Run(() => StartUpdateChecking());
            _lastUpdateCheck = now;
        }

        private void SettingsToolStripMenuItem_Click(object sender, EventArgs e) => ShowSettingsForm();
        
        private void AccessGameTimeLabel()
        {
            try
            {
                var span = TimeSpan.FromSeconds(settings.GameTime);

                var spanCurrent = CurrentSession.GetSessionTime();

                var totalMinutes = Math.Floor(span.TotalMinutes);
                var totalHours = Math.Floor(span.TotalHours);
                var totalMinutesCur = Math.Floor(spanCurrent.TotalMinutes);
                var totalHoursCur = Math.Floor(spanCurrent.TotalHours);

                var gameTimeTxt = string.Empty;
                var sessionTimeTxt = string.Empty;
              

                if (settings.GameTime >= 1 && totalMinutes < 1) gameTimeTxt = LocalizationManager.L(StringKeys.TimeSeconds, settings.GameTime.ToString("N0"));
                if (totalMinutes >= 1 && totalHours < 1) gameTimeTxt = LocalizationManager.L(StringKeys.TimeMinutes, totalMinutes.ToString("N0"));
                if (totalHours >= 1) gameTimeTxt = LocalizationManager.L(StringKeys.TimeHours, totalHours.ToString("N0"));

                if (!string.IsNullOrEmpty(gameTimeTxt))
                    GameTimeCountLabel.Text = gameTimeTxt;

                if (spanCurrent.TotalSeconds > 0 && totalMinutesCur < 1) sessionTimeTxt = LocalizationManager.L(StringKeys.TimeSeconds, spanCurrent.TotalSeconds.ToString("N0"));
                if (totalMinutesCur >= 1 && totalHoursCur < 1) sessionTimeTxt = LocalizationManager.L(StringKeys.TimeMinutes, totalMinutesCur.ToString("N0"));
                if (totalHoursCur >= 1) sessionTimeTxt = LocalizationManager.L(StringKeys.TimeHours, totalHoursCur.ToString("N0"));

                if (!string.IsNullOrWhiteSpace(sessionTimeTxt))
                    SessionTimeLabel.Text = sessionTimeTxt;
            }
            catch (Exception ex)
            {
                AppErrors.Log("Building the total and session play time labels", ex);
            }
        }


        /// <summary>
        /// Adds the session time earned since the previous accrual to the stored total.
        /// </summary>
        /// <remarks>
        /// GameTracker fires every five seconds, so the tail of the last interval never reaches settings unless
        /// the close path asks for it. SessionHandler keeps its own one second timer, so the session span is
        /// still current at close even after the designer timers stop.
        /// </remarks>
        private void AccrueGameTime()
        {
            lock (_gameTimeLock)
            {
                var span = CurrentSession.GetSessionTime();

                var newSecs = (span - _lastGameTimeSpan).TotalSeconds;
                if (newSecs > 0) settings.GameTime += newSecs;

                _lastGameTimeSpan = span;
            }
        }

        private void GameTracker_Tick(object sender, EventArgs e) => Task.Run(() => AccrueGameTime());

        private void GameTimeLabelTimer_Tick(object sender, EventArgs e)
        {
            if (!settings.TrackGameTime)
            {
                ToggleGameTracking(false);
                return;
            }

            AccessGameTimeLabel();
        }

        private void LaunchParametersTB_TextChanged(object sender, EventArgs e)
        {
            LaunchParametersTB.Height = (LaunchParametersTB.Text.Length >= 36) ? 50 : 20;
            LaunchParametersTB.ScrollBars = (LaunchParametersTB.Text.Length >= 139) ? ScrollBars.Vertical : ScrollBars.None;
        }

        private void StartUpdater()
        {
            try
            {
                var sb = Pool.Get<StringBuilder>();
                try
                {

                    var currentProc = Process.GetCurrentProcess();
                    var fileNameDir = currentProc?.MainModule?.FileName ?? string.Empty;

                    if (string.IsNullOrEmpty(fileNameDir) || !File.Exists(fileNameDir))
                    {
                        LocalizedMessageBox.ShowError(StringKeys.ErrorAppPathNotExistUpdate, fileNameDir);
                        return;
                    }

                    var tempFoVPath = sb.Clear().Append(PathInfos.Temp).Append(@"\coduofovchanger_temp.exe").ToString();

                    try
                    {
                        if (File.Exists(tempFoVPath))
                            File.Delete(tempFoVPath);
                    }
                    catch(Exception ex)
                    {
                        AppErrors.Log($"Deleting the leftover download at {tempFoVPath}", ex);
                    }

               

                    using (var wc = new WebClient())
                    {
                        wc.Headers.Add("user-agent", sb.Clear().Append("CoDUO FoV Changer/").Append(Application.ProductVersion).ToString());
                        wc.DownloadFile(LATEST_DOWNLOAD_URI, tempFoVPath);
                    }

                    var path = sb.Clear().Append(PathInfos.Temp).Append(@"\Mover.exe").ToString();


                    try
                    {
                        if (File.Exists(path))
                            File.Delete(path);
                    }
                    catch(Exception ex)
                    {
                        AppErrors.Log($"Deleting the leftover mover at {path}", ex);
                    }

                  

                    File.WriteAllBytes(path, Properties.Resources.Mover);
                    Log.WriteLine($"Created mover at: {path}");


                    var updaterInfo = new ProcessStartInfo
                    {
                        WorkingDirectory = Application.StartupPath,
                        FileName = path,
                        Arguments = sb.Clear()
                        .Append("-movefrom=\"")
                        .Append(tempFoVPath)
                        .Append("\" -moveto=\"")
                        .Append(fileNameDir)
                        .Append("\" -wait=1000 -autostart -waitstart=1000 -exitwait=1000 -waitforpid=")
                        .Append(currentProc.Id)
                        .ToString()
                    };

                    Process.Start(updaterInfo);

                    Log.WriteLine(sb.Clear().Append("Started mover with args: ").Append(updaterInfo.Arguments).Append(", now shutting down").ToString());

                    if (InvokeRequired) BeginInvoke((MethodInvoker)delegate { Close(); });
                    else Close();
                }
                finally { Pool.Free(ref sb); }
            }
            catch (Exception ex)
            {
                AppErrors.Report(StringKeys.ErrorUpdateFailed, "Downloading and starting the updater", ex, ex.Message);
            }
        }

        private void UpdateButton_Click(object sender, EventArgs e) { if (LocalizedMessageBox.ShowConfirm(StringKeys.ConfirmUpdateNow) == DialogResult.Yes) Task.Run(() => StartUpdater()); }

        private void UpdateProcessBox()
        {
            try
            {
                GamePIDBox.BeginUpdate();

                var selectedIndex = GamePIDBox.SelectedIndex;

                for (int i = 0; i < GamePIDBox.Items.Count; i++)
                {
                    var memory = GamePIDBox.GetMemoryFromIndex(i);
                    if (!memory?.IsRunning() ?? false) 
                        GamePIDBox.Items.Remove(GamePIDBox.Items[i]);
                }

                var allProcs = Pool.GetList<Process>();
                try
                {
                    GetAllGameProcessesNoAlloc(ref allProcs);

                    for (int i = 0; i < allProcs.Count; i++)
                    {
                        var proc = allProcs[i];

                        if (proc?.Id == 0)
                            continue;

                        var hasPid = false;

                        for (int j = 0; j < GamePIDBox.Items.Count; j++)
                        {

                            if (GamePIDBox?.GetMemoryFromIndex(j) != null)
                            {
                                hasPid = true;
                                break;
                            }

                        }

                        if (!hasPid)
                            GamePIDBox.AddProcessMemory(new Memory(proc.Id));
                    }
                }
                finally { Pool.FreeList(ref allProcs); }


                GamePIDBox.Visible = GamePIDBox.Items.Count > 0;

                if (GamePIDBox.Visible && GamePIDBox.SelectedItem == null)
                    GamePIDBox.SelectedIndex = ClampEx.Clamp(selectedIndex - 1, 0, GamePIDBox.Items.Count);


            }
            catch (Exception ex)
            {
                AppErrors.Report(StringKeys.ErrorProcessListFailed, "Listing the running Call of Duty and United Offensive processes", ex, ex.Message);
            }
            finally { GamePIDBox.EndUpdate(); }
        }

        private void ProccessChecker_Tick(object sender, EventArgs e)
        {
            IsYAPDetected = DetectYAP();
            ApplyYAPMode(GetEffectiveMode() == null); //recomputed per tick so a mode change in settings.json lands without a restart; ApplyYAPMode dedupes

            ApplyWidescreenGating(IsUOContext()); //dedupes as well

            if (_pendingRestartPid.HasValue && !IsRestartPending())
                _pendingRestartPid = null; //the game holding the old cvars is gone, so writes may resume

            UpdateProcessBox();

            BitmapHelper.ScalePictureBox(CoDPictureBox, 
                (ProcessExtension.IsAnyProcessRunning("CoDUOMP") || IsUOMemory())
                ? Properties.Resources.CoDUO 
                : ProcessExtension.IsAnyProcessRunning("CoDMP") 
                ? Properties.Resources.CoD1 
                : Properties.Resources.CoD1_UO_icon);
        }

        private void ChangelogToolStripMenuItem_Click(object sender, EventArgs e) => Process.Start(GITHUB_RELEASES_URI);

        private void InfoToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var ins = GetInstance<AboutForm>();

            if (ins != null) ins.UnminimizeAndSelect();
            else new AboutForm() { Owner = this, AttachToOwner = true }.Show();
        }

        private void openToolStripMenuItem_Click(object sender, EventArgs e) => UnminimizeFromTray();
        
        private void exitToolStripMenuItem1_Click(object sender, EventArgs e) => Application.Exit();

        private void settingsToolStripMenuItem1_Click(object sender, EventArgs e) => ShowSettingsForm();
        

        private void GamePIDBox_SelectedIndexChanged(object sender, EventArgs e)
        {
            MemorySelection = GamePIDBox.GetMemoryFromIndex(GamePIDBox.SelectedIndex);

            BitmapHelper.ScalePictureBox(CoDPictureBox, (IsUOMemory() || (ProcessExtension.IsAnyProcessRunning("CoDUOMP") && !ProcessExtension.IsAnyProcessRunning("mohaa") && !ProcessExtension.IsAnyProcessRunning("codmp"))) ? Properties.Resources.CoDUO : Properties.Resources.CoD1);
        }

        private void AdminLaunchButton_Click(object sender, EventArgs e) => TryRestartAsAdmin();

        private void ShowSettingsForm()
        {
            var ins = GetInstance<SettingsForm>();
            if (ins != null) ins.UnminimizeAndSelect();
            else new SettingsForm() { Owner = this, AttachToOwner = true }.Show();
        }

        private bool TryRestartAsAdmin()
        {
            if (Program.IsElevated)
            {
                var msg = $"{nameof(TryRestartAsAdmin)} called but {nameof(Program.IsElevated)} is true.";
                Console.WriteLine(msg);
                Log.WriteLine(msg);
                return false;
            }

            var fileNameDir = Process.GetCurrentProcess()?.MainModule?.FileName ?? string.Empty;

            if (string.IsNullOrWhiteSpace(fileNameDir) || !File.Exists(fileNameDir)) return false;
            else
            {

                //The -multi argument must be passed or else this will fail to open a second instance of the app
                //(if not passed it will instead try to select the existing app; an intentional feature).
                var startInfo = new ProcessStartInfo
                {
                    Verb = "runas",
                    Arguments = "-multi " + string.Join(" ", Environment.GetCommandLineArgs()),
                    WorkingDirectory = Application.StartupPath,
                    FileName = fileNameDir
                };

                try 
                { 
                    Process.Start(startInfo);
                    Close();
                }
                catch (System.ComponentModel.Win32Exception win32ex) when (win32ex.NativeErrorCode == 1223)
                {
                    AppErrors.Log("Relaunching elevated; the user cancelled the UAC prompt", win32ex);
                    return false;
                }

            }

            return true;
        }

        private bool DetectYAP()
        {
            if (string.IsNullOrWhiteSpace(settings?.BaseGamePath))
                return false;

            return File.Exists(Path.Combine(settings.BaseGamePath, "ddraw.dll"))
                && Directory.Exists(Path.Combine(settings.BaseGamePath, "menuwide"));
        }

        private bool? _appliedYAPDefer; //last UI state ApplyYAPMode applied; only touched on the UI thread

        //Applies the defer UI state: while the app stands aside for YAP (GetEffectiveMode() == null), FoV controls are disabled and the status shows YAP Active.
        private void ApplyYAPMode(bool defer)
        {
            if (InvokeRequired)
            {
                BeginInvoke((MethodInvoker)delegate { ApplyYAPMode(defer); });
                return;
            }

            if (_appliedYAPDefer == defer)
                return; //re-applied per tick now; skipping unchanged state keeps SetToolTip from hiding a visible tooltip

            _appliedYAPDefer = defer;

            FoVNumeric.Enabled = !defer;
            FoVLabel.Enabled = !defer;
            HotKeyHandler.Enabled = !defer;

            if (defer)
            {
                StatusLabel.ApplyLocalization(StatusLabelState.YAPDetected);
                StatusLabel.ForeColor = Color.DodgerBlue;
                toolTip1.SetToolTip(StatusLabel, LocalizationManager.L(StringKeys.InfoYAPDetected));
            }
        }

        #region Widescreen mode

        //Set while the radios are synced from settings, so a programmatic check never runs the pick flow. True from construction until MainForm_Load seeds them.
        private bool _suppressWidescreenRadioEvents = true;

        //The game that was running when the mode changed. It keeps the cvars it launched with until it is restarted.
        private int? _pendingRestartPid;

        private bool? _appliedUOContext; //last gating state ApplyWidescreenGating applied; only touched on the UI thread

        private void FovOnlyRadio_CheckedChanged(object sender, EventArgs e) { if (FovOnlyRadio.Checked) SelectWidescreenMode(WidescreenMode.FovOnly); }

        private void FovAdsRadio_CheckedChanged(object sender, EventArgs e) { if (FovAdsRadio.Checked) SelectWidescreenMode(WidescreenMode.FovAds); }

        private void FullWidescreenRadio_CheckedChanged(object sender, EventArgs e) { if (FullWidescreenRadio.Checked) SelectWidescreenMode(WidescreenMode.FullWidescreen); }

        //Clicking the checked radio raises no CheckedChanged, and the checked one can sit out of step with the setting: Unset renders as FOV only, and removing
        //the plugin from the game fixes form resets the mode. Both handlers commit the same pick, and the second call returns on the settings check.
        private void FovOnlyRadio_Click(object sender, EventArgs e) => FovOnlyRadio_CheckedChanged(sender, e);

        private void FovAdsRadio_Click(object sender, EventArgs e) => FovAdsRadio_CheckedChanged(sender, e);

        private void FullWidescreenRadio_Click(object sender, EventArgs e) => FullWidescreenRadio_CheckedChanged(sender, e);

        //Commits the mode the user picked: deploys the plugin when the mode needs one, stamps the cvars, and puts the selection back when the user backs out.
        private void SelectWidescreenMode(WidescreenMode target)
        {
            if (_suppressWidescreenRadioEvents || settings.WidescreenMode == target)
                return;

            if (target == WidescreenMode.FovOnly)
            {
                settings.WidescreenMode = WidescreenMode.FovOnly;

                //The zero matrix switches an installed plugin off. A config that never saw these cvars is left alone.
                if (YAPDeployer.IsInstalled(settings.BaseGamePath) && !GameConfig.WriteWidescreenCvars(WidescreenMode.FovOnly))
                    OfferElevationForGameFolder();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(settings.BaseGamePath))
                {
                    LocalizedMessageBox.ShowError(StringKeys.ErrorYAPNoGamePath);
                    SyncWidescreenRadios();
                    return;
                }

                if (!YAPDeployer.IsInstalled(settings.BaseGamePath))
                {
                    if (LocalizedMessageBox.ShowConfirm(StringKeys.ConfirmInstallYAP) != DialogResult.Yes)
                    {
                        SyncWidescreenRadios();
                        return;
                    }

                    var result = YAPDeployer.Install(settings.BaseGamePath); //the payload is a small zip, so the UI thread wears the extraction

                    if (result != YAPResult.Ok)
                    {
                        //Put the radios back before the dialog: an elevation prompt can close the app, and the mode was never committed.
                        SyncWidescreenRadios();

                        if (result == YAPResult.AccessDenied)
                            OfferElevationForGameFolder();
                        else
                            LocalizedMessageBox.ShowError(StringKeys.ErrorYAPInstallFailed);

                        return;
                    }
                }

                settings.WidescreenMode = target;

                if (!GameConfig.WriteWidescreenCvars(target))
                    OfferElevationForGameFolder();
            }

            if ((MemorySelection?.IsRunning() ?? false) && IsUOMemory())
            {
                _pendingRestartPid = MemorySelection.ProcMemory.ProcessPID;
                ApplyRestartRequiredStatus();
            }
        }

        //Windows refused a write into the game folder, which for a default Program Files install is what a standard token gets.
        //Restarting elevated is the only fix the app can offer; GameFixesForm calls this for the same failure on uninstall.
        internal void OfferElevationForGameFolder()
        {
            if (Program.IsElevated)
            {
                //Already the highest token this app can hold, so the block is something else: a read-only tree, or the game holding a file open.
                LocalizedMessageBox.ShowError(StringKeys.ErrorGameFolderAccessDenied);
                return;
            }

            if (LocalizedMessageBox.ShowConfirm(StringKeys.ConfirmRestartAsAdmin) != DialogResult.Yes)
                return;

            if (!TryRestartAsAdmin()) //UAC declined or the relaunch failed; the log has the reason
                LocalizedMessageBox.ShowError(StringKeys.ErrorGameFolderAccessDenied);
        }

        //Puts the radios on the committed mode. Unset shows as FOV only: that is what the app does until a mode is picked.
        //GameFixesForm calls this after removing the plugin resets the mode.
        internal void SyncWidescreenRadios()
        {
            _suppressWidescreenRadioEvents = true;
            try
            {
                switch (settings.WidescreenMode)
                {
                    case WidescreenMode.FovAds:
                        FovAdsRadio.Checked = true;
                        break;
                    case WidescreenMode.FullWidescreen:
                        FullWidescreenRadio.Checked = true;
                        break;
                    default:
                        FovOnlyRadio.Checked = true;
                        break;
                }
            }
            finally { _suppressWidescreenRadioEvents = false; }
        }

        private bool IsRestartPending()
        {
            var pid = _pendingRestartPid;

            return pid.HasValue && ProcessExtension.IsProcessAlive(pid.Value);
        }

        private void ApplyRestartRequiredStatus()
        {
            StatusLabel.ApplyLocalization(StatusLabelState.RestartRequired);
            StatusLabel.BeginInvoke((MethodInvoker)delegate
            {
                toolTip1.SetToolTip(StatusLabel, LocalizationManager.L(StringKeys.TooltipStatusRestartRequired));
                StatusLabel.ForeColor = Color.Orange;
            });
        }

        //The plugin ships for United Offensive only. With nothing running, the exe the user picked to launch decides.
        private bool IsUOContext()
        {
            if (MemorySelection?.IsRunning() ?? false)
                return IsUOMemory();

            var exe = settings.SelectedExecutable;

            return !string.IsNullOrWhiteSpace(exe) && exe.Contains("coduo", StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyWidescreenGating(bool isUO)
        {
            if (_appliedUOContext == isUO)
                return; //re-applied per tick; skipping unchanged state keeps SetToolTip from hiding a visible tooltip

            _appliedUOContext = isUO;

            FovAdsRadio.Enabled = isUO;
            FullWidescreenRadio.Enabled = isUO;

            var uoOnly = isUO ? string.Empty : LocalizationManager.L(StringKeys.TooltipWidescreenUOOnly);

            toolTip1.SetToolTip(FovAdsRadio, isUO ? LocalizationManager.L(StringKeys.TooltipFovAdsRadio) : uoOnly);
            toolTip1.SetToolTip(FullWidescreenRadio, isUO ? LocalizationManager.L(StringKeys.TooltipFullWidescreenRadio) : uoOnly);

            //A disabled control never sees the mouse, so the reason goes on the group box as well.
            toolTip1.SetToolTip(WidescreenGroupBox, uoOnly);
        }

        #endregion

        private void MinimizeIcon_BalloonTipClicked(object sender, EventArgs e) => UnminimizeFromTray();

        private void singleplayerToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var ins = GetInstance<GameFixesForm>();

            if (ins == null) new GameFixesForm() { Owner = this, AttachToOwner = true }.Show();
            else ins.UnminimizeAndSelect();
        }

        // Used to ensure that only left clicks result in the game starting/click event.
        // Right clicks will open the strip attached to the button.
        private void StartGameButton_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
                StartGame();
            else if (e.Button == MouseButtons.Right)
                StartGameButton.ContextMenuStrip.Show(Cursor.Position);
        }

        private void serversToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var ins = GetInstance<ServersForm>();

            if (ins == null) new ServersForm() { Owner = this, AttachToOwner = true }.Show();
            else ins.UnminimizeAndSelect();
        }

        private void MapArchiveToolStripMenuItem_Click(object sender, EventArgs e) => Process.Start(GITHUB_MAP_ARCHIVE_URI);

        private void PopulateLanguageMenu()
        {
            languageToolStripMenuItem.DropDownItems.Clear();
            var languages = LocalizationManager.Instance.GetAvailableLanguages();
            var currentCulture = LocalizationManager.Instance.CultureCode;

            foreach (var (CultureCode, LanguageName, NativeName) in languages)
            {
                var item = new ToolStripMenuItem($"{NativeName} ({CultureCode})")
                {
                    Tag = CultureCode,
                    CheckOnClick = false,
                    Checked = CultureCode.Equals(currentCulture, StringComparison.OrdinalIgnoreCase)
                };
                item.Click += (s, ev) =>
                {
                    LocalizationManager.Instance.LoadLocalization((string)((ToolStripMenuItem)s).Tag);
                };
                languageToolStripMenuItem.DropDownItems.Add(item);
            }
        }

        private void CheckBoxDesktopRes_CheckedChanged(object sender, EventArgs e)
        {
            settings.UseDesktopRes = checkBoxDesktopRes.Checked;
        }

        private void ServerBrowserToolStripMenuItem_Click(object sender, EventArgs e)
        {
            var ins = GetInstance<ServersForm>();

            if (ins == null) new ServersForm() { Owner = this, AttachToOwner = true }.Show();
            else ins.UnminimizeAndSelect();
        }

        private void GamePIDBox_VisibleChanged(object sender, EventArgs e)
        {
            if (!(sender is ComboBox box))
                return;

            selectedProcessLabel.Visible = box.Visible;
        }
    }
}