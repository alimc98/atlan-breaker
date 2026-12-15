using System;
using AtlanBreaker.Core;
using AtlanBreaker.Linux.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AtlanBreaker.Linux.ViewModels
{
    public partial class DashboardViewModel : ObservableObject
    {
        readonly Action togglePower;

        [ObservableProperty] string stateText = "";
        [ObservableProperty] string serverText = "";
        [ObservableProperty] string pingText = "";
        [ObservableProperty] string detailText = "";
        [ObservableProperty] string serviceText = "";
        [ObservableProperty] string feedbackText = "";
        [ObservableProperty] string powerButtonText = "";
        [ObservableProperty] bool isBusy;

        public DashboardViewModel(Action togglePowerAction)
        {
            togglePower = togglePowerAction;
            RefreshTexts();
        }

        [RelayCommand]
        void TogglePower() { if (togglePower != null) togglePower(); }

        public void RefreshTexts()
        {
            ServerText = LinuxStrings.ServerLabel + ": " + AtlanCore.ServerIP;
        }

        public void UpdateFromState(AppState s, bool sessionOn)
        {
            PowerButtonText = sessionOn ? LinuxStrings.PowerOffText : LinuxStrings.PowerOnText;
            ServerText = LinuxStrings.ServerLabel + ": " + AtlanCore.ServerIP;
            if (sessionOn && s.IsOn) StateText = LinuxStrings.Connected;
            else if (sessionOn && s.AnyOn) StateText = LinuxStrings.Disconnected + " (" + (s.Detail ?? "") + ")";
            else StateText = LinuxStrings.Disconnected;
            PingText = s.Ping >= 0
                ? LinuxStrings.PingLabel + ": " + LinuxStrings.FaDigits(s.Ping + " ms")
                : LinuxStrings.PingLabel + ": " + LinuxStrings.NoReply;
            DetailText = s.Detail ?? "";
            ServiceText = BuildServiceText(s);
        }

        string BuildServiceText(AppState s)
        {
            ServiceInfo info = s.ServiceInfo;
            if (info == null || !info.HasData) return LinuxStrings.MyService + ": " + LinuxStrings.ServiceUnavailable;
            string txt = LinuxStrings.MyService + ": ";
            if (info.VolumeLimited) txt += LinuxStrings.RemainingTraffic + " " + LinuxStrings.FormatBytes(info.RemainingBytes);
            else txt += LinuxStrings.RemainingTraffic + " " + LinuxStrings.Unlimited;
            if (info.HasReqToday) txt += "  ·  " + LinuxStrings.FaDigits(info.RemainingReqToday + "") + (LinuxStrings.IsFa ? " درخواست باقی‌مانده" : " requests left today");
            if (!string.IsNullOrEmpty(info.ExpiresText)) txt += "  ·  " + LinuxStrings.Expiry + " " + info.ExpiresText;
            if (info.DaysLeft.HasValue) txt += " (" + LinuxStrings.DaysLeft(info.DaysLeft.Value) + ")";
            return LinuxStrings.FaDigits(txt);
        }
    }
}
