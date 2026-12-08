// VR Rock Band — IMDM 327 Final Project
// RockBandSynth: a real-time FM synthesizer + auto backing band.
//
// Built on the ideas in the course's FMMidiSynth.cs (FM voices, FM drums, comb reverb,
// thread-safe hand-off to OnAudioFilterRead). Instead of reading a MIDI file, it:
//   1. Runs its own sample-accurate clock (BPM, 16th-note steps, bars, chord changes).
//   2. Plays a backing band (drums / bass / rhythm guitar / organ) that follows the chords.
//   3. Accepts live "gesture notes" from the player, snaps them to the 16th-note grid,
//      and resolves them against the chord that is playing at that moment.
// The part the player picks is muted in the backing band, so you replace that bandmate.
using System;
using System.Collections.Concurrent;
using System.Threading;
using UnityEngine;

namespace VRRockBand
{
    public enum BandPart { Drums = 0, Bass = 1, Guitar = 2, Keys = 3 }
    public enum DrumPiece { Kick = 0, Snare = 1, HiHat = 2, OpenHat = 3, Tom = 4, Crash = 5 }

    [RequireComponent(typeof(AudioSource))]
    public class RockBandSynth : MonoBehaviour
    {
        [Header("Tempo & Harmony")]
        [Range(70f, 200f)] public float bpm = 132f;
        public ProgressionPreset progression = ProgressionPreset.Anthem;
        [Tooltip("MIDI note of the key root. 40 = E2, the lowest string on a guitar.")]
        public int keyRootMidi = 40;
        [Range(1, 4)] public int barsPerChord = 1;

        [Header("Timing feel")]
        [Tooltip("Snap player notes to this many 16th notes (0 = no quantize, 1 = 16ths, 2 = 8ths).")]
        [Range(0, 4)] public int quantizeSteps = 1;
        [Tooltip("A hit that lands this early in a 16th still plays right away instead of waiting.")]
        [Range(0f, 0.6f)] public float lateTolerance = 0.35f;

        [Header("Backing band")]
        public bool backingBand = true;
        [Range(0f, 1f)] public float backingLevel = 0.55f;

        [Header("Mix")]
        [Range(0f, 1f)] public float masterGain = 0.75f;
        [Range(0f, 1f)] public float guitarDrive = 0.8f;
        [Range(0f, 0.8f)] public float reverbWet = 0.16f;

        // ---------- shared state (main thread <-> audio thread) ----------
        enum NoteKind { Drum, PowerChord, GuitarLead, BassNote, KeyNote, KeyChord }
        enum Timbre { Kick, Snare, HiHat, OpenHat, Tom, Crash, Guitar, GuitarLead, Bass, EPiano, Organ }

        struct Request
        {
            public NoteKind kind;
            public int index;       // drum piece / scale index / chord tone / up-stroke flag
            public int octave;
            public float velocity;
            public float gate;      // seconds
            public bool mute;       // palm mute
            public bool player;
            public long targetStep;
        }

        struct Voice
        {
            public bool active, released, player;
            public Timbre timbre;
            public BandPart part;
            public double freq, pc, pm, pc2, pm2;
            public float env, age, gate, vel, releaseStep, hp, lp, lastNoise;
        }

        readonly ConcurrentQueue<Request> requests = new ConcurrentQueue<Request>();
        volatile BandConductor conductor;
        volatile int playerPart = (int)BandPart.Guitar;
        volatile bool backingOn = true, ready;
        volatile float vBpm, vBackingLevel, vMaster, vDrive, vReverb, vLateTol;
        volatile int vQuantize, vBarsPerChord;

        // values published for visuals / gameplay
        volatile int publicStep, publicChordIndex;
        volatile float publicStepPhase;
        readonly float[] energy = new float[4];
        readonly int[] backingHits = new int[4];
        readonly int[] playerHits = new int[4];

        // ---------- audio-thread-only state ----------
        const int MaxVoices = 96;
        const double TwoPi = Math.PI * 2.0;
        readonly Voice[] voices = new Voice[MaxVoices];
        readonly Request[] pending = new Request[64];
        int pendingCount;
        readonly int[] chordNotes = new int[3];
        int sampleRate;
        long step = -1;
        double stepPhase = double.MaxValue;   // forces step 0 on the first sample
        int chordIndex;
        uint rng = 2463534242u;
        float gHp, gLp1, gLp2, bLp, prevGuitarIn;
        CombReverb reverb;
        ProgressionPreset builtPreset;
        int builtRoot;

