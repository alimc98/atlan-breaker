using System;
using System.Windows;
using System.Windows.Media;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    // Mini (300x112, always-on-top) view model: mirrors WinForms MiniForm.
    public partial class MiniViewModel : ObservableObject
    {
        readonly CoreService core;
        readonly ThemeService theme;

        public MiniViewModel(CoreService coreService, LanguageService languageService, ThemeService themeService = null)
        {
            core = coreService;
            theme = themeService;
            core.StateChanged += Refresh;
            languageService.Changed += Refresh;
            if (theme != null) theme.Changed += Refresh;
            Refresh();
        }

        public event Action CompactRequested;

        [ObservableProperty] string appTitleText = "";
        [ObservableProperty] Brush dotBrush;
        [ObservableProperty] string statusText = "";
        [ObservableProperty] bool powerIsOn;
        [ObservableProperty] string downCaption = "";
        [ObservableProperty] string upCaption = "";
        [ObservableProperty] string serverCaption = "";
        [ObservableProperty] string serverHostText = "";
        [ObservableProperty] string downText = "-";
        [ObservableProperty] string upText = "-";
        [ObservableProperty] bool logoOnDarkVisible;

        static Brush Brush(string key)
        {
            object v = Application.Current.TryFindResource(key);
            return v as Brush;
        }

        void Refresh()
        {
            AppState s = core.S;
            AppTitleText = UiText.AppTitle;
            DotBrush = Brush(s.IsOn ? "ABOk" : (s.AnyOn ? "ABWarn" : "ABText2"));
            OnPropertyChanged(nameof(DotBrush));
            StatusText = UiText.StatusShort(s.IsOn, s.AnyOn, s.HasAdapters);
            PowerIsOn = s.IsOn;
            OnPropertyChanged(nameof(PowerIsOn));
            DownCaption = UiText.Download;
            UpCaption = UiText.Upload;
            ServerCaption = UiText.Server;
            ServerHostText = AtlanCore.ServerIP;
            DownText = s.DownMbps < 0 ? "-" : s.DownMbps.ToString("0.0") + " Mbps";
            UpText = s.UpMbps < 0 ? "-" : s.UpMbps.ToString("0.0") + " Mbps";
            LogoOnDarkVisible = theme != null ? theme.IsDark : true;
            OnPropertyChanged(nameof(LogoOnDarkVisible));
        }

        [RelayCommand]
        void TogglePower() { core.TogglePower(Application.Current.MainWindow); }

        [RelayCommand]
        void Expand() { if (CompactRequested != null) CompactRequested(); }
    }
}
