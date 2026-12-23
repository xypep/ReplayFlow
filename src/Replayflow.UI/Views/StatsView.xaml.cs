using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Replayflow.Core;

namespace Replayflow.UI.Views;

/// <summary>Counted by the recorder; this view only asks for the numbers while it is visible.</summary>
public partial class StatsView : UserControl
{
    private static readonly Metric ClipCount = new("Clips", "Clips saved", d => d.Clips,
        value => value == 1 ? "1 clip" : $"{value:N0} clips");
    private static readonly Metric Time = new("Time", "Recorded time", d => d.RecordedSeconds, Format.Hours);
    private static readonly Metric Written = new("Written", "Written", d => d.WrittenBytes, value => Format.Size((long)value));

    private readonly IShell _shell;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(5) };
    private IReadOnlyList<PhysicalDrive> _drives = [];
    private IReadOnlyList<DayStats> _entries = [];
    private IReadOnlyList<DayStats> _days = []; // Entries of all drives added up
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
            _drives = PhysicalDrive.List();
            _refresh.Start();
            await LoadAsync();
        };
        Unloaded += (_, _) => _refresh.Stop();
    }

    /// <param name="Text">Formats a value including its unit.</param>
    private sealed record Metric(string Name, string Title, Func<DayStats, double> Value, Func<double, string> Text);

    private sealed record DriveRow(string Name, string Amount, double Share, string Detail, string Forecast);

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
        _entries = await _shell.Recorder.GetStatsAsync();
        _days = UsageHistory.MergeDrives(_entries);
        ShowDays();
    }

    private void ShowDays()
    {
        DateOnly day = Today;
        DayStats today = _days.LastOrDefault(d => d.Day == day) ?? new(day);

        Clips.Text = $"{_days.Sum(d => d.Clips):N0}";
        ClipsToday.Text = $"{today.Clips} today";
        Recorded.Text = Format.Hours(_days.Sum(d => d.RecordedSeconds));
        RecordedToday.Text = $"{Format.Hours(today.RecordedSeconds)} today";
        TotalWritten.Text = Format.Size(_days.Sum(d => d.WrittenBytes));
        WrittenToday.Text = $"{Format.Size(today.WrittenBytes)} today";

        IReadOnlyList<UsageBucket> buckets = UsageHistory.Bucket(_days, day, _range, _chartMetric.Value);
        Chart.Show(buckets);
        ChartStart.Text = FormatDay(buckets[0].First);
        ChartEnd.Text = "Today";
        Calendar.Show(_days, day, _calendarMetric.Value);
        ShowWear(day);
        ShowTexts();
    }

    private void ShowWear(DateOnly today)
    {
        DriveRow[] rows = [.. _entries.GroupBy(e => e.Drive ?? "")
            .OrderByDescending(g => g.Sum(e => e.WrittenBytes))
            .Select(g => CreateRow(g.Key, [.. g], today))];
        Drives.ItemsSource = rows;
        NoDrives.Visibility = rows.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        string hint = DriveModel.DescribeBetterBuffer(_shell.Settings.BufferFolder, _drives);
        BufferHint.Text = $"{hint} Change it in the settings under Folders.";
        BufferHint.Visibility = hint.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private DriveRow CreateRow(string id, IReadOnlyList<DayStats> days, DateOnly today)
    {
        PhysicalDrive? drive = _drives.FirstOrDefault(d => d.Id == id);
        string name = drive?.Name ?? (id.Length == 0 ? "Network or unknown drive" : "Drive that is not connected");
        string detail = $"Buffer {Format.Size(days.Sum(d => d.BufferBytes))}   |   Clips {Format.Size(days.Sum(d => d.ClipBytes))}" +
                        $"   |   Freed by trimming {Format.Size(days.Sum(d => d.FreedBytes))}";
        if (id.Length == 0 || drive is { IsHardDisk: true })
            return new(name, Format.Size(days.Sum(d => d.WrittenBytes)), 0, detail, "Writing wears out only SSDs.");

        DriveSetting setting = _shell.Settings.GetDrive(id);
        DriveWear wear = DriveWear.Calculate(setting, days, today);
        string estimated = setting.RatingTb == DriveSetting.DefaultRatingTb ? " (estimated)" : "";
        return new(name, $"{Format.Size(wear.WrittenBytes)} of {setting.RatingTb:N0} TB{estimated}",
            Math.Min(1, (double)wear.WrittenBytes / wear.RatingBytes), detail, DescribeForecast(wear));
    }

    private static string DescribeForecast(DriveWear wear)
    {
        if (wear.BytesPerYear is not { } perYear) return "Forecast after a week of use";
        if (perYear == 0) return "Not used in the last month";
        string pace = $"Replayflow writes about {Format.Size((long)perYear)} per year, {(perYear / wear.RatingBytes).ToString("0.0%", CultureInfo.InvariantCulture)} of the endurance. ";
        return pace + wear.YearsLeft switch
        {
            null => "Enter \"Already written\" in the settings to see how long that lasts.",
            > 100 => "That lasts over 100 years, other programs not included.",
            { } years => $"That lasts about {years:F0} more years, other programs not included.",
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
