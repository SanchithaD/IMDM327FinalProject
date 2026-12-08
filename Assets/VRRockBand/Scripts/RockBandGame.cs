// VR Rock Band — IMDM 327 Final Project
// RockBandGame: drop this one component on an empty GameObject and press Play.
// It creates the synth, hand input, stage, and player visuals, and handles switching
// instruments (you walk over and replace that bandmate).
//
// Desktop controls: 1-4 pick an instrument, Space = test hit, B = backing band on/off,
// P = next chord progression, Up/Down = tempo, Tab = crowd camera, I = input source, H = help.
// Headset / webcam: hold BOTH hands pinched for 1 second to switch to the next instrument.
using UnityEngine;

namespace VRRockBand
{
    [DisallowMultipleComponent]
    public class RockBandGame : MonoBehaviour
    {
        public BandPart startingPart = BandPart.Guitar;
        [Tooltip("Glide the camera / XR rig to the instrument you pick.")]
        public bool moveToInstrument = true;
        [Tooltip("Desktop/webcam: how far in front of the camera your virtual hands appear (m).")]
        public float desktopReach = 1.1f;
        public float switchHoldSeconds = 1.0f;
        public bool showHelp = true;

        RockBandSynth synth;
        BandHands hands;
        BandStage stage;
        PlayerVisuals visuals;
        Instrument[] instruments;
        Instrument current;
        Transform playerSpace;
        Camera cam;
        bool overview;
        float pinchHold;
        bool switchLatched;
        Vector3 desktopTargetPos;
        Quaternion desktopTargetRot;
        GUIStyle boxStyle;

        static readonly KeyCode[] PartKeys = { KeyCode.Alpha3, KeyCode.Alpha2, KeyCode.Alpha1, KeyCode.Alpha4 }; // Drums, Bass, Guitar, Keys
        static readonly BandPart[] CycleOrder = { BandPart.Guitar, BandPart.Bass, BandPart.Drums, BandPart.Keys };

        static System.Reflection.PropertyInfo xrActiveProp;
        static bool xrSearched;
        // XRSettings.isDeviceActive, looked up by reflection so the VR module is optional.
        static bool InHeadset
        {
            get
            {
                if (!xrSearched)
                {
                    xrSearched = true;
                    foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var t = asm.GetType("UnityEngine.XR.XRSettings");
                        if (t != null) { xrActiveProp = t.GetProperty("isDeviceActive"); break; }
                    }
                }
                try { return xrActiveProp != null && (bool)xrActiveProp.GetValue(null); }
                catch { return false; }
            }
        }

        void Awake()
        {
            synth = GetComponent<RockBandSynth>();
            if (synth == null) synth = gameObject.AddComponent<RockBandSynth>();
            hands = GetComponent<BandHands>();
            if (hands == null) hands = gameObject.AddComponent<BandHands>();

            playerSpace = new GameObject("Player Space").transform;
            playerSpace.SetParent(transform, false);
            hands.playerSpace = playerSpace;

            stage = new GameObject("Stage").AddComponent<BandStage>();
            stage.transform.SetParent(transform, false);
            stage.Build();

            visuals = new GameObject("Player Visuals").AddComponent<PlayerVisuals>();
            visuals.transform.SetParent(transform, false);
            visuals.Build(playerSpace);

            instruments = new Instrument[4];
            instruments[(int)BandPart.Drums] = new DrumsInstrument(synth);
            instruments[(int)BandPart.Bass] = new BassInstrument(synth);
            instruments[(int)BandPart.Guitar] = new GuitarInstrument(synth);
            instruments[(int)BandPart.Keys] = new KeysInstrument(synth);
            foreach (Instrument inst in instruments)
                inst.ZoneHit += (zone, strength) => stage.AddHype(strength * 0.05f);
        }

