using Azure;
using Azure.AI.OpenAI;
using Microsoft.Extensions.AI;
using Syncfusion.UI.Xaml.Chat;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Agent_Activity
{
    /// <summary>
    /// Handles a meeting request in one run: reasoning, a plan, calendar tools with approval for the booking,
    /// and the answer. The model chooses the tools and the arguments; this class runs them.
    /// </summary>
    public sealed class AssistantViewModel : INotifyPropertyChanged
    {
        private const string NotConnectedText =
            "No AI service is connected. Set AZURE_OPENAI_ENDPOINT and AZURE_OPENAI_KEY, then restart the app.";

        private const string ReasoningSystemPrompt =
            "Do not answer the request. In two or three short first-person sentences, say how you would approach it, in markdown.";

        private const string SchedulePlanPrompt =
            "You plan a meeting booking. Reply with one JSON object and nothing else: {\"Steps\": [\"...\"]}. " +
            "Use 3 to 4 short imperative steps. The steps must cover checking the calendar, choosing a free time, " +
            "and booking the meeting. Do not book anything.";

        private const string ToolSystemPrompt =
            "You schedule meetings. Use check_calendar to read a day, and book_meeting to book a time. " +
            "Check the calendar before you book. Dates use yyyy-MM-dd and times use HH:mm. " +
            "After the tools finish, say what you booked or why you could not.";

        private readonly MeetingScheduler scheduler = new MeetingScheduler();
        private readonly Dictionary<string, TaskCompletionSource<bool>> waitingForApproval =
            new Dictionary<string, TaskCompletionSource<bool>>();

        private CancellationTokenSource runCancellation;
        private bool isRunning;
        private bool isBusy;
        private string indicatorText = string.Empty;

        public event PropertyChangedEventHandler PropertyChanged;

        public Author CurrentUser { get; } = new Author { Name = "You" };

        public Author Assistant { get; } = new Author { Name = "Assistant" };

        public Author AgentAuthor { get; } = new Author { Name = "Scheduler" };

        public ObservableCollection<object> Messages { get; } = new ObservableCollection<object>();

        /// <summary>Text shown by the typing indicator, for example "Thinking" or "Checking the calendar".</summary>
        public string IndicatorText
        {
            get => indicatorText;
            private set { indicatorText = value; RaisePropertyChanged(); }
        }

        /// <summary>True while a run is in progress. The window shows the typing indicator then.</summary>
        public bool IsBusy
        {
            get => isBusy;
            private set { isBusy = value; RaisePropertyChanged(); }
        }

        /// <summary>Adds the prompt and an empty reply, then streams the run into the reply.</summary>
        public async Task SendAsync(SfAIAssistView chat, string prompt)
        {
            if (isRunning)
            {
                return;
            }

            Messages.Add(new TextMessage { Author = CurrentUser, DateTime = DateTime.Now, Text = prompt });
            var reply = new TextMessage
            {
                Author = Assistant,
                DateTime = DateTime.Now,
                Text = string.Empty,
                Status = MessageStatus.Streaming,
                IsStreamingEnabled = true,
            };
            Messages.Add(reply);

            if (!AIConnection.IsConnected)
            {
                reply.Text = NotConnectedText;
                reply.Status = MessageStatus.Complete;
                return;
            }

            isRunning = true;
            IsBusy = true;
            runCancellation = new CancellationTokenSource();
            var token = runCancellation.Token;

            try
            {
                await chat.StreamResponseAsync(reply, ScheduleAsync(prompt, reply, token), token);
                reply.Status = MessageStatus.Complete;
            }
            catch (OperationCanceledException)
            {
                reply.Status = MessageStatus.Stopped;
            }
            catch (Exception ex)
            {
                reply.Text = "The AI request failed: " + ex.Message;
                reply.Status = MessageStatus.Failed;
            }
            finally
            {
                reply.StatusText = null;
                runCancellation.Dispose();
                runCancellation = null;
                isRunning = false;
                IsBusy = false;
                IndicatorText = string.Empty;
            }
        }

        public void Stop()
        {
            runCancellation?.Cancel();
        }

        /// <summary>
        /// Called by the window for each tool call state change. It releases a call that waits for the user's answer:
        /// Running means allowed, Denied or Cancelled means refused.
        /// </summary>
        public void OnToolExecutionChanged(ToolExecutionChangedEventArgs e)
        {
            if (!waitingForApproval.TryGetValue(e.Tool.Id, out var answer))
            {
                return;
            }

            if (e.NewStatus == ToolCallStatus.Running)
            {
                answer.TrySetResult(true);
            }
            else if (e.NewStatus is ToolCallStatus.Denied or ToolCallStatus.Cancelled)
            {
                answer.TrySetResult(false);
            }
        }

        // The run: reasoning, then the plan, then the calendar tools, then the answer.
        private async IAsyncEnumerable<AIResponseChunk> ScheduleAsync(
            string prompt, TextMessage reply, [EnumeratorCancellation] CancellationToken ct = default)
        {
            // 1. Reasoning: a short summary streams into a block that collapses when the plan starts.
            SetIndicator("Thinking");
            var thought = new ReasoningActivity { State = ReasoningActivityState.Streaming, IsExpanded = true };
            reply.AgentActivities.Add(thought);
            await foreach (var update in AIConnection.ClientAI.GetStreamingResponseAsync(new[]
            {
                new ChatMessage(ChatRole.System, ReasoningSystemPrompt),
                new ChatMessage(ChatRole.User, prompt),
            }, cancellationToken: ct))
            {
                if (!string.IsNullOrEmpty(update.Text))
                {
                    thought.Text += update.Text;
                }
            }

            


            thought.State = ReasoningActivityState.Complete;
            thought.IsExpanded = false;

            // 2. Plan: the model proposes the steps, and each one becomes a StepActivity.
            SetIndicator("Planning");
            var planReply = await AIConnection.ClientAI.GetResponseAsync(
                new[]
                {
                    new ChatMessage(ChatRole.System, SchedulePlanPrompt),
                    new ChatMessage(ChatRole.User, prompt),
                },
                new ChatOptions { ResponseFormat = ChatResponseFormat.Json },
                ct);
            var steps = (JsonSerializer.Deserialize<PlanReply>(
                planReply.ToString(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })?.Steps ?? new List<string>())
                .Where(s => !string.IsNullOrWhiteSpace(s)).Take(4).ToList();

            reply.PlanTitle = "Schedule a meeting";
            for (int i = 0; i < steps.Count; i++)
            {
                reply.AgentActivities.Add(new StepActivity { Id = "step" + i, Label = steps[i], Status = StepStatus.Pending });
            }

            // 3. Tools: the model asks for calendar calls. Each round runs the calls and returns the results.
            SetIndicator("Checking the calendar");
            var options = new ChatOptions
            {
                Tools = new List<AITool>
                {
                    AIFunctionFactory.Create((string date) => scheduler.CheckCalendar(date),
                        "check_calendar", "Lists the meetings on a day. Arguments: date (yyyy-MM-dd)."),
                    AIFunctionFactory.Create((string title, string start, int minutes) => scheduler.BookMeeting(title, start, minutes),
                        "book_meeting", "Books a meeting. Arguments: title, start (yyyy-MM-dd HH:mm), minutes."),
                },
            };
            var messages = new List<ChatMessage>
            {
                new ChatMessage(ChatRole.System, ToolSystemPrompt),
                new ChatMessage(ChatRole.User, prompt),
            };

            for (int round = 0; round < 4; round++)
            {
                var next = await AIConnection.ClientAI.GetResponseAsync(messages, options, ct);
                var calls = next.Messages.SelectMany(m => m.Contents).OfType<FunctionCallContent>().ToList();
                if (calls.Count == 0)
                {
                    break;
                }

                messages.AddRange(next.Messages);
                foreach (var call in calls)
                {
                    // Plan step 1 is the calendar check and plan step 2 is the booking. Matched by position.
                    string stepId = call.Name == "book_meeting" ? "step1" : "step0";
                    reply.UpdateStep(stepId, StepStatus.Running);
                    var (result, succeeded) = await RunToolAsync(call, reply, ct);
                    reply.UpdateStep(stepId, succeeded ? StepStatus.Succeeded : StepStatus.Failed, result);
                    messages.Add(new ChatMessage(ChatRole.Tool, new List<AIContent> { new FunctionResultContent(call.CallId, result) }));
                }
            }

            // 4. Answer: the model confirms the result. Every plan step is done when the answer arrives.
            SetIndicator("Writing the answer");
            var final = await AIConnection.ClientAI.GetResponseAsync(messages, options, ct);
            for (int i = 0; i < steps.Count; i++)
            {
                reply.UpdateStep("step" + i, StepStatus.Succeeded);
            }

            yield return new AIResponseChunk(AIResponseChunkKind.Text, final.Text);
        }

        // Shows one tool call as a ToolCallActivity and runs it. A booking waits until the user allows or denies it.
        private async Task<(string Result, bool Succeeded)> RunToolAsync(FunctionCallContent call, TextMessage reply, CancellationToken ct)
        {
            bool isWrite = call.Name == "book_meeting";
            var activity = new ToolCallActivity
            {
                Id = call.CallId,
                ToolName = call.Name,
                DisplayName = isWrite ? "Book meeting" : "Check calendar",
                Description = isWrite ? "Adds a meeting to the calendar." : "Reads the meetings on a day.",
                Origin = "Calendar",
                SideEffect = isWrite ? ToolSideEffect.Write : ToolSideEffect.ReadOnly,
                ApprovalReason = isWrite ? "Booking adds a meeting that other people can see." : null,
                Arguments = JsonSerializer.Serialize(call.Arguments),
            };
            reply.AgentActivities.Add(activity);

            if (isWrite && !int.TryParse(ReadArg(call, "minutes"), out _))
            {
                // Checked before the user is asked, so a bad duration never reaches the approval card.
                activity.ErrorMessage = "The duration must be a whole number of minutes.";
                activity.Status = ToolCallStatus.Failed;
                return (activity.ErrorMessage, false);
            }

            if (isWrite)
            {
                // The control shows the Allow and Deny card. OnToolExecutionChanged completes this wait.
                SetIndicator("Waiting for your approval");
                var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                waitingForApproval[call.CallId] = answer;
                activity.Status = ToolCallStatus.AwaitingApproval;
                using (ct.Register(() => answer.TrySetCanceled()))
                {
                    bool approved = await answer.Task;
                    waitingForApproval.Remove(call.CallId);
                    if (!approved)
                    {
                        return ("The user denied the booking. Nothing was booked.", false);
                    }
                }
            }
            else
            {
                activity.Status = ToolCallStatus.Running;
            }

            SetIndicator("Running tool");
            string result = isWrite
                ? scheduler.BookMeeting(ReadArg(call, "title"), ReadArg(call, "start"), int.Parse(ReadArg(call, "minutes")))
                : scheduler.CheckCalendar(ReadArg(call, "date"));
            activity.Result = result;
            activity.Status = ToolCallStatus.Succeeded;
            return (result, true);
        }


        private static string ReadArg(FunctionCallContent call, string name) =>
            call.Arguments != null && call.Arguments.TryGetValue(name, out var value) ? value?.ToString() ?? string.Empty : string.Empty;

        private void SetIndicator(string text)
        {
            IndicatorText = text;
        }

        private void RaisePropertyChanged([CallerMemberName] string name = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        public sealed class PlanReply
        {
            public List<string> Steps { get; set; } = new List<string>();
        }
    }



}
