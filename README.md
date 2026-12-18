# VR Rock Band — IMDM 327 Final Project

**Sanchitha Dinesh · IMDM 327 Computational Virtual Reality · Fall 2026**

## Concept

My idea is an immersive rock band experience. This is personal to me because I've been getting into hardcore rock music and like to fantasize about playing in a band. I want to bring my pretend band to something actually experiential: doing pretend drumming and guitar riffs and producing real music in a fun, interactive way.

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

## Images
<img width="737" height="876" alt="Screenshot 2026-12-18 at 4 36 02 PM" src="https://github.com/user-attachments/assets/ffcf66bb-590d-4aef-9234-c9e46424acc7" />
<img width="721" height="874" alt="Screenshot 2026-12-18 at 4 36 33 PM" src="https://github.com/user-attachments/assets/35f155c7-dc53-437c-9fc6-d0c847f53f4e" />
<img width="731" height="890" alt="Screenshot 2026-12-18 at 4 36 49 PM" src="https://github.com/user-attachments/assets/73dcfb69-e4ed-4958-863a-0ee3823029ac" />
