// VR Rock Band — IMDM 327 Final Project
// Gesture -> music mapping for each instrument.
//
// All coordinates are in BandHands "player space": meters, origin at chest height,
// +x = player's right, +y = up. Each instrument publishes a set of PadZones, which the
// stage draws as glowing pads in front of the player so they can see where to hit.
using System;
using UnityEngine;

namespace VRRockBand
{
    public struct PadZone
    {
        public string label;
        public Vector2 center;
        public Vector2 size;
        public Color color;

        public PadZone(string label, float x, float y, float w, float h, Color color)
        {
            this.label = label;
            center = new Vector2(x, y);
            size = new Vector2(w, h);
            this.color = color;
        }
    }

    public abstract class Instrument
    {
        protected readonly RockBandSynth synth;
        public event Action<int, float> ZoneHit;   // (zone index, strength 0-1)

        protected Instrument(RockBandSynth synth) { this.synth = synth; }

        public abstract BandPart Part { get; }
        public abstract string DisplayName { get; }
        public abstract string Instructions { get; }
        public abstract PadZone[] Zones { get; }
        public virtual string Status => "";

        public abstract void Tick(BandHands hands, float time);
        public virtual void ManualTrigger(BandHands hands, float time) { }
        public virtual void Reset() { }

        protected void Flash(int zone, float strength) => ZoneHit?.Invoke(zone, strength);

        protected static int ZoneFromHeight(HandState hand, float lowTop, float midTop)
        {
            if (!hand.tracked) return 1;
            if (hand.local.y < lowTop) return 0;
            if (hand.local.y < midTop) return 1;
            return 2;
        }
    }

    // ------------------------------------------------------------------
    // Gesture detectors
    // ------------------------------------------------------------------

    /// Detects a downward "hit": the hand moves down fast, then suddenly slows (the impact).
    public sealed class StrikeDetector
    {
        public float minSpeed = 1.0f;   // m/s needed to count as a hit
        public float maxSpeed = 4.0f;   // m/s that counts as full velocity
        public float cooldown = 0.11f;

        float peak, lastHit = -10f;
        bool moving;

        public void Reset() { moving = false; peak = 0f; }

        public bool Update(HandState hand, float time, out float strength)
        {
            strength = 0f;
            if (!hand.tracked) { Reset(); return false; }
            float down = -hand.velocity.y;
            if (down > minSpeed * 0.5f)
            {
                moving = true;
                peak = Mathf.Max(peak, down);
            }
            if (moving && down < peak * 0.45f)
            {
                bool hit = peak >= minSpeed && time - lastHit > cooldown;
                float p = peak;
                Reset();
                if (hit)
                {
                    lastHit = time;
                    strength = 0.45f + 0.55f * Mathf.Clamp01((p - minSpeed) / (maxSpeed - minSpeed));
                    return true;
                }
            }
            return false;
        }
    }

    /// Detects the hand crossing a horizontal strum line, either down or up.
    public sealed class StrumDetector
    {
        public float lineY = -0.05f;
        public float hysteresis = 0.035f;
        public float minSpeed = 0.6f;
        public float maxSpeed = 3.5f;
        public float cooldown = 0.07f;

        int side;            // +1 above, -1 below, 0 unknown
        float lastStrum = -10f;

        public void Reset() { side = 0; }

        public bool Update(HandState hand, float time, out float strength, out bool upStroke)
        {
            strength = 0f;
            upStroke = false;
            if (!hand.tracked) { side = 0; return false; }
            float y = hand.local.y;
            int newSide = side;
            if (y > lineY + hysteresis) newSide = 1;
            else if (y < lineY - hysteresis) newSide = -1;

            bool crossed = side != 0 && newSide != side;
            side = newSide;
            if (!crossed) return false;

            float speed = Mathf.Abs(hand.velocity.y);
            if (speed < minSpeed || time - lastStrum < cooldown) return false;
            lastStrum = time;
            upStroke = newSide == 1;
            strength = 0.45f + 0.55f * Mathf.Clamp01((speed - minSpeed) / (maxSpeed - minSpeed));
            return true;
        }
    }

    // ------------------------------------------------------------------
    // Guitar: right hand strums across the line, left hand height = "fret position".
    // ------------------------------------------------------------------
    public sealed class GuitarInstrument : Instrument
    {
        const float LowTop = -0.16f, MidTop = 0.08f;
        readonly StrumDetector strum = new StrumDetector();
        static readonly Color Orange = new Color(1f, 0.45f, 0.1f);
        readonly PadZone[] zones =
        {
            new PadZone("STRUM", 0.22f, -0.05f, 0.5f, 0.035f, Orange),
            new PadZone("LOW CHORDS", -0.42f, -0.30f, 0.26f, 0.24f, new Color(0.9f, 0.2f, 0.15f)),
            new PadZone("HIGH CHORDS", -0.42f, -0.04f, 0.26f, 0.22f, new Color(1f, 0.6f, 0.1f)),
            new PadZone("SOLO", -0.42f, 0.26f, 0.26f, 0.32f, new Color(1f, 0.9f, 0.2f)),
        };
        string status = "";

