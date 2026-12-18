// Air Drums — AirDrum
//   v1:   one drum, motion-based hit, no help
//   v1.1: count a hit when tracking drops mid-swing
//   v2:   optional backing beat (kick + hi-hat) that leaves a gap on beats 2 and 4
//         for the player's snare. Turn "Backing Beat" on/off to compare.
//   v3:   optional drum kit: drums spread left to right, crash cymbal far right and
//         higher. Turn "Drum Kit" on/off to compare against the single drum.
//   v4a:  keyboard (from proposal feedback): same downward hit, but WHERE you hit picks a
//         key, low on the left. Sound comes from the course's FMMidiSynth.
//   v4b:  the keys follow a chord progression: every key plays a note from the chord
//         that's currently playing, so random playing still fits the song.
//   v4c:  the band carries the chords so you can hear them: a soft chord pad and a bass
//         line, each with its own on/off switch (they play when Backing Beat is on).
//   v4d:  the band plays the chords under the drums too.
//   v5:   club stage styling: dark room with colored stage lights, lights that flash when
//         you hit, and a crowd that bobs to the beat (more when you play). Each switchable.
//   v5b:  player's view: the camera stands behind the instruments, looking out at the crowd.
//   v5c:  feel like you're on a stage: you're up high above the crowd with the stage edge in
//         front of you, amps and monitors around you, and the crowd raises their hands
//         when you play hard.
//   v6:   heavier, metal backing: double kick on every half-beat, distorted power chords
//         that chug on every half-beat (instead of the soft pad), and a crash on beat 1 of
//         every bar. Each switchable.
//
// Setup: new scene -> empty GameObject -> Add Component -> AirDrum -> press Play.
// It builds the drums, the hand markers, and the sounds itself, and reads hands from
// HandReceiver (added automatically). Run HandTracker/hand_tracker.py at the same time.
//
// HOW A HIT IS DETECTED (motion-based, see DESIGN_LOG.md):
//   1. The hand starts moving DOWN faster than minDownSpeed   -> a swing has started
//   2. While swinging, remember the fastest speed (the peak)
//   3. When the speed suddenly drops below stopFraction x peak -> the hand "hit" something
//      (this is the moment your hand stops in the air, like hitting an invisible drumhead)
//   4. The peak speed decides how hard the hit was
//   5. WHERE the hand stopped decides which drum was hit

using System.Collections.Generic;
using IMDM327.EDMBoids;
using UnityEngine;
using UnityEngine.Rendering;

namespace AirDrums
{
    [RequireComponent(typeof(HandReceiver))]
    public class AirDrum : MonoBehaviour
    {
        public enum Instrument { Drums, Keyboard }

        [Header("Instrument")]
        public Instrument instrument = Instrument.Drums;

        [Header("Hit detection (speeds are in webcam-image heights per second)")]
        [Tooltip("The hand must move down at least this fast to count as a swing.")]
        public float minDownSpeed = 0.6f;

        [Tooltip("A swing this fast or faster counts as the hardest possible hit.")]
        public float hardestHitSpeed = 4f;

        [Tooltip("The hit happens when downward speed drops below this fraction of the swing's peak (the 'sudden stop').")]
        [Range(0.1f, 0.9f)] public float stopFraction = 0.35f;

        [Tooltip("Minimum time between two hits from the same hand (seconds), so one swing can't count twice.")]
        public float cooldown = 0.12f;
        public float referencePalmSize = 0.3f;

        [Header("Single drum (v1/v2)")]
        [Tooltip("How much of the webcam image's width counts as 'over the drum' (centered).")]
        [Range(0.1f, 1f)] public float drumWidth = 0.9f;

        [Tooltip("Harder hits play louder.")]
        public bool hitStrengthControlsVolume = true;

        [Header("v2: Backing beat")]
        [Tooltip("On = a band plays with you, leaving beats 2 and 4 for your snare. Off = just you.")]
        public bool backingBeat = false;

        [Tooltip("Tempo of the backing beat, in beats per minute.")]
        public float bpm = 100f;

        [Range(0f, 1f)] public float backingVolume = 0.6f;

        [Header("v3: Drum kit")]
        [Tooltip("On = several drums left to right plus a crash cymbal. Off = one snare in the middle.")]
        public bool drumKit = true;

        [Tooltip("The crash cymbal only counts if your hand stops above this height (0 = bottom of the camera, 1 = top).")]
        [Range(0f, 1f)] public float crashMinHeight = 0.5f;

        public enum Progression { I_V_vi_IV, I_IV_V_IV, vi_IV_I_V }

        [Header("v4: Keyboard")]
        [Tooltip("The chords that repeat, one per bar. Roman numerals = which step of the key each chord starts on.")]
        public Progression progression = Progression.I_V_vi_IV;

        [Tooltip("The song's key, as a MIDI note number. 60 = C.")]
        public int keyRoot = 60;

        [Tooltip("How many keys across the camera.")]
        [Range(3, 12)] public int keyCount = 8;

        [Header("v4c: Band plays the chords (keyboard + backing beat)")]
        [Tooltip("A soft, held chord each bar, so you can hear the progression.")]
        public bool chordPad = true;

        [Tooltip("The bass plays each chord's lowest note on every beat.")]
        public bool bassLine = true;

        [Header("v6: Metal backing")]
        [Tooltip("The kick drum hits on every half-beat instead of beats 1 and 3.")]
        public bool doubleKick = true;

        [Tooltip("Distorted power chords (root + fifth + octave) chug on every half-beat, instead of the soft pad.")]
        public bool powerChords = true;

        [Tooltip("A crash cymbal on beat 1 of every bar.")]
        public bool crashOnBar = true;