        // ================= Public API (main thread) =================
        public BandConductor Conductor => conductor;
        public BandPart PlayerPart
        {
            get => (BandPart)playerPart;
            set => playerPart = (int)value;
        }
        public int CurrentStep => publicStep;                     // global 16th-note counter
        public int StepInBar => ((publicStep % 16) + 16) % 16;
        public int Bar => publicStep < 0 ? 0 : publicStep / 16;
        public float StepPhase => publicStepPhase;               // 0..1 within the current 16th
        public float BeatPhase => ((StepInBar % 4) + publicStepPhase) / 4f; // 0..1 within the beat
        public int CurrentChordIndex => publicChordIndex;
        public string CurrentChordName => conductor != null ? conductor.ChordName(publicChordIndex) : "-";
        public string NextChordName => conductor != null ? conductor.ChordName(publicChordIndex + 1) : "-";

        public float GetEnergy(BandPart part) => Volatile.Read(ref energy[(int)part]);

        /// Returns velocity (0-1) of the most recent backing-band hit for this part, then clears it.
        public float ConsumeBackingHit(BandPart part) => Interlocked.Exchange(ref backingHits[(int)part], 0) / 127f;
        /// Returns velocity (0-1) of the most recent player note that actually sounded, then clears it.
        public float ConsumePlayerHit(BandPart part) => Interlocked.Exchange(ref playerHits[(int)part], 0) / 127f;

        public void PlayDrum(DrumPiece piece, float velocity) =>
            Enqueue(new Request { kind = NoteKind.Drum, index = (int)piece, velocity = velocity, player = true });

        /// octave 0 = low (E2 area), 1 = one octave up. upStroke skips the low root, like a real up-strum.
        public void StrumPowerChord(int octave, float velocity, bool palmMute, bool upStroke) =>
            Enqueue(new Request { kind = NoteKind.PowerChord, octave = octave, index = upStroke ? 1 : 0,
                velocity = velocity, mute = palmMute, gate = palmMute ? 0.11f : 1.4f, player = true });

        public void PlayGuitarLead(int scaleIndex, float velocity) =>
            Enqueue(new Request { kind = NoteKind.GuitarLead, index = scaleIndex, velocity = velocity, gate = 0.55f, player = true });

        /// chordTone: 0 root, 1 fifth, 2 octave.
        public void PlayBass(int chordTone, float velocity, bool mute) =>
            Enqueue(new Request { kind = NoteKind.BassNote, index = chordTone, velocity = velocity, mute = mute,
                gate = mute ? 0.12f : 0.6f, player = true });

        public void PlayKeyNote(int scaleIndex, float velocity, float gateSeconds) =>
            Enqueue(new Request { kind = NoteKind.KeyNote, index = scaleIndex, velocity = velocity, gate = gateSeconds, player = true });

        public void PlayKeyChord(float velocity, float gateSeconds) =>
            Enqueue(new Request { kind = NoteKind.KeyChord, velocity = velocity, gate = gateSeconds, player = true });

        void Enqueue(Request r)
        {
            r.velocity = Mathf.Clamp01(r.velocity);
            requests.Enqueue(r);
        }

        // ================= Unity lifecycle =================
        void Awake()
        {
            sampleRate = AudioSettings.outputSampleRate;
            reverb = new CombReverb(sampleRate);
            SyncSettings();
            AudioSource source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.clip = AudioClip.Create("RockBand_Silent", sampleRate, 1, sampleRate, false);
            ready = true;
        }

        void Start()
        {
            GetComponent<AudioSource>().Play();
        }

        void Update()
        {
            SyncSettings();
        }

        void OnValidate()
        {
            if (Application.isPlaying) SyncSettings();
        }

        void SyncSettings()
        {
            vBpm = Mathf.Clamp(bpm, 40f, 240f);
            vBackingLevel = backingLevel;
            vMaster = masterGain;
            vDrive = guitarDrive;
            vReverb = reverbWet;
            vLateTol = lateTolerance;
            vQuantize = quantizeSteps;
            vBarsPerChord = Mathf.Max(1, barsPerChord);
            backingOn = backingBand;
            if (conductor == null || builtPreset != progression || builtRoot != keyRootMidi)
            {
                conductor = new BandConductor(progression, keyRootMidi);
                builtPreset = progression;
                builtRoot = keyRootMidi;
            }
        }

