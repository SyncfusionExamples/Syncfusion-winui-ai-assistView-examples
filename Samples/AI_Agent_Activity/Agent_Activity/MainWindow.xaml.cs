using Microsoft.UI.Xaml;
using Syncfusion.UI.Xaml.Chat;
using System;
using System.Threading.Tasks;

namespace Agent_Activity
{
    /// <summary>Hosts the chat and sends each prompt to <see cref="AssistantViewModel"/>.</summary>
    public sealed partial class MainWindow : Window
    {
        public MainWindow()
        {
            this.InitializeComponent();
            this.Title = "AI AssistView: schedule a meeting";
            _ = AIConnection.ConnectAsync();
        }

        public AssistantViewModel ViewModel { get; } = new AssistantViewModel();

        private async void Chat_PromptRequest(object sender, PromptRequestEventArgs e)
        {
            // The sample adds the prompt itself, so the control must not add it again.
            e.Handled = true;
            if (e.InputMessage is not ITextMessage message || string.IsNullOrWhiteSpace(message.Text))
            {
                return;
            }

            await ViewModel.SendAsync(chat, message.Text);
        }

        private void Chat_StopResponding(object sender, EventArgs e)
        {
            ViewModel.Stop();
        }

        private void Chat_ToolExecutionChanged(object sender, ToolExecutionChangedEventArgs e)
        {
            ViewModel.OnToolExecutionChanged(e);
        }
    }
}
