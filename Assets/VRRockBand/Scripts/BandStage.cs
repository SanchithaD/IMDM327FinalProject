// VR Rock Band — IMDM 327 Final Project
// BandStage: builds a placeholder concert venue out of Unity primitives at runtime
// (stage, truss, spotlights, amps, drum kit, keyboard, bandmates, crowd), then animates
// it to the music. Every prop is a primitive, so each one can later be replaced by a
// Blender model (see the seminar topic) without touching the gameplay code.
using UnityEngine;

namespace VRRockBand
{
    public static class BandKit
    {
        static Shader litShader, spriteShader;
        static Font font;

        public static Material Lit(Color color, float emission = 0f)
        {
            if (litShader == null) litShader = Shader.Find("Universal Render Pipeline/Lit");
            if (litShader == null) litShader = Shader.Find("Standard");
            var m = new Material(litShader) { color = color };
            if (emission > 0f)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * emission);
            }
            return m;
        }

        public static Material Glow(Color color)
        {
            if (spriteShader == null) spriteShader = Shader.Find("Sprites/Default");
            return new Material(spriteShader) { color = color };
        }

        public static GameObject Prim(PrimitiveType type, Transform parent, Vector3 localPos, Vector3 scale,
            Material mat, Vector3 euler = default, string name = null)
        {
            GameObject g = GameObject.CreatePrimitive(type);
            if (name != null) g.name = name;
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            g.transform.localEulerAngles = euler;
            g.transform.localScale = scale;
            Collider c = g.GetComponent<Collider>();
            if (c != null) Object.Destroy(c);
            g.GetComponent<Renderer>().sharedMaterial = mat;
            return g;
        }

        public static TextMesh Text(Transform parent, string text, Vector3 localPos, float height, Color color,
            TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            var g = new GameObject("Text");
            g.transform.SetParent(parent, false);
            g.transform.localPosition = localPos;
            var tm = g.AddComponent<TextMesh>();
            tm.text = text;
            tm.fontSize = 64;
            tm.characterSize = height * 10f / tm.fontSize;
            tm.anchor = anchor;
            tm.alignment = TextAlignment.Center;
            tm.color = color;
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null)
            {
                tm.font = font;
                g.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            return tm;
        }

        public static Color PartColor(BandPart part)
        {
            switch (part)
            {
                case BandPart.Drums: return new Color(0.75f, 0.3f, 1f);
                case BandPart.Bass: return new Color(0.2f, 0.55f, 1f);
                case BandPart.Guitar: return new Color(1f, 0.4f, 0.1f);
                default: return new Color(0.25f, 1f, 0.55f);
            }
        }
    }

    public class BandStage : MonoBehaviour
    {
        // Feet position + facing for each instrument (the band faces the crowd at -Z).
        public static readonly Vector3[] Spots =
        {
            new Vector3(0f, 0.9f, 3.9f),     // Drums (on riser)
            new Vector3(2.3f, 0.5f, 1.5f),   // Bass
            new Vector3(-2.3f, 0.5f, 1.5f),  // Guitar
            new Vector3(4.4f, 0.5f, 3.4f),   // Keys
        };

        class Bandmate
        {
            public GameObject root;
            public Transform body, leftArm, rightArm, head;
            public float swing, baseY;
        }

        class Fan
        {
            public Transform root, leftArm, rightArm;
            public float phase, baseY, armUp;
        }

        readonly Bandmate[] bandmates = new Bandmate[4];
        readonly Light[] spotlights = new Light[4];
        Material[] lightBarMats;
        Fan[] crowd;
        Material backdropMat;
        TextMesh chordSign;
        float hype;
        int playerPart = -1;

        public float Hype => hype;

        public void Build()
        {
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.10f, 0.08f, 0.14f);

            var dirGo = new GameObject("Venue Light");
            dirGo.transform.SetParent(transform, false);
            dirGo.transform.rotation = Quaternion.Euler(50f, 160f, 0f);
            var dir = dirGo.AddComponent<Light>();
            dir.type = LightType.Directional;
            dir.intensity = 0.35f;
            dir.color = new Color(0.6f, 0.6f, 0.85f);

            Material floor = BandKit.Lit(new Color(0.06f, 0.06f, 0.07f));
            Material stageMat = BandKit.Lit(new Color(0.14f, 0.12f, 0.12f));
            Material metal = BandKit.Lit(new Color(0.35f, 0.35f, 0.38f));
            Material black = BandKit.Lit(new Color(0.03f, 0.03f, 0.03f));
            backdropMat = BandKit.Lit(new Color(0.05f, 0.03f, 0.08f), 0.4f);

            BandKit.Prim(PrimitiveType.Plane, transform, new Vector3(0f, 0f, -3f), new Vector3(4f, 1f, 3f), floor, name: "Venue Floor");
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(0f, 0.25f, 2.6f), new Vector3(12f, 0.5f, 6f), stageMat, name: "Stage");
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(0f, 3.2f, 5.75f), new Vector3(13f, 6.4f, 0.3f), backdropMat, name: "Backdrop");
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(0f, 0.7f, 4.1f), new Vector3(3.6f, 0.4f, 2.4f), stageMat, name: "Drum Riser");

            // Truss
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(0f, 5.4f, 0.4f), new Vector3(12.4f, 0.25f, 0.25f), metal, name: "Truss");
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(-6.1f, 2.7f, 0.4f), new Vector3(0.25f, 5.4f, 0.25f), metal);
            BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(6.1f, 2.7f, 0.4f), new Vector3(0.25f, 5.4f, 0.25f), metal);

            // Front light bar segments (pulse with the drums)
            lightBarMats = new Material[12];
            for (int i = 0; i < lightBarMats.Length; i++)
            {
                lightBarMats[i] = BandKit.Lit(Color.white, 1f);
                float x = -5.5f + i;
                BandKit.Prim(PrimitiveType.Cube, transform, new Vector3(x, 0.52f, -0.38f), new Vector3(0.8f, 0.06f, 0.06f), lightBarMats[i]);
            }

            // Band name on the backdrop + a big chord sign the crowd can read
            BandKit.Text(transform, "THE VR ROCK BAND", new Vector3(0f, 5.0f, 5.55f), 0.7f, new Color(1f, 0.35f, 0.15f));
            chordSign = BandKit.Text(transform, "", new Vector3(0f, 3.9f, 5.55f), 0.45f, new Color(1f, 0.9f, 0.6f));

            for (int p = 0; p < 4; p++)
            {
                BuildInstrumentProps((BandPart)p, metal, black);
                bandmates[p] = BuildBandmate((BandPart)p);
                spotlights[p] = BuildSpotlight((BandPart)p);
            }
            BuildCrowd();
        }

        void BuildInstrumentProps(BandPart part, Material metal, Material black)
        {
            var root = new GameObject(part + " Props").transform;
            root.SetParent(transform, false);
            root.localPosition = Spots[(int)part];
            root.localRotation = Quaternion.Euler(0f, 180f, 0f);   // local +Z now points at the crowd
            Color c = BandKit.PartColor(part);
            Material shell = BandKit.Lit(c * 0.7f);
            Material chrome = BandKit.Lit(new Color(0.85f, 0.75f, 0.35f));

            switch (part)
            {
                case BandPart.Drums:
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0f, 0.36f, 0.75f), new Vector3(0.7f, 0.22f, 0.7f), shell, new Vector3(90f, 0f, 0f), "Kick Drum");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(-0.42f, 0.72f, 0.45f), new Vector3(0.36f, 0.08f, 0.36f), BandKit.Lit(Color.white * 0.85f), name: "Snare");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0.05f, 0.92f, 0.72f), new Vector3(0.3f, 0.12f, 0.3f), shell, new Vector3(-20f, 0f, 0f), "Tom 1");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0.42f, 0.92f, 0.62f), new Vector3(0.32f, 0.12f, 0.32f), shell, new Vector3(-20f, 0f, 0f), "Tom 2");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(-0.78f, 1.0f, 0.4f), new Vector3(0.42f, 0.01f, 0.42f), chrome, name: "Hi-hat");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0.8f, 1.38f, 0.62f), new Vector3(0.6f, 0.01f, 0.6f), chrome, new Vector3(-12f, 0f, 0f), "Crash");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0f, 0.25f, -0.1f), new Vector3(0.4f, 0.25f, 0.4f), black, name: "Throne");
                    break;
                case BandPart.Keys:
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0f, 0.95f, 0.5f), new Vector3(1.3f, 0.09f, 0.38f), black, name: "Keyboard");
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0f, 1.0f, 0.45f), new Vector3(1.15f, 0.02f, 0.2f), BandKit.Lit(Color.white), name: "Keys");
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(-0.5f, 0.45f, 0.5f), new Vector3(0.05f, 0.9f, 0.05f), metal);
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0.5f, 0.45f, 0.5f), new Vector3(0.05f, 0.9f, 0.05f), metal);
                    break;
                default:
                    // Amp stack behind the player + mic stand in front
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0f, 0.55f, -0.8f), new Vector3(0.95f, 1.1f, 0.5f), black, name: "Amp Cab");
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0f, 1.32f, -0.8f), new Vector3(0.95f, 0.42f, 0.5f), BandKit.Lit(new Color(0.12f, 0.1f, 0.08f)), name: "Amp Head");
                    BandKit.Prim(PrimitiveType.Cube, root, new Vector3(0f, 0.55f, -0.54f), new Vector3(0.85f, 0.95f, 0.02f), BandKit.Lit(c * 0.25f, 0.6f), name: "Amp Grill");
                    BandKit.Prim(PrimitiveType.Cylinder, root, new Vector3(0f, 0.75f, 0.75f), new Vector3(0.025f, 0.75f, 0.025f), metal, name: "Mic Stand");
                    BandKit.Prim(PrimitiveType.Sphere, root, new Vector3(0f, 1.55f, 0.72f), Vector3.one * 0.07f, metal, name: "Mic");
                    break;
            }
        }

        Bandmate BuildBandmate(BandPart part)
        {
            var b = new Bandmate();
            b.root = new GameObject(part + " Bandmate");
            Transform r = b.root.transform;
            r.SetParent(transform, false);
            Vector3 feet = Spots[(int)part];
            bool seated = part == BandPart.Drums;
            r.localPosition = feet + (seated ? new Vector3(0f, -0.25f, 0.1f) : Vector3.zero);
            r.localRotation = Quaternion.Euler(0f, 180f, 0f);

            Color c = BandKit.PartColor(part);
            Material shirt = BandKit.Lit(c * 0.85f);
            Material skin = BandKit.Lit(new Color(0.85f, 0.65f, 0.5f));
            b.body = BandKit.Prim(PrimitiveType.Capsule, r, new Vector3(0f, 1.05f, 0f), new Vector3(0.45f, 0.55f, 0.32f), shirt).transform;
            b.head = BandKit.Prim(PrimitiveType.Sphere, r, new Vector3(0f, 1.78f, 0f), Vector3.one * 0.3f, skin).transform;
            b.leftArm = MakeArm(r, new Vector3(-0.3f, 1.42f, 0f), shirt);
            b.rightArm = MakeArm(r, new Vector3(0.3f, 1.42f, 0f), shirt);
            b.baseY = b.body.localPosition.y;

            if (part == BandPart.Guitar || part == BandPart.Bass)
            {
                Material wood = BandKit.Lit(part == BandPart.Guitar ? new Color(0.75f, 0.1f, 0.1f) : new Color(0.1f, 0.2f, 0.6f));
                Material neck = BandKit.Lit(new Color(0.25f, 0.15f, 0.08f));
                float neckLength = part == BandPart.Bass ? 0.8f : 0.65f;
                var axe = new GameObject("Guitar").transform;
                axe.SetParent(r, false);
                axe.localPosition = new Vector3(0.05f, 1.0f, 0.22f);
                axe.localRotation = Quaternion.Euler(0f, 0f, 28f);
                BandKit.Prim(PrimitiveType.Cube, axe, Vector3.zero, new Vector3(0.36f, 0.42f, 0.07f), wood);
                BandKit.Prim(PrimitiveType.Cube, axe, new Vector3(-0.18f - neckLength * 0.5f, 0.05f, 0f), new Vector3(neckLength, 0.06f, 0.04f), neck);
            }
            return b;
        }

        static Transform MakeArm(Transform parent, Vector3 shoulder, Material mat)
        {
            var pivot = new GameObject("Arm").transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = shoulder;
            BandKit.Prim(PrimitiveType.Capsule, pivot, new Vector3(0f, -0.3f, 0f), new Vector3(0.12f, 0.3f, 0.12f), mat);
            pivot.localRotation = Quaternion.Euler(-40f, 0f, 0f);
            return pivot;
        }

        Light BuildSpotlight(BandPart part)
        {
            Vector3 target = Spots[(int)part] + Vector3.up * 1.2f;
            var go = new GameObject(part + " Spotlight");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(target.x * 0.8f, 5.3f, 0.4f);
            go.transform.LookAt(transform.TransformPoint(target));
            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = BandKit.PartColor(part);
            l.range = 14f;
            l.spotAngle = 32f;
            l.intensity = 3f;
            return l;
        }

        void BuildCrowd()
        {
            var root = new GameObject("Crowd").transform;
            root.SetParent(transform, false);
            var list = new System.Collections.Generic.List<Fan>();
            var rng = new System.Random(327);
            for (int row = 0; row < 6; row++)
            {
                for (int col = 0; col < 10; col++)
                {
                    float x = -5.4f + col * 1.2f + (float)(rng.NextDouble() - 0.5) * 0.5f;
                    float z = -1.6f - row * 1.1f + (float)(rng.NextDouble() - 0.5) * 0.4f;
                    Color c = Color.HSVToRGB((float)rng.NextDouble(), 0.5f, 0.35f + 0.3f * (float)rng.NextDouble());
                    Material m = BandKit.Lit(c);
                    var fan = new Fan { root = new GameObject("Fan").transform, phase = (float)rng.NextDouble() };
                    fan.root.SetParent(root, false);
                    fan.root.localPosition = new Vector3(x, 0f, z);
                    fan.baseY = 0f;
                    float h = 0.9f + 0.15f * (float)rng.NextDouble();
                    BandKit.Prim(PrimitiveType.Capsule, fan.root, new Vector3(0f, h * 0.85f, 0f), new Vector3(0.42f, h * 0.85f, 0.3f), m);
                    BandKit.Prim(PrimitiveType.Sphere, fan.root, new Vector3(0f, h * 1.85f, 0f), Vector3.one * 0.26f, BandKit.Lit(new Color(0.8f, 0.62f, 0.5f)));
                    fan.leftArm = MakeArm(fan.root, new Vector3(-0.26f, h * 1.45f, 0f), m);
                    fan.rightArm = MakeArm(fan.root, new Vector3(0.26f, h * 1.45f, 0f), m);
                    list.Add(fan);
                }
            }
            crowd = list.ToArray();
        }

        /// The bandmate at the player's instrument steps aside (the player takes their place).
        public void SetPlayerPart(BandPart part)
        {
            playerPart = (int)part;
            for (int p = 0; p < 4; p++) bandmates[p].root.SetActive(p != playerPart);
        }

        public void AddHype(float amount) => hype = Mathf.Clamp01(hype + amount);

        public void Animate(RockBandSynth synth, float dt)
        {
            float beat = synth.BeatPhase;                       // 0..1 each quarter note
            float pulse = Mathf.Pow(1f - beat, 3f);              // sharp flash on every beat
            hype = Mathf.Max(0.15f, hype - dt * 0.06f);
            chordSign.text = synth.CurrentChordName + "   >   " + synth.NextChordName;

            for (int p = 0; p < 4; p++)
            {
                var part = (BandPart)p;
                float e = synth.GetEnergy(part);
                bool isPlayer = p == playerPart;
                spotlights[p].intensity = (isPlayer ? 4f : 1.5f) + e * (isPlayer ? 40f : 20f);
                spotlights[p].spotAngle = isPlayer ? 38f : 28f;

                Bandmate b = bandmates[p];
                if (!b.root.activeSelf) continue;
                float hit = synth.ConsumeBackingHit(part);
                if (hit > 0f) b.swing = Mathf.Max(b.swing, hit);
                b.swing = Mathf.MoveTowards(b.swing, 0f, dt * 6f);
                // Head-bang on the beat, arms swing on each note the bandmate plays.
                b.head.localPosition = new Vector3(0f, 1.78f - pulse * 0.05f, pulse * 0.06f);
                b.body.localPosition = new Vector3(0f, b.baseY - pulse * 0.02f, 0f);
                float armR = part == BandPart.Drums || part == BandPart.Keys ? -50f + b.swing * 40f : -70f + b.swing * 55f;
                float armL = part == BandPart.Drums ? -50f + b.swing * 30f : -60f;
                b.rightArm.localRotation = Quaternion.Euler(armR, 0f, 0f);
                b.leftArm.localRotation = Quaternion.Euler(armL, 0f, 0f);
            }

            float drums = synth.GetEnergy(BandPart.Drums);
            for (int i = 0; i < lightBarMats.Length; i++)
            {
                float k = Mathf.Clamp01(drums * 2.5f + pulse * 0.4f);
                Color c = Color.HSVToRGB(Mathf.Repeat(Time.time * 0.05f + i * 0.04f, 1f), 0.8f, 1f);
                lightBarMats[i].SetColor("_EmissionColor", c * (0.3f + 3f * k));
            }
            backdropMat.SetColor("_EmissionColor", new Color(0.25f, 0.05f, 0.35f) * (0.3f + pulse * hype * 1.5f));

            // Crowd jumps harder (and puts hands up) as hype rises from the player's playing.
            foreach (Fan f in crowd)
            {
                float local = Mathf.Repeat(beat + f.phase * 0.25f, 1f);
                float jump = Mathf.Abs(Mathf.Sin(local * Mathf.PI)) * (0.04f + 0.22f * hype);
                f.root.localPosition = new Vector3(f.root.localPosition.x, f.baseY + jump, f.root.localPosition.z);
                f.armUp = Mathf.Lerp(f.armUp, hype > 0.35f + f.phase * 0.5f ? 1f : 0f, dt * 3f);
                float a = Mathf.Lerp(-15f, -170f, f.armUp);
                f.leftArm.localRotation = Quaternion.Euler(a + jump * 60f, 0f, -10f);
                f.rightArm.localRotation = Quaternion.Euler(a + jump * 60f, 0f, 10f);
            }
        }
    }
}
