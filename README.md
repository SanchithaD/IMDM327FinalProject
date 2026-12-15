# VR Rock Band — IMDM 327 Final Project

**Sanchitha Dinesh · IMDM 327 Computational Virtual Reality · Fall 2026**

## Concept

My idea is a VR rock band experience. This is personal to me because I've been getting into hardcore rock music and like to fantasize about playing in a band. I want to bring my pretend band to something actually experiential: doing pretend drumming and guitar riffs and producing real music in a fun, interactive way.

This isn't meant to be a learning game or about how to do it right. It's mostly about having an interactive system that feels fun, like when you play air guitar or pretend to play drums.

## Research Question

> How much should the system help players sound good before it stops feeling like they're the ones playing?

I think the system should help players sound good, because the point is the fun of pretending to be in a band. But if their interaction with the instruments has little or minimal effect on the sound playing, it stops feeling like they're playing. Each version of this project tests a different amount of help, so I can find where that line is.

## Why I Rebuilt This Project

The first version of this project (`Assets/VRRockBand/`, committed Dec 7) was built in one pass, with four instruments, and without testing or iteration. After feedback from Professor Lee, I'm rebuilding it step by step in `Assets/AirDrums/`, starting with one instrument (drums). Every version is tested with players, and the decisions behind it are recorded in [DESIGN_LOG.md](DESIGN_LOG.md).

## Versions

| Version | What changes | Question it tests | Status |
|---|---|---|---|
| v1 | One drum, motion-based hit, raw sound (no help) | Does a motion-based hit feel like hitting a drum? | In progress |
| v2 | *Decided after testing v1* | | Planned |
| v3 | *Decided after testing v2* | | Planned |

## How I Test It

2–3 people try each version. I don't explain the gestures first. I watch for:

- **Not feeling like they're playing:** they stop moving or flail randomly to see if the music changes, their movements get smaller, or they say things like "is it even listening to me?"
- **Feeling like they're playing:** they lean in, hit harder on purpose, react when a big hit lands loud, or say "that was me!"

After each version I ask: *Did that feel like you were playing, or like it was playing for you?*

## How to Run

Unity 6 (6000.3), Python 3.10 or newer, and a webcam.

1. Install the hand tracker (one time):
   ```
   cd HandTracker
   python3 -m pip install -r requirements.txt
   ```
2. Start the hand tracker. A preview window shows a dot on each tracked hand:
   ```
   python3 HandTracker/hand_tracker.py
   ```
3. In Unity, open `Assets/AirDrums/AirDrums.unity` and press Play.
4. Stand back so the camera sees your hands, and air-drum downward over the middle of the screen.

## Demo

*[Add: representative image(s) and ~3 minute demo video]*

## Repository Structure

```
Assets/AirDrums/      Rebuild (Dec 13 onward)
HandTracker/          Webcam hand tracking (MediaPipe), sends hand positions to Unity
Assets/VRRockBand/    Original version (Dec 7)
DESIGN_LOG.md         Every design decision, alternatives, and test results
```