        [Header("v5: Club stage")]
        [Tooltip("Dark room with colored stage lights.")]
        public bool stageLights = true;

        [Tooltip("The stage lights flash when you hit something.")]
        public bool lightsFlashOnHits = true;

        [Tooltip("A crowd in front of the stage that bobs to the beat, more when you're playing.")]
        public bool crowd = true;

        [Tooltip("On = you're on stage behind the instruments, looking out at the crowd. Off = watching from the audience.")]
        public bool playerView = true;

        // Where the webcam image is drawn in the 3D scene (meters)
        const float AreaWidth = 1.6f, AreaHeight = 1.2f, AreaBottom = 0.4f;

        // One drum or cymbal: which part of the camera image it covers, and how it looks and sounds.
        class Drum
        {
            public string name;
            public float xMin, xMax;      // left/right range in the camera image (0..1)
            public float yMin;            // hand must stop above this height (0 = anywhere)
            public float height;          // where it's drawn, 0..1 of the camera image
            public float diameter, thickness;
            public Color color;
            public AudioClip clip;
            public Transform transform;
            public Material material;
            public float flash;

            public bool Contains(float x, float y) => x >= xMin && x <= xMax && y >= yMin;
        }

        class Hand
        {
            public Transform marker;
            public bool tracked, hasPrevious, swinging;
            public float x, y, previousY, downSpeed, peak, palmSize;
            public double previousTime, lastHitTime = -10;
        }

        HandReceiver receiver;
        AudioSource audioSource;
        Hand left, right;
        Drum singleDrum;                          // v1/v2
        readonly List<Drum> kit = new List<Drum>(); // v3, checked in order (cymbal first)
        int hitCount;
        float lastStrength;
        string lastDrumName = "-";
        float lastPacketRealtime = -10f;

        // v4: keyboard
        FMMidiSynth synth;
        readonly List<Drum> keys = new List<Drum>();   // each key reuses the Drum class: a zone + a shape that flashes
        double songStartTime;      // audio-clock time when bar 1 begins; chords and beat both count from here
        int lastEighth = -1;
        AudioClip backingCrashClip;
        AudioSource crashSource;   // its own source, so the long crash never gets cut off by the beat
        bool? powerChordSoundApplied;

        // v5: club stage
        Camera cam;
        Light houseLight;                 // the scene's original light, dimmed on stage
        float houseLightIntensity = 1f;
        Color originalBackground;
        CameraClearFlags originalClearFlags;
        AmbientMode originalAmbientMode;
        Color originalAmbientLight;
        readonly List<Light> stageSpots = new List<Light>();
        readonly List<float> spotBaseIntensity = new List<float>();
        GameObject stageRoot, crowdRoot;
        readonly List<Transform> crowdPeople = new List<Transform>();
        readonly List<float> crowdBaseY = new List<float>();
        readonly List<float> crowdOffset = new List<float>();
        readonly List<Transform[]> crowdArms = new List<Transform[]>();   // [left shoulder, right shoulder]
        readonly List<float> armThreshold = new List<float>();            // how hyped each person needs to be to raise their hands
        readonly List<float> armRaise = new List<float>();                // 0 = hands down, 1 = hands up
        float lightPulse;                 // 0..1, jumps up on a hit and fades
        float crowdEnergy;                // 0..1, rises as you play and slowly cools off
        bool stageLightsApplied;
        bool? playerViewApplied;

        // Backing beat
        AudioClip kickClip, hiHatClip;
        AudioSource[] backingSources;
        int nextBackingSource;
        double nextStepTime;   // when the next eighth note plays (audio clock, seconds)
        int step;              // 0..7 = which eighth note of the bar
        bool backingWasOn;

        void Start()
        {
            receiver = GetComponent<HandReceiver>();
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;

            kickClip = MakeKickSound();
            backingCrashClip = MakeCrashSound();
            crashSource = gameObject.AddComponent<AudioSource>();
            crashSource.playOnAwake = false;
            crashSource.clip = backingCrashClip;
            hiHatClip = MakeHiHatSound();
            backingSources = new AudioSource[8];
            for (int i = 0; i < backingSources.Length; i++)
            {
                backingSources[i] = gameObject.AddComponent<AudioSource>();
                backingSources[i].playOnAwake = false;
            }

            // v4: the course's FM synth makes the keyboard sound. It goes on its own object because
            // it generates sound through that object's AudioSource.
            synth = new GameObject("Keyboard Synth").AddComponent<FMMidiSynth>();
            synth.transform.SetParent(transform);
            synth.midiRelativePath = "";          // no song file: it only plays what we send it
            synth.boidsAffectAudio = false;       // no boids in this project
            synth.lead.SetPreset(FMMidiSynth.Instrument.ElectricPiano);
            synth.pad.SetPreset(FMMidiSynth.Instrument.Pad);

            songStartTime = AudioSettings.dspTime + 0.2;
            BuildScene();
            BuildStage();
        }

