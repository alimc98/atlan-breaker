using System;
using System.Collections.ObjectModel;
using System.Windows;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    public partial class AppearanceModeVm : ObservableObject
    {
        public AppThemeMode Mode { get; set; }
        [ObservableProperty] string label = "";
        [ObservableProperty] bool isSelected;
        [ObservableProperty] string icon = "";
    }

    public partial class SettingsViewModel : ObservableObject
    {
        readonly CoreService core;
        readonly ThemeService theme;
        readonly SettingsStore settings;
        readonly UpdateService updates;
        UpdateInfo pendingUpdate;

        public SettingsViewModel(CoreService coreService, ThemeService themeService, LanguageService languageService, SettingsStore settingsStore, UpdateService updateService)
        {
            core = coreService;
            theme = themeService;
            settings = settingsStore;
            updates = updateService;

            Modes = new ObservableCollection<AppearanceModeVm>
            {
                new AppearanceModeVm { Mode = AppThemeMode.Auto, Icon = "Monitor" },
                new AppearanceModeVm { Mode = AppThemeMode.Light, Icon = "WeatherSunny" },
                new AppearanceModeVm { Mode = AppThemeMode.Dark, Icon = "WeatherMoon" },
                new AppearanceModeVm { Mode = AppThemeMode.Oled, Icon = "WeatherMoon" }
            };

            core.StateChanged += Refresh;
            theme.Changed += Refresh;
            languageService.Changed += Refresh;
            Refresh();
        }

        public ObservableCollection<AppearanceModeVm> Modes { get; }

        [ObservableProperty] string appearanceTitle = "";
        [ObservableProperty] string startupTitle = "";
        [ObservableProperty] string rememberText = "";
        [ObservableProperty] bool rememberWindow;
        [ObservableProperty] string autoConnectText = "";
        [ObservableProperty] bool autoConnect;
        [ObservableProperty] string aboutTitle = "";
        [ObservableProperty] string appName = "";
        [ObservableProperty] string versionText = "";
        [ObservableProperty] string hostText = "";
        [ObservableProperty] string adminStatusText = "";
        [ObservableProperty] string adminActionText = "";
        [ObservableProperty] bool adminActionVisible;
        [ObservableProperty] bool logoOnDarkVisible;
        [ObservableProperty] string updatesTitle = "";
        [ObservableProperty] string updateStatusText = "";
        [ObservableProperty] string checkUpdateText = "";
        [ObservableProperty] string downloadInstallText = "";
        [ObservableProperty] bool isUpdateAvailable;
        [ObservableProperty] bool isUpdateBusy;
        [ObservableProperty] double updateProgress;

        partial void OnRememberWindowChanged(bool value)
        {
            settings.Set("start_last_mode", value ? "1" : "0");
            settings.Save();
        }

        partial void OnAutoConnectChanged(bool value)
        {
            core.SetAutoConnect(value);
        }

        void Refresh()
        {
            AppearanceTitle = UiText.Appearance;
            StartupTitle = UiText.Startup;
            RememberText = UiText.RememberWindow;
            // Assignment fires OnRememberWindowChanged only on actual change,
            // and then it just re-saves the same value — harmless.
            RememberWindow = settings.GetStr("start_last_mode", "1") != "0";
            AutoConnectText = UiText.AutoConnect;
            AutoConnect = settings.GetStr("auto_connect", "0") == "1";
            AboutTitle = UiText.About;
            AppName = UiText.AppTitle;
            VersionText = UiText.VersionText;
            HostText = AtlanCore.ServerIP;
            AdminStatusText = UiText.AdminRow + ": " + (core.S.Elevated ? UiText.AdminStatusOn : UiText.AdminStatusOff);
            AdminActionText = UiText.AdminAction;
            AdminActionVisible = !core.S.Elevated;
            LogoOnDarkVisible = theme.IsDark;
            UpdatesTitle = UiText.Updates;
            CheckUpdateText = UiText.CheckUpdate;
            DownloadInstallText = UiText.DownloadInstall;
            if (!IsUpdateBusy && !IsUpdateAvailable && string.IsNullOrEmpty(UpdateStatusText))
                UpdateStatusText = UiText.VersionText;
            if (IsUpdateAvailable && pendingUpdate != null)
                UpdateStatusText = UiText.UpdateAvailable(pendingUpdate.Tag);

            foreach (AppearanceModeVm m in Modes)
            {
                m.IsSelected = m.Mode == theme.Mode;
                m.Label = m.Mode == AppThemeMode.Auto ? UiText.ThemeAuto
                    : m.Mode == AppThemeMode.Light ? UiText.ThemeLight
                    : m.Mode == AppThemeMode.Oled ? UiText.ThemeOled
                    : UiText.ThemeDark;
                m.Icon = m.Mode == AppThemeMode.Auto ? "Monitor"
                    : m.Mode == AppThemeMode.Light ? "WeatherSunny" : "WeatherMoon";
            }
        }

        [RelayCommand]
        void PickMode(AppThemeMode mode) { theme.SetMode(mode); }

        [RelayCommand]
        void RestartAsAdmin() { core.TryElevate(Application.Current.MainWindow); }

        [RelayCommand]
        async System.Threading.Tasks.Task CheckUpdate()
        {
            if (IsUpdateBusy) return;
            IsUpdateBusy = true;
            IsUpdateAvailable = false;
            pendingUpdate = null;
            UpdateStatusText = UiText.UpdateChecking;
            UpdateInfo info = await updates.CheckAsync(System.Threading.CancellationToken.None);
            IsUpdateBusy = false;
            if (info != null)
            {
                pendingUpdate = info;
                IsUpdateAvailable = true;
                UpdateStatusText = UiText.UpdateAvailable(info.Tag);
                AppLog.Write("Update available (manual check): " + info.Tag);
            }
            else
            {
                UpdateStatusText = string.IsNullOrEmpty(updates.LastError) ? UiText.UpdateUpToDate : UiText.UpdateFailed;
            }
        }

        [RelayCommand]
        async System.Threading.Tasks.Task DownloadUpdate()
        {
            if (IsUpdateBusy || pendingUpdate == null) return;
            IsUpdateBusy = true;
            UpdateProgress = 0;
            UpdateStatusText = UiText.UpdateDownloading;
            var progress = new System.Progress<double>(delegate(double p) { UpdateProgress = p; });
            string err = await updates.DownloadAndInstallAsync(pendingUpdate, progress, System.Threading.CancellationToken.None);
            IsUpdateBusy = false;
            UpdateStatusText = err == null ? UiText.UpdateInstalling : UiText.UpdateFailed;
        }
    }
}
