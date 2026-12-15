using System;
using System.Windows;
using System.Windows.Media;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    public enum ShellPage { Dashboard, Settings, Connection, Log }

    public partial class ShellViewModel : ObservableObject
    {
        readonly CoreService core;
        readonly ThemeService theme;
        readonly LanguageService lang;

        public ShellViewModel(CoreService coreService, ThemeService themeService, LanguageService languageService)
        {
            core = coreService;
            theme = themeService;
            lang = languageService;

            core.StateChanged += RefreshState;
            core.Tick += delegate { TimerText = core.S.DurationText; };
            theme.Changed += RefreshAll;
            lang.Changed += RefreshAll;
            RefreshAll();
        }

        // Raised for Stage 3 windows (Compact/Mini), handled by App.
        public event Action CompactRequested;
        public event Action MiniRequested;

        [ObservableProperty] ShellPage currentPage = ShellPage.Dashboard;

        [ObservableProperty] string pageTitle = "";
        [ObservableProperty] string pageSub = "";
        [ObservableProperty] string chipText = "";
        [ObservableProperty] Brush chipDotBrush;
        [ObservableProperty] string timerText = "00:00:00";

        [ObservableProperty] bool noticeVisible;
        [ObservableProperty] string noticeText = "";
        [ObservableProperty] bool noticeIsError;

        [ObservableProperty] bool isEnSelected;
        [ObservableProperty] bool isFaSelected;
        [ObservableProperty] bool isSunSelected;
        [ObservableProperty] bool isMoonSelected;
        [ObservableProperty] bool logoOnDarkVisible;
        [ObservableProperty] string versionText = "";
        [ObservableProperty] string appTitleText = "";
        [ObservableProperty] string taglineText = "";
        [ObservableProperty] string navDashboardText = "";
        [ObservableProperty] string navCompactText = "";
        [ObservableProperty] string navMiniText = "";
        [ObservableProperty] string navSettingsText = "";
        [ObservableProperty] string navConnectionText = "";
        [ObservableProperty] string navLogText = "";
        [ObservableProperty] string navWindowModeText = "";

        public bool IsDashboardPage { get { return CurrentPage == ShellPage.Dashboard; } }
        public bool IsSettingsPage { get { return CurrentPage == ShellPage.Settings; } }
        public bool IsConnectionPage { get { return CurrentPage == ShellPage.Connection; } }
        public bool IsLogPage { get { return CurrentPage == ShellPage.Log; } }

        partial void OnCurrentPageChanged(ShellPage value)
        {
            OnPropertyChanged(nameof(IsDashboardPage));
            OnPropertyChanged(nameof(IsSettingsPage));
            OnPropertyChanged(nameof(IsConnectionPage));
            OnPropertyChanged(nameof(IsLogPage));
            RefreshHeader();
        }

        static Brush Brush(string key)
        {
            object v = Application.Current.TryFindResource(key);
            return v as Brush;
        }

        void RefreshHeader()
        {
            PageTitle = CurrentPage == ShellPage.Settings ? UiText.SettingsTitle
                : CurrentPage == ShellPage.Connection ? UiText.Connection
                : CurrentPage == ShellPage.Log ? UiText.Log
                : UiText.Dashboard;
            PageSub = CurrentPage == ShellPage.Settings || CurrentPage == ShellPage.Connection ? AtlanCore.ServerIP
                : CurrentPage == ShellPage.Log ? "atlan-breaker.log"
                : UiText.OffHint;
        }

        void RefreshState()
        {
            AppState s = core.S;
            ChipText = UiText.StatusFull(s.IsOn, s.AnyOn, s.HasAdapters);
            ChipDotBrush = Brush(!s.HasAdapters ? "ABErr" : (s.IsOn ? "ABOk" : (s.AnyOn ? "ABWarn" : "ABText2")));
            TimerText = s.DurationText;

            bool has = core.HasNotice;
            NoticeVisible = has;
            NoticeText = has ? core.NoticeMessage : "";
            NoticeIsError = core.NoticeKind == "err";
            OnPropertyChanged(nameof(NoticeIsError));
        }

        void RefreshAll()
        {
            RefreshHeader();
            RefreshState();
            IsEnSelected = !lang.IsFa;
            IsFaSelected = lang.IsFa;
            IsSunSelected = !theme.IsDark;
            IsMoonSelected = theme.IsDark;
            LogoOnDarkVisible = theme.IsDark;
            VersionText = UiText.VersionText;
            AppTitleText = UiText.AppTitle;
            TaglineText = UiText.Tagline;
            NavDashboardText = UiText.Dashboard;
            NavCompactText = UiText.Compact;
            NavMiniText = UiText.Mini;
            NavSettingsText = UiText.SettingsTitle;
            NavConnectionText = UiText.Connection;
            NavLogText = UiText.Log;
            NavWindowModeText = UiText.WindowMode;
            OnPropertyChanged(nameof(IsEnSelected));
            OnPropertyChanged(nameof(IsFaSelected));
            OnPropertyChanged(nameof(IsSunSelected));
            OnPropertyChanged(nameof(IsMoonSelected));
            OnPropertyChanged(nameof(LogoOnDarkVisible));
            OnPropertyChanged(nameof(VersionText));
        }

        [RelayCommand]
        void GoDashboard() { CurrentPage = ShellPage.Dashboard; }

        [RelayCommand]
        void GoSettings() { CurrentPage = ShellPage.Settings; }

        [RelayCommand]
        void GoConnection() { CurrentPage = ShellPage.Connection; }

        [RelayCommand]
        void GoLog() { CurrentPage = ShellPage.Log; }

        [RelayCommand]
        void GoCompact() { if (CompactRequested != null) CompactRequested(); }

        [RelayCommand]
        void GoMini() { if (MiniRequested != null) MiniRequested(); }

        [RelayCommand]
        void SetLanguageEnglish() { if (lang.IsFa) lang.SetFa(false); }

        [RelayCommand]
        void SetLanguageFa() { if (!lang.IsFa) lang.SetFa(true); }

        [RelayCommand]
        void SetThemeLight() { theme.SetMode(AppThemeMode.Light); }

        [RelayCommand]
        void SetThemeDark() { theme.SetMode(AppThemeMode.Dark); }

        [RelayCommand]
        void DismissNotice() { core.ClearFeedback(); }
    }
}
