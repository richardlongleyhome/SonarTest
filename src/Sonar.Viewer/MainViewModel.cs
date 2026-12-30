using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows.Data;
using Sonar.Core;
using Sonar.Core.Tracking;

namespace Sonar.Viewer;

/// <summary>The scenario list, its filters, and the long-running jobs (generate, analyse, retune).</summary>
public sealed class MainViewModel : Observable
{
    private readonly Workspace _files = new();
    private readonly ScenarioLibrary _library;
    private readonly ObservableCollection<ScenarioRow> _rows = [];
    private CancellationTokenSource? _job;
    private string _status = "", _searchText = "", _sort = SortNumber;
    private string? _matchGroup;
    private double _progress;
    private Choice _ship = Labels.ShipMovements[0], _submarine = Labels.SubmarineMovements[0], _positionConfidence = Labels.Confidences[0],
        _trackConfidence = Labels.Confidences[0], _position = Labels.Positions[0], _outcome = Labels.Outcomes[0], _solvability = Labels.Solvabilities[0], _bearingError = Labels.BearingErrors[0], _purpose = Labels.Purposes[0],
        _direction = Labels.Directions[0];

    private const string SortNumber = "Number", SortWorst = "Largest track error first", SortBest = "Smallest track error first",
        SortPosition = "Surest of position first", SortTrack = "Surest of track first";

    public MainViewModel()
    {
        _library = new ScenarioLibrary(_files.Scenarios);
        View = (ListCollectionView)CollectionViewSource.GetDefaultView(_rows);
        View.Filter = o => o is ScenarioRow row && Filter.Matches(row.Scenario, row.Result);
    }

    public ListCollectionView View { get; }
    public TrackerSettings Settings { get; private set; } = new();
    public IReadOnlyList<string> Sorts { get; } = [SortNumber, SortPosition, SortTrack, SortWorst, SortBest];

    public Choice Ship { get => _ship; set => SetFilter(ref _ship, value); }
    public Choice Submarine { get => _submarine; set => SetFilter(ref _submarine, value); }
    public Choice PositionConfidence { get => _positionConfidence; set => SetFilter(ref _positionConfidence, value); }
    public Choice TrackConfidence { get => _trackConfidence; set => SetFilter(ref _trackConfidence, value); }
    public Choice PositionChoice { get => _position; set => SetFilter(ref _position, value); }
    public Choice Direction { get => _direction; set => SetFilter(ref _direction, value); }
    public Choice OutcomeChoice { get => _outcome; set => SetFilter(ref _outcome, value); }
    public Choice SolvabilityChoice { get => _solvability; set => SetFilter(ref _solvability, value); }
    public Choice BearingError { get => _bearingError; set => SetFilter(ref _bearingError, value); }
    public Choice PurposeChoice { get => _purpose; set => SetFilter(ref _purpose, value); }
    public string SearchText { get => _searchText; set { if (Set(ref _searchText, value)) RefreshList(); } }
    public string Sort { get => _sort; set { if (Set(ref _sort, value)) ApplySort(); } }

    /// <summary>When set, only scenarios with this ship track are listed.</summary>
    public string? MatchGroup
    {
        get => _matchGroup;
        set
        {
            if (value is not null) ResetFilters(); // so that every submarine movement shows
            _matchGroup = value;
            Notify(null);
            RefreshList();
        }
    }

    public string Status { get => _status; private set => Set(ref _status, value); }
    public double Progress { get => _progress; private set => Set(ref _progress, value); }
    public bool IsBusy => _job is not null;
    public bool IsIdle => !IsBusy;
    /// <summary>A scenario the user has just made and has not yet chosen to keep.</summary>
    public ScenarioRow? Pending { get; private set; }
    public bool HasPending => Pending is not null;
    /// <summary>False if the saved set could not be read, so that it cannot be overwritten.</summary>
    public bool CanChangeSet => IsIdle && !HasPending && _library.CanSave;
    public string NextCustomId => CustomScenario.NextId(_rows.Select(r => r.Scenario));
    public bool CanAnalyse => IsIdle && _rows.Any(r => r.Result is null);
    public bool HasScenarios => _rows.Count > 0;

