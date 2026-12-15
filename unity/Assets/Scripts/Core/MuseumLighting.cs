using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Keeps a hall's gallery spots affordable on a phone: every lamp lights the
    /// room, the few nearest the viewer also cast soft shadows, and lamps far
    /// behind walls of distance fade out instead of popping.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MuseumLighting : MonoBehaviour
    {
        [SerializeField] private Light[] lamps = Array.Empty<Light>();
        [SerializeField] private float[] strength = Array.Empty<float>();
        [SerializeField] private float reach = 34f;
        [SerializeField] private int hall = -1;
        [SerializeField] private Texture reflection;
        /// <summary>Hall index this rig belongs to (0 station … 8 cinema).</summary>
        public int Hall => hall;
        /// <summary>Captured surroundings used for glossy reflections in this hall.</summary>
        public Texture Reflection => reflection;
        [SerializeField] private Renderer[] glows = Array.Empty<Renderer>();
        private float[] distance = Array.Empty<float>();
        private int[] order = Array.Empty<int>();
        private float next;
        private Color[] tint, glowRest;
        private MaterialPropertyBlock glowBlock;
        private float shownMemory;
        // One lantern for the whole museum, wherever the memory is happening.
        private static Light lantern;
        private static readonly int Emission = Shader.PropertyToID("_EmissionColor");
        private static readonly Color LanternTint = new(1f, .71f, .40f, 1);
        // The gallery lamps no longer sink to
        // embers (4.5 %) but burn on as oil lamps, lower and amber, so the hall, its people and its objects can be seen
        // everywhere; the lamps by the hearth and the lantern are still the brightest, warmest light (MuseumAtmosphere).
        private static readonly Color OilTint = new(1f, .74f, .46f, 1);
        private const float HearthReach = 5.5f;     // lamps this close to the hearth burn as lantern light
        private const float ByHearth = .8f;         // what a lamp by the hearth keeps in a memory
        private const float OilLamps = .55f;        // what every other lamp keeps
        private const float PastGlow = .35f;        // what glowing surfaces (fixtures, lit photographs) keep
        private const float LanternPower = 4.6f;

        /// <summary>How far the halls have slipped into 1920 (0 … 1), and where the lantern stands. Set by <see cref="MuseumAtmosphere.Remember"/>.</summary>
        public static float Memory;
        public static Vector3 Hearth;

        /// <summary>Surfaces that glow on their own (fixtures, lit photographs): they go dark in a memory.</summary>
        public void SetGlows(Renderer[] glowing) => glows = glowing;

        /// <summary>Shadow-casting lamps kept around the viewer. Set from the device tier.</summary>
        public static int VisibleHall = -1;
        public static int ShadowBudget = 4;
        /// <summary>
        /// Most lamps lit at once in a hall. Phones cap the lights a camera can see at 32;
        /// the nearest lamps win and the rest stay dark until the viewer walks toward them.
        /// </summary>
        public static int LampBudget = 64;

        public void SetHall(int index) => hall = index;
        public void SetReflection(Texture surroundings) => reflection = surroundings;

        public void Configure(Light[] lights, float visibleReach)
        {
            lamps = lights; reach = visibleReach;
            strength = new float[lights.Length];
            for (int i = 0; i < lights.Length; i++) strength[i] = lights[i] ? lights[i].intensity : 0;
        }

        private void LateUpdate()
        {
            // A memory arriving or leaving is followed frame by frame; otherwise a few times a second is enough.
            bool sliding = !Mathf.Approximately(shownMemory, Memory);
            if (lantern && Memory > 0f) Burn(Memory);
            if (!sliding && Time.unscaledTime < next) return;
            next = Time.unscaledTime + .2f;
            var viewer = Camera.main;
            if (!viewer)
            {
                // An untagged or temporarily disabled main camera must not freeze the lamps.
                foreach (var candidate in Camera.allCameras) { viewer = candidate; break; }
            }
            if (viewer) Focus(viewer.transform.position, sliding ? 1f : .2f * 4f);
        }

        /// <summary>Selects shadow casters and fades distant lamps around a viewpoint.</summary>
        public void Focus(Vector3 viewer, float blend = 1f)
        {
            int count = lamps.Length;
            if (distance.Length != count) { distance = new float[count]; order = new int[count]; }
            float memory = Memory;
            if (tint == null || tint.Length != count)
            {
                // Taken before any memory has coloured the lamps.
                tint = new Color[count];
                for (int i = 0; i < count; i++) tint[i] = lamps[i] ? lamps[i].color : Color.white;
            }
            for (int i = 0; i < count; i++)
            {
                order[i] = i;
                distance[i] = lamps[i] ? (lamps[i].transform.position - viewer).sqrMagnitude : float.MaxValue;
            }
            Array.Sort(distance, order);
            float far = reach * reach, near = far * .55f;
            for (int rank = 0; rank < count; rank++)
            {
                var lamp = lamps[order[rank]];
                if (!lamp) continue;
                float visible = (hall<=1 || VisibleHall!=0) && rank < LampBudget ? 1f - Mathf.InverseLerp(near, far, distance[rank]) : 0f;
                float goal = strength[order[rank]] * visible;
                if (memory > 0f || shownMemory > 0f)
                {
                    bool byHearth = (lamp.transform.position - Hearth).sqrMagnitude < HearthReach * HearthReach;
                    goal *= Mathf.Lerp(1f, byHearth ? ByHearth : OilLamps, memory);
                    lamp.color = Color.Lerp(tint[order[rank]], byHearth ? LanternTint : OilTint, memory);
                }
                lamp.intensity = Mathf.Lerp(lamp.intensity, goal, Mathf.Clamp01(blend));
                bool lit = lamp.intensity > .02f;
                if (lamp.enabled != lit) lamp.enabled = lit;
                // Outdoor fixtures need no shadow maps in morning sunlight.
                // Keep preloaded halls from competing for the same shadow atlas.
                var wanted = hall>1 && hall==VisibleHall && rank < ShadowBudget && lit && lamp.type == LightType.Spot
                    ? LightShadows.Soft : LightShadows.None;
                if (lamp.shadows != wanted) lamp.shadows = wanted;
            }
            Remembered(memory);
        }

        /// <summary>The parts of a memory that are not gallery lamps: glowing surfaces dim and a lantern is lit.</summary>
        private void Remembered(float memory)
        {
            if (!Mathf.Approximately(memory, shownMemory) && glows.Length > 0)
            {
                glowBlock ??= new MaterialPropertyBlock();
                if (glowRest == null || glowRest.Length != glows.Length)
                {
                    glowRest = new Color[glows.Length];
                    for (int i = 0; i < glows.Length; i++)
                        glowRest[i] = glows[i] && glows[i].sharedMaterial && glows[i].sharedMaterial.HasProperty(Emission)
                            ? glows[i].sharedMaterial.GetColor(Emission) : Color.black;
                }
                for (int i = 0; i < glows.Length; i++)
                {
                    if (!glows[i]) continue;
                    if (memory <= 0f) { glows[i].SetPropertyBlock(null); continue; }
                    glows[i].GetPropertyBlock(glowBlock);
                    glowBlock.SetColor(Emission, glowRest[i] * Mathf.Lerp(1f, PastGlow, memory));
                    glows[i].SetPropertyBlock(glowBlock);
                }
            }
            shownMemory = memory;
            if (memory <= 0f)
            {
                if (lantern) { if (Application.isPlaying) Destroy(lantern.gameObject); else DestroyImmediate(lantern.gameObject); }
                return;
            }
            if (!lantern)
            {
                lantern = new GameObject("Memory lantern", typeof(Light)).GetComponent<Light>();
                lantern.gameObject.hideFlags = HideFlags.DontSave;
                lantern.type = LightType.Point;
                lantern.color = LanternTint;
                lantern.range = 10f;
                // Its long shadows are the look; the smallest phones go without them.
                lantern.shadows = ShadowBudget >= 2 ? LightShadows.Soft : LightShadows.None;
                lantern.shadowStrength = .92f;
                lantern.shadowNearPlane = .12f;
            }
            Burn(memory);
        }

        private static void Burn(float memory)
        {
            lantern.transform.position = Hearth;
            // A flame is never still.
            float breath = Application.isPlaying ? 1f + .07f * Mathf.Sin(Time.unscaledTime * 9.3f) + .05f * Mathf.Sin(Time.unscaledTime * 23.1f) : 1f;
            lantern.intensity = LanternPower * memory * breath;
        }
    }
}
