using System.Diagnostics;
using Sonar.Core;
using Sonar.Core.Tracking;

const string Usage = """
    Usage:
      generate [--seed N] [--variations N] [--file PATH] [--append | --replace]
      summary  [--file PATH]
      evaluate [--file PATH] [--settings PATH] [--on training|heldout|all] [--straight] [--details] [--csv PATH]

      matched  [--seed N] [--variations N] [--settling SECONDS] [--settings PATH] [--file PATH [--append]] [--csv PATH]
      tune     [--file PATH] [--settings PATH] [--minutes N] [--seed N]

    matched runs the same ship tracks with and without submarine turns; --file also saves them, --variations is
    the number of tracks per ship movement.
    tune improves the settings file using training scenarios only, and logs what it tried.
    generate makes a new scenario set. If the file already exists, choose --append or --replace.
    The default file is data/scenarios.json, the default seed 1, and the default variations 3.
    """;

try
{
    string command = args.FirstOrDefault() ?? "";
    string file = "data/scenarios.json";
    int seed = 1, variations = 3, minutes = 5, settling = ScenarioGenerator.SettlingSeconds;
    bool append = false, replace = false, straight = false, details = false;
    string settingsFile = "data/settings.json", on = "training", csv = "";
    for (int i = 1; i < args.Length; i++)
    {
        switch (args[i])
        {
            case "--seed": seed = Number(ref i, 0); break;
            case "--variations": variations = Number(ref i, 1); break;
            case "--file": file = Value(ref i); break;
            case "--append": append = true; break;
            case "--replace": replace = true; break;
            case "--settling": settling = Number(ref i, 0); break;
            case "--minutes": minutes = Number(ref i, 1); break;
            case "--straight": straight = true; break;
            case "--csv": csv = Value(ref i); break;
            case "--details": details = true; break;
            case "--settings": settingsFile = Value(ref i); break;
            case "--on": on = Value(ref i).ToLowerInvariant(); break;
            default: throw new ArgumentException($"Unknown option {args[i]}");
        }
    }

    switch (command)
    {
        case "generate":
            if (append && replace) throw new ArgumentException("Choose either --append or --replace, not both.");
            if (File.Exists(file) && !append && !replace)
                throw new ArgumentException($"{file} already exists. Add --append or --replace.");
            List<Scenario> all = File.Exists(file) ? ScenarioStore.Load(file) : [];
            if (!append) all.RemoveAll(s => s.Purpose != Purpose.Custom); // hand-made ones cannot be generated again
            all = ScenarioGenerator.Extend(all, seed, variations);
            ScenarioStore.Save(file, all);
            Console.WriteLine($"Saved {all.Count} scenarios to {Path.GetFullPath(file)}");
            Summarise(all);
            return 0;
        case "summary":
            Summarise(ScenarioStore.Load(file));
            return 0;
        case "evaluate":
            TrackerSettings settings = TrackerSettings.LoadOrDefault(settingsFile);
            if (straight) settings = settings with { MaxManoeuvres = 0 };
            var clock = Stopwatch.StartNew();
            Result[] results = Evaluator.Run(Select(ScenarioStore.Load(file), on), settings);
            Console.WriteLine($"{results.Length} {on} scenarios in {clock.Elapsed.TotalSeconds:0.0} s");
            Report.Print(results, details);
            if (csv != "") Report.WriteCsv(csv, results);
            return 0;
        case "matched":
            List<Scenario> matched = ScenarioGenerator.GenerateMatched(seed, variations, ["steady", "starboard", "lead-lag", "dogleg", "zigzag"], settling);
            if (args.Contains("--file"))
            {
                if (File.Exists(file) && !append) throw new ArgumentException($"{file} already exists. Add --append or choose another name.");
                List<Scenario> existing = File.Exists(file) ? ScenarioStore.Load(file) : [];
                if (existing.Any(s => s.MatchGroup is not null)) throw new ArgumentException($"{file} already has matched scenarios.");
                ScenarioStore.Save(file, [.. existing, .. matched]);
                Console.WriteLine($"Saved {existing.Count + matched.Count} scenarios to {Path.GetFullPath(file)}");
            }
            Result[] compared = Evaluator.Run(matched, TrackerSettings.LoadOrDefault(settingsFile));
            Report.PrintMatched(compared, "steady");
            if (csv != "") Report.WriteCsv(csv, compared);
            return 0;
        case "tune":
            var tuner = new Tuner(Select(ScenarioStore.Load(file), "training"), seed);
            tuner.Run(TrackerSettings.LoadOrDefault(settingsFile), TimeSpan.FromMinutes(minutes), step =>
            {
                Console.WriteLine($"{(step.Accepted ? "KEPT    " : "rejected")} {step.MeanError,6:0.00}%  {step.Change}");
                File.AppendAllText(settingsFile + ".log", System.Text.Json.JsonSerializer.Serialize(step) + Environment.NewLine);
                if (step.Accepted) step.Settings.Save(settingsFile);
            });
            Console.WriteLine($"Settings are in {Path.GetFullPath(settingsFile)}");
            return 0;
        default:
            Console.WriteLine(Usage);
            return command == "" ? 0 : 1;
    }

    string Value(ref int i) => ++i < args.Length ? args[i] : throw new ArgumentException($"{args[i - 1]} needs a value.");
    int Number(ref int i, int minimum)
    {
        string option = args[i], text = Value(ref i);
        return int.TryParse(text, out int n) && n >= minimum
            ? n : throw new ArgumentException($"{option} needs a whole number of at least {minimum}.");
    }
}
catch (Exception e) when (e is ArgumentException or IOException or System.Text.Json.JsonException or InvalidOperationException)
{
    Console.Error.WriteLine($"Error: {e.Message}");
    return 1;
}

static List<Scenario> Select(List<Scenario> all, string on) => on switch
{
    "training" => all.Where(s => s.Purpose == Purpose.Training).ToList(),
    "heldout" => all.Where(s => s.Purpose == Purpose.HeldOut).ToList(),
    "all" => all,
    _ => throw new ArgumentException("--on must be training, heldout or all."),
};

static void Summarise(List<Scenario> all)
{
    Console.WriteLine($"Training {all.Count(s => s.Purpose == Purpose.Training)}, held out {all.Count(s => s.Purpose == Purpose.HeldOut)}");
    Table("All scenarios", _ => "total");
    Table("By purpose", s => s.Purpose.ToString());
    Table("By bearing error (degrees)", s => s.BearingSigma.ToString("0.0"));
    Table("By submarine movement", s => s.SubmarineMovement);
    Table("By ship movement", s => s.ShipMovement);

    void Table(string title, Func<Scenario, string> key)
    {
        Console.WriteLine();
        Console.WriteLine($"{title,-28}{"Solvable",10}{"Marginal",10}{"Unsolvable",12}{"Median best-case range error",31}");
        foreach (var group in all.GroupBy(key))
        {
            double[] errors = group.Select(s => s.BestCaseRangeErrorPercent).Order().ToArray();
            Console.WriteLine($"  {group.Key,-26}{Count(Solvability.Solvable),10}{Count(Solvability.Marginal),10}{Count(Solvability.Unsolvable),12}{errors[errors.Length / 2],30:0.0}%");
            int Count(Solvability s) => group.Count(x => x.Solvability == s);
        }
    }
}