    /// <summary>For example "12 of 360 shown: 50% good positions, 67% good tracks".</summary>
    public string Shown
    {
        get
        {
            var analysed = View.Cast<ScenarioRow>().Where(r => r.Result is not null).ToList();
            string text = $"{View.Count} of {_rows.Count} shown";
            if (analysed.Count == 0) return text;
            return $"{text}: {Share(analysed.Select(r => r.Result!), r => r.Position.IsGood):0}% good positions, {Share(analysed.Select(r => r.Result!), r => r.IsTrackGood):0}% good tracks";
        }
    }

    private ResultFilter Filter => new()
    {
        ShipMovement = (string?)_ship.Value,
        SubmarineMovement = (string?)_submarine.Value,
        PositionConfidence = (ConfidenceLevel?)_positionConfidence.Value,
        TrackConfidence = (ConfidenceLevel?)_trackConfidence.Value,
        Position = (PositionResult?)_position.Value,
        Outcome = (Outcome?)_outcome.Value,
        Solvability = (Solvability?)_solvability.Value,
        BearingSigma = (double?)_bearingError.Value,
        DirectionCertain = (bool?)_direction.Value,
        Purpose = (Purpose?)_purpose.Value,
        MatchGroup = _matchGroup,
        Text = _searchText,
    };

    public void ClearFilters()
    {
        ResetFilters();
        Notify(null); // everything
        RefreshList();
    }

    private void ResetFilters()
    {
        _matchGroup = null;
        _direction = Labels.Directions[0];
        _ship = Labels.ShipMovements[0]; _submarine = Labels.SubmarineMovements[0];
        _positionConfidence = _trackConfidence = Labels.Confidences[0]; _position = Labels.Positions[0];
        _outcome = Labels.Outcomes[0]; _solvability = Labels.Solvabilities[0]; _bearingError = Labels.BearingErrors[0];
        _purpose = Labels.Purposes[0]; _searchText = "";
    }

