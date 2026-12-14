// Air Drums — AirDrum
//   v1:   one drum, motion-based hit, no help
//   v1.1: count a hit when tracking drops mid-swing
//   v2:   optional backing beat (kick + hi-hat) that leaves a gap on beats 2 and 4
//         for the player's snare. Turn "Backing Beat" on/off to compare v1 and v2.
//
// Setup: new scene -> empty GameObject -> Add Component -> AirDrum -> press Play.
// It builds the drum, the hand markers, and the sound itself, and reads hands from
// HandReceiver (added automatically). Run HandTracker/hand_tracker.py at the same time.
//
// HOW A HIT IS DETECTED (motion-based, see DESIGN_LOG.md):
//   1. The hand starts moving DOWN faster than minDownSpeed   -> a swing has started
//   2. While swinging, remember the fastest speed (the peak)
//   3. When the speed suddenly drops below stopFraction x peak -> the hand "hit" something
//      (this is the moment your hand stops in the air, like hitting an invisible drumhead)
//   4. The peak speed decides how hard the hit was
//
// v1 gives the player no help: the sound plays the moment you hit, and only if your
// hand is over the drum.

using UnityEngine;

namespace AirDrums
{
    [RequireComponent(typeof(HandReceiver))]
    public class AirDrum : MonoBehaviour
    {
        [Header("Hit detection (speeds are in webcam-image heights per second)")]
        [Tooltip("The hand must move down at least this fast to count as a swing.")]
        public float minDownSpeed = 0.6f;

        [Tooltip("A swing this fast or faster counts as the hardest possible hit.")]
        public float hardestHitSpeed = 4f;

        [Tooltip("The hit happens when downward speed drops below this fraction of the swing's peak (the 'sudden stop').")]
        [Range(0.1f, 0.9f)] public float stopFraction = 0.35f;

        [Tooltip("Minimum time between two hits from the same hand (seconds), so one swing can't count twice.")]
        public float cooldown = 0.12f;

        [Header("Drum")]
        [Tooltip("How much of the webcam image's width counts as 'over the drum' (centered).")]
        [Range(0.1f, 1f)] public float drumWidth = 0.9f;

        [Tooltip("Harder hits play louder.")]
        public bool hitStrengthControlsVolume = true;

        [Tooltip("Optional: drag a drum sample here. If empty, a snare sound is generated in code.")]
        public AudioClip drumClip;

        [Header("v2: Backing beat")]
        [Tooltip("On = v2 (a band plays with you). Off = v1 (just you).")]
        public bool backingBeat = false;

        [Tooltip("Tempo of the backing beat, in beats per minute.")]
        public float bpm = 100f;

        [Range(0f, 1f)] public float backingVolume = 0.6f;

        // Where the webcam image is drawn in the 3D scene (meters)
        const float AreaWidth = 1.6f, AreaHeight = 1.2f, AreaBottom = 0.4f, DrumHeight = 0.8f;

        class Hand
        {
            public Transform marker;
            public bool tracked, hasPrevious, swinging;
            public float x, y, previousY, downSpeed, peak;
            public double previousTime, lastHitTime = -10;
        }

        HandReceiver receiver;
        AudioSource audioSource;
        Hand left, right;
        Transform drum;
        Material drumMaterial;
        Color drumColor = new Color(0.85f, 0.15f, 0.2f);
        float flash;
        int hitCount;
        float lastStrength;
        float lastPacketRealtime = -10f;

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
            if (drumClip == null) drumClip = MakeSnareSound();

            kickClip = MakeKickSound();
            hiHatClip = MakeHiHatSound();
            backingSources = new AudioSource[8];
            for (int i = 0; i < backingSources.Length; i++)
            {
                backingSources[i] = gameObject.AddComponent<AudioSource>();
                backingSources[i].playOnAwake = false;
            }

            BuildScene();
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