        void Update()
        {
            // Handle every webcam frame that arrived since the last Unity frame, in order,
            // so a quick hit can't slip between two Unity frames.
            while (receiver.Samples.TryDequeue(out HandSample s))
            {
                lastPacketRealtime = Time.realtimeSinceStartup;
                ProcessSample(s.side == 'L' ? left : right, s);
            }

            MoveMarker(left);
            MoveMarker(right);
            RunBackingBeat();

            // Show the single drum, the kit, or the keyboard, depending on the Inspector.
            bool drums = instrument == Instrument.Drums;
            singleDrum.transform.gameObject.SetActive(drums && !drumKit);
            foreach (Drum d in kit) d.transform.gameObject.SetActive(drums && drumKit);
            if (keys.Count != keyCount) BuildKeys();
            foreach (Drum k in keys) k.transform.gameObject.SetActive(!drums);
            foreach (Drum k in keys) AnimateDrum(k);

            // v4c/v6: the band plays the chords when the backing beat is on, counted in half-beats.
            if (powerChords != powerChordSoundApplied) ApplyChordSound();
            int eighth = CurrentEighth();
            if (eighth != lastEighth)
            {
                lastEighth = eighth;
                if (backingBeat) PlayBand(eighth);
            }

            // The single drum follows the Drum Width slider.
            singleDrum.xMin = 0.5f - drumWidth * 0.5f;
            singleDrum.xMax = 0.5f + drumWidth * 0.5f;
            singleDrum.diameter = drumWidth * AreaWidth;

            kit[0].yMin = crashMinHeight;   // the crash follows the Crash Min Height slider

            AnimateDrum(singleDrum);
            foreach (Drum d in kit) AnimateDrum(d);
            AnimateStage();
        }

        void ProcessSample(Hand hand, HandSample s)
        {
            if (!s.tracked)
            {
                // Fast swings blur or leave the frame, so the webcam loses the hand right at the hit.
                // If the hand vanishes mid-swing, count it as a hit instead of throwing it away.
                if (hand.swinging)
                {
                    Hit(hand.x, hand.y, Strength(hand.peak));
                    hand.lastHitTime = s.time;
                }
                // Then forget its motion so the jump back in isn't read as a new swing.
                hand.tracked = hand.hasPrevious = hand.swinging = false;
                return;
            }

            hand.tracked = true;
            hand.x = s.x;
            hand.y = s.y;
            if (s.palmSize > 0.01f)
                hand.palmSize = hand.palmSize <= 0f ? s.palmSize : Mathf.Lerp(hand.palmSize, s.palmSize, 0.2f);

            if (hand.hasPrevious)
            {
                double dt = s.time - hand.previousTime;
                if (dt > 0.001 && dt < 0.25)
                {
                    float rawDownSpeed = (hand.previousY - s.y) / (float)dt;   // positive = moving down
                    if (hand.palmSize > 0.01f)
                        rawDownSpeed *= referencePalmSize / hand.palmSize;
                    // Smooth a little, because webcam tracking jitters.
                    hand.downSpeed = Mathf.Lerp(hand.downSpeed, rawDownSpeed, 0.6f);
                    DetectHit(hand, s.time);
                }
                else
                {
                    hand.swinging = false;   // too long since the last frame to trust the speed
                }
            }

            hand.previousY = s.y;
            hand.previousTime = s.time;
            hand.hasPrevious = true;
        }

        void DetectHit(Hand hand, double time)
        {
            if (!hand.swinging)
            {
                // Step 1: a fast downward movement starts a swing.
                if (hand.downSpeed > minDownSpeed && time - hand.lastHitTime > cooldown)
                {
                    hand.swinging = true;
                    hand.peak = hand.downSpeed;
                }
                return;
            }

            // Step 2: track the fastest point of the swing.
            hand.peak = Mathf.Max(hand.peak, hand.downSpeed);

            // Step 3: the sudden stop.
            if (hand.downSpeed < hand.peak * stopFraction)
            {
                hand.swinging = false;
                hand.lastHitTime = time;

                // Step 4 (how hard) and Step 5 (where): play whatever is under the hand.
                Hit(hand.x, hand.y, Strength(hand.peak));
            }
        }

        // 0 = barely a swing, 1 = hardest hit
        float Strength(float peakSpeed) => Mathf.InverseLerp(minDownSpeed, hardestHitSpeed, peakSpeed);

        void Hit(float x, float y, float strength)
        {
            if (instrument == Instrument.Keyboard)
            {
                PlayKey(x, strength);
                return;
            }
            Drum d = DrumAt(x, y);
            if (d != null) PlayHit(d, strength);
        }

        Drum DrumAt(float x, float y)
        {
            if (!drumKit) return singleDrum.Contains(x, y) ? singleDrum : null;
            foreach (Drum d in kit)
                if (d.Contains(x, y)) return d;   // cymbal is first, so a high hit on the right crashes
            return null;
        }

        void PlayHit(Drum drum, float strength)
        {
            float volume = hitStrengthControlsVolume ? Mathf.Lerp(0.25f, 1f, strength) : 1f;
            audioSource.PlayOneShot(drum.clip, volume);
            drum.flash = Mathf.Max(drum.flash, 0.4f + 0.6f * strength);
            OnPlayerHit(strength);
            hitCount++;
            lastStrength = strength;
            lastDrumName = drum.name;
        }

        // ---------------- v4: Keyboard and chords ----------------
        //
        // A chord is three notes that sound good together: the ROOT, the THIRD (3 or 4 steps
        // up, which makes it sound happy/major or sad/minor) and the FIFTH (7 steps up).
        // A progression is a short list of chords that repeats, one chord per bar.
        // With C as the key, I_V_vi_IV is C - G - Am - F, a progression used in countless rock songs.
        //
        // The keys never play a fixed note. Each key plays a note FROM THE CURRENT CHORD,
        // low on the left and high on the right, so whatever key the player hits fits the music.

        struct Chord { public int root; public bool minor; }   // root = steps above the key

        Chord[] ChordsFor(Progression p)
        {
            switch (p)
            {
                case Progression.I_IV_V_IV:
                    return new[] { new Chord { root = 0 }, new Chord { root = 5 }, new Chord { root = 7 }, new Chord { root = 5 } };
                case Progression.vi_IV_I_V:
                    return new[] { new Chord { root = 9, minor = true }, new Chord { root = 5 }, new Chord { root = 0 }, new Chord { root = 7 } };
                default: // I_V_vi_IV
                    return new[] { new Chord { root = 0 }, new Chord { root = 7 }, new Chord { root = 9, minor = true }, new Chord { root = 5 } };
            }
        }

