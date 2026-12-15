using System.Windows;
using AtlanBreaker.App.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.App.ViewModels
{
    public partial class LogViewModel : ObservableObject
    {
        readonly CoreService core;

        public LogViewModel(CoreService coreService, LanguageService languageService)
        {
            core = coreService;
            core.StateChanged += delegate { Refresh(); };
            languageService.Changed += Refresh;
            Refresh();
        }

        [ObservableProperty] string logText = "";
        [ObservableProperty] string refreshText = "";
        [ObservableProperty] string copyText = "";
        [ObservableProperty] string openFolderText = "";
        [ObservableProperty] string emptyText = "";

        [RelayCommand]
        void Refresh()
        {
            RefreshText = UiText.LogRefresh;
            CopyText = UiText.LogCopy;
            OpenFolderText = UiText.LogOpenFolder;
            EmptyText = UiText.LogEmpty;
            string text = AppLog.ReadTail();
            LogText = string.IsNullOrEmpty(text.Trim()) ? UiText.LogEmpty : text;
        }

        [RelayCommand]
        void CopyLog()
        {
            try { Clipboard.SetText(AppLog.ReadTail()); } catch { }
        }

        [RelayCommand]
        void OpenFolder()
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = "\"" + AtlanBreaker.Core.AtlanCore.ExeDir + "\"",
                    UseShellExecute = true,
                });
            }
            catch { }
        }
    }
}
