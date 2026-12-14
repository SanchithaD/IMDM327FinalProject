// Air Drums — AirDrum (v1: one drum, motion-based hit, no help)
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
        [Range(0.1f, 1f)] public float drumWidth = 2.0f;

        [Tooltip("Harder hits play louder.")]
        public bool hitStrengthControlsVolume = true;

        [Tooltip("Optional: drag a drum sample here. If empty, a drum sound is generated in code.")]
        public AudioClip drumClip;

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

        void Start()
        {
            receiver = GetComponent<HandReceiver>();
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.playOnAwake = false;
            if (drumClip == null) drumClip = MakeDrumSound();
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

        // A short drum hit made from scratch: a low tone that drops in pitch (the body
        // of the drum) plus a quick burst of noise (the attack of the stick).
        static AudioClip MakeDrumSound()
        {
            int rate = AudioSettings.outputSampleRate;
            int length = (int)(rate * 0.5f);
            float[] data = new float[length];
            var random = new System.Random(1);
            double phase = 0;
            for (int i = 0; i < length; i++)
            {
                float t = i / (float)rate;
                float pitch = 70f + 110f * Mathf.Exp(-t * 30f);
                phase += 2.0 * Mathf.PI * pitch / rate;
                float body = Mathf.Sin((float)phase) * Mathf.Exp(-t * 10f);
                float attack = (float)(random.NextDouble() * 2.0 - 1.0) * Mathf.Exp(-t * 40f) * 0.5f;
                data[i] = (body + attack) * 0.8f;
            }
            AudioClip clip = AudioClip.Create("AirDrum", length, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        // ---------------- On-screen status (for testing) ----------------

        void OnGUI()
        {
            bool connected = Time.realtimeSinceStartup - lastPacketRealtime < 1f;
            string status = connected
                ? $"Hits: {hitCount}    Last hit strength: {lastStrength:0.00}"
                : "Waiting for hand_tracker.py ... (run: python3 HandTracker/hand_tracker.py)";
            GUI.Label(new Rect(12, 12, 700, 24), status);
            if (connected)
                GUI.Label(new Rect(12, 34, 700, 24),
                    $"Left: {(left.tracked ? $"speed {left.downSpeed:0.0}" : "not visible")}    " +
                    $"Right: {(right.tracked ? $"speed {right.downSpeed:0.0}" : "not visible")}");
        }
    }
}
