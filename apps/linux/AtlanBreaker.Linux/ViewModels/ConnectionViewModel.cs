using System.Collections.ObjectModel;
using AtlanBreaker.Core;
using AtlanBreaker.Linux.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AtlanBreaker.Linux.ViewModels
{
    public class AdapterRow : ObservableObject
    {
        public string Name { get; set; }
        public string ServersText { get; set; }
        public string StateText { get; set; }
        public bool IsPanel { get; set; }
    }

    public partial class ConnectionViewModel : ObservableObject
    {
        [ObservableProperty] string summaryText = "";
        [ObservableProperty] string hostText = "";

        public ObservableCollection<AdapterRow> Adapters { get; } = new ObservableCollection<AdapterRow>();

        public void RefreshTexts()
        {
            HostText = AtlanCore.ServerIP;
        }

        public void UpdateFromState(AppState s, bool sessionOn)
        {
            RefreshTexts();
            Adapters.Clear();
            bool anyPanel = false;
            foreach (AdapterInfo2 a in s.Adapters)
            {
                bool panel = a.HasAtlan;
                anyPanel = anyPanel || panel;
                string state = panel ? LinuxStrings.PanelDns : (a.Servers.Count == 0 ? LinuxStrings.NoDns : LinuxStrings.DirectDns);
                Adapters.Add(new AdapterRow
                {
                    Name = a.Name,
                    ServersText = a.ServersText,
                    StateText = state,
                    IsPanel = panel
                });
            }
            if (Adapters.Count == 0) SummaryText = LinuxStrings.NoAdapters;
            else SummaryText = (sessionOn && anyPanel) ? LinuxStrings.ConnViaPanel : LinuxStrings.ConnDirectOnly;
        }
    }
}
