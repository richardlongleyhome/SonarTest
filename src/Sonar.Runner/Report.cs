using Sonar.Core;
using Sonar.Core.Tracking;

internal static class Report
{
    public static void WriteCsv(string path, Result[] results) => File.WriteAllLines(path,
        results.Select(r => string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{r.Scenario.Id},{r.Scenario.ShipMovement},{r.Scenario.SubmarineMovement},{r.Scenario.Solvability},{r.TrackErrorPercent:0.###},{r.Estimate.UncertaintyPercent:0.###},{r.RangeInsideInterval},{r.Outcome},{r.Position.IsGood},{r.Position.RangePercent:0.###},{r.Position.CourseDegrees:0.###},{r.Position.SpeedPercent:0.###},{r.Estimate.PositionConfidence:0.###},{r.Estimate.TrackConfidence:0.###}"))
            .Prepend("id,ship,submarine,solvability,error,uncertainty,inside,outcome,positiongood,rangeerror,courseerror,speederror,positionconfidence,trackconfidence"));

    /// <summary>Compares each submarine movement with the baseline movement on the same ship tracks.</summary>
    public static void PrintMatched(Result[] results, string baseline)
    {
        Dictionary<string, Result> before = results.Where(r => r.Scenario.SubmarineMovement == baseline).ToDictionary(r => r.Scenario.MatchGroup!);
        Console.WriteLine($"{before.Count} ship tracks, each run with every submarine movement");
        Console.WriteLine();
        Console.WriteLine($"{"Submarine",-12}{"Sure of position",18}{"of those right",16}{"Median range claim",20}{"Good position",15}{"Good track",12}{"Mean track error",18}{"In interval",13}{"Best possible",15}");
        foreach (var g in results.GroupBy(r => r.Scenario.SubmarineMovement))
        {
            Result[] all = g.ToArray(), sure = all.Where(IsSure).ToArray();
            Console.WriteLine($"{g.Key,-12}{Share(all, IsSure),17:0}%{Share(sure, r => r.Position.IsGood),15:0}%{Median(all, r => r.Estimate.UncertaintyPercent),19:0.0}%" +
                $"{Share(all, r => r.Position.IsGood),14:0}%{Share(all, r => r.IsTrackGood),11:0}%{all.Average(Capped),17:0.0}%{Share(all, r => r.RangeInsideInterval),12:0}%{Median(all, r => r.Scenario.BestCaseRangeErrorPercent),14:0.0}%");
        }

        Console.WriteLine();
        Console.WriteLine($"Same track compared with {baseline}:");
        Console.WriteLine($"{"Submarine",-12}{"Surer of position",19}{"Better track",14}{"Change in track error (standard error)",40}{"Position fixed",16}{"Position lost",15}");
        foreach (var g in results.Where(r => r.Scenario.SubmarineMovement != baseline).GroupBy(r => r.Scenario.SubmarineMovement))
        {
            var pairs = g.Select(r => (Now: r, Was: before[r.Scenario.MatchGroup!])).ToArray();
            double[] change = pairs.Select(p => Capped(p.Now) - Capped(p.Was)).ToArray();
            double mean = change.Average(), error = Math.Sqrt(change.Average(c => (c - mean) * (c - mean)) / change.Length);
            Console.WriteLine($"{g.Key,-12}{Share(pairs, p => p.Now.Estimate.PositionConfidence > p.Was.Estimate.PositionConfidence),18:0}%{Share(change, c => c < 0),13:0}%" +
                $"{$"{mean:+0.0;-0.0} ({error:0.0})",40}{pairs.Count(p => p.Now.Position.IsGood && !p.Was.Position.IsGood),16}{pairs.Count(p => !p.Now.Position.IsGood && p.Was.Position.IsGood),15}");
        }

        static bool IsSure(Result r) => r.Estimate.PositionConfidence >= .5;
        static double Capped(Result r) => Math.Min(r.TrackErrorPercent, Evaluator.ErrorCap);
        static double Share<T>(T[] items, Func<T, bool> test) => items.Length == 0 ? 0 : 100.0 * items.Count(test) / items.Length;
        static double Median(Result[] items, Func<Result, double> value) => items.Select(value).Order().ElementAt(items.Length / 2);
    }

    public static void Print(Result[] results, bool details)
    {
        Table("All", _ => "total");
        Table("By solvability", r => r.Scenario.Solvability.ToString());
        Table("By ship movement", r => r.Scenario.ShipMovement);
        Table("By submarine movement", r => r.Scenario.SubmarineMovement);
        Claims("Position", r => r.Estimate.PositionConfidence, r => r.Position.IsGood);
        Claims("Track", r => r.Estimate.TrackConfidence, r => r.IsTrackGood);

        Console.WriteLine();
        Console.WriteLine("Track outcomes");
        foreach (var g in results.GroupBy(r => r.Outcome).OrderBy(g => g.Key)) Console.WriteLine($"  {g.Key,-18}{g.Count(),5}");

        if (!details) return;
        Console.WriteLine();
        foreach (Result r in results.Where(r => r.Outcome is not (Outcome.Good or Outcome.Unsolvable)).OrderBy(r => r.Scenario.BestCaseRangeErrorPercent))
            Console.WriteLine($"{r.Scenario.Id} {r.Outcome,-16} error {r.TrackErrorPercent,4:0}%  best case {r.Scenario.BestCaseRangeErrorPercent,3:0}%  " +
                $"manoeuvres {r.Estimate.Motion.Manoeuvres.Count}/{r.Scenario.Ship.Orders.Count}  {r.Scenario.Name}");

        // Honest confidence means these two columns match.
        void Claims(string title, Func<Result, double> confidence, Func<Result, bool> isRight)
        {
            Console.WriteLine();
            Console.WriteLine($"{title + " confidence",-24}{"Count",6}{"Claimed",10}{"Right",8}");
            foreach (var g in results.GroupBy(r => ResultFilter.LevelOf(confidence(r))).OrderBy(g => g.Key))
                Console.WriteLine($"  {g.Key,-22}{g.Count(),6}{100 * g.Average(confidence),9:0}%{100.0 * g.Count(isRight) / g.Count(),7:0}%");
        }

        void Table(string title, Func<Result, string> key)
        {
            Console.WriteLine();
            Console.WriteLine($"{title,-24}{"Count",6}{"Good position",15}{"Good track",12}{"Median error",14}{"Mean (capped)",15}{"In interval",13}");
            foreach (var g in results.GroupBy(key))
            {
                double[] e = g.Select(r => r.TrackErrorPercent).Order().ToArray();
                Console.WriteLine($"  {g.Key,-22}{e.Length,6}{100.0 * g.Count(r => r.Position.IsGood) / e.Length,14:0}%{100.0 * g.Count(r => r.IsTrackGood) / e.Length,11:0}%" +
                    $"{e[e.Length / 2],13:0.0}%{e.Average(v => Math.Min(v, Evaluator.ErrorCap)),14:0.0}%{100.0 * g.Count(r => r.RangeInsideInterval) / e.Length,12:0}%");
            }
        }
    }
}