        // ================= Audio thread =================
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!ready || conductor == null || channels <= 0)
            {
                Array.Clear(data, 0, data.Length);
                return;
            }

            BandConductor cond = conductor;
            double samplesPerStep = sampleRate * 60.0 / vBpm / 4.0;
            int q = vQuantize;
            float tolerance = vLateTol;

            // Hand-off of player notes: play now, or wait for the next grid line.
            while (requests.TryDequeue(out Request r))
            {
                bool onGridNow = q <= 0 || (step >= 0 && step % q == 0 && stepPhase < tolerance * samplesPerStep);
                if (onGridNow) Fire(r, cond);
                else if (pendingCount < pending.Length)
                {
                    long s = Math.Max(step, 0);
                    r.targetStep = (s / q + 1) * q;
                    pending[pendingCount++] = r;
                }
            }

            float drive = 1f + vDrive * 22f;
            float wet = vReverb;
            float master = vMaster;
            float gLpA = OnePole(4200f), gLpB = OnePole(6500f), gHpA = OnePole(110f), bLpA = OnePole(1100f);
            double drumAbs = 0, bassAbs = 0, gtrAbs = 0, keyAbs = 0;
            int frames = data.Length / channels;

            for (int i = 0; i < data.Length; i += channels)
            {
                if (stepPhase >= samplesPerStep)
                {
                    stepPhase = stepPhase == double.MaxValue ? 0 : stepPhase - samplesPerStep;
                    step++;
                    OnStep(cond);
                }
                stepPhase += 1.0;

                float drums = 0f, bass = 0f, guitar = 0f, keys = 0f;
                for (int v = 0; v < MaxVoices; v++)
                {
                    if (!voices[v].active) continue;
                    float s = RenderVoice(ref voices[v]);
                    switch (voices[v].part)
                    {
                        case BandPart.Drums: drums += s; break;
                        case BandPart.Bass: bass += s; break;
                        case BandPart.Guitar: guitar += s; break;
                        default: keys += s; break;
                    }
                }

                // Guitar amp: high-pass, heavy tanh distortion, two-pole "cabinet" low-pass.
                gHp += gHpA * (guitar - gHp);
                float g = guitar - gHp;
                g = (float)Math.Tanh(g * drive) * 0.9f;
                gLp1 += gLpA * (g - gLp1);
                gLp2 += gLpB * (gLp1 - gLp2);
                float guitarOut = gLp2 * 0.34f;

                // Bass: gentle saturation and low-pass.
                float b = (float)Math.Tanh(bass * 1.8f);
                bLp += bLpA * (b - bLp);
                float bassOut = bLp * 0.55f;

                float drumsOut = drums * 0.8f;
                float keysOut = keys * 0.42f;

                drumAbs += Math.Abs(drumsOut);
                bassAbs += Math.Abs(bassOut);
                gtrAbs += Math.Abs(guitarOut);
                keyAbs += Math.Abs(keysOut);

                // Simple stereo placement: guitar slightly left, keys slightly right.
                float left = drumsOut + bassOut + guitarOut * 0.62f + keysOut * 0.38f;
                float right = drumsOut + bassOut + guitarOut * 0.38f + keysOut * 0.62f;
                reverb.Process(left, right, wet, out float outL, out float outR);
                outL = (float)Math.Tanh(outL * master * 1.4f);
                outR = (float)Math.Tanh(outR * master * 1.4f);

                if (channels == 1) data[i] = 0.5f * (outL + outR);
                else
                {
                    data[i] = outL;
                    data[i + 1] = outR;
                    for (int c = 2; c < channels; c++) data[i + c] = 0.5f * (outL + outR);
                }
            }

