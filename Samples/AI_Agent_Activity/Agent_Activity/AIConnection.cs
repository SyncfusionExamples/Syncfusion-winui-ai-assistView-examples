using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using System;
using System.Threading.Tasks;

namespace Agent_Activity
{
    /// <summary>
    /// Connects to an Azure OpenAI chat deployment. The endpoint, key and model come from environment variables,
    /// so no secret is written in source code.
    /// </summary>
    public static class AIConnection
    {
        public static IChatClient ClientAI { get; private set; }

        public static bool IsConnected => ClientAI != null;

        /// <summary>Creates the client and checks it with one short call. Returns false when the settings are missing or the check fails.</summary>
        public static async Task<bool> ConnectAsync()
        {
            string endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT");

            string key = Environment.GetEnvironmentVariable("AZURE_OPENAI_KEY");

            string model = Environment.GetEnvironmentVariable("AZURE_OPENAI_MODEL");
            if (string.IsNullOrEmpty(endpoint) || string.IsNullOrEmpty(key))
            {
                return false;
            }

            try
            {
                var candidate = new AzureOpenAIClient(new Uri(endpoint), new AzureKeyCredential(key))
                    .GetChatClient(model)
                    .AsIChatClient();
                await candidate.GetResponseAsync("Hello, test check");
                ClientAI = candidate;
                return true;
            }
            catch (Exception)
            {
                ClientAI = null;
                return false;
            }
        }
    }
}