        public GuitarInstrument(RockBandSynth synth) : base(synth) { }
        public override BandPart Part => BandPart.Guitar;
        public override string DisplayName => "Electric Guitar";
        public override PadZone[] Zones => zones;
        public override string Status => status;
        public override string Instructions =>
            "Strum: swing RIGHT hand down/up across the strum line.\n" +
            "LEFT hand height: low = heavy chords, middle = high chords, raised = SOLO notes.\n" +
            "Pinch LEFT hand = palm-mute chugs.";

        public override void Reset() => strum.Reset();

        public override void Tick(BandHands hands, float time)
        {
            HandState l = hands.Left;
            int fret = ZoneFromHeight(l, LowTop, MidTop);
            bool mute = l.tracked && l.pinch;
            status = fret == 2 ? "SOLO" : (fret == 0 ? "Low power chords" : "High power chords") + (mute ? " (palm mute)" : "");

            if (strum.Update(hands.Right, time, out float strength, out bool up))
                Play(fret, strength, mute, up, l);
        }

        public override void ManualTrigger(BandHands hands, float time)
        {
            HandState l = hands.Left;
            Play(ZoneFromHeight(l, LowTop, MidTop), 0.85f, l.tracked && l.pinch, false, l);
        }

        void Play(int fret, float strength, bool mute, bool up, HandState l)
        {
            if (fret == 2)
            {
                // Higher left hand = higher note. Every index is a note that fits the current chord.
                int index = Mathf.Clamp(Mathf.FloorToInt((l.local.y - MidTop) / 0.045f), 0, 8);
                synth.PlayGuitarLead(index, strength);
            }
            else
            {
                synth.StrumPowerChord(fret == 0 ? 0 : 1, strength, mute, up);
            }
            Flash(0, strength);
            Flash(fret + 1, strength);
        }
    }

    // ------------------------------------------------------------------
    // Bass: same strum motion, left hand picks root / fifth / octave.
    // ------------------------------------------------------------------
    public sealed class BassInstrument : Instrument
    {
        const float LowTop = -0.14f, MidTop = 0.1f;
        readonly StrumDetector strum = new StrumDetector { minSpeed = 0.5f };
        static readonly Color Blue = new Color(0.2f, 0.55f, 1f);
        readonly PadZone[] zones =
        {
            new PadZone("PLUCK", 0.22f, -0.05f, 0.5f, 0.035f, Blue),
            new PadZone("ROOT", -0.42f, -0.28f, 0.26f, 0.24f, new Color(0.15f, 0.3f, 0.9f)),
            new PadZone("FIFTH", -0.42f, -0.02f, 0.26f, 0.24f, new Color(0.25f, 0.6f, 1f)),
            new PadZone("OCTAVE", -0.42f, 0.24f, 0.26f, 0.26f, new Color(0.5f, 0.85f, 1f)),
        };

        public BassInstrument(RockBandSynth synth) : base(synth) { }
        public override BandPart Part => BandPart.Bass;
        public override string DisplayName => "Bass";
        public override PadZone[] Zones => zones;
        public override string Instructions =>
            "Pluck: swing RIGHT hand across the line.\n" +
            "LEFT hand height picks root / fifth / octave of the chord.\n" +
            "Pinch LEFT hand = short muted notes.";

        public override void Reset() => strum.Reset();

        public override void Tick(BandHands hands, float time)
        {
            if (strum.Update(hands.Right, time, out float strength, out _))
                Play(hands.Left, strength);
        }

        public override void ManualTrigger(BandHands hands, float time) => Play(hands.Left, 0.85f);

        void Play(HandState l, float strength)
        {
            int tone = ZoneFromHeight(l, LowTop, MidTop);
            synth.PlayBass(tone, strength, l.tracked && l.pinch);
            Flash(0, strength);
            Flash(tone + 1, strength);
        }
    }

    // ------------------------------------------------------------------
    // Drums: strike down with either hand over a pad. Strike low = kick drum.
    // ------------------------------------------------------------------
    public sealed class DrumsInstrument : Instrument
    {
        readonly StrikeDetector leftStick = new StrikeDetector();
        readonly StrikeDetector rightStick = new StrikeDetector();
        const float KickTop = -0.31f;
        readonly PadZone[] zones =
        {
            new PadZone("HI-HAT", -0.45f, -0.06f, 0.26f, 0.2f, new Color(0.95f, 0.85f, 0.3f)),
            new PadZone("SNARE", -0.15f, -0.13f, 0.26f, 0.2f, new Color(0.95f, 0.95f, 0.95f)),
            new PadZone("TOM", 0.15f, -0.08f, 0.26f, 0.2f, new Color(0.9f, 0.3f, 0.2f)),
            new PadZone("CRASH", 0.45f, 0.1f, 0.26f, 0.2f, new Color(1f, 0.75f, 0.2f)),
            new PadZone("KICK", 0f, -0.4f, 0.9f, 0.13f, new Color(0.6f, 0.2f, 0.9f)),
        };