            float scale = 3f / Math.Max(1, frames);
            Meter(0, (float)(drumAbs * scale));
            Meter(1, (float)(bassAbs * scale));
            Meter(2, (float)(gtrAbs * scale));
            Meter(3, (float)(keyAbs * scale));
            publicStep = (int)Math.Max(0, step);
            publicStepPhase = (float)Math.Min(1.0, stepPhase / samplesPerStep);
            publicChordIndex = chordIndex;
        }

        float OnePole(float cutoff) => 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / sampleRate);

        void Meter(int part, float target)
        {
            target = Mathf.Clamp01(target);
            float prev = Volatile.Read(ref energy[part]);
            Volatile.Write(ref energy[part], target > prev ? Mathf.Lerp(prev, target, 0.6f) : Mathf.Lerp(prev, target, 0.1f));
        }

        // ---------- the backing band "sheet music" (runs every 16th note) ----------
        void OnStep(BandConductor cond)
        {
            int s = (int)(step % 16);
            long bar = step / 16;
            int phraseBar = (int)(bar % 4);
            chordIndex = (int)((bar / vBarsPerChord) % cond.ChordCount);
            bool chordChange = s == 0 && bar % vBarsPerChord == 0;

            // Release any player notes that were waiting for this grid line (resolved against the NEW chord).
            for (int i = pendingCount - 1; i >= 0; i--)
            {
                if (pending[i].targetStep > step) continue;
                Fire(pending[i], cond);
                pending[i] = pending[--pendingCount];
            }

            if (!backingOn) return;
            int me = playerPart;
            float lvl = vBackingLevel;

            // Drums: kick 1 & 3 (+ "and of 3"), snare 2 & 4, 8th-note hats, crash every 4 bars, fill in bar 4.
            if (me != (int)BandPart.Drums)
            {
                bool fill = phraseBar == 3 && s >= 12;
                if (fill)
                {
                    DrumPiece p = s < 14 ? DrumPiece.Snare : DrumPiece.Tom;
                    Fire(new Request { kind = NoteKind.Drum, index = (int)p, velocity = lvl * (0.75f + 0.08f * (s - 12)) }, cond);
                }
                else
                {
                    if (s == 0 || s == 8 || s == 10)
                        Fire(new Request { kind = NoteKind.Drum, index = (int)DrumPiece.Kick, velocity = lvl }, cond);
                    if (s == 4 || s == 12)
                        Fire(new Request { kind = NoteKind.Drum, index = (int)DrumPiece.Snare, velocity = lvl * 0.95f }, cond);
                    if (s == 0 && phraseBar == 0)
                        Fire(new Request { kind = NoteKind.Drum, index = (int)DrumPiece.Crash, velocity = lvl * 0.8f }, cond);
                    else if (s % 2 == 0)
                        Fire(new Request { kind = NoteKind.Drum, index = (int)DrumPiece.HiHat, velocity = lvl * (s % 4 == 0 ? 0.7f : 0.45f) }, cond);
                }
            }

            // Bass: driving 8th-note roots, octave pop at the end of each bar.
            if (me != (int)BandPart.Bass && s % 2 == 0)
            {
                int tone = s == 14 ? 2 : 0;
                Fire(new Request { kind = NoteKind.BassNote, index = tone, velocity = lvl * 0.9f, gate = 0.16f }, cond);
            }

            // Rhythm guitar: big chord on 1, palm-muted chugs, chord stab on the "and of 3".
            if (me != (int)BandPart.Guitar)
            {
                if (s == 0 || s == 10)
                    Fire(new Request { kind = NoteKind.PowerChord, velocity = lvl * 0.65f, gate = s == 0 ? 0.55f : 0.4f }, cond);
                else if (s == 4 || s == 6 || s == 14)
                    Fire(new Request { kind = NoteKind.PowerChord, velocity = lvl * 0.5f, mute = true, gate = 0.09f }, cond);
            }

            // Organ pad: holds the chord quietly under everything.
            if (me != (int)BandPart.Keys && chordChange)
            {
                float barSeconds = (float)(60.0 / vBpm * 4.0);
                Fire(new Request { kind = NoteKind.KeyChord, velocity = lvl * 0.35f, gate = barSeconds * vBarsPerChord * 0.95f, index = 1 }, cond);
            }
        }

        // ---------- turn a request into actual voices ----------
        void Fire(Request r, BandConductor cond)
        {
            float vel = r.velocity;
            switch (r.kind)
            {
                case NoteKind.Drum:
                {
                    var piece = (DrumPiece)r.index;
                    if (piece == DrumPiece.HiHat) Choke(Timbre.OpenHat, r.player, 0.02f);
                    StartVoice(BandPart.Drums, (Timbre)piece, 0, vel, 1f, r.player);
                    MarkHit(BandPart.Drums, vel, r.player);
                    break;
                }
                case NoteKind.PowerChord:
                {
                    Choke(Timbre.Guitar, r.player, 0.03f);
                    cond.PowerChord(chordIndex, 40 + 12 * Mathf.Clamp(r.octave, 0, 2), chordNotes);
                    int first = r.index == 1 ? 1 : 0;   // up-stroke skips the low root
                    for (int n = first; n < 3; n++)
                        StartVoice(BandPart.Guitar, Timbre.Guitar, chordNotes[n], vel * (r.index == 1 ? 0.8f : 1f), r.gate, r.player);
                    MarkHit(BandPart.Guitar, vel, r.player);
                    break;
                }
                case NoteKind.GuitarLead:
                {
                    Choke(Timbre.GuitarLead, r.player, 0.025f);
                    int note = cond.SafeScaleNote(chordIndex, r.index, 64); // from E4 up
                    StartVoice(BandPart.Guitar, Timbre.GuitarLead, note, vel, r.gate, r.player);
                    MarkHit(BandPart.Guitar, vel, r.player);
                    break;
                }
                case NoteKind.BassNote:
                {
                    Choke(Timbre.Bass, r.player, 0.02f);
                    int root = cond.ChordRoot(chordIndex, 28); // E1 area
                    int note = r.index == 1 ? root + 7 : r.index == 2 ? root + 12 : root;
                    StartVoice(BandPart.Bass, Timbre.Bass, note, vel, r.gate, r.player);
                    MarkHit(BandPart.Bass, vel, r.player);
                    break;
                }
                case NoteKind.KeyNote:
                {
                    int note = cond.SafeScaleNote(chordIndex, r.index, 60); // from C4 up
                    StartVoice(BandPart.Keys, Timbre.EPiano, note, vel, r.gate, r.player);
                    MarkHit(BandPart.Keys, vel, r.player);
                    break;
                }
                case NoteKind.KeyChord:
                {
                    Timbre t = r.index == 1 ? Timbre.Organ : Timbre.EPiano;
                    if (t == Timbre.Organ) Choke(Timbre.Organ, r.player, 0.15f);
                    cond.Triad(chordIndex, 52, chordNotes); // from E3 up
                    for (int n = 0; n < 3; n++) StartVoice(BandPart.Keys, t, chordNotes[n], vel, r.gate, r.player);
                    MarkHit(BandPart.Keys, vel, r.player);
                    break;
                }
            }
        }

        void MarkHit(BandPart part, float vel, bool player)
        {
            int v = Mathf.Clamp(Mathf.RoundToInt(vel * 127f), 1, 127);
            if (player) Interlocked.Exchange(ref playerHits[(int)part], v);
            else Interlocked.Exchange(ref backingHits[(int)part], v);
        }

        void Choke(Timbre timbre, bool player, float releaseSeconds)
        {
            for (int i = 0; i < MaxVoices; i++)
            {
                if (!voices[i].active || voices[i].timbre != timbre || voices[i].player != player || voices[i].released) continue;
                voices[i].released = true;
                voices[i].releaseStep = voices[i].env / Mathf.Max(1f, releaseSeconds * sampleRate);
            }
        }

        void StartVoice(BandPart part, Timbre timbre, int midi, float vel, float gate, bool player)
        {
            if (vel <= 0.001f) return;
            int slot = -1;
            float quietest = float.MaxValue;
            for (int i = 0; i < MaxVoices; i++)
            {
                if (!voices[i].active) { slot = i; break; }
                if (voices[i].env < quietest) { quietest = voices[i].env; slot = i; }
            }
            voices[slot] = new Voice
            {
                active = true, player = player, part = part, timbre = timbre,
                freq = midi > 0 ? BandConductor.MidiToHz(midi) : 0, gate = Mathf.Max(0.02f, gate),
                vel = vel * (player ? 1f : 0.85f), env = 0f
            };
        }

        float Noise()
        {
            rng ^= rng << 13; rng ^= rng >> 17; rng ^= rng << 5;
            return (rng / (float)uint.MaxValue) * 2f - 1f;
        }

        // ---------- per-voice synthesis ----------
        float RenderVoice(ref Voice v)
        {
            float dt = 1f / sampleRate;
            v.age += dt;
            float t = v.age;
            float s;
            switch (v.timbre)
            {
                case Timbre.Kick:
                {
                    float env = Mathf.Exp(-t * 9f);
                    v.env = env;
                    double f = 48.0 + 130.0 * Math.Exp(-t * 32.0);
                    s = (float)Math.Sin(v.pc + 1.8 * env * Math.Sin(v.pm)) * env;
                    s += Noise() * Mathf.Exp(-t * 350f) * 0.25f;            // beater click
                    Advance(ref v.pc, f); Advance(ref v.pm, f * 1.5);
                    if (t > 0.55f) v.active = false;
                    return s * v.vel * 1.1f;
                }
                case Timbre.Snare:
                {
                    float n = Noise();
                    float bright = n - v.lastNoise; v.lastNoise = n;       // crude high-pass
                    float tone = (float)Math.Sin(v.pc + 2.0 * Math.Exp(-t * 30) * Math.Sin(v.pm)) * Mathf.Exp(-t * 22f);
                    Advance(ref v.pc, 185.0 * (1.0 + 0.4 * Math.Exp(-t * 40))); Advance(ref v.pm, 185.0 * 2.3);
                    v.env = Mathf.Exp(-t * 13f);
                    s = tone * 0.55f + bright * v.env * 0.55f;
                    if (t > 0.35f) v.active = false;
                    return s * v.vel;
                }
                case Timbre.HiHat:
                case Timbre.OpenHat:
                {
                    float n = Noise();
                    float bright = n - v.lastNoise; v.lastNoise = n;
                    float metal = (float)Math.Sin(v.pc + 18.0 * Math.Sin(v.pm));
                    Advance(ref v.pc, 420.0); Advance(ref v.pm, 420.0 * 13.71);
                    float hatDecay = v.timbre == Timbre.HiHat ? 70f : 6f;
                    if (!v.released) v.env = Mathf.Exp(-t * hatDecay);
                    else { v.env = Mathf.Max(0f, v.env - v.releaseStep); }
                    s = (bright * 0.45f + metal * 0.12f) * v.env;
                    if (v.env < 0.0005f || t > 1.2f) v.active = false;
                    return s * v.vel * 0.6f;
                }
                case Timbre.Tom:
                {
                    float env = Mathf.Exp(-t * 7f);
                    v.env = env;
                    double f = 105.0 + 70.0 * Math.Exp(-t * 14.0);
                    s = (float)Math.Sin(v.pc + 0.8 * env * Math.Sin(v.pm)) * env;
                    Advance(ref v.pc, f); Advance(ref v.pm, f * 1.6);
                    if (t > 0.7f) v.active = false;
                    return s * v.vel * 0.85f;
                }
                case Timbre.Crash:
                {
                    float n = Noise();
                    float bright = n - v.lastNoise; v.lastNoise = n;
                    float metal = (float)Math.Sin(v.pc + 30.0 * Math.Sin(v.pm)) * Mathf.Exp(-t * 3f);
                    Advance(ref v.pc, 530.0); Advance(ref v.pm, 530.0 * 13.71);
                    v.env = Mathf.Exp(-t * 2.3f);
                    s = bright * v.env * 0.42f + metal * 0.15f;
                    if (t > 2.4f) v.active = false;
                    return s * v.vel;
                }
            }

            // ----- pitched voices: ADSR-ish envelope -----
            float attack, decay, sustain, release;
            switch (v.timbre)
            {
                case Timbre.Guitar: attack = 0.003f; decay = 0.5f; sustain = 0.6f; release = 0.08f; break;
                case Timbre.GuitarLead: attack = 0.004f; decay = 0.6f; sustain = 0.7f; release = 0.12f; break;
                case Timbre.Bass: attack = 0.004f; decay = 0.25f; sustain = 0.7f; release = 0.06f; break;
                case Timbre.EPiano: attack = 0.003f; decay = 0.9f; sustain = 0.25f; release = 0.35f; break;
                default: attack = 0.05f; decay = 0.3f; sustain = 0.9f; release = 0.4f; break; // Organ
            }
            if (!v.released && t >= v.gate)
            {
                v.released = true;
                v.releaseStep = v.env / Mathf.Max(1f, release * sampleRate);
            }
            if (v.released)
            {
                v.env -= v.releaseStep;
                if (v.env <= 0.0001f) { v.active = false; return 0f; }
            }
            else
            {
                v.env = t < attack ? t / attack : sustain + (1f - sustain) * Mathf.Exp(-(t - attack) / decay);
                if (v.timbre == Timbre.Guitar || v.timbre == Timbre.GuitarLead) v.env *= Mathf.Exp(-t * 0.35f);
            }

            double freq = v.freq;
            switch (v.timbre)
            {
                case Timbre.Guitar:
                {
                    // Two slightly detuned ratio-1 FM operators = buzzy, saw-like tone before the distortion.
                    double index = 1.4 + 2.2 * Math.Exp(-t * 6.0);
                    s = (float)(Math.Sin(v.pc + index * Math.Sin(v.pm)) + Math.Sin(v.pc2 + index * Math.Sin(v.pm2))) * 0.5f;
                    Advance(ref v.pc, freq); Advance(ref v.pm, freq);
                    Advance(ref v.pc2, freq * 1.0045); Advance(ref v.pm2, freq * 1.0045);
                    break;
                }
                case Timbre.GuitarLead:
                {
                    float vib = Mathf.Clamp01((t - 0.22f) * 3f);
                    freq *= 1.0 + 0.007 * vib * Math.Sin(TwoPi * 5.6 * t);
                    double index = 1.6 + 1.5 * Math.Exp(-t * 5.0);
                    s = (float)Math.Sin(v.pc + index * Math.Sin(v.pm));
                    Advance(ref v.pc, freq); Advance(ref v.pm, freq);
                    break;
                }
                case Timbre.Bass:
                {
                    double index = 0.7 + 1.7 * Math.Exp(-t * 10.0);
                    s = (float)Math.Sin(v.pc + index * Math.Sin(v.pm));
                    Advance(ref v.pc, freq); Advance(ref v.pm, freq);
                    break;
                }
                case Timbre.EPiano:
                {
                    double index = 0.25 + 1.9 * Math.Exp(-t * 2.5);
                    s = (float)Math.Sin(v.pc + index * Math.Sin(v.pm));
                    s += (float)Math.Sin(v.pc2) * 0.12f * Mathf.Exp(-t * 9f);  // bell-like "tine"
                    Advance(ref v.pc, freq); Advance(ref v.pm, freq); Advance(ref v.pc2, freq * 7.0);
                    break;
                }
                default: // Organ
                {
                    s = (float)(Math.Sin(v.pc + 0.7 * Math.Sin(v.pm)) + 0.35 * Math.Sin(v.pc2));
                    Advance(ref v.pc, freq); Advance(ref v.pm, freq * 2.0); Advance(ref v.pc2, freq * 2.0);
                    s *= 0.7f;
                    break;
                }
            }
            return s * v.env * v.vel;
        }

        void Advance(ref double phase, double freq)
        {
            phase += TwoPi * freq / sampleRate;
            if (phase > TwoPi) phase -= TwoPi;
        }

        /// Four-comb stereo reverb (same idea as FMMidiSynth's SimpleStereoReverb).
        sealed class CombReverb
        {
            readonly float[][] lines = new float[4][];
            readonly int[] idx = new int[4];
            readonly float[] damp = new float[4];

            public CombReverb(int sr)
            {
                float[] times = { 0.0297f, 0.0371f, 0.0411f, 0.0437f };
                for (int i = 0; i < 4; i++) lines[i] = new float[Mathf.Max(8, Mathf.RoundToInt(sr * times[i] * 2.3f))];
            }

            public void Process(float inL, float inR, float wet, out float outL, out float outR)
            {
                float a = Comb(0, inL, 0.78f), b = Comb(1, inR, 0.78f);
                float c = Comb(2, inL, 0.74f), d = Comb(3, inR, 0.74f);
                outL = inL + (a + c) * 0.35f * wet;
                outR = inR + (b + d) * 0.35f * wet;
            }

            float Comb(int i, float input, float feedback)
            {
                float y = lines[i][idx[i]];
                damp[i] = y * 0.6f + damp[i] * 0.4f;
                lines[i][idx[i]] = input + damp[i] * feedback;
                if (++idx[i] >= lines[i].Length) idx[i] = 0;
                return y;
            }
        }
    }
}
