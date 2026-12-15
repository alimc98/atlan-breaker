using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Media;
using AtlanBreaker.Linux.ViewModels;

namespace AtlanBreaker.Linux
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            var vm = new MainViewModel();
            DataContext = vm;
            ApplyDirection(vm.IsFa);
            vm.PropertyChanged += delegate(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(MainViewModel.IsFa)) ApplyDirection(vm.IsFa);
            };
        }

        void ApplyDirection(bool fa)
        {
            FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }
}
