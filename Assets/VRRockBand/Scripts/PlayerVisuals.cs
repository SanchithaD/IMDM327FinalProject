// VR Rock Band — IMDM 327 Final Project
// PlayerVisuals: what the player sees in front of them, in player space:
// glowing hit pads for the current instrument, hand markers with motion trails,
// a floating chord / beat display (works inside the headset, unlike OnGUI), and a held guitar.
using UnityEngine;

namespace VRRockBand
{
    public class PlayerVisuals : MonoBehaviour
    {
        class Pad
        {
            public Transform tf;
            public Material mat;
            public Color color;
            public Vector3 baseScale;
            public float flash;
        }

        Transform playerSpace, padRoot, heldGuitar;
        Pad[] pads = new Pad[0];
        Transform[] handMarkers = new Transform[2];
        Material[] handMats = new Material[2];
        TrailRenderer[] trails = new TrailRenderer[2];
        Material[] beatMats = new Material[4];
        TextMesh titleText, chordText, statusText;
        Instrument bound;

        public void Build(Transform playerSpace)
        {
            this.playerSpace = playerSpace;
            padRoot = new GameObject("Pads").transform;
            padRoot.SetParent(playerSpace, false);

            for (int h = 0; h < 2; h++)
            {
                handMats[h] = BandKit.Lit(Color.white, 2f);
                handMarkers[h] = BandKit.Prim(PrimitiveType.Sphere, transform, Vector3.zero, Vector3.one * 0.06f, handMats[h], name: h == 0 ? "Left Hand" : "Right Hand").transform;
                trails[h] = handMarkers[h].gameObject.AddComponent<TrailRenderer>();
                trails[h].time = 0.25f;
                trails[h].widthMultiplier = 0.035f;
                trails[h].widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
                trails[h].material = BandKit.Glow(Color.white);
                trails[h].minVertexDistance = 0.01f;
            }

            titleText = BandKit.Text(playerSpace, "", new Vector3(0f, 0.47f, 0.05f), 0.045f, Color.white);
            chordText = BandKit.Text(playerSpace, "", new Vector3(0f, 0.41f, 0.05f), 0.035f, new Color(1f, 0.85f, 0.4f));
            statusText = BandKit.Text(playerSpace, "", new Vector3(0f, -0.5f, 0.05f), 0.025f, new Color(0.8f, 0.9f, 1f));
            for (int i = 0; i < 4; i++)
            {
                beatMats[i] = BandKit.Glow(new Color(1f, 1f, 1f, 0.2f));
                BandKit.Prim(PrimitiveType.Quad, playerSpace, new Vector3(-0.09f + i * 0.06f, 0.36f, 0.05f), new Vector3(0.04f, 0.015f, 1f), beatMats[i]);
            }

            // A guitar that hangs in front of you when you play guitar or bass.
            heldGuitar = new GameObject("Held Guitar").transform;
            heldGuitar.SetParent(playerSpace, false);
            heldGuitar.localPosition = new Vector3(0.05f, -0.32f, 0.12f);
            heldGuitar.localRotation = Quaternion.Euler(0f, 0f, 25f);
            BandKit.Prim(PrimitiveType.Cube, heldGuitar, Vector3.zero, new Vector3(0.34f, 0.4f, 0.06f), BandKit.Lit(new Color(0.75f, 0.1f, 0.1f)));
            BandKit.Prim(PrimitiveType.Cube, heldGuitar, new Vector3(-0.5f, 0.04f, 0f), new Vector3(0.65f, 0.055f, 0.035f), BandKit.Lit(new Color(0.25f, 0.15f, 0.08f)));
        }