        void Start()
        {
            cam = Camera.main;
            if (cam != null && !InHeadset)
            {
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.02f, 0.01f, 0.04f);
                cam.nearClipPlane = 0.05f;
            }
            SelectInstrument(startingPart, instant: true);
        }

        public void SelectInstrument(BandPart part, bool instant = false)
        {
            current?.Reset();
            current = instruments[(int)part];
            current.Reset();
            synth.PlayerPart = part;
            stage.SetPlayerPart(part);
            visuals.Bind(current);
            overview = false;
            if (moveToInstrument) MoveRigTo(part, instant);
        }

        void MoveRigTo(BandPart part, bool instant)
        {
            if (cam == null) return;
            Vector3 feet = stage.transform.TransformPoint(BandStage.Spots[(int)part]);
            if (InHeadset)
            {
                // Move the XR rig so the player's head lands on the spot, facing the crowd (-Z).
                Transform rig = cam.transform.root;
                rig.rotation = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Inverse(Quaternion.Euler(0f, cam.transform.localEulerAngles.y, 0f));
                Vector3 headOffset = cam.transform.position - rig.position;
                rig.position = new Vector3(feet.x - headOffset.x, feet.y, feet.z - headOffset.z);
            }
            else
            {
                desktopTargetPos = feet + new Vector3(0f, 1.65f, 0.55f);
                desktopTargetRot = Quaternion.Euler(14f, 180f, 0f);
                if (instant) cam.transform.SetPositionAndRotation(desktopTargetPos, desktopTargetRot);
            }
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            float dt = Time.deltaTime, t = Time.time;
            HandleKeys();
            UpdateDesktopCamera(dt);
            UpdatePlayerSpace();

            hands.Tick(dt);
            string hint = HandleSwitchGesture(dt);
            if (!overview) current.Tick(hands, t);

            float playerHit = synth.ConsumePlayerHit(current.Part);
            if (playerHit > 0f) stage.AddHype(playerHit * 0.04f);

            stage.Animate(synth, dt);
            visuals.SetVisible(!overview);
            visuals.Animate(hands, synth, current, hint, dt);
        }

        void HandleKeys()
        {
            for (int p = 0; p < 4; p++)
                if (BandInput.GetKeyDown(PartKeys[p])) SelectInstrument((BandPart)p);
            if (BandInput.GetKeyDown(KeyCode.Space)) current.ManualTrigger(hands, Time.time);
            if (BandInput.GetKeyDown(KeyCode.B)) synth.backingBand = !synth.backingBand;
            if (BandInput.GetKeyDown(KeyCode.P))
                synth.progression = (ProgressionPreset)(((int)synth.progression + 1) % 4);
            if (BandInput.GetKeyDown(KeyCode.UpArrow)) synth.bpm = Mathf.Min(200f, synth.bpm + 4f);
            if (BandInput.GetKeyDown(KeyCode.DownArrow)) synth.bpm = Mathf.Max(70f, synth.bpm - 4f);
            if (BandInput.GetKeyDown(KeyCode.Tab) && !InHeadset) overview = !overview;
            if (BandInput.GetKeyDown(KeyCode.H)) showHelp = !showHelp;
            if (BandInput.GetKeyDown(KeyCode.I)) hands.mode = (HandInputMode)(((int)hands.mode + 1) % System.Enum.GetValues(typeof(HandInputMode)).Length);
        }

        void UpdateDesktopCamera(float dt)
        {
            if (cam == null || InHeadset) return;
            Vector3 pos = overview ? new Vector3(0f, 4.2f, -9.5f) : desktopTargetPos;
            Quaternion rot = overview ? Quaternion.LookRotation(new Vector3(0f, 1.6f, 2.5f) - pos) : desktopTargetRot;
            float k = 1f - Mathf.Exp(-dt * 4f);
            cam.transform.SetPositionAndRotation(Vector3.Lerp(cam.transform.position, pos, k), Quaternion.Slerp(cam.transform.rotation, rot, k));
        }

        /// Player space sits at chest height. In the headset it's at your body; on desktop it's
        /// pushed out in front of the camera so you can see your virtual hands and the pads.
        void UpdatePlayerSpace()
        {
            if (cam == null) return;
            Vector3 fwd = cam.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
            fwd.Normalize();
            bool xr = hands.ActiveSource == HandInputMode.XRHands;
            float reach = xr ? 0.15f : desktopReach;
            float drop = xr ? 0.45f : 0.3f;
            playerSpace.SetPositionAndRotation(cam.transform.position + fwd * reach + Vector3.down * drop, Quaternion.LookRotation(fwd));
        }

        string HandleSwitchGesture(float dt)
        {
            bool bothPinch = hands.Left.tracked && hands.Right.tracked && hands.Left.pinch && hands.Right.pinch
                             && hands.ActiveSource != HandInputMode.MouseSimulation;
            if (!bothPinch)
            {
                pinchHold = 0f;
                switchLatched = false;
                return null;
            }
            if (switchLatched) return null;
            pinchHold += dt;
            if (pinchHold >= switchHoldSeconds)
            {
                switchLatched = true;
                int i = System.Array.IndexOf(CycleOrder, current.Part);
                SelectInstrument(CycleOrder[(i + 1) % CycleOrder.Length]);
                return null;
            }
            int bar = Mathf.RoundToInt(pinchHold / switchHoldSeconds * 10f);
            return "Switching instrument " + new string('|', bar) + new string('.', 10 - bar);
        }

        void OnGUI()
        {
            if (!showHelp || InHeadset) return;
            if (boxStyle == null)
            {
                boxStyle = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 13, richText = true, wordWrap = true };
                boxStyle.normal.textColor = Color.white;
            }
            string text =
                $"<b>VR ROCK BAND</b>   input: <b>{hands.ActiveSource}</b>   hype: {Mathf.RoundToInt(stage.Hype * 100)}%\n" +
                $"Playing: <b>{current.DisplayName}</b>   chord: <b>{synth.CurrentChordName}</b>   {synth.progression}   {Mathf.RoundToInt(synth.bpm)} BPM   backing: {(synth.backingBand ? "on" : "off")}\n\n" +
                current.Instructions + "\n\n" +
                "<b>Keys</b>  1 Guitar  2 Bass  3 Drums  4 Keys  |  Space test hit  |  B backing  |  P progression  |  Up/Down tempo  |  Tab crowd view  |  I input  |  H hide\n" +
                (hands.ActiveSource == HandInputMode.MouseSimulation
                    ? "<b>Mouse sim</b>  mouse = right hand (flick down to hit/strum), click = pinch  |  W/S or scroll = left hand height, Q = left pinch  |  hold Shift = move left hand"
                    : "Hold BOTH hands pinched for 1 s to switch instrument.");
            float w = Mathf.Min(560f, Screen.width - 24f);
            GUI.Box(new Rect(Screen.width - w - 12f, 12f, w, 200f), text, boxStyle);
        }
    }
}
