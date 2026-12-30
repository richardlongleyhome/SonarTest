# Sonar Tracker simulation

Estimates a ship's track from noisy sonar bearings alone (bearings-only target motion analysis).

Based on a real problem from the early 1990s, when the computing power and knowledge available weren't enough to solve it well.

What was asked for, and the decisions made, are in [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md).

- `src/Sonar.Core` - vessel movement, scenarios, sonar readings, solvability analysis
- `src/Sonar.Core/Tracking` - the tracking algorithm, its scoring and its self-tuning
- `src/Sonar.Viewer` - the desktop app: radar display, filters, new scenarios, retuning
- `src/Sonar.Runner` - command line
- `tests/Sonar.Tests` - tests
- `data/scenarios.json` - the generated scenario set
- `data/settings.json` - what the algorithm has learned (delete it to return to the defaults)
- `data/settings.json.log` - every tuning change tried, and whether it was kept
- `data/errors.log` - details of any unexpected error in the viewer

## Viewer

    dotnet run -c Release --project src/Sonar.Viewer

In Visual Studio, set Sonar.Viewer as the startup project. Space plays and pauses.
Finished results are kept in `data/results.cache.json`, which is safe to delete.

Create your own scenario draws up a submarine and a ship step by step, tracks the result and asks whether to keep it.
These are numbered C0001 onwards, described automatically, never used for tuning, and kept when the generated set is replaced.

## Commands

    dotnet run --project src/Sonar.Runner -- generate --seed 1            # new set
    dotnet run --project src/Sonar.Runner -- generate --seed 2 --append   # add to it
    dotnet run --project src/Sonar.Runner -- generate --seed 3 --replace  # start again
    dotnet run --project src/Sonar.Runner -- summary
    dotnet run -c Release --project src/Sonar.Runner -- evaluate --on heldout --details
    dotnet run -c Release --project src/Sonar.Runner -- matched --variations 20   # same ship tracks, with and without submarine turns
    dotnet run -c Release --project src/Sonar.Runner -- tune --minutes 10 --seed 2
    dotnet test

## How tracking works

1. Fit many straight tracks to the bearings, then add turns and speed changes one at a time, plus regular zigzags.
   Also fit short stretches at several assumed ranges and join pairs that need no jump or unlikely change of speed.
2. Charge each track for being implausible or complicated, so manoeuvres need evidence. Typical speeds, turning circles
   and acceleration come from published warship data (see `Movements.cs`). Speeds and turns beyond a ship's limits are all but ruled out.
3. Of the tracks that fit about equally well, choose the one with the smallest expected error, and report a range interval from their spread.

4. Challenge the leading tracks with their mirror images along the line of sight, and state how sure it is of the direction.

5. State two confidences: that the ship's position is right now (range, course and speed together), and that the whole track is right.
   Each supposes in turn that many other believable tracks are the real one, and counts how often the answer would still be right.
   The figures are then corrected, using training scenarios, so that answers given 70% are right about 70% of the time.

## What counts as right

- Position: at the last reading, range within 15%, course within 20 degrees and speed within 20%, all at once.
- Track: the average distance from the real ship over the whole run is under 15% of the real range.

The limits are in `Success.cs`. After changing them or the tracking, retune so that the confidences are corrected again.

## Rules

- The algorithm receives only `Scenario.ToTrackingInput()`, never the real track. Only `Evaluator` sees that.
- Tune on `Training` scenarios; judge improvement on `HeldOut` ones or a fresh set.
