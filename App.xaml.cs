using System;
using Windows.ApplicationModel.Activation;
using Windows.UI;
using Windows.UI.ViewManagement;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace LumiaMapsJP
{
    sealed partial class App : Application
    {
        public App()
        {
            this.InitializeComponent();
        }

        protected override void OnLaunched(LaunchActivatedEventArgs e)
        {
            try
            {
                if (Windows.Foundation.Metadata.ApiInformation.IsTypePresent("Windows.UI.ViewManagement.StatusBar"))
                {
                    var bar = StatusBar.GetForCurrentView();
                    bar.BackgroundColor = Color.FromArgb(255, 20, 20, 20);
                    bar.ForegroundColor = Colors.White;
                    bar.BackgroundOpacity = 1.0;
                }
            }
            catch { }

            Frame root = Window.Current.Content as Frame;
            if (root == null)
            {
                root = new Frame();
                Window.Current.Content = root;
            }
            if (root.Content == null)
                root.Navigate(typeof(MainPage), e.Arguments);
            Window.Current.Activate();
        }
    }
}
