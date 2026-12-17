using Microsoft.UI.Xaml;
using System;

namespace Agent_Activity
{
    /// <summary>Starts the sample window.</summary>
    public partial class App : Application
    {
        private Window window;

        public App()
        {
            this.InitializeComponent();

            // The key comes from the environment, never from source code.
           // SyncfusionLicenseProvider.RegisterLicense(Environment.GetEnvironmentVariable("SYNCFUSION_LICENSE_KEY") ?? string.Empty);
        }

        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            window = new MainWindow();
            window.Activate();
        }
    }
}
