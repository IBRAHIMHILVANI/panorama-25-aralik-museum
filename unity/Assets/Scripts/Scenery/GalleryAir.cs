using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace AntepMuseum
{
    /// <summary>
    /// Air you can see inside a hall: faint light shafts under the strongest
    /// gallery spots around the viewer and a few dust motes drifting through the
    /// nearest beams. Everything is pooled and follows the lamps the hall's
    /// lighting keeps lit, so a shaft dims and returns with its lamp. Nothing is
    /// created on the low device tier. In the editor the effect follows whichever
    /// camera renders, so headless review images show it too.
    /// </summary>
    [ExecuteAlways, DisallowMultipleComponent]
    public sealed class GalleryAir : MonoBehaviour
    {
        [SerializeField] private Material shaftMaterial;
        [SerializeField] private Material dustMaterial;
        [SerializeField] private Mesh cone;
        [Tooltip("Additive brightness of a shaft under a lamp at full power.")]
        [SerializeField] private float shaftStrength = .06f;
        [Tooltip("Brightness of the dust motes.")]
        [SerializeField] private float dustStrength = .55f;
        [Tooltip("Lamps further than this from the viewer get no shaft or dust.")]
        [SerializeField] private float reach = 20f;

        private const string ReduceMotionSetting = "antep-reduce-motion";
        private const float SelectEvery = .3f, FadeSeconds = .9f;
        private const int SettingEvery = 6;   // the motion setting is re-read on every sixth selection
        private const float MinBeam = 1.1f, MaxBeam = 7.5f;
        private static readonly int ColourId = Shader.PropertyToID("_Color");
        private static readonly int StrengthId = Shader.PropertyToID("_Strength");
        private static readonly RaycastHit[] Landings = new RaycastHit[16];

        private sealed class Shaft
        {
            public Transform body; public MeshRenderer renderer; public Material material;
            public int lamp = -1; public float weight, goal;
        }

        private sealed class Motes
        {
            public Transform body; public ParticleSystem system; public int lamp = -1;
        }

        private Light[] lamps = Array.Empty<Light>();
        private float[] beam = Array.Empty<float>(), peak = Array.Empty<float>(), score = Array.Empty<float>();
        private int[] chosen = Array.Empty<int>();
        private bool[] taken = Array.Empty<bool>();
        private Shaft[] shafts = Array.Empty<Shaft>();
        private Motes[] motes = Array.Empty<Motes>();
        private Transform holder, hall;
        private Material dustInstance;
        private Vector3 viewer;
        private bool hasViewer, reduceMotion, gathered;
        private float nextSelect;
        private int selections;
        private MuseumQuality.Tier builtFor;

        /// <summary>Assets and strengths chosen by the scene generator for this hall.</summary>
        public void Configure(Material shaft, Material dust, Mesh unitCone, float shaftBrightness, float dustBrightness, float lampReach)
        {
            shaftMaterial = shaft; dustMaterial = dust; cone = unitCone;
            shaftStrength = shaftBrightness; dustStrength = dustBrightness; reach = lampReach;
            Release();
        }

        /// <summary>Slows the dust to a near standstill for players who asked for less motion.</summary>
        public void SetReducedMotion(bool reduced)
        {
            if (reduceMotion == reduced) return;
            reduceMotion = reduced;
            foreach (var slot in motes) if (slot.system) Calm(slot.system);
        }

        private void OnEnable()
        {
            reduceMotion = PlayerPrefs.GetInt(ReduceMotionSetting, 0) != 0;
            RenderPipelineManager.beginCameraRendering += Watch;
        }

        private void OnDisable()
        {
            RenderPipelineManager.beginCameraRendering -= Watch;
            Release();
        }

        /// <summary>Remembers where the player's camera is; in the editor the air is posed for it at once.</summary>
        private void Watch(ScriptableRenderContext context, Camera camera)
        {
            if (!camera || camera.cameraType != CameraType.Game) return;
            if (Application.isPlaying)
            {
                // The player's view decides, never a helper camera drawing into a texture.
                if (camera.targetTexture) return;
                var main = Camera.main;
                if (main && main != camera) return;
            }
            viewer = camera.transform.position; hasViewer = true;
            if (Application.isPlaying) return;
            gathered = false;
            Focus(viewer, true);
        }

        private void Update()
        {
            if (!Application.isPlaying || !hasViewer) return;
            float now = Time.unscaledTime;
            if (now >= nextSelect)
            {
                nextSelect = now + SelectEvery;
                // The player can change the motion setting in the menu while a hall is open.
                if (selections++ % SettingEvery == 0) SetReducedMotion(PlayerPrefs.GetInt(ReduceMotionSetting, 0) != 0);
                Focus(viewer, false);
            }
            Fade(Time.unscaledDeltaTime / FadeSeconds);
        }

        /// <summary>Chooses the lamps that get a shaft and dust around a viewpoint. With <paramref name="snap"/> there is no fade.</summary>
        public void Focus(Vector3 viewpoint, bool snap)
        {
            if (!shaftMaterial || !dustMaterial || !cone) return;
            var tier = MuseumQuality.Current;
            int shaftBudget = tier == MuseumQuality.Tier.High ? 4 : tier == MuseumQuality.Tier.Medium ? 2 : 0;
            int dustBudget = tier == MuseumQuality.Tier.High ? 3 : tier == MuseumQuality.Tier.Medium ? 2 : 0;
            if (holder && builtFor != tier) Release();
            if (shaftBudget == 0) return;
            if (!gathered) Gather();
            if (!holder) Build(shaftBudget, dustBudget, tier);

            Rank(viewpoint, shafts.Length);
            for (int i = 0; i < taken.Length; i++) taken[i] = false;
            // A shaft keeps its lamp while that lamp stays among the chosen ones.
            foreach (var shaft in shafts)
            {
                int place = shaft.lamp >= 0 ? Array.IndexOf(chosen, shaft.lamp) : -1;
                shaft.goal = place >= 0 ? 1 : 0;
                if (place >= 0) taken[place] = true;
            }
            foreach (var shaft in shafts)
            {
                if (shaft.goal > 0 || (shaft.weight > 0 && !snap)) continue;
                int place = FirstFree();
                if (place < 0) { shaft.lamp = -1; continue; }
                taken[place] = true;
                shaft.lamp = chosen[place]; shaft.goal = 1; shaft.weight = 0;
                Pose(shaft.body, shaft.lamp, true);
            }
            if (snap) Fade(1f);

            // Dust goes to the best-placed beams; motes already in the air simply live out their time.
            for (int i = 0; i < motes.Length; i++)
            {
                var slot = motes[i];
                int lamp = i < chosen.Length ? chosen[i] : -1;
                if (lamp != slot.lamp)
                {
                    slot.lamp = lamp;
                    var emission = slot.system.emission;
                    emission.enabled = lamp >= 0;
                    if (lamp >= 0) Seed(slot, lamp);
                }
                if (snap && lamp >= 0) slot.system.Simulate(9f, true, true);
            }
        }

        private int FirstFree()
        {
            for (int i = 0; i < chosen.Length; i++)
                if (chosen[i] >= 0 && !taken[i]) return i;
            return -1;
        }

        /// <summary>Down-pointing spot lamps of the hall this component is dressed into.</summary>
        private void Gather()
        {
            gathered = true;
            hall = transform.parent ? transform.parent : transform;
            var all = hall.GetComponentsInChildren<Light>(true);
            int count = 0;
            foreach (var lamp in all) if (Suits(lamp)) count++;
            lamps = new Light[count];
            count = 0;
            foreach (var lamp in all) if (Suits(lamp)) lamps[count++] = lamp;
            beam = new float[count]; peak = new float[count]; score = new float[count];
            foreach (var shaft in shafts) { shaft.lamp = -1; shaft.weight = 0; shaft.goal = 0; }
            foreach (var slot in motes) slot.lamp = -1;
        }

        private static bool Suits(Light lamp) => lamp && lamp.type == LightType.Spot && lamp.transform.forward.y < -.55f;

        private void Build(int shaftBudget, int dustBudget, MuseumQuality.Tier tier)
        {
            builtFor = tier;
            var flags = Application.isPlaying ? HideFlags.None : HideFlags.HideAndDontSave;
            holder = new GameObject("Gallery air") { hideFlags = flags }.transform;
            // In the game the pool lives and dies with its hall. In the editor it is a hidden,
            // unsaved object kept outside the hall so it never ends up in a saved scene.
            if (Application.isPlaying) holder.SetParent(transform, false);
            holder.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            dustInstance = new Material(dustMaterial) { hideFlags = flags };
            dustInstance.SetFloat(StrengthId, dustStrength);

            shafts = new Shaft[shaftBudget];
            for (int i = 0; i < shaftBudget; i++)
            {
                var body = new GameObject("Light shaft", typeof(MeshFilter), typeof(MeshRenderer)) { hideFlags = flags };
                body.transform.SetParent(holder, false);
                body.GetComponent<MeshFilter>().sharedMesh = cone;
                var renderer = body.GetComponent<MeshRenderer>();
                var material = new Material(shaftMaterial) { hideFlags = flags };
                material.SetColor(ColourId, Color.black);
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.enabled = false;
                shafts[i] = new Shaft { body = body.transform, renderer = renderer, material = material };
            }

            motes = new Motes[dustBudget];
            for (int i = 0; i < dustBudget; i++)
            {
                var body = new GameObject("Dust motes", typeof(ParticleSystem)) { hideFlags = flags };
                body.transform.SetParent(holder, false);
                motes[i] = new Motes { body = body.transform, system = Drift(body) };
            }
            chosen = new int[shaftBudget];
            taken = new bool[shaftBudget];
        }

        /// <summary>A sparse, slow particle system: motes appear, hang in the beam and fade.</summary>
        private ParticleSystem Drift(GameObject body)
        {
            var system = body.GetComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = system.main;
            main.playOnAwake = false;
            main.loop = true; main.prewarm = true; main.duration = 10f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(7f, 12f);
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(.010f, .024f);
            main.maxParticles = 48;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0f;
            main.cullingMode = ParticleSystemCullingMode.Pause;

            var emission = system.emission;
            emission.rateOverTime = 4.2f;
            emission.enabled = false;

            var shape = system.shape;
            shape.shapeType = ParticleSystemShapeType.ConeVolume;
            shape.radius = .05f;

            var settle = system.velocityOverLifetime;
            settle.enabled = true;
            settle.space = ParticleSystemSimulationSpace.World;
            settle.x = new ParticleSystem.MinMaxCurve(-.012f, .012f);
            settle.y = new ParticleSystem.MinMaxCurve(-.020f, -.004f);
            settle.z = new ParticleSystem.MinMaxCurve(-.012f, .012f);

            var wander = system.noise;
            wander.strength = .035f; wander.frequency = .22f; wander.scrollSpeed = .06f;
            wander.octaveCount = 1; wander.quality = ParticleSystemNoiseQuality.Low;

            var life = system.colorOverLifetime;
            life.enabled = true;
            var glow = new Gradient();
            glow.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .18f), new GradientAlphaKey(1f, .72f), new GradientAlphaKey(0f, 1f) });
            life.color = new ParticleSystem.MinMaxGradient(glow);

            var renderer = body.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = dustInstance;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            renderer.minParticleSize = 0f;
            renderer.maxParticleSize = .009f;   // a mote never grows into a disc near the camera
            Calm(system);
            return system;
        }

        private void Calm(ParticleSystem system)
        {
            var main = system.main;
            main.simulationSpeed = reduceMotion ? .3f : 1f;
            var wander = system.noise;
            wander.enabled = !reduceMotion;
        }

        /// <summary>Scores every lamp for the viewpoint and keeps the best few in <see cref="chosen"/>.</summary>
        private void Rank(Vector3 viewpoint, int keep)
        {
            for (int i = 0; i < lamps.Length; i++)
            {
                score[i] = 0;
                var lamp = lamps[i];
                if (!lamp || !lamp.enabled || !lamp.gameObject.activeInHierarchy || lamp.intensity < .05f) continue;
                if (lamp.intensity > peak[i]) peak[i] = lamp.intensity;
                var pose = lamp.transform;
                Vector3 origin = pose.position;
                if ((origin - viewpoint).sqrMagnitude > (reach + MaxBeam) * (reach + MaxBeam)) continue;
                if (beam[i] <= 0) beam[i] = Measure(lamp, hall);
                float away = Vector3.Distance(origin + pose.forward * (beam[i] * .5f), viewpoint);
                if (away >= reach) continue;
                score[i] = lamp.intensity * (1f - away / reach);
            }
            for (int place = 0; place < keep; place++)
            {
                int best = -1; float top = 0;
                for (int i = 0; i < lamps.Length; i++)
                    if (score[i] > top) { top = score[i]; best = i; }
                chosen[place] = best;
                if (best >= 0) score[best] = 0;
            }
        }

        /// <summary>
        /// Length of a lamp's beam: down to the first surface of its own hall. The visitor and
        /// the guides are not part of the hall, so somebody standing under the lamp when it is
        /// first measured does not shorten its shaft for good.
        /// </summary>
        private static float Measure(Light lamp, Transform hall)
        {
            var pose = lamp.transform;
            float limit = Mathf.Min(lamp.range, MaxBeam + 1f);
            int count = Physics.RaycastNonAlloc(pose.position + pose.forward * .2f, pose.forward, Landings, limit,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.MaxValue;
            for (int i = 0; i < count; i++)
                if (Landings[i].distance < nearest && Landings[i].collider.transform.IsChildOf(hall)) nearest = Landings[i].distance;
            float length = nearest < float.MaxValue ? nearest + .35f : Mathf.Min(limit, 3.6f);
            return Mathf.Clamp(length, MinBeam, MaxBeam);
        }

        /// <summary>Half-angle of the visible shaft: the bright core of the spot, never its full spill.</summary>
        private static float Spread(Light lamp) => Mathf.Clamp(lamp.innerSpotAngle * .5f, 11f, 21f);

        private void Pose(Transform body, int index, bool scaled)
        {
            var lamp = lamps[index];
            var pose = lamp.transform;
            body.SetPositionAndRotation(pose.position, pose.rotation);
            if (!scaled) return;
            float length = beam[index];
            float radius = Mathf.Tan(Spread(lamp) * Mathf.Deg2Rad) * length;
            Vector3 size = new Vector3(radius, radius, length);
            Vector3 parent = holder.lossyScale;
            body.localScale = new Vector3(size.x / Mathf.Max(parent.x, 1e-4f), size.y / Mathf.Max(parent.y, 1e-4f), size.z / Mathf.Max(parent.z, 1e-4f));
        }

        private void Seed(Motes slot, int index)
        {
            var lamp = lamps[index];
            Pose(slot.body, index, false);
            slot.body.localScale = Vector3.one;
            var shape = slot.system.shape;
            shape.angle = Spread(lamp) * .8f;
            shape.length = Mathf.Max(.6f, beam[index] - .5f);
            var main = slot.system.main;
            Color bright = lamp.color; bright.a = 1f;
            Color faint = bright; faint.a = .3f;
            main.startColor = new ParticleSystem.MinMaxGradient(faint, bright);
            if (!slot.system.isPlaying) slot.system.Play(true);
        }

        private void Fade(float step)
        {
            foreach (var shaft in shafts)
            {
                shaft.weight = Mathf.MoveTowards(shaft.weight, shaft.goal, step);
                var lamp = shaft.lamp >= 0 && shaft.lamp < lamps.Length ? lamps[shaft.lamp] : null;
                bool shown = shaft.weight > .002f && lamp && lamp.enabled;
                if (shaft.renderer.enabled != shown) shaft.renderer.enabled = shown;
                if (!shown) { if (!lamp) shaft.weight = 0; continue; }
                float power = peak[shaft.lamp] > 0 ? Mathf.Clamp01(lamp.intensity / peak[shaft.lamp]) : 0;
                Color colour = lamp.color * (shaftStrength * shaft.weight * power);
                colour.a = 1;
                shaft.material.SetColor(ColourId, colour);
            }
        }

        private void Release()
        {
            foreach (var shaft in shafts) Discard(shaft.material);
            Discard(dustInstance);
            if (holder) Discard(holder.gameObject);
            shafts = Array.Empty<Shaft>(); motes = Array.Empty<Motes>();
            chosen = Array.Empty<int>(); taken = Array.Empty<bool>();
            holder = null; dustInstance = null; gathered = false;
        }

        private static void Discard(UnityEngine.Object item)
        {
            if (!item) return;
            if (Application.isPlaying) Destroy(item); else DestroyImmediate(item);
        }
    }
}