        public DrumsInstrument(RockBandSynth synth) : base(synth) { }
        public override BandPart Part => BandPart.Drums;
        public override string DisplayName => "Drums";
        public override PadZone[] Zones => zones;
        public override string Instructions =>
            "Hit DOWN with either hand over a pad: hi-hat, snare, tom, crash.\n" +
            "Hit down LOW (below your waist) for the kick drum.\n" +
            "Pinch while hitting the hi-hat to open it.";

        public override void Reset() { leftStick.Reset(); rightStick.Reset(); }

        public override void Tick(BandHands hands, float time)
        {
            if (leftStick.Update(hands.Left, time, out float sl)) Hit(hands.Left, sl);
            if (rightStick.Update(hands.Right, time, out float sr)) Hit(hands.Right, sr);
        }

        public override void ManualTrigger(BandHands hands, float time) => Hit(hands.Right, 0.85f);

        void Hit(HandState hand, float strength)
        {
            Vector3 p = hand.local;
            int zone;
            if (p.y < KickTop) zone = 4;
            else if (p.x < -0.3f) zone = 0;
            else if (p.x < 0f) zone = 1;
            else if (p.x < 0.3f) zone = 2;
            else zone = 3;

            DrumPiece piece;
            switch (zone)
            {
                case 0: piece = hand.pinch ? DrumPiece.OpenHat : DrumPiece.HiHat; break;
                case 1: piece = DrumPiece.Snare; break;
                case 2: piece = DrumPiece.Tom; break;
                case 3: piece = DrumPiece.Crash; break;
                default: piece = DrumPiece.Kick; break;
            }
            synth.PlayDrum(piece, strength);
            Flash(zone, strength);
        }
    }

    // ------------------------------------------------------------------
    // Keys: right hand taps a key (left = low, right = high); left hand tap = full chord.
    // Every key is a "safe scale" note, so any tap fits the chord.
    // ------------------------------------------------------------------
    public sealed class KeysInstrument : Instrument
    {
        const int KeyCount = 9;
        const float Left = -0.6f, Right = 0.6f, KeyY = -0.14f;
        readonly StrikeDetector melodyHand = new StrikeDetector { minSpeed = 0.8f };
        readonly StrikeDetector chordHand = new StrikeDetector { minSpeed = 0.8f };
        readonly PadZone[] zones;

        public KeysInstrument(RockBandSynth synth) : base(synth)
        {
            zones = new PadZone[KeyCount + 1];
            float w = (Right - Left) / KeyCount;
            for (int i = 0; i < KeyCount; i++)
            {
                Color c = Color.Lerp(new Color(0.3f, 1f, 0.6f), new Color(0.3f, 0.8f, 1f), i / (float)(KeyCount - 1));
                zones[i] = new PadZone("", Left + w * (i + 0.5f), KeyY, w * 0.88f, 0.2f, c);
            }
            zones[KeyCount] = new PadZone("CHORD (left hand)", 0f, 0.06f, 1.2f, 0.05f, new Color(0.7f, 0.4f, 1f));
        }

        public override BandPart Part => BandPart.Keys;
        public override string DisplayName => "Keyboard";
        public override PadZone[] Zones => zones;
        public override string Instructions =>
            "Tap DOWN with your RIGHT hand on a key (left = low, right = high).\n" +
            "Tap DOWN with your LEFT hand anywhere = full chord.\n" +
            "Pinch RIGHT hand while tapping = let the note ring.";

        public override void Reset() { melodyHand.Reset(); chordHand.Reset(); }

        int KeyAt(float x) => Mathf.Clamp(Mathf.FloorToInt((x - Left) / (Right - Left) * KeyCount), 0, KeyCount - 1);

        public override void Tick(BandHands hands, float time)
        {
            HandState r = hands.Right, l = hands.Left;
            if (melodyHand.Update(r, time, out float s)) PlayKey(r, s);
            if (chordHand.Update(l, time, out float c))
            {
                synth.PlayKeyChord(c, 0.9f);
                Flash(KeyCount, c);
            }
        }

        public override void ManualTrigger(BandHands hands, float time) => PlayKey(hands.Right, 0.85f);

        void PlayKey(HandState hand, float strength)
        {
            int key = KeyAt(hand.local.x);
            synth.PlayKeyNote(key, strength, hand.pinch ? 1.6f : 0.45f);
            Flash(key, strength);
        }
    }
}
