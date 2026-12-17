using System;
using System.Collections.Generic;
using System.Linq;

namespace Agent_Activity
{
    /// <summary>
    /// A small in-memory calendar that the scheduler tools read and write. It stands in for a real calendar service,
    /// so the sample runs without one.
    /// </summary>
    public sealed class MeetingScheduler
    {
        private readonly List<Meeting> meetings = new List<Meeting>
        {
            new Meeting("Standup", new DateTime(2026, 1, 12, 9, 0, 0), 30),
            new Meeting("Design review", new DateTime(2026, 1, 12, 14, 0, 0), 60),
        };

        public IReadOnlyList<Meeting> Meetings => meetings;

        /// <summary>Returns the meetings that overlap the given day, as text the model can read.</summary>
        public string CheckCalendar(string date)
        {
            if (!DateTime.TryParse(date, out var day))
            {
                return "Invalid date. Use the format yyyy-MM-dd.";
            }

            var booked = meetings.Where(m => m.Start.Date == day.Date).OrderBy(m => m.Start).ToList();
            if (booked.Count == 0)
            {
                return $"No meetings on {day:yyyy-MM-dd}. The whole day is free.";
            }

            return string.Join("; ", booked.Select(m => $"{m.Start:HH:mm} to {m.Start.AddMinutes(m.Minutes):HH:mm} {m.Title}"));
        }

        /// <summary>Books a meeting. The sample calls this only after the user approves the call.</summary>
        public string BookMeeting(string title, string start, int minutes)
        {
            if (!DateTime.TryParse(start, out var startTime))
            {
                return "Invalid start time. Use the format yyyy-MM-dd HH:mm.";
            }

            var end = startTime.AddMinutes(minutes);
            if (meetings.Any(m => m.Start < end && startTime < m.Start.AddMinutes(m.Minutes)))
            {
                return $"Not booked: {startTime:HH:mm} overlaps another meeting.";
            }

            meetings.Add(new Meeting(title, startTime, minutes));
            return $"Booked \"{title}\" on {startTime:yyyy-MM-dd} from {startTime:HH:mm} to {end:HH:mm}.";
        }
    }

    public sealed class Meeting
    {
        public Meeting(string title, DateTime start, int minutes)
        {
            Title = title;
            Start = start;
            Minutes = minutes;
        }

        public string Title { get; }

        public DateTime Start { get; }

        public int Minutes { get; }
    }
}