        double BarLength => 4.0 * 60.0 / bpm;   // 4 beats per bar

        int CurrentBar() => Mathf.Max(0, (int)((AudioSettings.dspTime - songStartTime) / BarLength));

        int CurrentEighth() => Mathf.Max(0, (int)((AudioSettings.dspTime - songStartTime) / (BarLength / 8.0)));

        Chord CurrentChord()
        {
            Chord[] chords = ChordsFor(progression);
            return chords[CurrentBar() % chords.Length];
        }

        // The notes of a chord, counted in half steps above its root.
        static int[] ChordTones(Chord c) => new[] { 0, c.minor ? 3 : 4, 7 };

        int KeyNote(int key, Chord c)
        {
            int[] tones = ChordTones(c);
            int octave = key / tones.Length;
            int tone = tones[key % tones.Length];
            return keyRoot - 12 + c.root + tone + 12 * octave;   // starts one octave below the key
        }

        void PlayKey(float x, float strength)
        {
            int key = Mathf.Clamp((int)(x * keyCount), 0, keyCount - 1);
            float velocity = hitStrengthControlsVolume ? Mathf.Lerp(0.35f, 1f, strength) : 0.8f;
            int note = KeyNote(key, CurrentChord());
            synth.PlayNote(note, velocity, FMMidiSynth.SynthRole.Lead, 0.4f);

            keys[key].flash = Mathf.Max(keys[key].flash, 0.4f + 0.6f * strength);
            OnPlayerHit(strength);
            hitCount++;
            lastStrength = strength;
            lastDrumName = $"Key {key + 1} ({NoteName(note)})";
        }

        // v4c: on every beat the bass plays the chord's root (its lowest, "home" note), two
        // octaves down. On the first beat of each bar the pad also plays the whole chord,
        // held for the bar. Both follow the same progression as the keys.
        // v6: with Power Chords on, the soft pad is replaced by short, gritty power chords on
        // every half-beat (the "chug" of a metal rhythm guitar).
        void PlayBand(int eighth)
        {
            Chord c = ChordsFor(progression)[(eighth / 8) % 4];
            float eighthLength = (float)(BarLength / 8.0);
            bool onTheBeat = eighth % 2 == 0;

            if (bassLine && onTheBeat)
                synth.PlayNote(keyRoot - 24 + c.root, backingVolume * 0.9f, FMMidiSynth.SynthRole.Bass, eighthLength * 1.6f);

            if (powerChords)
            {
                // A power chord is only the root and the fifth (plus the root again an octave up).
                // With no third, it's neither happy nor sad, which is why it sounds so heavy and works
                // over any chord. Accents on the beat make it chug.
                float accent = onTheBeat ? 1f : 0.7f;
                foreach (int tone in new[] { 0, 7, 12 })
                    synth.PlayNote(keyRoot - 24 + c.root + tone, backingVolume * 0.7f * accent, FMMidiSynth.SynthRole.Pad, eighthLength * 0.75f);
            }
            else if (chordPad && eighth % 8 == 0)
            {
                foreach (int tone in ChordTones(c))
                    synth.PlayNote(keyRoot - 12 + c.root + tone, backingVolume * 0.6f, FMMidiSynth.SynthRole.Pad, (float)BarLength * 0.95f);
            }
        }

        // v6: the Pad voice doubles as the rhythm guitar. For power chords it gets a gritty FM
        // sound: a high modulation index adds lots of buzzing overtones, close to distortion,
        // with a fast attack and short release so each chug is tight.
        void ApplyChordSound()
        {
            if (powerChords)
            {
                synth.pad.modulatorRatio = 1f;
                synth.pad.modulationIndex = 9f;
                synth.pad.amplitude = 0.22f;
                synth.pad.attackSeconds = 0.003f;
                synth.pad.decaySeconds = 0.15f;
                synth.pad.sustain = 0.55f;
                synth.pad.releaseSeconds = 0.06f;
            }
            else
            {
                synth.pad.SetPreset(FMMidiSynth.Instrument.Pad);
            }
            powerChordSoundApplied = powerChords;
        }

        static readonly string[] NoteNames = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };
        static string NoteName(int midi) => NoteNames[((midi % 12) + 12) % 12];
        string ChordName(Chord c) => NoteName(keyRoot + c.root) + (c.minor ? "m" : "");

        void BuildKeys()
        {
            foreach (Drum k in keys) Destroy(k.transform.gameObject);
            keys.Clear();
            float width = 1f / keyCount;
            for (int i = 0; i < keyCount; i++)
            {
                Drum k = new Drum
                {
                    name = $"Key {i + 1}", xMin = i * width, xMax = (i + 1) * width, height = 0.33f,
                    diameter = width * AreaWidth * 0.85f, thickness = 0.06f,
                    color = new Color(0.92f, 0.92f, 0.95f),
                };
                MakeKey(k);
                keys.Add(k);
            }
        }

        void MakeKey(Drum k)
        {
            k.transform = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            k.transform.name = k.name;
            Destroy(k.transform.GetComponent<Collider>());
            k.material = MakeMaterial(k.color);
            k.transform.GetComponent<Renderer>().material = k.material;
            float centerX = (k.xMin + k.xMax) * 0.5f;
            k.transform.position = new Vector3((centerX - 0.5f) * AreaWidth, AreaBottom + k.height * AreaHeight, 0f);
        }

        // ---------------- v5: Club stage ----------------

