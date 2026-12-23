using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ReplayClip.Core;

namespace ReplayClip.UI.Views;

/// <summary>Counted by the recorder; this view only asks for the numbers while it is visible.</summary>
public partial class StatsView : UserControl
{
    private const long BytesPerTerabyte = 1_000_000_000_000;

    private static readonly Metric ClipCount = new("Clips", "Clips saved", d => d.Clips,
        value => value == 1 ? "1 clip" : $"{value:N0} clips");
    private static readonly Metric Time = new("Time", "Recorded time", d => d.RecordedSeconds, Format.Hours);
    private static readonly Metric Written = new("Written", "Written", d => d.WrittenBytes, value => Format.Size((long)value));

    private readonly IShell _shell;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<DayStats> _days = [];
    private Metric _chartMetric = ClipCount;
    private Metric _calendarMetric = Time;
    private int? _range = 30;

    public StatsView(IShell shell)
    {
        InitializeComponent();
        _shell = shell;
        AddChoices(ChartMetrics, [ClipCount, Time, Written], m => m.Name, _chartMetric, m => _chartMetric = m);
        AddChoices(CalendarMetrics, [Time, ClipCount], m => m.Name, _calendarMetric, m => _calendarMetric = m);
        AddChoices<int?>(Ranges, [7, 30, 90, null], r => r is null ? "All" : $"{r}d", _range, r => _range = r);
        Chart.HoverChanged += _ => ShowTexts();
        Calendar.HoverChanged += _ => ShowTexts();

        _refresh.Tick += async (_, _) =>
        {
            if (Window.GetWindow(this) is { WindowState: not WindowState.Minimized }) await LoadAsync();
        };
        Loaded += async (_, _) =>
        {
            _refresh.Start();
            await LoadAsync();
        };
        Unloaded += (_, _) => _refresh.Stop();
    }

    /// <param name="Text">Formats a value including its unit.</param>
    private sealed record Metric(string Name, string Title, Func<DayStats, double> Value, Func<double, string> Text);

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    private void AddChoices<T>(Panel panel, T[] choices, Func<T, string> name, T selected, Action<T> select)
    {
        foreach (T choice in choices)
        {
            var button = new RadioButton
            {
                Content = name(choice),
                Style = (Style)FindResource("Segment"),
                IsChecked = Equals(choice, selected),
            };
            button.Checked += (_, _) =>
            {
                select(choice);
                ShowDays();
            };
            panel.Children.Add(button);
        }
    }

    private async Task LoadAsync()
    {
        _days = await _shell.Recorder.GetStatsAsync();
        ShowDays();
    }

    private void ShowDays()
    {
        DateOnly day = Today;
        DayStats today = _days.LastOrDefault(d => d.Day == day) ?? new(day);
        long written = _days.Sum(d => d.WrittenBytes);

        Clips.Text = $"{_days.Sum(d => d.Clips):N0}";
        ClipsToday.Text = $"{today.Clips} today";
        Recorded.Text = Format.Hours(_days.Sum(d => d.RecordedSeconds));
        RecordedToday.Text = $"{Format.Hours(today.RecordedSeconds)} today";
        TotalWritten.Text = Format.Size(written);
        WrittenToday.Text = $"{Format.Size(today.WrittenBytes)} today";

        IReadOnlyList<UsageBucket> buckets = UsageHistory.Bucket(_days, day, _range, _chartMetric.Value);
        Chart.Show(buckets);
        ChartStart.Text = FormatDay(buckets[0].First);
        ChartEnd.Text = "Today";
        Calendar.Show(_days, day, _calendarMetric.Value);
        ShowWear(written, day);
        ShowTexts();
    }

    private void ShowWear(long written, DateOnly today)
    {
        long rating = _shell.Settings.SsdRatingTb * BytesPerTerabyte;
        WearBar.Value = Math.Min(1, (double)written / rating);
        WearText.Text = $"{Format.Size(written)} of {_shell.Settings.SsdRatingTb:N0} TB";
        WearDetail.Text = $"Buffer {Format.Size(_days.Sum(d => d.BufferBytes))}   |   Clips {Format.Size(_days.Sum(d => d.ClipBytes))}" +
                          $"   |   Freed by trimming {Format.Size(_days.Sum(d => d.FreedBytes))}";
        WearForecast.Text = UsageHistory.YearsUntil(rating, _days, today) switch
        {
            null => "Forecast after a week of use",
            > 100 => "Over 100 years left at this pace",
            { } years => $"About {years:F0} years left at this pace",
        };
    }

    /// <summary>Titles, or the values under the mouse.</summary>
    private void ShowTexts()
    {
        ChartText.Text = Describe(Chart.Hovered, _chartMetric);
        CalendarText.Text = Describe(Calendar.Hovered, _calendarMetric);
    }

    private static string Describe(UsageBucket? hovered, Metric metric)
    {
        if (hovered is null) return metric.Title;
        string days = hovered.First == hovered.Last
            ? FormatDay(hovered.First)
            : $"{FormatDay(hovered.First)} - {FormatDay(hovered.Last)}";
        return $"{days}: {metric.Text(hovered.Value)}";
    }

    // The interface is English, whatever the language of Windows.
    private static string FormatDay(DateOnly day) => day.ToString("d MMM yyyy", CultureInfo.InvariantCulture);
}
