using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Sonar.Core;
using Sonar.Core.Tracking;

namespace Sonar.Viewer;

public partial class MainWindow : Window
{
    private static readonly TimeSpan PauseBetweenScenarios = TimeSpan.FromSeconds(2);

    private readonly MainViewModel _model = new();
    private readonly Stopwatch _frame = new();
    private Scene? _scene;
    private ScenarioRow? _row;
    private EstimatedTrack? _final;
    private EstimatedTrack[] _live = [];
    private CancellationTokenSource? _liveJob;
    private bool _playing;
    private TimeSpan _finishedFor;
    private ScenarioRow? _beforePending;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _model;
        Loaded += async (_, _) =>
        {
            await _model.LoadAsync();
            if (List.SelectedItem is null && List.Items.Count > 0) List.SelectedIndex = 0;
        };
        // The list fills before tracking finishes, so choose something to look at straight away.
        _model.PropertyChanged += (_, e) =>
        {
            UpdateSameShipButton();
            if (e.PropertyName == nameof(MainViewModel.HasScenarios) && List.SelectedItem is null && List.Items.Count > 0) List.SelectedIndex = 0;
        };
        Closed += (_, _) => { _model.Cancel(); _liveJob?.Cancel(); };
        Closing += Window_Closing;
        PreviewKeyDown += Window_PreviewKeyDown;
    }

    // ---- Choosing a scenario ----

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // Filtering out the current scenario leaves it on screen until another is chosen.
        if (List.SelectedItem is not ScenarioRow row || row == _row) return;
        if (_row is not null) _row.PropertyChanged -= Row_PropertyChanged;
        _row = row;
        _row.PropertyChanged += Row_PropertyChanged;
        List.ScrollIntoView(row);

        _scene = new Scene(row.Scenario);
        TitleText.Text = $"{row.Scenario.Id}: {row.Name}";
        UpdateSameShipButton();
        LoadEstimates();
        TimeSlider.Maximum = row.Scenario.DurationSeconds;
        TimeSlider.Value = _playing ? 0 : row.Scenario.DurationSeconds;
        _finishedFor = TimeSpan.Zero;
        Redraw();
    }

    private void Row_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ScenarioRow.Result)) { LoadEstimates(); Redraw(); }
    }

    /// <summary>Shows the final estimate at once, then works out in the background what was believed along the way.</summary>
    private async void LoadEstimates()
    {
        _liveJob?.Cancel();
        _live = [];
        Scenario scenario = _row!.Scenario;
        Result? result = _row.Result;
        _final = result is null ? null : new EstimatedTrack(result.Estimate, scenario.DurationSeconds, scenario.DurationSeconds);
        _scene!.FitTo(_final);
        ShowResult(result);
        if (result is null) return;

        var job = _liveJob = new CancellationTokenSource();
        TrackerSettings settings = _model.Settings;
        try
        {
            EstimatedTrack[] live = await Task.Run(() => LiveEstimates.Run(scenario, settings, job.Token)
                .Select(e => new EstimatedTrack(e.Estimate, e.Time, scenario.DurationSeconds)).ToArray());
            if (_liveJob != job) return;
            _live = live;
            Redraw();
        }
        catch (OperationCanceledException) { } // another scenario was chosen
    }

    private void Move(int step)
    {
        if (List.Items.Count == 0) return;
        int index = List.SelectedIndex < 0 ? 0 : (List.SelectedIndex + step + List.Items.Count) % List.Items.Count;
        List.SelectedIndex = index;
    }

    // ---- Playback ----

    private void SetPlaying(bool playing)
    {
        if (_scene is null || playing == _playing) return;
        _playing = playing;
        PlayButton.Content = playing ? "Pause" : "Play";
        if (playing)
        {
            if (TimeSlider.Value >= TimeSlider.Maximum) TimeSlider.Value = 0;
            _finishedFor = TimeSpan.Zero;
            _frame.Restart();
            CompositionTarget.Rendering += NextFrame;
        }
        else CompositionTarget.Rendering -= NextFrame;
    }

    private void NextFrame(object? sender, EventArgs e)
    {
        TimeSpan elapsed = _frame.Elapsed;
        _frame.Restart();
        if (TimeSlider.Value < TimeSlider.Maximum)
        {
            double speed = double.Parse((string)((ComboBoxItem)SpeedBox.SelectedItem).Tag);
            TimeSlider.Value += elapsed.TotalSeconds * speed;
            return;
        }
        if (CycleBox.IsChecked != true || List.Items.Count < 2) { SetPlaying(false); return; }
        _finishedFor += elapsed;
        if (_finishedFor >= PauseBetweenScenarios) Move(1);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Space plays or pauses, except where it already has a meaning.
        if (e.Key != Key.Space || Keyboard.FocusedElement is ButtonBase or TextBoxBase or ComboBox or ComboBoxItem) return;
        SetPlaying(!_playing);
        e.Handled = true;
    }

    // ---- Drawing ----

    private void Redraw()
    {
        if (_scene is null) return;
        double time = TimeSlider.Value;
        EstimatedTrack? estimate = CurrentEstimate(time);
        Radar.ShowActual = ActualBox.IsChecked == true;
        Radar.ShowBearings = BearingBox.IsChecked == true;
        Radar.FollowSubmarine = FollowBox.IsChecked == true;
        Radar.Show(_scene, estimate, time);
        ShowReadings(estimate, (int)time);
    }

    private EstimatedTrack? CurrentEstimate(double time) =>
        LiveBox.IsChecked == true && _live.Length > 0 ? _live.LastOrDefault(e => e.Time <= time) : _final;

    private void ShowReadings(EstimatedTrack? estimate, int t)
    {
        ClockText.Text = $"{Clock(t)} / {Clock(_scene!.Scenario!.DurationSeconds)}";
        VesselState sub = _scene.Submarine[t], ship = _scene.Ship[t];
        double range = Units.Distance(sub.X, sub.Y, ship.X, ship.Y);
        bool showReal = ActualBox.IsChecked == true;
        RealRange.Text = showReal ? Km(range) : "hidden";
        RealCourse.Text = showReal ? $"{ship.Heading:000}°" : "hidden";
        RealSpeed.Text = showReal ? Knots(ship.Speed) : "hidden";
        RealAverage.Text = showReal ? Average(_scene.ShipSailed, t) : "hidden";
        RealSailed.Text = showReal ? Km(_scene.ShipSailed[t]) : "hidden";

        if (estimate is null)
        {
            GuessRange.Text = GuessCourse.Text = GuessSpeed.Text = GuessAverage.Text = GuessSailed.Text = "-";
            GapText.Text = DirectionText.Text = "";
            BeliefText.Text = _final is null ? "Not tracked yet." : "Waiting for enough bearings.";
            return;
        }
        int from = Math.Max(0, t - 1);
        double x = estimate.X[t], y = estimate.Y[t], x0 = estimate.X[from], y0 = estimate.Y[from];
        if (t == 0) { x0 = x; y0 = y; x = estimate.X[1]; y = estimate.Y[1]; }
        GuessCourse.Text = $"{Units.Bearing(x0, y0, x, y):000}°";
        GuessSpeed.Text = Knots(Units.Distance(x0, y0, x, y));
        GuessAverage.Text = Average(estimate.Distance, t);
        GuessSailed.Text = Km(estimate.Distance[t]);
        double guess = Units.Distance(sub.X, sub.Y, estimate.X[t], estimate.Y[t]);
        GuessRange.Text = Km(guess);
        double gap = Units.Distance(ship.X, ship.Y, estimate.X[t], estimate.Y[t]);
        GapText.Text = showReal ? $"The estimate is {Km(gap)} out, {100 * gap / range:0}% of the range." : "";
        TrackEstimate e = estimate.Estimate;
        DirectionText.Text = DescribeDirection(e);
        double ratio = guess / e.FinalRange;
        BeliefText.Text = $"The tracker thinks the range is {Km(e.RangeLow * ratio)} to {Km(e.RangeHigh * ratio)}, using bearings up to {Clock(estimate.Time)}. "
            + $"With those it is {100 * e.PositionConfidence:0}% sure of the position then, and {100 * e.TrackConfidence:0}% sure of the track."
            + (_scene.Scenario!.CanHear(t) ? "" : " The sonar is settling after a turn, so there are no new bearings.");
    }

    /// <summary>Empty when the tracker is sure which way the ship is heading.</summary>
    private static string DescribeDirection(TrackEstimate e) =>
        e.IsDirectionCertain ? ""
        : e.RivalCourse is { } rival ? $"Not sure of the direction: it could also be heading about {rival:000}°."
        : "Not sure of the direction.";

    private void ShowResult(Result? r)
    {
        if (r is null) { ResultText.Text = "Not tracked yet."; return; }
        ResultText.Text =
            $"Position: {(r.Position.IsGood ? "good" : "poor")}, {100 * r.Estimate.PositionConfidence:0}% confident\n" +
            $"   Range {r.Position.RangePercent:0}% out{Miss(r.Position.IsRangeGood, $"{Success.RangePercent:0}%")}\n" +
            $"   Course {r.Position.CourseDegrees:0}° out{Miss(r.Position.IsCourseGood, $"{Success.CourseDegrees:0}°")}\n" +
            $"   Speed {r.Position.SpeedPercent:0}% out{Miss(r.Position.IsSpeedGood, $"{Success.SpeedPercent:0}%")}\n" +
            $"Track: {(r.IsTrackGood ? "good" : "poor")}, {100 * r.Estimate.TrackConfidence:0}% confident\n" +
            $"   Average {r.TrackErrorPercent:0}% of range out{Miss(r.IsTrackGood, $"{Success.TrackPercent:0}%")}\n" +
            (r.Outcome == Outcome.Good ? "" : $"   {Labels.Of(r.Outcome)["Poor: ".Length..]}\n") +
            $"Sure of direction: {(r.Estimate.IsDirectionCertain ? "yes" : "no")} ({100 * r.Estimate.CourseConfidence:0}%)\n" +
            $"Real range in its interval: {(r.RangeInsideInterval ? "yes" : "no")}\n" +
            $"Geometry: {Labels.Of(r.Scenario.Solvability).ToLowerInvariant()}, best possible error {r.Scenario.BestCaseRangeErrorPercent:0.0}%\n" +
            $"Ship manoeuvres: {r.Scenario.Ship.Orders.Count} real, {r.Estimate.Motion.Manoeuvres.Count} estimated\n" +
            $"Used for: {Labels.Of(r.Scenario.Purpose).ToLowerInvariant()}";
    }

    private static string Miss(bool good, string limit) => good ? "" : $" (limit {limit})";

    private static string Average(double[] sailed, int t) => t == 0 ? "-" : Knots(sailed[t] / t);
    private static string Clock(int seconds) => $"{seconds / 60}:{seconds % 60:00}";
    private static string Km(double metres) => $"{metres / 1000:0.0} km";
    private static string Knots(double ms) => $"{Units.MsToKnots(ms):0.0} kn";

    // ---- Controls ----

    private void Time_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => Redraw();
    private void Option_Click(object sender, RoutedEventArgs e) => Redraw();
    private void Play_Click(object sender, RoutedEventArgs e) => SetPlaying(!_playing);
    private void Previous_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Move(1);
    private void ClearFilters_Click(object sender, RoutedEventArgs e) => _model.ClearFilters();
    private void Stop_Click(object sender, RoutedEventArgs e) => _model.Cancel();
    private async void Analyse_Click(object sender, RoutedEventArgs e) => await _model.AnalyseAsync();

    /// <summary>Switches between this ship's matched scenarios and the whole list.</summary>
    private void SameShip_Click(object sender, RoutedEventArgs e) =>
        _model.MatchGroup = _model.MatchGroup is null ? _row?.Scenario.MatchGroup : null;

    private void UpdateSameShipButton()
    {
        bool comparing = _model.MatchGroup is not null;
        SameShipButton.Content = comparing ? "Back to all scenarios" : "Compare submarine moves";
        SameShipButton.Visibility = comparing || _row?.Scenario.MatchGroup is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        SetPlaying(false);
        TimeSlider.Value = TimeSlider.Maximum;
    }

    private async void CreateOwn_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new CreateScenarioWindow(_model.NextCustomId) { Owner = this };
        if (dialog.ShowDialog() != true || !await _model.TryOutAsync(dialog.Scenario!)) return;
        _beforePending = _row;
        List.SelectedItem = _model.Pending;
    }

    private async void Keep_Click(object sender, RoutedEventArgs e) => await _model.KeepPendingAsync();

    private void Discard_Click(object sender, RoutedEventArgs e)
    {
        bool showing = _row == _model.Pending;
        _model.DiscardPending();
        if (!showing) return;
        if (_beforePending is not null && List.Items.Contains(_beforePending)) List.SelectedItem = _beforePending;
        else if (List.Items.Count > 0) List.SelectedIndex = 0;
        else ShowNothing();
    }

    private void ShowNothing()
    {
        SetPlaying(false);
        _liveJob?.Cancel();
        _row = null; _scene = null; _final = null; _live = [];
        TitleText.Text = "Choose a scenario";
        ResultText.Text = "";
        Radar.Show(null, null, 0);
    }

    /// <summary>Closing with an undecided scenario would lose it, so ask.</summary>
    private async void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (!_model.HasPending) return;
        MessageBoxResult answer = MessageBox.Show(this, "Keep the scenario you made?", "Sonar simulation", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.No) return;
        e.Cancel = true;
        if (answer == MessageBoxResult.Yes && await _model.KeepPendingAsync()) Close();
    }

    private async void NewScenarios_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new NewScenariosWindow(_model.HasScenarios) { Owner = this };
        if (dialog.ShowDialog() == true) await _model.CreateScenariosAsync(dialog.Seed, dialog.Variations, dialog.Replace);
    }

    private async void Retune_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new RetuneWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;
        await _model.RetuneAsync(dialog.Minutes, (before, after) => MessageBox.Show(this,
            $"Average error on the held-back scenarios:\n\nCurrent settings: {before:0.0}%\nNew settings: {after:0.0}%\n\n" +
            (after < before - .3 ? "The new settings look better." : after > before + .3 ? "The new settings look worse." : "There is no real difference.") +
            "\n\nKeep the new settings?",
            "Retuning finished", MessageBoxButton.YesNo, MessageBoxImage.Question,
            after < before ? MessageBoxResult.Yes : MessageBoxResult.No) == MessageBoxResult.Yes);
    }
}
