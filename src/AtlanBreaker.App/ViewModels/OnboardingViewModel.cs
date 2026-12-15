using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    // First-run onboarding (no saved account): Welcome -> Link (panel
    // verified) -> Verified -> save account -> enter app. Mirrors the
    // WinForms OnboardingForm flow and strings (UiText).
    public partial class OnboardingViewModel : ObservableObject
    {
        readonly LanguageService lang;
        readonly ThemeService theme;

        public OnboardingViewModel(LanguageService languageService, ThemeService themeService)
        {
            lang = languageService;
            theme = themeService;
            languageService.Changed += RefreshTexts;
            theme.Changed += RefreshTexts;
            RefreshTexts();
        }

        public event Action<bool> CloseRequested;

        [ObservableProperty] int step; // 0 welcome, 1 link, 2 verified
        [ObservableProperty] bool isWelcome = true;
        [ObservableProperty] bool isLink;
        [ObservableProperty] bool isVerified;
        [ObservableProperty] string linkText = "";
        [ObservableProperty] string errorText = "";
        [ObservableProperty] bool errorVisible;
        [ObservableProperty] bool isChecking;

        [ObservableProperty] string appTitleText = "";
        [ObservableProperty] string taglineText = "";
        [ObservableProperty] string bullet1Text = "";
        [ObservableProperty] string bullet2Text = "";
        [ObservableProperty] string bullet3Text = "";
        [ObservableProperty] string welcomeTitleText = "";
        [ObservableProperty] string welcomeBodyText = "";
        [ObservableProperty] string ctaText = "";
        [ObservableProperty] string quitText = "";
        [ObservableProperty] string connectTitleText = "";
        [ObservableProperty] string connectCaptionText = "";
        [ObservableProperty] string placeholderText = "";
        [ObservableProperty] string pasteText = "";
        [ObservableProperty] string verifyText = "";
        [ObservableProperty] string checkingText = "";
        [ObservableProperty] string verifiedText = "";
        [ObservableProperty] bool isEnSelected;
        [ObservableProperty] bool isFaSelected;
        [ObservableProperty] bool isSunSelected;
        [ObservableProperty] bool isMoonSelected;

        void RefreshTexts()
        {
            AppTitleText = UiText.AppTitle;
            TaglineText = UiText.Tagline;
            Bullet1Text = UiText.Bullet1;
            Bullet2Text = UiText.Bullet2;
            Bullet3Text = UiText.Bullet3;
            WelcomeTitleText = UiText.WelcomeTitle;
            WelcomeBodyText = UiText.WelcomeBody;
            CtaText = UiText.AddAccountCta;
            QuitText = UiText.Quit;
            ConnectTitleText = UiText.ConnectTitle;
            ConnectCaptionText = UiText.ConnectCaption;
            PlaceholderText = UiText.LinkPlaceholder;
            PasteText = UiText.Paste;
            VerifyText = UiText.VerifyContinue;
            CheckingText = UiText.Checking;
            VerifiedText = UiText.VerifiedOpening;
            IsEnSelected = !lang.IsFa;
            IsFaSelected = lang.IsFa;
            IsSunSelected = !theme.IsDark;
            IsMoonSelected = theme.IsDark;
            OnPropertyChanged(nameof(IsEnSelected));
            OnPropertyChanged(nameof(IsFaSelected));
            OnPropertyChanged(nameof(IsSunSelected));
            OnPropertyChanged(nameof(IsMoonSelected));
        }

        void ShowStep(int s)
        {
            Step = s;
            IsWelcome = s == 0;
            IsLink = s == 1;
            IsVerified = s == 2;
            OnPropertyChanged(nameof(IsWelcome));
            OnPropertyChanged(nameof(IsLink));
            OnPropertyChanged(nameof(IsVerified));
        }

        [RelayCommand]
        void Begin() { ShowStep(1); }

        [RelayCommand]
        void Back() { if (!IsChecking) ShowStep(0); }

        [RelayCommand]
        void Quit()
        {
            if (IsChecking) return;
            if (CloseRequested != null) CloseRequested(false);
        }

        [RelayCommand]
        void Paste()
        {
            if (IsChecking) return;
            try
            {
                string t = Clipboard.GetText();
                if (!string.IsNullOrEmpty(t)) LinkText = t.Trim();
            }
            catch { }
        }

        partial void OnLinkTextChanged(string value)
        {
            ErrorText = "";
            ErrorVisible = false;
        }

        [RelayCommand(CanExecute = nameof(CanVerify))]
        async Task VerifyAsync()
        {
            if (IsChecking) return;
            IsChecking = true;
            ErrorText = "";
            ErrorVisible = false;
            VerifyCommand.NotifyCanExecuteChanged();

            string link = LinkText;
            string token = null;
            string err = null;
            await Task.Run(delegate { err = CoreService.ValidateLink(link, out token); });

            IsChecking = false;
            VerifyCommand.NotifyCanExecuteChanged();
            if (err != null || token == null)
            {
                ErrorText = CoreService.LinkErrorText(err ?? "invalid");
                ErrorVisible = true;
                return;
            }

            ShowStep(2);
            await Task.Delay(700);

            // token was validated; re-parse to be safe (WinForms behavior).
            string tok = AtlanCore.ParseToken(link);
            if (tok == null)
            {
                ShowStep(1);
                ErrorText = UiText.ErrLinkInvalid;
                ErrorVisible = true;
                return;
            }
            AtlanCore.SaveAccounts(new List<string> { tok }, 0);
            if (CloseRequested != null) CloseRequested(true);
        }

        bool CanVerify() { return !IsChecking; }

        partial void OnIsCheckingChanged(bool value)
        {
            VerifyCommand.NotifyCanExecuteChanged();
        }

        [RelayCommand]
        void SetLanguageEnglish() { if (lang.IsFa) lang.SetFa(false); }

        [RelayCommand]
        void SetLanguageFa() { if (!lang.IsFa) lang.SetFa(true); }

        [RelayCommand]
        void SetThemeLight() { theme.SetMode(AppThemeMode.Light); }

        [RelayCommand]
        void SetThemeDark() { theme.SetMode(AppThemeMode.Dark); }
    }
}
