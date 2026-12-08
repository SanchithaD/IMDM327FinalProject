// VR Rock Band — IMDM 327 Final Project
// BandConductor: the music-theory brain of the band.
//
// The player never has to know what chord is playing. Every gesture asks the
// conductor for "chord tone #2" or "safe scale note #5", and the conductor answers
// with a MIDI note that fits the chord playing at that moment. That keeps random arm
// movements sounding like music.
//
// Pure C# (no UnityEngine), immutable after construction, so the audio thread can read it safely.
using System;
using System.Collections.Generic;

namespace VRRockBand
{
    public enum ChordQuality { Major, Minor }

    public enum ProgressionPreset
    {
        Anthem,        // i - VI - III - VII   (Em  C  G  D)   arena / emo rock
        Heavy,         // i - bII - i - VII    (Em  F  Em D)   phrygian, hardcore / metal
        ClassicRock,   // I - bVII - IV - I    (E   D  A  E)   AC/DC-style
        PopPunk        // I - V - vi - IV      (E   B  C#m A)  pop-punk
    }

    [Serializable]
    public struct BandChord
    {
        public int rootOffset;        // semitones above the key root
        public ChordQuality quality;

        public BandChord(int rootOffset, ChordQuality quality)
        {
            this.rootOffset = rootOffset;
            this.quality = quality;
        }
    }

    public sealed class BandConductor
    {
        static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        static readonly int[] MinorPentatonic = { 0, 3, 5, 7, 10 };
        static readonly int[] MajorPentatonic = { 0, 2, 4, 7, 9 };

        public readonly int keyRootMidi;          // e.g. 40 = E2 (lowest note of a guitar)
        public readonly ProgressionPreset preset;
        public readonly BandChord[] chords;
        readonly int[][] chordPitchClasses;       // triad pitch classes (0-11) per chord
        readonly int[][] safePitchClasses;        // chord tones + non-clashing pentatonic tones, sorted

        public int ChordCount => chords.Length;

        public BandConductor(ProgressionPreset preset, int keyRootMidi)
        {
            this.preset = preset;
            this.keyRootMidi = keyRootMidi;
            chords = BuildProgression(preset);
            int[] scale = (preset == ProgressionPreset.PopPunk) ? MajorPentatonic : MinorPentatonic;

            chordPitchClasses = new int[chords.Length][];
            safePitchClasses = new int[chords.Length][];
            for (int c = 0; c < chords.Length; c++)
            {
                int root = Mod12(keyRootMidi + chords[c].rootOffset);
                int third = chords[c].quality == ChordQuality.Major ? 4 : 3;
                int[] triad = { root, Mod12(root + third), Mod12(root + 7) };
                chordPitchClasses[c] = triad;

                // Safe scale = chord tones + pentatonic tones that are at least a whole step away
                // from every chord tone. Over C major this turns E minor pentatonic into
                // C D E G A, so you get no half-step clashes on any chord.
                var safe = new SortedSet<int>(triad);
                foreach (int degree in scale)
                {
                    int pc = Mod12(keyRootMidi + degree);
                    bool clashes = false;
                    foreach (int chordTone in triad)
                    {
                        int d = Math.Abs(pc - chordTone);
                        d = Math.Min(d, 12 - d);
                        if (d == 1) { clashes = true; break; }
                    }
                    if (!clashes) safe.Add(pc);
                }
                safePitchClasses[c] = new int[safe.Count];
                safe.CopyTo(safePitchClasses[c]);
            }
        }

        static BandChord[] BuildProgression(ProgressionPreset p)
        {
            switch (p)
            {
                case ProgressionPreset.Heavy:
                    return new[] { new BandChord(0, ChordQuality.Minor), new BandChord(1, ChordQuality.Major),
                                   new BandChord(0, ChordQuality.Minor), new BandChord(10, ChordQuality.Major) };
                case ProgressionPreset.ClassicRock:
                    return new[] { new BandChord(0, ChordQuality.Major), new BandChord(10, ChordQuality.Major),
                                   new BandChord(5, ChordQuality.Major), new BandChord(0, ChordQuality.Major) };
                case ProgressionPreset.PopPunk:
                    return new[] { new BandChord(0, ChordQuality.Major), new BandChord(7, ChordQuality.Major),
                                   new BandChord(9, ChordQuality.Minor), new BandChord(5, ChordQuality.Major) };
                default: // Anthem
                    return new[] { new BandChord(0, ChordQuality.Minor), new BandChord(8, ChordQuality.Major),
                                   new BandChord(3, ChordQuality.Major), new BandChord(10, ChordQuality.Major) };
            }
        }

        public static int Mod12(int x) => ((x % 12) + 12) % 12;
        public static double MidiToHz(int midi) => 440.0 * Math.Pow(2.0, (midi - 69) / 12.0);
        public static string NoteName(int midi) => NoteNames[Mod12(midi)];

        int WrapChord(int chordIndex) => ((chordIndex % chords.Length) + chords.Length) % chords.Length;

        public string ChordName(int chordIndex)
        {
            BandChord c = chords[WrapChord(chordIndex)];
            return NoteName(keyRootMidi + c.rootOffset) + (c.quality == ChordQuality.Minor ? "m" : "");
        }

        /// Root of the chord at or above minMidi (guitar/bass anchor note).
        public int ChordRoot(int chordIndex, int minMidi)
        {
            int pc = Mod12(keyRootMidi + chords[WrapChord(chordIndex)].rootOffset);
            int note = minMidi - Mod12(minMidi) + pc;
            if (note < minMidi) note += 12;
            return note;
        }

        /// Power chord (root, fifth, octave): what rock guitarists actually play.
        public void PowerChord(int chordIndex, int minMidi, int[] output3)
        {
            int root = ChordRoot(chordIndex, minMidi);
            output3[0] = root;
            output3[1] = root + 7;
            output3[2] = root + 12;
        }

        /// Full triad (root position) for keys.
        public void Triad(int chordIndex, int minMidi, int[] output3)
        {
            int root = ChordRoot(chordIndex, minMidi);
            int third = chords[WrapChord(chordIndex)].quality == ChordQuality.Major ? 4 : 3;
            output3[0] = root;
            output3[1] = root + third;
            output3[2] = root + 7;
        }

        /// The index-th note of the "safe scale", counting upward from baseMidi.
        /// Any index gives a note that fits the current chord.
        public int SafeScaleNote(int chordIndex, int index, int baseMidi)
        {
            int[] pcs = safePitchClasses[WrapChord(chordIndex)];
            if (index < 0) index = 0;
            // Find the first safe note >= baseMidi, then step up index times.
            int note = baseMidi;
            int found = -1;
            for (int n = baseMidi; n < baseMidi + 12; n++)
            {
                if (Array.IndexOf(pcs, Mod12(n)) >= 0) { found = n; break; }
            }
            note = found < 0 ? baseMidi : found;
            for (int i = 0; i < index; i++)
            {
                do { note++; } while (Array.IndexOf(pcs, Mod12(note)) < 0);
            }
            return note;
        }
    }
}