            // Drum flashes and squashes on a hit, then settles back.
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 4f);
            drumMaterial.color = Color.Lerp(drumColor, Color.white, flash * 0.8f);
            float squash = 1f - 0.35f * flash;
            drum.localScale = new Vector3(DrumDiameter, 0.08f * squash, DrumDiameter);
        }

        float DrumDiameter => drumWidth * AreaWidth;

        void ProcessSample(Hand hand, HandSample s)
        {
            if (!s.tracked)
            {
                // Fast swings blur or leave the frame, so the webcam loses the hand right at the hit.
                // If the hand vanishes mid-swing, count it as a hit instead of throwing it away.
                if (hand.swinging && Mathf.Abs(hand.x - 0.5f) <= drumWidth * 0.5f)
                {
                    float strength = Mathf.InverseLerp(minDownSpeed, hardestHitSpeed, hand.peak);
                    PlayHit(strength);
                    hand.lastHitTime = s.time;
                }
                // Then forget its motion so the jump back in isn't read as a new swing.
                hand.tracked = hand.hasPrevious = hand.swinging = false;
                return;
            }

            hand.tracked = true;
            hand.x = s.x;
            hand.y = s.y;

            if (hand.hasPrevious)
            {
                double dt = s.time - hand.previousTime;
                if (dt > 0.001 && dt < 0.25)
                {
                    float rawDownSpeed = (hand.previousY - s.y) / (float)dt;   // positive = moving down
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

                if (Mathf.Abs(hand.x - 0.5f) <= drumWidth * 0.5f)   // only if the hand is over the drum
                {
                    // Step 4: how hard was it? 0 = barely a swing, 1 = hardest hit
                    float strength = Mathf.InverseLerp(minDownSpeed, hardestHitSpeed, hand.peak);
                    PlayHit(strength);
                }
            }
        }

        void PlayHit(float strength)
        {
            float volume = hitStrengthControlsVolume ? Mathf.Lerp(0.25f, 1f, strength) : 1f;
            audioSource.PlayOneShot(drumClip, volume);
            flash = Mathf.Max(flash, 0.4f + 0.6f * strength);
            hitCount++;
            lastStrength = strength;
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
            if (!backingWasOn)
            {
                // Just switched on: start a new bar shortly from now.
                nextStepTime = now + 0.1;
                step = 0;
                backingWasOn = true;
            }

            double stepLength = 60.0 / bpm / 2.0;   // one eighth note, in seconds
            const double lookAhead = 0.1;            // schedule anything due in the next 0.1 s

            while (nextStepTime < now + lookAhead)
            {
                bool onTheBeat = step % 2 == 0;
                ScheduleBacking(hiHatClip, nextStepTime, backingVolume * (onTheBeat ? 0.5f : 0.3f));
                if (step == 0 || step == 4)          // beats 1 and 3
                    ScheduleBacking(kickClip, nextStepTime, backingVolume);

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
            cam.transform.position = new Vector3(0f, 1.3f, -1.8f);
            cam.transform.LookAt(new Vector3(0f, 1.0f, 0f));

            if (FindFirstObjectByType<Light>() == null)
            {
                var light = new GameObject("Light").AddComponent<Light>();
                light.type = LightType.Directional;
                light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            }

            drum = GameObject.CreatePrimitive(PrimitiveType.Cylinder).transform;
            drum.name = "Drum";
            Destroy(drum.GetComponent<Collider>());   // hits come from motion, not collisions
            drum.position = new Vector3(0f, DrumHeight, 0f);
            drumMaterial = MakeMaterial(drumColor);
            drum.GetComponent<Renderer>().material = drumMaterial;

            left = new Hand { marker = MakeMarker("Left Hand", new Color(1f, 0.3f, 1f)) };
            right = new Hand { marker = MakeMarker("Right Hand", new Color(0.2f, 1f, 1f)) };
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
            Vector3 target = new Vector3((hand.x - 0.5f) * AreaWidth, AreaBottom + hand.y * AreaHeight, 0f);
            hand.marker.position = target;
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

        // The player's drum: a snare. A short tone (the drum's body) plus a burst of
        // noise (the snare wires) that rattles a bit longer.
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
            string status = connected
                ? $"{(backingBeat ? "v2 (backing beat)" : "v1 (just you)")}    Hits: {hitCount}    Last hit strength: {lastStrength:0.00}"
                : "Waiting for hand_tracker.py ... (run: python3 HandTracker/hand_tracker.py)";
            GUI.Label(new Rect(12, 12, 700, 24), status);
            if (connected)
                GUI.Label(new Rect(12, 34, 700, 24),
                    $"Left: {(left.tracked ? $"speed {left.downSpeed:0.0}" : "not visible")}    " +
                    $"Right: {(right.tracked ? $"speed {right.downSpeed:0.0}" : "not visible")}");
        }
    }
}