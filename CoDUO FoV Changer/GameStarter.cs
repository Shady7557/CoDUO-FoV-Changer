using CoDUO_FoV_Changer.Util;
using CoDUO_FoV_Changer.Forms;
using Localization;
using ProcessExtensions;
using ShadyPool;
using StringExtension;
using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CoDUO_FoV_Changer
{
    internal class GameStarter
    {
        // enum for result of StartGame:

        public enum StartStatus
        {
            GenericFailure,
            Success,
            SteamNotRunning,
            FileNotFound
        }

        public static async Task<StartStatus> StartGame(string exePath, string optionalArgs = "", string forcedArgs = "")
        {
            if (string.IsNullOrWhiteSpace(exePath))
                throw new ArgumentNullException(nameof(exePath));

            try
            {
                if (!File.Exists(exePath))
                    return StartStatus.FileNotFound;

                var exeDirectory = Path.GetDirectoryName(exePath);

                var hasForcedArgs = !string.IsNullOrWhiteSpace(forcedArgs);


                var launchFileName = Path.GetFileName(exePath);

                var oldCfg = string.Empty;
                var gameType = launchFileName.Contains("coduo", StringComparison.OrdinalIgnoreCase) ? GameConfig.GameType.CoDUOMP : GameConfig.GameType.CoDMP;

                var useSteam = GameConfig.ShouldUseSteam(exePath);


                try
                {
                    if (useSteam)
                    {
                        SteamUtil.EnsureSteamDll(exeDirectory);

                        if (!ProcessExtension.IsAnyProcessRunning("steam"))
                            return StartStatus.SteamNotRunning;

                    }
                }
                catch (Exception ex)
                {
                    AppErrors.Log("Checking Steam before launch", ex);
                }


                var sb = Pool.Get<StringBuilder>();

                var argStr = string.Empty;
                try
                {
                   argStr = sb
                  .Clear()
                  .Append(forcedArgs)
                  .Append(" ")
                  .Append(optionalArgs)
                  .ToString();
                }
                finally { Pool.Free(ref sb); }



                var startInfo = new ProcessStartInfo
                {
                    Arguments = argStr,
                    FileName = exePath,
                    WorkingDirectory = exeDirectory
                };

                var gameProc = Process.Start(startInfo);

                try
                {
                    if (Settings.Instance.UseSteamOverlay)
                        await SteamUtil.EnsureSteamOverlay(gameProc.Id, gameType, 5000);
                    
                }
                catch (Exception ex)
                {
                    AppErrors.Log("Ensuring Steam overlay for process " + gameProc.Id, ex);
                }
            }
            catch (Exception ex)
            {
                AppErrors.Report(StringKeys.ErrorFailedToStartGame, "Launching the game executable", ex, ex.Message);

                // Falling through to Success told every caller the game had started, including the ones that
                // then wait on a process that never existed.
                return StartStatus.GenericFailure;
            }

            return StartStatus.Success;
        }
    }
}
