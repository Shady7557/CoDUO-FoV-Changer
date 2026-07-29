using CurtLog;
using System;
using System.IO;
using System.IO.Compression;
using System.Reflection;

namespace CoDUO_FoV_Changer.Util
{
    internal enum YAPResult
    {
        Ok,

        // Windows refused the write. The game usually sits under Program Files, so this is the common failure and elevation clears it.
        AccessDenied,

        Failed
    }

    // Unpacks the widescreen plugin (a quieted CoDUO-YAP fork) from the embedded payload zip into the game folder.
    internal static class YAPDeployer
    {
        private const string PAYLOAD_RESOURCE = "CoDUO_FoV_Changer.Resources.YAPPayload.zip";

        private const string DDRAW_FILE = "ddraw.dll";
        private const string MENUWIDE_DIR = "menuwide";

        // YAP asks about large address aware on every launch until this file exists.
        private const string LAA_MARKER = "dontaskagain.LAA";

        // The zip entry names plus the marker Install writes itself. Uninstall deletes exactly these, in this order.
        // ddraw.dll has to stay first: it is the file a running game holds open, so an uninstall that cannot have it
        // fails before any data file is gone.
        private static readonly string[] PayloadFiles =
        {
            DDRAW_FILE,
            "menuwide/hud.json",
            "menuwide/blackscreens.json",
            "menuwide/_hudelem_shaders.json",
            "uo/ui/options_sound.menu",
            "YAP_raw/gfx/reticle/side_skinny.tga",
            "YAP_LICENSE.txt",
            "YAP_SOURCE.txt",
            LAA_MARKER
        };

        // Deepest first, so each one is checked after whatever we removed below it. 'uo' itself stays: it is the game's own folder.
        private static readonly string[] PayloadDirectories =
        {
            "YAP_raw/gfx/reticle",
            "YAP_raw/gfx",
            "YAP_raw",
            MENUWIDE_DIR,
            "uo/ui"
        };

        public static bool IsInstalled(string basePath)
        {
            if (string.IsNullOrWhiteSpace(basePath))
                return false;

            return File.Exists(Path.Combine(basePath, DDRAW_FILE)) && Directory.Exists(Path.Combine(basePath, MENUWIDE_DIR));
        }

        /// <summary>
        /// Extracts the payload into the game folder, leaving any file that is already there untouched.
        /// </summary>
        /// <returns><see cref="YAPResult.Ok"/> when the plugin is in place afterwards, whoever put it there.</returns>
        public static YAPResult Install(string basePath)
        {
            if (string.IsNullOrWhiteSpace(basePath) || !Directory.Exists(basePath))
            {
                Log.WriteLine($"{nameof(YAPDeployer)}: cannot install, game path does not exist: {basePath}");
                return YAPResult.Failed;
            }

            try
            {
                var root = Path.GetFullPath(basePath).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

                using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream(PAYLOAD_RESOURCE))
                {
                    if (payload == null)
                    {
                        Log.WriteLine($"{nameof(YAPDeployer)}: embedded resource {PAYLOAD_RESOURCE} is missing.");
                        return YAPResult.Failed;
                    }

                    using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
                    {
                        foreach (var entry in archive.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name))
                                continue;

                            var destination = Path.GetFullPath(Path.Combine(basePath, ToLocalPath(entry.FullName)));

                            // Today's archive is built by our own script, but nothing else stops a future entry name
                            // from walking out of the game folder.
                            if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                            {
                                Log.WriteLine($"{nameof(YAPDeployer)}: skipping {entry.FullName}, it lands outside {basePath}");
                                continue;
                            }

                            // Never overwrite: this could be the user's own YAP build, or menuwide JSONs they edited.
                            if (File.Exists(destination))
                            {
                                Log.WriteLine($"{nameof(YAPDeployer)}: keeping existing {entry.FullName}");
                                continue;
                            }

                            Directory.CreateDirectory(Path.GetDirectoryName(destination));

                            entry.ExtractToFile(destination);

                            // Claim ownership at the write itself. If a later entry throws, a dll we already wrote
                            // would otherwise stay unowned forever: the retry skips it as existing and never gets here.
                            if (entry.FullName.Equals(DDRAW_FILE, StringComparison.OrdinalIgnoreCase))
                            {
                                Settings.Instance.YAPInstalledByApp = true;

                                // Settings otherwise reach disk at app close, and a crash before then orphans the dll: uninstall refuses
                                // to touch a plugin the app does not own.
                                if (Settings.Instance.HasChanged)
                                    Settings.SaveInstanceToDisk();
                            }
                        }
                    }
                }

                var laaMarker = Path.Combine(basePath, LAA_MARKER);

                if (!File.Exists(laaMarker))
                    File.WriteAllBytes(laaMarker, Array.Empty<byte>());

                return IsInstalled(basePath) ? YAPResult.Ok : YAPResult.Failed;
            }
            catch (UnauthorizedAccessException ex)
            {
                AppErrors.Log($"{nameof(YAPDeployer)}: install blocked, cannot write to {basePath}", ex);
                return YAPResult.AccessDenied;
            }
            catch (Exception ex)
            {
                AppErrors.Log($"{nameof(YAPDeployer)}: install failed", ex);
                return YAPResult.Failed;
            }
        }

        /// <summary>
        /// Deletes the payload files and the directories that they leave empty. Callers decide whether the app owns the install.
        /// </summary>
        public static YAPResult Uninstall(string basePath)
        {
            if (string.IsNullOrWhiteSpace(basePath) || !Directory.Exists(basePath))
            {
                Log.WriteLine($"{nameof(YAPDeployer)}: cannot uninstall, game path does not exist: {basePath}");
                return YAPResult.Failed;
            }

            try
            {
                for (int i = 0; i < PayloadFiles.Length; i++)
                {
                    var path = Path.Combine(basePath, ToLocalPath(PayloadFiles[i]));

                    if (!File.Exists(path))
                        continue;

                    // Delete throws the same exception for a read-only file as it does for a denied ACL, and only the second one
                    // is worth an elevation prompt. Drop the attribute so the two cases stay apart.
                    var attributes = File.GetAttributes(path);

                    if ((attributes & FileAttributes.ReadOnly) == FileAttributes.ReadOnly)
                        File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);

                    File.Delete(path);
                }

                for (int i = 0; i < PayloadDirectories.Length; i++)
                    DeleteIfEmpty(Path.Combine(basePath, ToLocalPath(PayloadDirectories[i])));

                Settings.Instance.YAPInstalledByApp = false;

                return YAPResult.Ok;
            }
            catch (UnauthorizedAccessException ex)
            {
                AppErrors.Log($"{nameof(YAPDeployer)}: uninstall blocked, cannot write to {basePath}", ex);
                return YAPResult.AccessDenied;
            }
            catch (IOException ex)
            {
                AppErrors.Log($"{nameof(YAPDeployer)}: uninstall stopped, a payload file is in use", ex);
                return YAPResult.Failed;
            }
            catch (Exception ex)
            {
                AppErrors.Log($"{nameof(YAPDeployer)}: uninstall failed", ex);
                return YAPResult.Failed;
            }
        }

        private static void DeleteIfEmpty(string directory)
        {
            if (Directory.Exists(directory) && Directory.GetFileSystemEntries(directory).Length == 0)
                Directory.Delete(directory);
        }

        private static string ToLocalPath(string zipPath)
        {
            return zipPath.Replace('/', Path.DirectorySeparatorChar);
        }
    }
}
