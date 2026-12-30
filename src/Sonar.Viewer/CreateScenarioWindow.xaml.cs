using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Sonar.Core;

namespace Sonar.Viewer;

/// <summary>Draws up a scenario by hand: the submarine first, then the ship. The plot follows every change.</summary>
public partial class CreateScenarioWindow : Window
{
    /// <summary>One vessel's entries, kept as typed so that going back and forth loses nothing.</summary>
    private sealed class Entry(string heading, string speed)
    {
        public string Heading = heading, Speed = speed;
        public readonly List<Change> Changes = [];
    }

    private sealed record ChangeRow(Change Change, string Text)
    {
        public string RemoveName => $"Remove: {Text}";
    }

    private readonly string _id;
    private readonly Entry _submarine = new("45", "6"), _ship = new("90", "12");
    private bool _onShip, _ready;

    public CreateScenarioWindow(string id)
    {
        _id = id;
        InitializeComponent();
        Plot.ShowBearings = false;
        Kind_Changed(this, null);
        _ready = true;
        ShowStep(false);
    }

    /// <summary>The finished scenario, once the dialog has been accepted.</summary>
    public Scenario? Scenario { get; private set; }

    private Entry Current => _onShip ? _ship : _submarine;

    // ---- Steps ----

    private void ShowStep(bool ship)
    {
        _ready = false;
        _onShip = ship;
        StepTitle.Text = ship ? "Step 2 of 2: the ship" : "Step 1 of 2: your submarine";
        StepHint.Text = ship ? "Place the ship, then say how it moves. The tracker never sees any of this, only the bearings."
            : $"After each turn your sonar needs {ScenarioGenerator.SettlingSeconds / 60} minutes to settle before it hears anything.";
        SubmarineStart.Visibility = ship ? Visibility.Collapsed : Visibility.Visible;
        ShipPlace.Visibility = BackButton.Visibility = ship ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = ship ? "Track it" : "Next: the ship";
        HeadingBox.Text = Current.Heading;
        SpeedBox.Text = Current.Speed;
        AddProblem.Text = StartBox.Text = NewHeadingBox.Text = NewSpeedBox.Text = "";
        _ready = true;
        Update();
    }

    private void Back_Click(object sender, RoutedEventArgs e) => ShowStep(false);
    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Next_Click(object sender, RoutedEventArgs e)
    {
        if (!_onShip) { ShowStep(true); return; }
        try
        {
            double sigma = double.Parse((string)((ComboBoxItem)SigmaBox.SelectedItem).Tag, CultureInfo.InvariantCulture);
            Scenario = CustomScenario.Create(_id, Draft(_submarine), Draft(_ship), Distance(), Bearing(), Duration(), sigma, Random.Shared.Next());
            DialogResult = true;
        }
        catch (Exception x) when (x is FormatException or ArgumentException or InvalidOperationException) { ProblemText.Text = x.Message; }
    }

    // ---- Checking and drawing ----

    private void Input_Changed(object sender, TextChangedEventArgs e)
    {
        if (!_ready) return;
        Current.Heading = HeadingBox.Text;
        Current.Speed = SpeedBox.Text;
        Update();
    }

    /// <summary>Checks everything entered so far, and draws it if it makes sense. Otherwise the last good drawing stays.</summary>
    private void Update()
    {
        ChangeList.ItemsSource = Rows();
        NoChanges.Visibility = Current.Changes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        string? problem;
        string warnings = "";
        try
        {
            int duration = Duration();
            VesselDraft submarine = Draft(_submarine);
            problem = CustomScenario.Problem(submarine, duration, false);
            VesselPlan? ship = null;
            if (problem is null && _onShip)
            {
                VesselDraft draft = Draft(_ship);
                double distance = Distance(), bearing = Bearing();
                problem = CustomScenario.Problem(draft, duration, true);
                if (problem is null)
                {
                    ship = CustomScenario.ShipPlan(draft, distance, bearing); // worth seeing even if the vessels would collide
                    problem = CustomScenario.Problem(submarine, draft, distance, bearing, duration);
                    warnings = string.Join("\n", CustomScenario.ShipWarnings(draft));
                }
            }
            if (!_onShip ? problem is null : ship is not null) Plot.Show(new Scene(CustomScenario.Plan(submarine), ship, duration), null, duration);
        }
        catch (FormatException x) { problem = x.Message; }
        ProblemText.Text = problem ?? (warnings == "" ? "" : warnings + "\nYou can still go ahead, but the tracker assumes ships can't do this, so it may do worse.");
        NextButton.IsEnabled = problem is null;
    }