    public async Task LoadAsync()
    {
        try
        {
            Settings = TrackerSettings.LoadOrDefault(_files.Settings);
            Status = "Loading scenarios...";
            var (scenarios, results) = await Task.Run(() =>
            {
                List<Scenario> s = _library.Load();
                return (s, ResultCache.Load(_files.Results, Settings, s));
            });
            Fill(scenarios, results);
            Notify(nameof(CanChangeSet));
            if (scenarios.Count == 0)
            {
                Status = "There are no scenarios yet. Choose New scenarios to create some.";
                return;
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            Status = $"A data file could not be read, so nothing will be saved over it. Restore a backup or move it away, then reopen the app. {e.Message}";
            return;
        }
        await AnalyseAsync();
    }

    /// <summary>Runs the tracker on every scenario that has no result yet.</summary>
    public Task AnalyseAsync()
    {
        List<ScenarioRow> waiting = _rows.Where(r => r.Result is null).ToList();
        if (waiting.Count == 0) { Status = Overall(); return Task.CompletedTask; }

        return RunJobAsync(async cancel =>
        {
            Dictionary<string, ScenarioRow> byId = waiting.ToDictionary(r => r.Scenario.Id);
            int done = 0;
            var progress = new Progress<Result>(r =>
            {
                byId[r.Scenario.Id].Result = r;
                Progress = 100.0 * ++done / waiting.Count;
                Status = $"Tracking scenario {done} of {waiting.Count}...";
                if (done % 40 == 0) RefreshList();
            });
            try
            {
                Result[] results = await Task.Run(() => Evaluator.Run(waiting.Select(r => r.Scenario).ToList(), Settings,
                    onResult: ((IProgress<Result>)progress).Report, cancel: cancel));
                foreach (Result r in results) byId[r.Scenario.Id].Result = r;
            }
            finally { SaveResults(); }
            return Overall();
        });
    }

    public async Task CreateScenariosAsync(int seed, int variations, bool replace)
    {
        bool created = await RunJobAsync(async cancel =>
        {
            Status = "Creating scenarios...";
            List<ScenarioRow> staying = _rows.Where(r => !replace || r.Scenario.Purpose == Purpose.Custom).ToList(); // hand-made ones cannot be generated again
            List<Scenario> existing = staying.Select(r => r.Scenario).ToList();
            List<Result> results = staying.Where(r => r.Result is not null).Select(r => r.Result!).ToList();
            List<Scenario> all = await Task.Run(() =>
            {
                List<Scenario> set = ScenarioGenerator.Extend(existing, seed, variations);
                cancel.ThrowIfCancellationRequested();
                _library.Save(set, _files.PreviousScenarios);
                return set;
            });
            Fill(all, results);
            return "Scenarios created.";
        });
        if (created) await AnalyseAsync();
    }

    /// <summary>Tracks a scenario the user has made and lists it, without saving it yet.</summary>
    public async Task<bool> TryOutAsync(Scenario scenario)
    {
        bool tracked = await RunJobAsync(async _ =>
        {
            Status = "Tracking your scenario...";
            Result result = await Task.Run(() => Evaluator.Evaluate(scenario, new Tracker(Settings)));
            Pending = new ScenarioRow(scenario) { Result = result };
            _rows.Add(Pending);
            ResetFilters(); // so that it shows
            return "Your scenario has been tracked. Choose whether to keep it.";
        });
        Notify(null);
        return tracked;
    }

    /// <summary>Saves the scenario just made. It stays pending if that fails.</summary>
    public async Task<bool> KeepPendingAsync()
    {
        if (Pending is null) return false;
        bool saved = await RunJobAsync(async _ =>
        {
            Status = "Saving...";
            List<Scenario> all = _rows.Select(r => r.Scenario).ToList();
            await Task.Run(() => _library.Save(all, _files.ScenariosBeforeKeep));
            string id = Pending.Scenario.Id;
            Pending = null;
            SaveResults();
            return $"{id} has been kept.";
        });
        Notify(null);
        return saved;
    }

    public void DiscardPending()
    {
        if (Pending is null || IsBusy) return;
        _rows.Remove(Pending);
        Pending = null;
        Status = "Your scenario was discarded.";
        Notify(null);
        RefreshList();
    }

    /// <param name="shouldKeep">Shown the average error on held-back scenarios before and after; decides whether to keep the change.</param>
    public async Task RetuneAsync(int minutes, Func<double, double, bool> shouldKeep)
    {
        bool kept = false;
        await RunJobAsync(async cancel =>
        {
            List<Scenario> training = _rows.Where(r => r.Scenario.Purpose == Purpose.Training).Select(r => r.Scenario).ToList();
            List<Scenario> heldOut = _rows.Where(r => r.Scenario.Purpose == Purpose.HeldOut).Select(r => r.Scenario).ToList();
            TrackerSettings before = Settings, after = before;
            int tried = 0, improvements = 0;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            IProgress<TuningStep> progress = new Progress<TuningStep>(step =>
            {
                Progress = Math.Min(100, 100 * clock.Elapsed.TotalMinutes / minutes);
                Status = $"Retuning: {tried} changes tried, {improvements} kept. Average training error {step.MeanError:0.0}% on the last try.";
            });
            var (oldError, newError) = await Task.Run(() =>
            {
                new Tuner(training, Random.Shared.Next()).Run(before, TimeSpan.FromMinutes(minutes), step =>
                {
                    File.AppendAllText(_files.TuningLog, JsonSerializer.Serialize(step) + Environment.NewLine);
                    tried++;
                    if (step.Accepted) { improvements++; after = step.Settings; }
                    progress.Report(step);
                }, cancel);
                return (AverageError(heldOut, before, cancel), AverageError(heldOut, after, cancel));
            });

            if (!shouldKeep(oldError, newError)) return "The new settings were discarded. " + Overall();
            if (File.Exists(_files.Settings)) File.Copy(_files.Settings, _files.PreviousSettings, overwrite: true);
            after.Save(_files.Settings);
            Settings = after;
            foreach (ScenarioRow row in _rows) row.Result = null;
            kept = true;
            return "New settings saved.";
        });
        if (kept) await AnalyseAsync();
    }

    public void Cancel() => _job?.Cancel();

    private static double AverageError(List<Scenario> scenarios, TrackerSettings settings, CancellationToken cancel) =>
        Evaluator.Run(scenarios, settings, diagnose: false, cancel: cancel).Average(r => Math.Min(r.TrackErrorPercent, Evaluator.ErrorCap));

    /// <summary>Runs one job at a time, reporting its closing message, a cancellation or a failure. Returns true if it finished.</summary>
    private async Task<bool> RunJobAsync(Func<CancellationToken, Task<string>> job)
    {
        if (_job is not null) return false;
        _job = new CancellationTokenSource();
        Progress = 0;
        NotifyBusy();
        try
        {
            Status = await job(_job.Token);
            return true;
        }
        catch (OperationCanceledException) { Status = "Stopped."; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException or AggregateException)
        {
            Status = $"That didn't work: {e.Message}";
        }
        finally
        {
            _job.Dispose();
            _job = null;
            Progress = 0;
            NotifyBusy();
            ApplySort();
        }
        return false;
    }

    private void Fill(List<Scenario> scenarios, List<Result> results)
    {
        Dictionary<string, Result> byId = results.ToDictionary(r => r.Scenario.Id);
        _rows.Clear();
        foreach (Scenario s in scenarios) _rows.Add(new ScenarioRow(s) { Result = byId.GetValueOrDefault(s.Id) });
        Notify(nameof(HasScenarios));
        Notify(nameof(Shown));
    }

    private void SaveResults()
    {
        try { ResultCache.Save(_files.Results, Settings, _rows.Where(r => r.Result is not null).Select(r => r.Result!)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // only costs a re-run next time
    }

    private string Overall()
    {
        List<Result> all = _rows.Where(r => r.Result is not null).Select(r => r.Result!).ToList();
        if (all.Count == 0) return "";
        return $"Good position at the end: {Share(all, r => r.Position.IsGood):0}% of {all.Count}. Good track throughout: {Share(all, r => r.IsTrackGood):0}%.";
    }

    private static double Share(IEnumerable<Result> results, Func<Result, bool> test) => 100 * results.Average(r => test(r) ? 1.0 : 0);

    private void SetFilter(ref Choice field, Choice? value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        if (value is not null && Set(ref field, value, name)) RefreshList();
    }

    private void ApplySort()
    {
        View.CustomSort = _sort switch
        {
            SortWorst => By(r => -r.TrackErrorPercent),
            SortBest => By(r => r.TrackErrorPercent),
            SortPosition => By(r => -r.Estimate.PositionConfidence),
            SortTrack => By(r => -r.Estimate.TrackConfidence),
            _ => null,
        };
        RefreshList();

        static Comparer<object> By(Func<Result, double> key)
        {
            double Value(object o) => ((ScenarioRow)o).Result is { } r ? key(r) : double.MaxValue; // not analysed: last
            return Comparer<object>.Create((a, b) => Value(a).CompareTo(Value(b)));
        }
    }

    private void RefreshList()
    {
        View.Refresh();
        Notify(nameof(Shown));
    }

    private void NotifyBusy()
    {
        Notify(nameof(IsBusy)); Notify(nameof(IsIdle)); Notify(nameof(CanAnalyse)); Notify(nameof(CanChangeSet));
    }
}
