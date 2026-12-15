using System.Collections.ObjectModel;
using AtlanBreaker.App.Services;
using AtlanBreaker.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AtlanBreaker.App.ViewModels
{
    public partial class AdapterRowVm : ObservableObject
    {
        [ObservableProperty] string name = "";
        [ObservableProperty] string serversText = "";
        [ObservableProperty] string stateText = "";
        [ObservableProperty] bool isPanel;
    }

    // Per-adapter DNS view: which adapters resolve through AtlanBreaker DNS
    // and which go direct (other servers or system default).
    public partial class ConnectionViewModel : ObservableObject
    {
        readonly CoreService core;

        public ConnectionViewModel(CoreService coreService, LanguageService languageService)
        {
            core = coreService;
            core.StateChanged += Refresh;
            languageService.Changed += Refresh;
            Refresh();
        }

        public ObservableCollection<AdapterRowVm> Adapters { get; } = new ObservableCollection<AdapterRowVm>();

        [ObservableProperty] string summaryText = "";
        [ObservableProperty] string hostText = "";

        void Refresh()
        {
            HostText = AtlanCore.DnsHost + " · " + AtlanCore.ServerIP;
            Adapters.Clear();
            bool anyPanel = false;
            foreach (AdapterInfo2 a in core.S.Adapters)
            {
                var row = new AdapterRowVm();
                row.Name = a.Name;
                row.ServersText = a.Servers.Count == 0 ? UiText.NoDns : a.ServersText;
                row.IsPanel = a.HasAtlan;
                row.StateText = a.HasAtlan ? UiText.PanelDns : (a.Servers.Count == 0 ? UiText.NoDns : UiText.DirectDns);
                if (a.HasAtlan) anyPanel = true;
                Adapters.Add(row);
            }
            SummaryText = Adapters.Count == 0 ? UiText.NoAdaptersText
                : anyPanel ? UiText.ConnViaPanel : UiText.ConnDirectOnly;
        }
    }
}
