namespace Sonar.Core.Tracking;

public sealed record TimedEstimate(int Time, TrackEstimate Estimate);

/// <summary>What the tracker would have believed at each stage, using only the bearings heard by then.</summary>
public static class LiveEstimates
{
    public const int FirstEstimateSeconds = 120, StepSeconds = 60;

    public static TimedEstimate[] Run(Scenario scenario, TrackerSettings settings, CancellationToken cancel = default)
    {
        TrackingInput input = scenario.ToTrackingInput();
        var tracker = new Tracker(settings);
        int last = (int)input.Observations[^1].Time;
        var times = new List<int>();
        for (int t = FirstEstimateSeconds; t < last; t += StepSeconds) times.Add(t);
        times.Add(last);
        // A submarine that turns straight away hears too little at first to say anything.
        times.RemoveAll(t => input.Observations.TakeWhile(o => o.Time <= t).Count() < Tracker.FewestReadings);

        var estimates = new TimedEstimate[times.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2), CancellationToken = cancel };
        Parallel.For(0, times.Count, options, i =>
        {
            Observation[] heard = input.Observations.TakeWhile(o => o.Time <= times[i]).ToArray();
            estimates[i] = new TimedEstimate(times[i], tracker.Estimate(input with { Observations = heard }));
        });
        return estimates;
    }
}
