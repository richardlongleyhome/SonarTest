# Sonar Tracker – Requirements

This document records what was asked for, how each requirement was met, and the decisions made along the way.

**Sources.** Phases 2 to 5 come from the working conversation of 30 December 2026. The record of the conversation before
that was not available when this was written, so Phase 1 is **worked out from the finished code** and may not match the
original wording. See [To be completed by the owner](#to-be-completed-by-the-owner).

Status key: **Done** · **Tried, not adopted** · **Proposed** (not agreed yet)

## Background

A submarine listening passively hears which direction a ship's sound comes from, but not how far away it is. The project
simulates that situation and tries to work out the ship's range, course, speed and track from those bearings alone.

## Phase 1 – simulation, tracker and viewer (worked out from the code)

| # | What the program does | Status | Notes |
|---|---|---|---|
| 1.1 | Simulate a submarine and a ship, each with realistic movements | Done | Ship speeds, turning circles and acceleration follow published warship figures; sources are in `Movements.cs`. |
| 1.2 | Give the tracker only noisy bearings | Done | Errors of 0.5°, 1° or 2°. The tracker never sees the real ship. |
| 1.3 | Treat the sonar as deaf during a submarine turn and for 3 minutes after | Done | Stands for a towed sonar needing to straighten. |
| 1.4 | Generate sets of scenarios covering every pairing of movements | Done | Some are held back from tuning, so results can be checked fairly. |
| 1.5 | Estimate the ship's track, including turns, speed changes and zigzags | Done | How it works is described in the README. |
| 1.6 | State a range interval and whether the ship's direction is certain | Done | |
| 1.7 | Rate whether each scenario could be solved at all | Done | Compares with the best accuracy the geometry allows. |
| 1.8 | Retune the tracker's settings from training scenarios | Done | The user sees held-back results before and after, and decides whether to keep the change. |
| 1.9 | Show each scenario on a radar display, with playback and filters | Done | Includes the estimate as it was at each moment. |
| 1.10 | Compare submarine movements against the same ship track | Done | |

## Phase 2 – realism and judging success

| # | Requirement | Status | Notes |
|---|---|---|---|
| 2.1 | Explain why the estimate in S0917 looks slower but sails further | Done | Not a fault. The ship was slow and then sped up; the tracker explained that as one steady, higher speed throughout. |
| 2.2 | Remove full circles unless there is evidence that ships make them | Done | A short search found none for a ship on patrol. 281 scenarios removed. The tracker can still consider a circle as an explanation. |
| 2.3 | Judge where the ship ends up separately from how well the track matches | Done | Position: range within 15%, course within 20° and speed within 20%, all at once. Track: average error under 15% of range. |
| 2.4 | Give a track confidence and a position confidence | Done | Corrected using training scenarios, then checked on held-back ones: the stated and actual success rates are close, erring towards caution. |
| 2.5 | Choose the answer by expected final position | Tried, not adopted | Five versions tested. The best on training scenarios fixed 21 and broke 17, no better than chance. |

## Phase 3 – create your own scenario

| # | Requirement | Status | Notes |
|---|---|---|---|
| 3.1 | Start with the submarine's heading and speed, and the total tracking time | Done | |
| 3.2 | Add turns and speed changes: when, over how long, and the new value | Done | Both can also happen together. |
| 3.3 | Plot the movements on screen | Done | Redrawn after every change, with the start of each change marked. |
| 3.4 | Then ask for the ship's distance, heading and speed, and its changes | Done | Also asks for its direction from the submarine, which is needed to place it. |
| 3.5 | Track it like any other scenario and show the results | Done | |
| 3.6 | Offer to keep or discard it | Done | Asks before closing if undecided. |
| 3.7 | Work out the description automatically | Done | Recognised movements use the same wording as generated ones; others are described step by step. |

## Phase 4 – display

| # | Requirement | Status | Notes |
|---|---|---|---|
| 4.1 | Fix the scrollbar covering the figures in the right-hand panel | Done | Wider panel, with the key moved under the radar. A small window still scrolls, but nothing is covered. |

## Phase 5 – code quality

| # | Requirement | Status | Notes |
|---|---|---|---|
| 5.1 | Review the code against good practice and fix what is found | Done | Included a serious fault: keeping a scenario after a damaged file failed to load would have replaced the whole set. |
| 5.2 | Put the project under version control and on GitHub | Done | |

## Results

On the 223 held-back scenarios: 39% good final positions and 51% good tracks. 107 of them (48%) are rated effectively
unsolvable from the bearings available.

## Decisions made while building

These weren't specified. Each can be revisited.

- **The success limits** in 2.3 were proposed as a starting point and then agreed.
- **Hand-made scenarios** are numbered from C0001, never used for tuning, and kept when the generated set is replaced.
- **Impossible entries are refused; unrealistic ones only get a warning.** The tracker assumes a ship can't do them, so it may do worse.
- **Retuning still aims for the best track,** not the best final position. It corrects both confidences afterwards.
- **Two processor cores are left free** during long jobs, so the computer stays usable.

## Known limits

- A ship that changes speed is often mistaken for one at a steady speed.
- Creating a scenario has to wait until any tracking in progress has finished.
- A hand-made scenario can't yet be edited, or deleted once kept.

## Proposed next

- Test making the tracker readier to believe in speed changes.
- Test removing full circles from the tracker's search.
- Allow a scenario to be created while others are still being tracked.

## To be completed by the owner

- Why the project was started, and the original request.
- Which parts of Phase 1 were asked for, and which were decided while building.
- Anything asked for in Phase 1 that was changed or dropped.
