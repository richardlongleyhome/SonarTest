# Sonar Tracker – Requirements

This document records what was asked for, how each requirement was met, and the decisions made along the way.

**Sources.** Phases 1 to 3 come from the owner's original notes and later account of the work. Phases 4 to 7 come from the
working conversation of 30 December 2026. Notes on how phases 1 to 3 were met are taken from the finished code.

Status key: **Done** · **Partly done** · **Tried, not adopted** · **Proposed** (not agreed yet)

## Background

A submarine listening passively hears which direction a ship's sound comes from, but not how far away it is, and even the
direction is never completely accurate. The aim is an algorithm that can still work out the ship's course, by finding the
best fit across everything that could vary: its range, speed, heading and turns, relative to the submarine's own movement.
That is both a mathematical problem and a conceptual one.

The idea comes from a real project the owner worked on at Ferranti in the early 1990s, which never reached satisfactory
results, even after weeks of effort. The approach was similar: create an initial set of best fits, then refine them. But
computers were slow, so each attempt took a long time to calculate. Partly because of that, it was hard to see why an idea
for finding the best fits hadn't worked. This version was working within half a day.

The original notes didn't expect every course to be found: "some margin or error is expected. The objective is to get this
as small as possible."

## Phase 1 – create the scenarios

| # | Requirement | Status | Notes |
|---|---|---|---|
| 1.1 | Create about 100 scenarios of a ship and a submarine, some with turns and some without | Done | Grew to more than 3,000, covering every pairing of 11 ship movements and 9 submarine movements, plus matched sets that change only the submarine's movement. |
| 1.2 | Keep movements realistic for a ship such as a frigate | Done | Speeds, turning circles and acceleration follow published warship figures; sources are in `Movements.cs`. |
| 1.3 | Create sonar bearings a few seconds apart, with realistic errors | Done | Every 5 to 10 seconds, with errors of 0.5°, 1° or 2°. The sonar also hears nothing during a submarine turn and for 3 minutes after. |
| 1.4 | Name each scenario by describing what happens in it | Done | |

## Phase 2 – the tracking algorithm

| # | Requirement | Status | Notes |
|---|---|---|---|
| 2.1 | Estimate the ship's course from the bearings and the submarine's own movement alone | Done | The tracker never sees the real ship. How it works is described in the README. |
| 2.2 | Detect turns as well as straight courses | Done | Also speed changes and zigzags. |
| 2.3 | Compare estimates with the real positions | Done | Also works out why a poor track went wrong, and whether the geometry could have been solved at all. |
| 2.4 | Improve step by step by learning from what works and what fails | Done | Tries changes to its settings on training scenarios and keeps those that help. Other scenarios are held back to check the gain is real. |
| 2.5 | If possible, store the logic so it can improve without rewriting the code | Partly done | The settings are stored as data and can be improved from within the app. The method itself is still code; the notes accepted rewrites for this. |
| 2.6 | Break tracks into segments (added as a refinement) | Done | Short stretches are fitted at several assumed ranges, then joined where one ship could have sailed both. |

## Phase 3 – the radar display

| # | Requirement | Status | Notes |
|---|---|---|---|
| 3.1 | Plot the submarine, the real ship and the estimated ship on a mock radar display | Done | Also shades where the tracker thinks the ship is. |
| 3.2 | View in real time, speeded up, or complete | Done | Real time up to 300 times. |
| 3.3 | Choose a scenario from a list, or cycle through them | Done | |
| 3.4 | Rerun phases 1 and 2 from the app, adding to or replacing the scenarios | Done | **New scenarios** and **Retune**. |
| 3.5 | Report how well each scenario was tracked | Done | |
| 3.6 | Filter the list, and improve the layout (added as refinements) | Done | |

## Phase 4 – realism and judging success

| # | Requirement | Status | Notes |
|---|---|---|---|
| 4.1 | Explain why the estimate in S0917 looks slower but sails further | Done | Not a fault. The ship was slow and then sped up; the tracker explained that as one steady, higher speed throughout. |
| 4.2 | Remove full circles unless there is evidence that ships make them | Done | A short search found none for a ship on patrol. 281 scenarios removed. The tracker can still consider a circle as an explanation. |
| 4.3 | Judge where the ship ends up separately from how well the track matches | Done | Position: range within 15%, course within 20° and speed within 20%, all at once. Track: average error under 15% of range. |
| 4.4 | Give a track confidence and a position confidence | Done | Corrected using training scenarios, then checked on held-back ones: the stated and actual success rates are close, erring towards caution. |
| 4.5 | Choose the answer by expected final position | Tried, not adopted | Five versions tested. The best on training scenarios fixed 21 and broke 17, no better than chance. |
| 4.6 | Make the tracker readier to believe in speed changes | Tried, not adopted | Seven versions tested on training scenarios. The best halved the charge for a speed change, from 6 to 3. On 1,411 scenarios not used to choose it, it fixed 16 positions and broke 15, no better than chance. |
| 4.7 | Find out whether wrong answers come from a poor search | Done | Mostly not. Of 551 wrong final positions in 891 new scenarios, the real track scored clearly better than the answer given in only 24. In the rest, the wrong track scored about as well or better. |

## Phase 5 – create your own scenario

| # | Requirement | Status | Notes |
|---|---|---|---|
| 5.1 | Start with the submarine's heading and speed, and the total tracking time | Done | |
| 5.2 | Add turns and speed changes: when, over how long, and the new value | Done | Both can also happen together. |
| 5.3 | Plot the movements on screen | Done | Redrawn after every change, with the start of each change marked. |
| 5.4 | Then ask for the ship's distance, heading and speed, and its changes | Done | Also asks for its direction from the submarine, which is needed to place it. |
| 5.5 | Track it like any other scenario and show the results | Done | |
| 5.6 | Offer to keep or discard it | Done | Asks before closing if undecided. |
| 5.7 | Work out the description automatically | Done | Recognised movements use the same wording as generated ones; others are described step by step. |

## Phase 6 – display

| # | Requirement | Status | Notes |
|---|---|---|---|
| 6.1 | Fix the scrollbar covering the figures in the right-hand panel | Done | Wider panel, with the key moved under the radar. A small window still scrolls, but nothing is covered. |

## Phase 7 – code quality

| # | Requirement | Status | Notes |
|---|---|---|---|
| 7.1 | Review the code against good practice and fix what is found | Done | Included a serious fault: keeping a scenario after a damaged file failed to load would have replaced the whole set. |
| 7.2 | Put the project under version control and on GitHub | Done | |

## Results

On the 223 held-back scenarios: 39% good final positions and 51% good tracks. 107 of them (48%) are rated effectively
unsolvable from the bearings available.

## Decisions made while building

These weren't specified. Each can be revisited.

- **The success limits** in 4.3 were proposed as a starting point and then agreed.
- **Hand-made scenarios** are numbered from C0001, never used for tuning, and kept when the generated set is replaced.
- **Impossible entries are refused; unrealistic ones only get a warning.** The tracker assumes a ship can't do them, so it may do worse.
- **Retuning still aims for the best track,** not the best final position. It corrects both confidences afterwards.
- **Two processor cores are left free** during long jobs, so the computer stays usable.

## Known limits

- A ship that changes speed is often mistaken for one at a steady speed. Making speed changes easier to believe didn't fix this (see 4.6).
- Creating a scenario has to wait until any tracking in progress has finished.
- A hand-made scenario can't yet be edited, or deleted once kept.

## Proposed next

- Test removing full circles from the tracker's search.
- Allow a scenario to be created while others are still being tracked.