        public void Bind(Instrument instrument)
        {
            if (bound != null) bound.ZoneHit -= OnZoneHit;
            bound = instrument;
            bound.ZoneHit += OnZoneHit;

            foreach (Pad p in pads) Destroy(p.tf.gameObject);
            PadZone[] zones = instrument.Zones;
            pads = new Pad[zones.Length];
            for (int i = 0; i < zones.Length; i++)
            {
                PadZone z = zones[i];
                var pad = new Pad { color = z.color, mat = BandKit.Glow(new Color(z.color.r, z.color.g, z.color.b, 0.22f)) };
                pad.baseScale = new Vector3(z.size.x, z.size.y, 1f);
                pad.tf = BandKit.Prim(PrimitiveType.Quad, padRoot, new Vector3(z.center.x, z.center.y, 0.1f), pad.baseScale, pad.mat, name: "Pad " + i).transform;
                if (!string.IsNullOrEmpty(z.label))
                {
                    TextMesh label = BandKit.Text(pad.tf, z.label, new Vector3(0f, 0f, -0.01f), 0.02f, Color.white);
                    // undo the pad's non-uniform scale so text is not squashed
                    label.transform.localScale = new Vector3(1f / pad.baseScale.x, 1f / pad.baseScale.y, 1f);
                }
                pads[i] = pad;
            }

            bool holdsGuitar = instrument.Part == BandPart.Guitar || instrument.Part == BandPart.Bass;
            heldGuitar.gameObject.SetActive(holdsGuitar);
            titleText.text = instrument.DisplayName.ToUpper();
            titleText.color = BandKit.PartColor(instrument.Part);
        }

        void OnZoneHit(int zone, float strength)
        {
            if (zone >= 0 && zone < pads.Length) pads[zone].flash = Mathf.Max(pads[zone].flash, strength);
        }

        public void SetVisible(bool visible)
        {
            padRoot.gameObject.SetActive(visible);
            titleText.gameObject.SetActive(visible);
            chordText.gameObject.SetActive(visible);
            statusText.gameObject.SetActive(visible);
            for (int h = 0; h < 2; h++) handMarkers[h].gameObject.SetActive(visible);
        }

        public void Animate(BandHands hands, RockBandSynth synth, Instrument instrument, string switchHint, float dt)
        {
            for (int i = 0; i < pads.Length; i++)
            {
                Pad p = pads[i];
                p.flash = Mathf.MoveTowards(p.flash, 0f, dt * 4f);
                float a = 0.22f + 0.7f * p.flash;
                p.mat.color = new Color(p.color.r, p.color.g, p.color.b, a);
                p.tf.localScale = Vector3.Scale(p.baseScale, new Vector3(1f + p.flash * 0.15f, 1f + p.flash * 0.15f, 1f));
            }

            HandState[] hs = { hands.Left, hands.Right };
            for (int h = 0; h < 2; h++)
            {
                bool show = hs[h].tracked && padRoot.gameObject.activeSelf;
                if (handMarkers[h].gameObject.activeSelf != show)
                {
                    handMarkers[h].gameObject.SetActive(show);
                    trails[h].Clear();
                }
                if (!show) continue;
                handMarkers[h].position = hs[h].world;
                Color c = hs[h].pinch ? Color.white : (h == 0 ? new Color(0.3f, 0.8f, 1f) : new Color(1f, 0.5f, 0.2f));
                handMats[h].color = c;
                handMats[h].SetColor("_EmissionColor", c * 2f);
                trails[h].startColor = new Color(c.r, c.g, c.b, 0.8f);
                trails[h].endColor = new Color(c.r, c.g, c.b, 0f);
            }

            int beatInBar = synth.StepInBar / 4;
            for (int i = 0; i < 4; i++)
                beatMats[i].color = i == beatInBar ? new Color(1f, 0.85f, 0.3f, 0.95f) : new Color(1f, 1f, 1f, 0.15f);

            chordText.text = synth.CurrentChordName + "  >  " + synth.NextChordName + "     " + Mathf.RoundToInt(synth.bpm) + " BPM";
            statusText.text = string.IsNullOrEmpty(switchHint) ? instrument.Status : switchHint;
        }
    }
}
