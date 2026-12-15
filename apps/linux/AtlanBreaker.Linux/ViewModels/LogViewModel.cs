using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using AtlanBreaker.Core;
using AtlanBreaker.Linux.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.Linux.ViewModels
{
    public partial class LogViewModel : ObservableObject
    {
        [ObservableProperty] string logText = "";

        public string RefreshButtonText { get { return LinuxStrings.Refresh; } }

        public void RefreshTexts()
        {
            OnPropertyChanged(nameof(RefreshButtonText));
            if (string.IsNullOrEmpty(LogText)) LogText = LinuxStrings.LogEmpty;
        }

        [RelayCommand]
        void Refresh()
        {
            try
            {
                string path = Path.Combine(AtlanCore.ExeDir, "atlan-breaker.log");
                if (!File.Exists(path)) { LogText = LinuxStrings.LogEmpty; return; }
                string text = File.ReadAllText(path, Encoding.UTF8);
                int keep = 64 * 1024;
                if (text.Length > keep) text = text.Substring(text.Length - keep);
                LogText = string.IsNullOrEmpty(text) ? LinuxStrings.LogEmpty : text;
            }
            catch (Exception ex) { LogText = ex.Message; }
        }

        public void RefreshAsync() { RefreshCommand.Execute(null); }
    }
}
