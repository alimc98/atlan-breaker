using System.ComponentModel;
using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Media;
using AtlanBreaker.Linux.ViewModels;

namespace AtlanBreaker.Linux
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
            Icon = LoadAppIcon();
            var vm = new MainViewModel();
            DataContext = vm;
            ApplyDirection(vm.IsFa);
            vm.PropertyChanged += delegate(object sender, PropertyChangedEventArgs e)
            {
                if (e.PropertyName == nameof(MainViewModel.IsFa)) ApplyDirection(vm.IsFa);
            };
        }

        // App icon from the embedded Avalonia asset (see Assets/app-icon.png).
        static WindowIcon LoadAppIcon()
        {
            try
            {
                using (var stream = AssetLoader.Open(new Uri("avares://AtlanBreaker/Assets/app-icon.png")))
                {
                    return new WindowIcon(stream);
                }
            }
            catch
            {
                return null;
            }
        }

        void ApplyDirection(bool fa)
        {
            FlowDirection = fa ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }
    }
}
