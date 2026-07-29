using CoDUO_FoV_Changer.Forms;
using System;
using System.Runtime.CompilerServices;

namespace CoDUO_FoV_Changer.Util
{
    /// <summary>
    /// One path for handling a failure, split by whether the user can do anything about it.
    /// </summary>
    /// <remarks>
    /// Everything reaches the log. Only a failure that changes what the user can do next reaches the screen,
    /// through <see cref="Report"/>. Choosing between the two is the caller's job, and the choice is the point:
    /// a dialog for something the user cannot act on trains them to dismiss dialogs without reading.
    /// </remarks>
    internal static class AppErrors
    {
        /// <summary>
        /// Writes a failure to the log and leaves the user alone.
        /// </summary>
        /// <param name="context">
        /// What the app was attempting, in plain words. The log line carries no call site of its own, so a bare
        /// stack trace often does not say which operation failed.
        /// </param>
        public static void Log(string context, Exception ex = null)
        {
            var text = BuildText(context, ex);

            Console.WriteLine(text);

            try { WriteToLog(text); }
            catch
            {
                // Landing here usually means the logger is the thing that broke, so the fallback cannot use it.
                if (ex != null)
                    EmergencyLogger.WriteException(ex);
            }
        }

        /// <summary>
        /// Writes one line through CurtLog.
        /// </summary>
        /// <remarks>
        /// Separate and never inlined so that the reference to CurtLog resolves on entry to this method, inside
        /// the caller's try, rather than on entry to <see cref="Log"/>, ahead of it. CurtLog ships as an embedded
        /// resource that AssemblyResolve unpacks, so a failure to load it is a real path, and it has to land in a
        /// catch that can still reach EmergencyLogger.
        /// </remarks>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void WriteToLog(string text) => CurtLog.Log.WriteLine(text);

        /// <summary>
        /// Writes a failure to the log, then tells the user what went wrong.
        /// </summary>
        /// <param name="stringKey">A <c>StringKeys</c> entry, so the message follows the selected language.</param>
        /// <param name="context">
        /// What the app was attempting, for the log. The localized string is written for the user and rarely says
        /// enough to debug from, so this carries the detail that the dialog leaves out.
        /// </param>
        /// <param name="args">Placeholder values for the localized string.</param>
        /// <remarks>
        /// Reserve this for a failure the user asked for and did not get, or one that leaves the app unable to do
        /// its job. LocalizedMessageBox handles the thread hop, so this is safe to call from a background task.
        /// The log write happens first, so a dialog that fails still leaves a record behind.
        /// </remarks>
        public static void Report(string stringKey, string context, Exception ex, params object[] args)
        {
            Log(context + " (shown to the user as " + stringKey + ")", ex);

            LocalizedMessageBox.ShowError(stringKey, args);
        }

        private static string BuildText(string context, Exception ex)
        {
            if (ex == null)
                return string.IsNullOrEmpty(context) ? "A failure was reported with no detail." : context;

            return string.IsNullOrEmpty(context) ? ex.ToString() : context + Environment.NewLine + ex.ToString();
        }
    }
}
