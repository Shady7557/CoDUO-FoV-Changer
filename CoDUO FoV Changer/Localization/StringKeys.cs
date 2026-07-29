namespace Localization
{
    /// <summary>
    /// Strongly-typed string keys for localization.
    /// Using these constants instead of raw strings provides compile-time safety.
    /// </summary>
    public static class StringKeys
    {
        #region Errors

        public const string ErrorFailedToStartGame = "Error.FailedToStartGame";
        public const string ErrorSteamNotRunningStartAttempt = "Error.SteamNotRunning.StartAttempt";
        public const string ErrorSteamNotRunningPleaseStart = "Error.SteamNotRunning.PleaseStart";
        public const string ErrorAppPathNotExist = "Error.AppPathNotExist";
        public const string ErrorAppPathNotExistUpdate = "Error.AppPathNotExistUpdate";
        public const string ErrorFailedHotkeysForm = "Error.FailedHotkeysForm";
        public const string ErrorFailedCDKeyForm = "Error.FailedCDKeyForm";
        public const string ErrorGenericError = "Error.GenericError";
        public const string ErrorUpdateFailed = "Error.UpdateFailed";
        public const string ErrorProcessListFailed = "Error.ProcessListFailed";
        public const string ErrorSelectedNotExecutable = "Error.SelectedNotExecutable";
        public const string ErrorUnableToDetermineGameName = "Error.UnableToDetermineGameName";
        public const string ErrorUnableToDetermineGameVersion = "Error.UnableToDetermineGameVersion";
        public const string ErrorFailedToGrabServerList = "Error.FailedToGrabServerList";
        public const string ErrorNoServersFound = "Error.NoServersFound";
        public const string ErrorYAPUninstallFailed = "Error.YAPUninstallFailed";
        public const string ErrorYAPInstallFailed = "Error.YAPInstallFailed";
        public const string ErrorYAPNoGamePath = "Error.YAPNoGamePath";
        public const string ErrorGameFolderAccessDenied = "Error.GameFolderAccessDenied";

        #endregion

        #region Info

        public const string InfoAutoDetectedPath = "Info.AutoDetectedPath";
        public const string InfoSetInstallPath = "Info.SetInstallPath";
        public const string InfoSelectExePrompt = "Info.SelectExePrompt";
        public const string InfoSelectedExecutable = "Info.SelectedExecutable";
        public const string InfoCheckingTooQuickly = "Info.CheckingTooQuickly";
        public const string InfoYAPDetected = "Info.YAPDetected";
        public const string InfoYAPNotInstalledByApp = "Info.YAPNotInstalledByApp";
        public const string InfoYAPUninstallDone = "Info.YAPUninstallDone";

        #endregion

        #region Confirmations

        public const string ConfirmUpdateNow = "Confirm.UpdateNow";
        public const string ConfirmCloseWithoutSaving = "Confirm.CloseWithoutSaving";
        public const string ConfirmConnectToServer = "Confirm.ConnectToServer";
        public const string ConfirmUninstallYAP = "Confirm.UninstallYAP";
        public const string ConfirmInstallYAP = "Confirm.InstallYAP";
        public const string ConfirmRestartAsAdmin = "Confirm.RestartAsAdmin";

        #endregion

        #region Hotkeys

        public const string HotkeySetFoVUp = "Hotkey.SetFoVUp";
        public const string HotkeySetFoVDown = "Hotkey.SetFoVDown";
        public const string HotkeySetModifier = "Hotkey.SetModifier";

        #endregion

        #region Tooltips

        public const string TooltipMinimizeCheckBox = "Tooltip.MainForm.MinimizeCheckBox";
        public const string TooltipDesktopRes = "Tooltip.MainForm.checkBoxDesktopRes";
        public const string TooltipStatusNotFound = "Tooltip.MainForm.StatusLabel.NotFound";
        public const string TooltipStatusRequiresElevation = "Tooltip.MainForm.StatusLabel.RequiresElevation";
        public const string TooltipStatusFailedWrite = "Tooltip.MainForm.StatusLabel.FailedWrite";
        public const string TooltipStatusRestartRequired = "Tooltip.MainForm.StatusLabel.RestartRequired";
        public const string TooltipFovAdsRadio = "Tooltip.MainForm.FovAdsRadio";
        public const string TooltipFullWidescreenRadio = "Tooltip.MainForm.FullWidescreenRadio";
        public const string TooltipWidescreenUOOnly = "Tooltip.MainForm.WidescreenUOOnly";
        public const string TooltipAltTabFixCheckbox = "Tooltip.AdvancedSettingsForm.altTabFixCheckbox";

        #endregion

        #region Control States

        public const string ControlStatusLabelNotRunning = "Control.MainForm.StatusLabel.NotRunning";
        public const string ControlStatusLabelSuccess = "Control.MainForm.StatusLabel.Success";
        public const string ControlStatusLabelRequiresElevation = "Control.MainForm.StatusLabel.RequiresElevation";
        public const string ControlStatusLabelYAPDetected = "Control.MainForm.StatusLabel.YAPDetected";
        public const string ControlStatusLabelRestartRequired = "Control.MainForm.StatusLabel.RestartRequired";

        public const string ControlCheckUpdatesLabelChecking = "Control.MainForm.CheckUpdatesLabel.Checking";
        public const string ControlCheckUpdatesLabelNoUpdatesFound = "Control.MainForm.CheckUpdatesLabel.NoUpdatesFound";
        public const string ControlCheckUpdatesLabelUpdatesAvailable = "Control.MainForm.CheckUpdatesLabel.UpdatesAvailable";

        public const string ControlFavoritesButtonShowFavorites = "Control.ServersForm.FavoritesButton.ShowFavorites";
        public const string ControlFavoritesButtonShowAll = "Control.ServersForm.FavoritesButton.ShowAll";

        #endregion

        #region Time Units

        public const string TimeSeconds = "Time.Seconds";
        public const string TimeMinutes = "Time.Minutes";
        public const string TimeHours = "Time.Hours";

        #endregion

        #region UI Strings

        public const string UIMinimizedToTrayTitle = "UI.MinimizedToTray.Title";
        public const string UIMinimizedToTrayMessage = "UI.MinimizedToTray.Message";
        public const string UIServersFormTitle = "UI.ServersForm.Title";
        public const string UIServersFormTitleFavorites = "UI.ServersForm.TitleFavorites";
        public const string UIPinging = "UI.Pinging";
        public const string UILocateInstallDir = "UI.LocateInstallDirectory";
        public const string UICopyColumn = "UI.CopyColumn";

        #endregion
    }
}