    private List<ChangeRow> Rows() => Current.Changes.OrderBy(c => c.Start).Select(c => new ChangeRow(c,
        $"{CustomScenario.Clock(c.Start)} to {CustomScenario.Clock(c.End)}: " + string.Join(" and ", new[]
        {
            c.NewHeading is { } h ? $"turn {(c.Side == TurnSide.Shortest ? "" : c.Side.ToString().ToLowerInvariant() + " ")}to {h:000}°" : null,
            c.NewKnots is { } k ? $"go to {k:0.#} knots" : null,
        }.OfType<string>()))).ToList();

    // ---- Changes ----

    private void Kind_Changed(object sender, SelectionChangedEventArgs? e)
    {
        if (TurnFields is null || SpeedFields is null) return; // still loading
        TurnFields.Visibility = KindBox.SelectedIndex != 1 ? Visibility.Visible : Visibility.Collapsed;
        SpeedFields.Visibility = KindBox.SelectedIndex != 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var change = new Change(Time(StartBox, "when it starts"), Time(LengthBox, "how long it takes"),
                KindBox.SelectedIndex != 1 ? Heading(NewHeadingBox.Text, "the new heading") : null,
                KindBox.SelectedIndex != 0 ? Number(NewSpeedBox.Text, "the new speed") : null, (TurnSide)SideBox.SelectedIndex);
            VesselDraft with = Draft(Current) with { Changes = [.. Current.Changes, change] };
            if (CustomScenario.Problem(with, Duration(), _onShip) is { } problem) { AddProblem.Text = problem; return; }
            Current.Changes.Add(change);
            AddProblem.Text = StartBox.Text = NewHeadingBox.Text = NewSpeedBox.Text = "";
            Update();
        }
        catch (FormatException x) { AddProblem.Text = x.Message; }
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        Current.Changes.Remove((Change)((Button)sender).Tag);
        AddProblem.Text = "";
        Update();
    }

    // ---- Reading the boxes. Each throws a FormatException saying what to correct. ----

    private int Duration() => (int)Math.Round(60 * Math.Clamp(Number(DurationBox.Text, "the total tracking time"), 0, 10_000));
    private double Distance() => 1000 * Number(DistanceBox.Text, "the distance");
    private double Bearing() => Heading(BearingBox.Text, "the ship's direction");

    private static VesselDraft Draft(Entry entry) =>
        new(Heading(entry.Heading, "the initial heading"), Number(entry.Speed, "the initial speed"), entry.Changes);

    private static double Number(string text, string what) =>
        double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out double value) && double.IsFinite(value)
            ? value : throw new FormatException($"Enter {what} as a number.");

    private static double Heading(string text, string what) =>
        Number(text, what) is >= 0 and <= 360 and var value ? Units.Wrap360(value) : throw new FormatException($"Enter {what} from 0 to 360 degrees.");

    /// <summary>Whole seconds, from minutes such as 12.5 or minutes and seconds such as 12:30.</summary>
    private static int Time(TextBox box, string what)
    {
        string[] parts = box.Text.Split(':');
        double minutes = Number(parts[0], what), seconds = parts.Length > 1 ? Number(parts[1], what) : 0;
        if (parts.Length > 2 || minutes is < 0 or > 10_000 || seconds is < 0 or >= 60) throw new FormatException($"Enter {what} in minutes, such as 12.5 or 12:30.");
        return (int)Math.Round(60 * minutes + seconds);
    }
}