        void BuildStage()
        {
            cam = Camera.main;
            originalBackground = cam.backgroundColor;
            originalClearFlags = cam.clearFlags;
            originalAmbientMode = RenderSettings.ambientMode;
            originalAmbientLight = RenderSettings.ambientLight;
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { houseLight = l; houseLightIntensity = l.intensity; break; }

            stageRoot = new GameObject("Club Stage");

            // The stage the player stands on (the instruments are at its front edge), the audience
            // floor below it, and the club's far wall behind the crowd. The far wall glows a little
            // so the crowd shows up as silhouettes against it.
            // v5c: the stage is 1.5 m above the audience floor, so you look DOWN at the crowd.
            MakeBox("Stage", new Vector3(0f, -0.45f, -0.6f), new Vector3(4.5f, 1.5f, 2.4f), new Color(0.12f, 0.08f, 0.06f), stageRoot.transform);
            MakeBox("Audience Floor", new Vector3(0f, -1.25f, 3f), new Vector3(9f, 0.1f, 5f), new Color(0.05f, 0.04f, 0.05f), stageRoot.transform);
            Transform wall = MakeBox("Far Wall", new Vector3(0f, 0.9f, 5.5f), new Vector3(10f, 4.2f, 0.1f), new Color(0.05f, 0.03f, 0.08f), stageRoot.transform);

            // A glowing strip along the front edge of the stage, so you can see where the stage ends.
            Transform edge = MakeBox("Stage Edge Light", new Vector3(0f, 0.31f, 0.58f), new Vector3(4.5f, 0.02f, 0.04f), new Color(0.6f, 0.2f, 0.8f), stageRoot.transform);
            Material edgeMaterial = edge.GetComponent<Renderer>().material;
            edgeMaterial.EnableKeyword("_EMISSION");
            edgeMaterial.SetColor("_EmissionColor", new Color(0.9f, 0.3f, 1.2f));

            // v5c: stage gear. Amp stacks on both sides, and floor monitors (wedges) at the front edge
            // tilted toward you, like a real performer has.
            Color gear = new Color(0.07f, 0.07f, 0.08f);
            Color grille = new Color(0.16f, 0.16f, 0.18f);
            foreach (float side in new[] { -1f, 1f })
            {
                MakeBox("Amp Stack", new Vector3(1.4f * side, 0.7f, 0.15f), new Vector3(0.5f, 0.8f, 0.4f), gear, stageRoot.transform);
                MakeBox("Amp Head", new Vector3(1.4f * side, 1.2f, 0.15f), new Vector3(0.52f, 0.2f, 0.36f), gear, stageRoot.transform);

                Transform monitor = MakeBox("Monitor", new Vector3(0.55f * side, 0.4f, 0.42f), new Vector3(0.42f, 0.2f, 0.28f), gear, stageRoot.transform);
                monitor.rotation = Quaternion.Euler(30f, 0f, 0f);    // face tilted up toward the player
                Transform speaker = MakeBox("Monitor Grille", Vector3.zero, new Vector3(0.36f, 0.15f, 0.01f), grille, monitor);
                speaker.localPosition = new Vector3(0f, 0f, -0.51f);
                speaker.localRotation = Quaternion.identity;
                speaker.localScale = new Vector3(0.86f, 0.75f, 0.05f);
            }
            Material wallMaterial = wall.GetComponent<Renderer>().material;
            wallMaterial.EnableKeyword("_EMISSION");
            wallMaterial.SetColor("_EmissionColor", new Color(0.25f, 0.08f, 0.35f));

            // Three colored spotlights above the stage, aimed at where the instruments are.
            Color[] colors = { new Color(1f, 0.2f, 0.7f), new Color(0.2f, 0.8f, 1f), new Color(1f, 0.7f, 0.2f) };
            float[] xs = { -0.8f, 0f, 0.8f };
            for (int i = 0; i < 3; i++)
            {
                var spot = new GameObject($"Stage Light {i + 1}").AddComponent<Light>();
                spot.transform.SetParent(stageRoot.transform);
                spot.type = LightType.Spot;
                spot.color = colors[i];
                spot.range = 7f;
                spot.spotAngle = 60f;
                spot.intensity = 6f;
                spot.transform.position = new Vector3(xs[i], 2.8f, -0.4f);
                spot.transform.LookAt(new Vector3(xs[i] * 0.6f, 0.8f, 0.2f));
                stageSpots.Add(spot);
                spotBaseIntensity.Add(spot.intensity);
            }

            // The crowd: four rows of simple silhouettes out in the audience, past the instruments.
            crowdRoot = new GameObject("Crowd");
            var random = new System.Random(7);
            Color silhouette = new Color(0.04f, 0.03f, 0.06f);
            for (int row = 0; row < 4; row++)
            {
                float z = 1.6f + row * 0.55f;
                int count = 8 + row * 2;
                float spacing = 0.38f;
                for (int i = 0; i < count; i++)
                {
                    float x = (i - (count - 1) * 0.5f) * spacing + (float)(random.NextDouble() - 0.5) * 0.12f;
                    float top = -0.15f + (float)(random.NextDouble() - 0.5) * 0.14f;   // standing on the audience floor, below the stage
                    Transform person = new GameObject("Person").transform;
                    person.SetParent(crowdRoot.transform);
                    person.position = new Vector3(x, 0f, z);

                    Transform body = GameObject.CreatePrimitive(PrimitiveType.Capsule).transform;
                    Destroy(body.GetComponent<Collider>());
                    body.SetParent(person, false);
                    body.localScale = new Vector3(0.2f, 0.42f, 0.16f);
                    body.localPosition = new Vector3(0f, top - 0.16f - 0.42f, 0f);
                    body.GetComponent<Renderer>().material = MakeMaterial(silhouette);

                    Transform head = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
                    Destroy(head.GetComponent<Collider>());
                    head.SetParent(person, false);
                    head.localScale = Vector3.one * 0.16f;
                    head.localPosition = new Vector3(0f, top - 0.08f, 0f);
                    head.GetComponent<Renderer>().material = MakeMaterial(silhouette);

                    // v5c: two arms that hang down, and go up when this person gets hyped.
                    var arms = new Transform[2];
                    for (int a = 0; a < 2; a++)
                    {
                        Transform shoulder = new GameObject("Shoulder").transform;
                        shoulder.SetParent(person, false);
                        shoulder.localPosition = new Vector3(a == 0 ? -0.1f : 0.1f, top - 0.24f, 0f);
                        Transform arm = GameObject.CreatePrimitive(PrimitiveType.Capsule).transform;
                        Destroy(arm.GetComponent<Collider>());
                        arm.SetParent(shoulder, false);
                        arm.localScale = new Vector3(0.06f, 0.17f, 0.06f);
                        arm.localPosition = new Vector3(0f, 0.17f, 0f);   // the arm sticks out along the shoulder's "up"
                        arm.GetComponent<Renderer>().material = MakeMaterial(silhouette);
                        arms[a] = shoulder;
                    }
                    crowdArms.Add(arms);
                    armThreshold.Add(0.25f + (float)random.NextDouble() * 0.6f);
                    armRaise.Add(0f);

                    crowdPeople.Add(person);
                    crowdBaseY.Add(0f);
                    crowdOffset.Add((float)random.NextDouble() * 0.25f);   // not everyone bounces at exactly the same moment
                }
            }

            ApplyStageLights(stageLights);
        }

        void ApplyStageLights(bool on)
        {
            stageRoot.SetActive(on);
            if (on)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.015f, 0.03f);
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.08f, 0.06f, 0.1f);
                if (houseLight != null) houseLight.intensity = houseLightIntensity * 0.15f;
            }
            else
            {
                cam.clearFlags = originalClearFlags;
                cam.backgroundColor = originalBackground;
                RenderSettings.ambientMode = originalAmbientMode;
                RenderSettings.ambientLight = originalAmbientLight;
                if (houseLight != null) houseLight.intensity = houseLightIntensity;
            }
            stageLightsApplied = on;
        }

        // Called whenever the player hits a drum or a key.
        void OnPlayerHit(float strength)
        {
            if (lightsFlashOnHits) lightPulse = Mathf.Max(lightPulse, 0.4f + 0.6f * strength);
            crowdEnergy = Mathf.Min(1f, crowdEnergy + 0.15f + 0.15f * strength);
        }

        void AnimateStage()
        {
            if (stageRoot == null) return;
            if (stageLights != stageLightsApplied) ApplyStageLights(stageLights);
            if (playerView != playerViewApplied) ApplyCameraView(playerView);

            // Lights: flash on a hit, then fade back.
            lightPulse = Mathf.MoveTowards(lightPulse, 0f, Time.deltaTime * 3f);
            for (int i = 0; i < stageSpots.Count; i++)
                stageSpots[i].intensity = spotBaseIntensity[i] * (1f + 2.5f * lightPulse);

            // Crowd: bounce on every beat. They always bob a little, and bounce higher the more you play.
            crowdRoot.SetActive(crowd);
            crowdEnergy = Mathf.MoveTowards(crowdEnergy, 0f, Time.deltaTime * 0.25f);
            double beatLength = BarLength / 4.0;
            double beats = (AudioSettings.dspTime - songStartTime) / beatLength;
            float height = 0.01f + 0.06f * crowdEnergy;
            for (int i = 0; i < crowdPeople.Count; i++)
            {
                float phase = (float)((beats + crowdOffset[i]) % 1.0);
                float bounce = Mathf.Abs(Mathf.Sin(phase * Mathf.PI)) * height;
                Vector3 p = crowdPeople[i].position;
                crowdPeople[i].position = new Vector3(p.x, crowdBaseY[i] + bounce, p.z);

                // v5c: hands go up once the crowd is hyped enough for this person, and come down as it cools.
                float target = crowdEnergy > armThreshold[i] ? 1f : 0f;
                armRaise[i] = Mathf.MoveTowards(armRaise[i], target, Time.deltaTime * (target > armRaise[i] ? 4f : 1.5f));
                float wave = Mathf.Sin((float)beats * Mathf.PI) * 8f * armRaise[i];   // a little sway with the beat
                crowdArms[i][0].localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(170f, 25f, armRaise[i]) + wave);
                crowdArms[i][1].localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-170f, -25f, armRaise[i]) - wave);
            }
        }

        void ApplyCameraView(bool player)
        {
            if (player)
            {
                // Standing on stage just behind the instruments, looking down at them and out at the crowd.
                cam.transform.position = new Vector3(0f, 1.6f, -1.3f);
                cam.transform.LookAt(new Vector3(0f, 0.7f, 1.2f));
            }
            else
            {
                // The original view, from the audience.
                cam.transform.position = new Vector3(0f, 1.3f, -1.8f);
                cam.transform.LookAt(new Vector3(0f, 1.0f, 0f));
            }
            playerViewApplied = player;
        }

        static Transform MakeBox(string name, Vector3 position, Vector3 size, Color color, Transform parent)
        {
            Transform t = GameObject.CreatePrimitive(PrimitiveType.Cube).transform;
            t.name = name;
            Destroy(t.GetComponent<Collider>());
            t.SetParent(parent);
            t.position = position;
            t.localScale = size;
            t.GetComponent<Renderer>().material = MakeMaterial(color);
            return t;
        }

        // ---------------- v2: Backing beat ----------------
        //
        // A basic rock beat counted in eighth notes (8 steps per bar):
        //   step:     0   1   2   3   4   5   6   7
        //   beat:     1   &   2   &   3   &   4   &
        //   hi-hat:   x   x   x   x   x   x   x   x
        //   kick:     x               x
        //   snare:            YOU             YOU      <- the gap the player fills
        //
        // Sounds are scheduled slightly ahead on Unity's audio clock (PlayScheduled),
        // so the beat stays steady even if a Unity frame is late.

        void RunBackingBeat()
        {
            if (!backingBeat)
            {
                backingWasOn = false;
                return;
            }

            double now = AudioSettings.dspTime;
            double stepLength = 60.0 / bpm / 2.0;   // one eighth note, in seconds
            if (!backingWasOn)
            {
                // Just switched on: join in on the next eighth note of the song's clock,
                // so the beat lines up with the chord changes.
                long stepIndex = (long)System.Math.Ceiling((now + 0.05 - songStartTime) / stepLength);
                if (stepIndex < 0) stepIndex = 0;
                nextStepTime = songStartTime + stepIndex * stepLength;
                step = (int)(stepIndex % 8);
                backingWasOn = true;
            }
            const double lookAhead = 0.1;            // schedule anything due in the next 0.1 s

            while (nextStepTime < now + lookAhead)
            {
                bool onTheBeat = step % 2 == 0;
                ScheduleBacking(hiHatClip, nextStepTime, backingVolume * (onTheBeat ? 0.5f : 0.3f));
                if (doubleKick)                      // v6: every half-beat, the metal "double kick"
                    ScheduleBacking(kickClip, nextStepTime, backingVolume * (onTheBeat ? 1f : 0.8f));
                else if (step == 0 || step == 4)     // beats 1 and 3
                    ScheduleBacking(kickClip, nextStepTime, backingVolume);
                if (crashOnBar && step == 0)         // v6: crash on beat 1 of every bar
                {
                    crashSource.volume = backingVolume * 0.5f;
                    crashSource.PlayScheduled(nextStepTime);
                }

                nextStepTime += stepLength;
                step = (step + 1) % 8;
            }
        }

        void ScheduleBacking(AudioClip clip, double time, float volume)
        {
            // Rotate through several AudioSources so a new sound never cuts off one still playing.
            AudioSource source = backingSources[nextBackingSource];
            nextBackingSource = (nextBackingSource + 1) % backingSources.Length;
            source.clip = clip;
            source.volume = volume;
            source.PlayScheduled(time);
        }

        // ---------------- Scene ----------------

        void BuildScene()
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                cam = new GameObject("Main Camera").AddComponent<Camera>();
                cam.tag = "MainCamera";
                cam.gameObject.AddComponent<AudioListener>();
            }

            if (FindFirstObjectByType<Light>() == null)
            {
                var light = new GameObject("Light").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }

            AudioClip snare = MakeSnareSound();

            // v1/v2: one snare in the middle.
            singleDrum = MakeDrum(new Drum
            {
                name = "Snare", xMin = 0.05f, xMax = 0.95f, height = 0.33f,
                diameter = drumWidth * AreaWidth, thickness = 0.08f,
                color = new Color(0.85f, 0.15f, 0.2f), clip = snare,
            });

            // v3: the kit, left to right. The crash is listed FIRST so that a high hit on the
            // far right counts as the cymbal; a low hit there falls through to the floor tom.
            kit.Add(MakeDrum(new Drum
            {
                name = "Crash", xMin = 0.75f, xMax = 1.00f, yMin = crashMinHeight, height = 0.62f,
                diameter = 0.42f, thickness = 0.015f,
                color = new Color(0.95f, 0.75f, 0.2f), clip = MakeCrashSound(),
            }));
            kit.Add(MakeDrum(new Drum
            {
                name = "High Tom", xMin = 0.00f, xMax = 0.33f, height = 0.38f,
                diameter = 0.36f, thickness = 0.12f,
                color = new Color(0.2f, 0.45f, 0.9f), clip = MakeTomSound(210f, 150f, "HighTom"),
            }));
            kit.Add(MakeDrum(new Drum
            {
                name = "Snare", xMin = 0.33f, xMax = 0.62f, height = 0.33f,
                diameter = 0.38f, thickness = 0.08f,
                color = new Color(0.85f, 0.15f, 0.2f), clip = snare,
            }));
            kit.Add(MakeDrum(new Drum
            {
                name = "Floor Tom", xMin = 0.62f, xMax = 1.00f, height = 0.28f,
                diameter = 0.44f, thickness = 0.18f,
                color = new Color(0.3f, 0.75f, 0.35f), clip = MakeTomSound(110f, 75f, "FloorTom"),
            }));

            left = new Hand { marker = MakeMarker("Left Hand", new Color(1f, 0.3f, 1f)) };
            right = new Hand { marker = MakeMarker("Right Hand", new Color(0.2f, 1f, 1f)) };
        }

        Drum MakeDrum(Drum d)
        {
            d.transform = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            d.transform.name = d.name;
            Destroy(d.transform.GetComponent<Collider>());   // hits come from motion, not collisions
            d.material = MakeMaterial(d.color);
            d.transform.GetComponent<Renderer>().material = d.material;
            float centerX = (d.xMin + d.xMax) * 0.5f;
            d.transform.position = new Vector3((centerX - 0.5f) * AreaWidth, AreaBottom + d.height * AreaHeight, 0f);
            return d;
        }

        void AnimateDrum(Drum d)
        {
            // Flash and squash on a hit, then settle back.
            d.flash = Mathf.MoveTowards(d.flash, 0f, Time.deltaTime * 4f);
            d.material.color = Color.Lerp(d.color, Color.white, d.flash * 0.8f);
            float squash = 1f - 0.35f * d.flash;
            float depth = keys.Contains(d) ? 0.35f : d.diameter;   // keys are long boxes, drums are round
            d.transform.localScale = new Vector3(d.diameter, d.thickness * squash, depth);
        }

        Transform MakeMarker(string name, Color color)
        {
            Transform t = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            t.name = name;
            Destroy(t.GetComponent<Collider>());
            t.localScale = Vector3.one * 0.08f;
            t.GetComponent<Renderer>().material = MakeMaterial(color);
            t.gameObject.SetActive(false);
            return t;
        }

        void MoveMarker(Hand hand)
        {
            hand.marker.gameObject.SetActive(hand.tracked);
            if (!hand.tracked) return;
            hand.marker.position = new Vector3((hand.x - 0.5f) * AreaWidth, AreaBottom + hand.y * AreaHeight, 0f);
        }

        static Material MakeMaterial(Color color)
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            var m = new Material(shader);
            m.color = color;
            return m;
        }

        // ---------------- Drum sounds, made from scratch ----------------

        // Snare: a short tone (the drum's body) plus a burst of noise (the snare wires).
        static AudioClip MakeSnareSound()
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 0.35f);
            float[] data = new float[length];
            var random = new System.Random(1);
            double phase = 0;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float pitch = 180f + 60f * Mathf.Exp(-t * 40f);
                phase += 2.0 * Mathf.PI * pitch / rate;
                float body = Mathf.Sin((float)phase) * Mathf.Exp(-t * 25f) * 0.6f;
                float wires = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 14f) * 0.7f;
                data[i] = (body + wires) * 0.8f;
            }
            return MakeClip("Snare", data, rate);
        }

        // Toms: a tone that slides down from startPitch to endPitch, with a little stick noise.
        // A high tom is a higher, shorter version of a floor tom.
        static AudioClip MakeTomSound(float startPitch, float endPitch, string name)
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 0.6f);
            float[] data = new float[length];
            var random = new System.Random(3);
            double phase = 0;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float pitch = endPitch + (startPitch - endPitch) * Mathf.Exp(-t * 12f);
                phase += 2.0 * Mathf.PI * pitch / rate;
                float body = Mathf.Sin((float)phase) * Mathf.Exp(-t * 7f);
                float stick = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 60f) * 0.3f;
                data[i] = (body + stick) * 0.8f;
            }
            return MakeClip(name, data, rate);
        }

        // Crash cymbal: long, bright, shimmering noise that fades slowly.
        static AudioClip MakeCrashSound()
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 1.8f);
            float[] data = new float[length];
            var random = new System.Random(4);
            float previous = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                float bright = noise - previous * 0.7f;   // tilt the noise toward high frequencies
                previous = noise;
                float shimmer = 1f + 0.15f * Mathf.Sin(t * 2f * Mathf.PI * 6f);
                data[i] = bright * Mathf.Exp(-t * 2.2f) * shimmer * 0.4f;
            }
            return MakeClip("Crash", data, rate);
        }

        // Backing kick: a low tone that drops quickly in pitch ("boom").
        static AudioClip MakeKickSound()
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 0.4f);
            float[] data = new float[length];
            double phase = 0;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float pitch = 50f + 100f * Mathf.Exp(-t * 35f);
                phase += 2.0 * Mathf.PI * pitch / rate;
                data[i] = Mathf.Sin((float)phase) * Mathf.Exp(-t * 9f) * 0.9f;
            }
            return MakeClip("Kick", data, rate);
        }

        // Backing hi-hat: very short, bright noise ("tss").
        static AudioClip MakeHiHatSound()
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 0.08f);
            float[] data = new float[length];
            var random = new System.Random(2);
            float previous = 0f;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float noise = (float)(random.NextDouble() * 2.0 - 1.0);
                float bright = noise - previous;   // keeps only the high, hissy part of the noise
                previous = noise;
                data[i] = bright * Mathf.Exp(-t * 60f) * 0.35f;
            }
            return MakeClip("HiHat", data, rate);
        }

        static AudioClip MakeClip(string name, float[] data, int rate)
        {
            AudioClip clip = AudioClip.Create(name, data.Length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------- On-screen status (for testing) ----------------

        void OnGUI()
        {
            bool connected = Time.realtimeSinceStartup - lastPacketRealtime < 1f;
            string mode = instrument == Instrument.Keyboard
                ? $"Keyboard (chord: {ChordName(CurrentChord())})"
                : (drumKit ? "Drum kit" : "Single drum");
            mode += backingBeat ? " + backing beat" : "";
            string status = connected
                ? $"{mode}    Hits: {hitCount}    Last: {lastDrumName} ({lastStrength:0.00})"
                : "Waiting for hand_tracker.py ... (run: python HandTracker/hand_tracker.py)";
            GUI.Label(new Rect(12, 12, 800, 24), status);
            if (connected)
                GUI.Label(new Rect(12, 34, 800, 24),
                    $"Left: {(left.tracked ? $"speed {left.downSpeed:0.0}  palm {left.palmSize:0.00}" : "not visible")}    " +
                    $"Right: {(right.tracked ? $"speed {right.downSpeed:0.0}  palm {right.palmSize:0.00}" : "not visible")}");
            // Switch instruments with an on-screen button.
            string label = instrument == Instrument.Drums ? "Switch to Keyboard" : "Switch to Drums";
            if (GUI.Button(new Rect(12, 60, 200, 36), label))
                instrument = instrument == Instrument.Drums ? Instrument.Keyboard : Instrument.Drums;
        }
    }
}