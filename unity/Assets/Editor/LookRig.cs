using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// The museum's visual finish: render pipeline quality, colour grade, daylight
    /// and the gallery lighting of every hall. Scene generation and the headless
    /// look review both run it, so regeneration always reproduces the look.
    /// </summary>
    internal static class LookRig
    {
        private const string Stage = "Assets/CampaignStage";
        private const string PipelinePath = "Assets/ArchiveStage/MuseumRP.asset";
        private const string RendererPath = "Assets/ArchiveStage/Renderer.asset";
        private const string GradePath = Stage + "/MuseumGrade.asset";
        private const string Container = "Gallery lighting";

        [Serializable] private sealed class Layout { public Room[] rooms; public Tram tram; }
        [Serializable] private sealed class Tram { public float[] origin; public float yaw; }
        [Serializable] private sealed class Room { public int id; public string anchor; public View[] views; }
        [Serializable] private sealed class View { public string id; public float[] position, target; }

        // Per hall: lamp strength, lamp reach, lamp colour, how far lamps stay lit around the viewer.
        private static readonly (float power, float range, Color tint, float reach)[] Lamps =
        {
            (0, 0, Color.white, 0), (0, 0, Color.white, 0),
            (17f, 17f, new Color(1f, .95f, .88f), 50f),   // map hall: neutral, airy
            (19f, 13f, new Color(1f, .87f, .72f), 32f),   // archive: warm pools
            (17f, 13f, new Color(1f, .84f, .66f), 32f),   // kastel: candle-warm stone
            (12f, 13f, new Color(1f, .90f, .78f), 34f),   // paintings: dim, but the floor and walls read (IMG_2145)
            (19f, 14f, new Color(1f, .88f, .74f), 34f),   // dioramas
            (20f, 16f, new Color(1f, .90f, .76f), 46f),   // panorama
            (8f, 12f, new Color(1f, .82f, .64f), 30f)     // cinema: low house lights
        };

        public static void ConfigurePipeline()
        {
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(PipelinePath);
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(RendererPath);
            if (!pipeline || !renderer) throw new InvalidOperationException("Museum render pipeline assets are missing.");
            var p = new SerializedObject(pipeline);
            Set(p, "m_SupportsHDR", true);
            Set(p, "m_MSAA", 4);
            Set(p, "m_RenderScale", 1f);
            Set(p, "m_RequireDepthTexture", true);
            Set(p, "m_MainLightShadowmapResolution", 2048);
            Set(p, "m_ShadowDistance", 70f);
            Set(p, "m_ShadowCascadeCount", 3);
            Set(p, "m_AdditionalLightsRenderingMode", 1);
            Set(p, "m_AdditionalLightsPerObjectLimit", 8);
            Set(p, "m_AdditionalLightShadowsSupported", true);
            Set(p, "m_AdditionalLightsShadowmapResolution", 2048);
            Set(p, "m_SoftShadowsSupported", true);
            Set(p, "m_SoftShadowQuality", 2);
            Set(p, "m_ReflectionProbeBlending", true);
            Set(p, "m_ReflectionProbeBoxProjection", true);
            Set(p, "m_ColorGradingMode", 0);
            p.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(pipeline);

            var r = new SerializedObject(renderer);
            var post = AssetDatabase.LoadAssetAtPath<PostProcessData>(
                "Packages/com.unity.render-pipelines.universal/Runtime/Data/PostProcessData.asset");
            if (!post) throw new InvalidOperationException("URP post-processing resources were not found.");
            r.FindProperty("postProcessData").objectReferenceValue = post;
            Set(r, "m_RenderingMode", 2); // Forward+: every gallery lamp lights every surface
            r.ApplyModifiedPropertiesWithoutUndo();
            AmbientOcclusion(renderer);
            EditorUtility.SetDirty(renderer);
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
            AssetDatabase.SaveAssets();
        }

        private static void AmbientOcclusion(UniversalRendererData renderer)
        {
            var feature = renderer.rendererFeatures.OfType<ScreenSpaceAmbientOcclusion>().FirstOrDefault();
            if (!feature)
            {
                feature = ScriptableObject.CreateInstance<ScreenSpaceAmbientOcclusion>();
                feature.name = "Museum contact shading";
                AssetDatabase.AddObjectToAsset(feature, renderer);
                renderer.rendererFeatures.Add(feature);
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long id);
                var data = new SerializedObject(renderer);
                var map = data.FindProperty("m_RendererFeatureMap");
                if (map != null)
                {
                    map.arraySize = renderer.rendererFeatures.Count;
                    map.GetArrayElementAtIndex(map.arraySize - 1).longValue = id;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
            }
            var s = new SerializedObject(feature);
            Set(s, "m_Settings.AOMethod", 1);
            Set(s, "m_Settings.Downsample", true);
            Set(s, "m_Settings.AfterOpaque", false);
            Set(s, "m_Settings.Source", 0);
            Set(s, "m_Settings.NormalSamples", 1);
            Set(s, "m_Settings.Intensity", 2.1f);
            Set(s, "m_Settings.DirectLightingStrength", .35f);
            Set(s, "m_Settings.Radius", .34f);
            Set(s, "m_Settings.Samples", 1);
            Set(s, "m_Settings.BlurQuality", 1);
            Set(s, "m_Settings.Falloff", 70f);
            s.ApplyModifiedPropertiesWithoutUndo();
            feature.SetActive(true);
            EditorUtility.SetDirty(feature);
        }

        private static VolumeProfile Grade()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GradePath);
            if (!profile)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, GradePath);
            }
            var tone = Part<Tonemapping>(profile); tone.mode.Override(TonemappingMode.ACES);
            var bloom = Part<Bloom>(profile);
            bloom.threshold.Override(1.05f); bloom.intensity.Override(.38f); bloom.scatter.Override(.66f);
            bloom.tint.Override(new Color(1f, .95f, .87f)); bloom.highQualityFiltering.Override(false);
            var colour = Part<ColorAdjustments>(profile);
            colour.postExposure.Override(.25f); colour.contrast.Override(14f); colour.saturation.Override(8f);
            var balance = Part<WhiteBalance>(profile); balance.temperature.Override(8f); balance.tint.Override(0f);
            var edge = Part<Vignette>(profile); edge.intensity.Override(.24f); edge.smoothness.Override(.42f);
            // Silent until a hall slips into 1920; kept in the asset so its shader variant ships with the player.
            var grain = Part<FilmGrain>(profile);
            grain.type.Override(FilmGrainLookup.Medium1); grain.intensity.Override(0f); grain.response.Override(.7f);
            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static T Part<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (!profile.TryGet(out T part))
            {
                part = profile.Add<T>(true);
                AssetDatabase.AddObjectToAsset(part, profile);
            }
            part.active = true;
            EditorUtility.SetDirty(part);
            return part;
        }

        /// <summary>Daylight, sky, grade and camera settings of the persistent scene.</summary>
        public static void DressMain()
        {
            var profile = Grade();
            var holder = GameObject.Find("Museum grade");
            if (!holder) holder = new GameObject("Museum grade", typeof(Volume));
            var volume = holder.GetComponent<Volume>();
            volume.isGlobal = true; volume.priority = 1; volume.sharedProfile = profile;

            var sun = RenderSettings.sun;
            if (sun) Daylight(sun);
            if (RenderSettings.skybox && RenderSettings.skybox.shader && RenderSettings.skybox.shader.name == "Skybox/Procedural")
            {
                var sky = RenderSettings.skybox;
                sky.SetColor("_SkyTint", new Color(.52f, .50f, .50f));
                sky.SetColor("_GroundColor", new Color(.70f, .60f, .50f));
                sky.SetFloat("_Exposure", 1.18f);
                sky.SetFloat("_AtmosphereThickness", 1.35f);
                sky.SetFloat("_SunSize", .05f);
                sky.SetFloat("_SunSizeConvergence", 4f);
                EditorUtility.SetDirty(sky);
            }
            foreach (var camera in Object.FindObjectsByType<Camera>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                camera.allowHDR = true; camera.allowMSAA = true;
                var extra = camera.GetUniversalAdditionalCameraData();
                extra.renderPostProcessing = true; extra.renderShadows = true;
                extra.antialiasing = AntialiasingMode.None;
            }
        }

        /// <summary>
        /// Golden-hour sun placed from the museum's arrival view: low and warm from the
        /// visitor's left, so facades glow, shadows run long across the paving and the
        /// open station reads as a place at a time of day rather than an empty noon.
        /// </summary>
        public static void Daylight(Light sun)
        {
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText("Assets/Models/Campaign/Layout.json"));
            var arrival = layout.rooms.First(r => r.id == 1).views.First(v => v.id == "arrival");
            Vector3 ahead = MuseumRoute.Convert(arrival.target) - MuseumRoute.Convert(arrival.position);
            ahead.y = 0; ahead.Normalize();
            const float elevation = 27f;
            Vector3 travel = Quaternion.AngleAxis(-62f, Vector3.up) * ahead;
            travel = (travel * Mathf.Cos(elevation * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(elevation * Mathf.Deg2Rad)).normalized;
            sun.transform.rotation = Quaternion.LookRotation(travel, Vector3.up);
            sun.type = LightType.Directional;
            sun.color = new Color(1f, .80f, .58f);
            sun.intensity = 2.7f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .84f;
            sun.shadowBias = .04f; sun.shadowNormalBias = .5f;
        }

        /// <summary>
        /// Captures a hall's lit surroundings into a cubemap so polished stone, glass and
        /// metal reflect the room they are in. Run after <see cref="DressRoom"/>.
        /// </summary>
        public static void CaptureReflection(Transform root, int room)
        {
            var hall = root.GetComponent<MuseumLighting>();
            if (!hall) return;
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText("Assets/Models/Campaign/Layout.json"));
            var info = layout.rooms.First(r => r.id == room);
            var anchor = info.views.FirstOrDefault(v => v.id == info.anchor) ?? info.views[0];
            Vector3 eye = MuseumRoute.Convert(anchor.position);
            if (room == 0) eye = MuseumRoute.Convert(info.views.First(v => v.id == "station").position);

            bool outside = room <= 1;
            Light temporarySun = null; Material priorSky = RenderSettings.skybox;
            if (outside && !RenderSettings.sun)
            {
                temporarySun = new GameObject("Capture daylight", typeof(Light)).GetComponent<Light>();
                Daylight(temporarySun);
                RenderSettings.sun = temporarySun;
            }
            if (outside && !RenderSettings.skybox)
                RenderSettings.skybox = AssetDatabase.LoadAssetAtPath<Material>(Stage + "/GaziantepSky.mat");
            var holder = new GameObject("Reflection capture", typeof(Camera));
            var camera = holder.GetComponent<Camera>();
            camera.transform.position = eye;
            camera.nearClipPlane = .08f; camera.farClipPlane = outside ? 460f : 90f;
            camera.allowHDR = true;
            var extra = camera.GetUniversalAdditionalCameraData();
            extra.renderPostProcessing = false; extra.renderShadows = true;
            MuseumAtmosphere.Apply(room, RenderSettings.sun, camera);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = null;
            hall.Focus(eye);
            // People move; a hall's captured surroundings must not contain them.
            var people = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).Where(r => !r.forceRenderingOff).ToArray();
            foreach (var person in people) person.forceRenderingOff = true;
            if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            {
                Debug.LogWarning("Look rig: no graphics device, hall reflections skipped. Run without -nographics.");
                foreach (var person in people) person.forceRenderingOff = false;
                Object.DestroyImmediate(holder);
                if (temporarySun) { RenderSettings.sun = null; Object.DestroyImmediate(temporarySun.gameObject); }
                RenderSettings.skybox = priorSky;
                return;
            }

            string folder = Stage + "/Reflections";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Stage, "Reflections");
            string path = $"{folder}/Hall{room:00}.cubemap";
            int size = outside ? 128 : 64;
            var cube = new Cubemap(size, TextureFormat.RGBAHalf, true) { name = $"Hall{room:00} surroundings" };
            // Each face is rendered as an ordinary square view: no dependence on the
            // editor's game view size, which a headless run does not have.
            var faces = new (CubemapFace face, Vector3 forward, Vector3 up)[]
            {
                (CubemapFace.PositiveX, Vector3.right, Vector3.up), (CubemapFace.NegativeX, Vector3.left, Vector3.up),
                (CubemapFace.PositiveY, Vector3.up, Vector3.back), (CubemapFace.NegativeY, Vector3.down, Vector3.forward),
                (CubemapFace.PositiveZ, Vector3.forward, Vector3.up), (CubemapFace.NegativeZ, Vector3.back, Vector3.up)
            };
            camera.fieldOfView = 90; camera.aspect = 1;
            var target = RenderTexture.GetTemporary(size, size, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear);
            var reader = new Texture2D(size, size, TextureFormat.RGBAHalf, false, true);
            var strip = new Texture2D(size * 6, size, TextureFormat.RGB24, false);
            camera.targetTexture = target;
            for (int i = 0; i < faces.Length; i++)
            {
                camera.transform.rotation = Quaternion.LookRotation(faces[i].forward, faces[i].up);
                camera.Render(); camera.Render();
                RenderTexture.active = target;
                reader.ReadPixels(new Rect(0, 0, size, size), 0, 0); reader.Apply();
                RenderTexture.active = null;
                var pixels = reader.GetPixels();
                var rows = new Color[pixels.Length];
                // Cubemap faces are stored top row first; a read-back starts at the bottom.
                for (int y = 0; y < size; y++) Array.Copy(pixels, y * size, rows, (size - 1 - y) * size, size);
                cube.SetPixels(rows, faces[i].face);
                for (int k = 0; k < pixels.Length; k++)
                {
                    var c = pixels[k]; c = new Color(c.r / (1 + c.r), c.g / (1 + c.g), c.b / (1 + c.b));
                    pixels[k] = c.gamma;
                }
                strip.SetPixels(i * size, 0, size, size, pixels);
            }
            camera.targetTexture = null;
            RenderTexture.ReleaseTemporary(target);
            string review = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "reflections");
            Directory.CreateDirectory(review);
            strip.Apply();
            File.WriteAllBytes(Path.Combine(review, $"hall{room:00}.jpg"), strip.EncodeToJPG(85));
            Object.DestroyImmediate(strip); Object.DestroyImmediate(reader);
            foreach (var person in people) person.forceRenderingOff = false;
            Object.DestroyImmediate(holder);
            if (temporarySun) { RenderSettings.sun = null; Object.DestroyImmediate(temporarySun.gameObject); }
            RenderSettings.skybox = priorSky;
            cube.SmoothEdges(2);
            cube.Apply(true);
            var existing = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
            if (existing) AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(cube, path);
            hall.SetReflection(cube);

            var rig = root.Find(Container) ?? new GameObject(Container).transform;
            rig.SetParent(root, false);
            var bounds = new Bounds(eye, Vector3.one);
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                if (renderer.enabled) bounds.Encapsulate(renderer.bounds);
            var probe = new GameObject("Hall reflection", typeof(ReflectionProbe)).GetComponent<ReflectionProbe>();
            probe.transform.SetParent(rig, false);
            probe.transform.position = eye;
            probe.mode = ReflectionProbeMode.Custom;
            probe.customBakedTexture = cube;
            probe.boxProjection = !outside;
            probe.size = bounds.size + Vector3.one * 2f;
            probe.center = bounds.center - eye;
            probe.blendDistance = 2f;
            probe.importance = 1;
            probe.intensity = 1f;
            probe.hdr = true;
            EditorUtility.SetDirty(hall);
        }

        /// <summary>Gallery lamps, shadows and glowing fixtures of one hall. Safe to run repeatedly.</summary>
        public static void DressRoom(Transform root, int room)
        {
            var previous = root.Find(Container);
            if (previous) Object.DestroyImmediate(previous.gameObject);
            foreach (var old in root.GetComponentsInChildren<Light>(true).Where(l => l.name == "Museum ambient fill").ToArray())
                Object.DestroyImmediate(old.gameObject);
            var keeper = root.GetComponent<MuseumLighting>();
            if (keeper) Object.DestroyImmediate(keeper);
            bool outside = room <= 1;
            var curated = MuseumLooks.ForRoom($"part{room:00}");
            // Source materials that cover two real materials: the named renderers get their own copy first.
            foreach (var split in curated.Splits) SplitMaterial(root, room, split);
            // Shells that carry their own inner faces: those faces get a second material (the tram's lining).
            foreach (var lining in curated.Linings) SplitLining(root, room, lining);
            foreach (var prefix in curated.TwoSided) MakeTwoSided(root, room, prefix);
            // Everything that rides with the tram projects its finish in its own space, or it would swim.
            var coach = root.Find("PT8 Tram");

            // Who wears what: a finish aligned to the hall reads the floors it covers.
            var wearers = new Dictionary<Material, List<MeshRenderer>>();
            var order = new List<Material>();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled) continue;
                foreach (var surface in renderer.sharedMaterials)
                {
                    if (!surface || !surface.shader) continue;
                    if (!wearers.TryGetValue(surface, out var list)) { wearers.Add(surface, list = new List<MeshRenderer>()); order.Add(surface); }
                    list.Add(renderer);
                }
            }
            foreach (var surface in order)
            {
                // Untextured materials get a finish. Ones finished before are finished again from the
                // source they keep, so the current finish table, pictures and rules always apply.
                var pane = curated.GlassFor(surface.name);
                if (pane != null) { Glaze(surface, pane.Value.colour, pane.Value.alpha); continue; }
                bool lit = surface.shader.name == "Universal Render Pipeline/Lit";
                bool textured = surface.HasProperty("_BaseMap") && surface.GetTexture("_BaseMap");
                bool rides = coach && wearers[surface].All(r => r.transform.IsChildOf(coach));
                if (lit && textured && curated.DropsPhoto(surface.name))
                {
                    // A photo crop stretched over a whole surface (the cinema carpet): the finish replaces it.
                    surface.SetTexture("_BaseMap", null);
                    textured = false;
                }
                if (lit && !textured) Finish(surface, surface.name, room, curated, rides, wearers[surface]);
                else if (Refinishable(surface))
                {
                    // Only this hall's own finishes: a material finished without a hall's rules (the story props
                    // CampaignProps finishes by name and shares between halls) keeps the finish it was given.
                    if (FinishedBy(surface, room))
                        Finish(surface, surface.name, room, curated, rides || surface.GetFloat("_ObjectSpace") > .5f, wearers[surface]);
                }
                // A finished part of the tram that predates the stored source (the passenger doors' enamel,
                // kept from an earlier generation): finished once from what it wears, in the tram's space.
                else if (rides && surface.shader.name == "Antep Museum/Surface") Finish(surface, surface.name, room, curated, true, wearers[surface]);
            }

            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled) continue;
                var material = renderer.sharedMaterial;
                string shader = material && material.shader ? material.shader.name : "";
                bool flat = shader.EndsWith("/Unlit", StringComparison.Ordinal) || shader.Contains("Glass");
                bool thin = material && (material.name.StartsWith("Photo_", StringComparison.Ordinal) || material.name.Contains("Lettering"));
                // Small trim and fixtures add shadow-pass cost without a readable shadow.
                var extent = renderer.bounds.size;
                bool trim = Mathf.Max(extent.x, extent.y, extent.z) < .32f || Fixtures.Any(f => material && material.name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0);
                renderer.shadowCastingMode = flat || thin || trim ? ShadowCastingMode.Off : ShadowCastingMode.On;
                renderer.receiveShadows = !flat;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                Glow(material);
                // Documents and photographs stay legible away from a lamp.
                if (thin && material.HasProperty("_EmissionColor") && material.IsKeywordEnabled("_EMISSION") && !flat)
                    material.SetColor("_EmissionColor", Color.white * .28f);
            }

            var lamps = root.GetComponentsInChildren<Light>(true).Where(l => l.type != LightType.Directional).ToList();
            foreach (var sunlight in root.GetComponentsInChildren<Light>(true).Where(l => l.type == LightType.Directional)) sunlight.enabled = false;
            if (outside)
            {
                foreach (var lamp in lamps) lamp.enabled = false;
                var open = root.gameObject.AddComponent<MuseumLighting>();
                open.Configure(Array.Empty<Light>(), 0); open.SetHall(room);
                if (room == 0) CabinLights(root);
                return;
            }

            var design = Lamps[room];
            foreach (var lamp in lamps)
            {
                lamp.enabled = true;
                lamp.color = design.tint;
                lamp.intensity = design.power;
                lamp.range = design.range;
                if (lamp.type == LightType.Spot)
                {
                    lamp.spotAngle = Mathf.Clamp(lamp.spotAngle, 70f, 104f);
                    lamp.innerSpotAngle = lamp.spotAngle * .40f;
                }
                Tune(lamp);
            }

            // Halls with few modelled fixtures get an accent on every reviewed exhibit view.
            var rig = new GameObject(Container).transform;
            rig.SetParent(root, false);
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText("Assets/Models/Campaign/Layout.json"));
            var info = layout.rooms.First(r => r.id == room);
            Physics.SyncTransforms();
            var ceilings = root.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.enabled && r.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0).Select(r => r.bounds).ToArray();
            foreach (var view in info.views)
            {
                Vector3 eye = MuseumRoute.Convert(view.position), target = MuseumRoute.Convert(view.target);
                Vector3 toward = target - eye; toward.y = 0;
                if (toward.sqrMagnitude < .04f) continue;
                if (lamps.Any(l => (l.transform.position - target).sqrMagnitude < 3.2f * 3.2f)) continue;
                Vector3 ahead = eye + toward.normalized * Mathf.Min(1.1f, toward.magnitude * .35f);
                float floor = eye.y - 1.65f;
                float mountHeight = Mathf.Min(floor + 3.2f, CeilingAbove(ceilings, ahead, eye.y) - .30f);
                if (mountHeight < floor + 2.0f) continue;
                Vector3 mount = new Vector3(ahead.x, mountHeight, ahead.z);
                if (lamps.Any(l => (l.transform.position - mount).sqrMagnitude < 2.2f * 2.2f)) continue;
                var accent = new GameObject("Accent · " + view.id, typeof(Light)).GetComponent<Light>();
                accent.transform.SetParent(rig, false);
                accent.transform.SetPositionAndRotation(mount, Quaternion.LookRotation(target - mount, Vector3.up));
                accent.type = LightType.Spot;
                accent.color = design.tint;
                accent.intensity = design.power * 1.15f;
                accent.range = Mathf.Max(design.range, (target - mount).magnitude + 5f);
                accent.spotAngle = 64f; accent.innerSpotAngle = 30f;
                Tune(accent);
                lamps.Add(accent);
            }
            // Soft, shadowless bounce where visitors stand: light returning from floor and walls.
            foreach (var view in info.views)
            {
                Vector3 eye = MuseumRoute.Convert(view.position);
                if (lamps.Any(l => l.name.StartsWith("Bounce", StringComparison.Ordinal) && (l.transform.position - eye).sqrMagnitude < 5f * 5f)) continue;
                var bounce = new GameObject("Bounce · " + view.id, typeof(Light)).GetComponent<Light>();
                bounce.transform.SetParent(rig, false);
                bounce.transform.position = eye + Vector3.up * .55f;
                bounce.type = LightType.Point;
                bounce.color = Color.Lerp(design.tint, Color.white, .35f);
                bounce.intensity = design.power * .15f;
                bounce.range = 12.5f;
                Tune(bounce);
                lamps.Add(bounce);
            }
            var keeperNew = root.gameObject.AddComponent<MuseumLighting>();
            keeperNew.Configure(lamps.ToArray(), design.reach); keeperNew.SetHall(room);
            // Fixtures and lit photographs: the rig darkens them when the hall slips into a memory.
            keeperNew.SetGlows(root.GetComponentsInChildren<MeshRenderer>(true)
                .Where(r => r.enabled && r.sharedMaterial && r.sharedMaterial.IsKeywordEnabled("_EMISSION")).Cast<Renderer>().ToArray());
        }

        // The finish table is data: Assets/Art/SurfaceLibrary/SurfaceFinishes.json, beside the packs and pictures it
        // names. One entry per finish (pack, metres per tile, tone, macro, relief, smoothness and metallic (<0 keeps
        // the source), gloss variation), the keyword fallbacks in order, and for a finish with a colour picture
        // (<pack>-albedo.png beside its pack) the per-material spread, the frame yaw and offset.
        // Tools/Imaging/install_finish.py writes entries.
        internal const string FinishTable = MuseumLooks.Surfaces + "SurfaceFinishes.json";

        [Serializable] private sealed class FinishCatalog { public FinishData[] finishes; public KeywordData[] keywords; }
        [Serializable] private sealed class KeywordData { public string finish; public string[] words; }
        [Serializable]
        private sealed class FinishData
        {
            public string id, pack;
            public float tile, tone, macro, relief, smooth, gloss, metal;
            public float tint;          // picture only: brightness spread between materials sharing it (0.05 = ±5 %)
            public string yaw;          // picture only: "" none, "auto" from the modelled floor outlines, or degrees
            public float[] offset;      // picture only: frame offset u, v in metres (joints on an edge)
            public string fallback;     // worn instead while this finish's pack is not installed
            public string source;       // where the picture came from, for the record
            public string color;        // sRGB "#rrggbb" these surfaces wear when no rule gives one: replaces the model's
                                        // tint, or multiplies the picture; measured from the photographs (see "source")
        }

        private static string finishText;
        private static Dictionary<string, FinishData> finishes;
        private static KeywordData[] keywords;

        /// <summary>Reads the finish table, again whenever the file changed.</summary>
        private static void LoadFinishes()
        {
            string text = File.ReadAllText(FinishTable);
            if (text == finishText) return;
            var catalog = JsonUtility.FromJson<FinishCatalog>(text);
            if (catalog?.finishes == null || catalog.finishes.Length == 0 || catalog.keywords == null)
                throw new InvalidDataException("Museum finish table is empty or malformed: " + FinishTable);
            finishes = catalog.finishes.ToDictionary(f => f.id, StringComparer.Ordinal);
            foreach (var f in catalog.finishes)
                if (!string.IsNullOrEmpty(f.fallback) && !finishes.ContainsKey(f.fallback))
                    throw new InvalidDataException($"Finish {f.id} falls back to unknown finish {f.fallback}.");
            keywords = catalog.keywords;
            finishText = text;
        }

        /// <summary>The finish itself, or the one it falls back to while its pack is not installed yet.</summary>
        private static FinishData Installed(string id)
        {
            var f = finishes[id];
            for (int hop = 0; hop < 4 && !string.IsNullOrEmpty(f.fallback) && !File.Exists(MuseumLooks.Surfaces + f.pack + "-pack.png"); hop++)
                f = finishes[f.fallback];
            return f;
        }

        /// <summary>A material this rig finished earlier; it keeps the source it was finished from.</summary>
        private static bool Refinishable(Material material) =>
            material && material.shader && material.shader.name == "Antep Museum/Surface" &&
            material.HasProperty("_FinishSourceSurface") && material.GetVector("_FinishSourceSurface").w > .5f;

        /// <summary>
        /// True when this hall's rules finished the material (Finish stores room + 1 in the source's z; a finish
        /// given without a hall's rules stores 0). DressRoom re-finishes only those: a story prop finished by its
        /// name alone and shared between halls must not take on the rules of whichever hall dresses it last.
        /// </summary>
        private static bool FinishedBy(Material material, int room) =>
            Mathf.RoundToInt(material.GetVector("_FinishSourceSurface").z) == room + 1;

        /// <summary>
        /// Gives an untextured opaque material a projected finish. The meshes have no
        /// UVs, so this is what turns flat colour into stone, plaster, timber and metal.
        /// </summary>
        public static void Finish(Material material, string sourceName, int room, MuseumLooks curated, bool moves = false) =>
            Finish(material, sourceName, room, curated, moves, null);

        private static void Finish(Material material, string sourceName, int room, MuseumLooks curated, bool moves, IReadOnlyList<MeshRenderer> wearers)
        {
            if (!material || Fixtures.Any(f => sourceName.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)) return;
            string name = sourceName.ToLowerInvariant();
            if (name.Contains("glass") || name.Contains("lettering") || name.Contains("leaves") || name.Contains("foliage") ||
                name.Contains("flag") || name.Contains("identity") || name.Contains("screen") || name.Contains("led")) return;
            LoadFinishes();
            string id = curated?.ProfileFor(sourceName);
            if (id == "stone" && room <= 1) id = "paver";
            if (id == null || !finishes.ContainsKey(id))
                id = keywords.FirstOrDefault(k => k.words.Any(w => name.Contains(w)))?.finish ?? "paint";
            if (id == "stone" && room <= 1) id = "paver";
            var f = Installed(id);
            var pack = AssetDatabase.LoadAssetAtPath<Texture2D>(MuseumLooks.Surfaces + f.pack + "-pack.png");
            var shader = Shader.Find("Antep Museum/Surface");
            if (!pack || !shader) throw new InvalidOperationException("Missing museum finish: " + f.pack);
            // A colour picture of the same tile, when one is installed beside the pack.
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(MuseumLooks.Surfaces + f.pack + "-albedo.png");

            // What the generator handed in. A material finished before keeps it, so finishing again
            // starts from the source instead of compounding the lift and the finish's own values.
            bool stored = material.shader == shader && Refinishable(material);
            var kept = stored ? material.GetVector("_FinishSourceSurface") : Vector4.zero;
            Color source = stored ? (Color)material.GetVector("_FinishSource") : material.HasProperty("_BaseColor") ? material.GetColor("_BaseColor") : Color.white;
            float sourceSmooth = stored ? kept.x : material.HasProperty("_Smoothness") ? material.GetFloat("_Smoothness") : .3f;
            float sourceMetal = stored ? kept.y : material.HasProperty("_Metallic") ? material.GetFloat("_Metallic") : 0;
            float cull = material.HasProperty("_Cull") ? material.GetFloat("_Cull") : 0;

            // A colour measured for these surfaces: the hall's rule first, else the worn finish's own.
            var given = curated?.ColourFor(sourceName) ?? Hex(f);
            Color tint = given ?? source;
            float smooth = sourceSmooth, metal = sourceMetal;
            bool dark = tint.maxColorComponent < .14f;
            if (albedo)
            {
                // The picture carries the colour; materials sharing it (slab sets, block sets) differ by a few percent only.
                if (f.metal >= 0) metal = f.metal;
                if (f.smooth >= 0) smooth = f.smooth;
                tint = Spreaded(given ?? Color.white, f.tint, sourceName);
            }
            else
            {
                // Painted or blackened metalwork reads as coated steel, not as a mirror.
                if (f.metal > .5f && dark) { metal = .35f; smooth = .46f; }
                else { if (f.metal >= 0) metal = f.metal; if (f.smooth >= 0) smooth = f.smooth; }
                // Near-black model tints carry almost no light: lift them just enough to model form.
                // A colour measured from the photographs is worn as given.
                if (dark && given == null) tint = Color.Lerp(tint, new Color(.085f, .085f, .09f, 1), .65f);
                // Materials sharing a pack-only finish (slab sets) may also differ by a set spread instead of their tints.
                else if (given != null && f.tint > 0) tint = Spreaded(tint, f.tint, sourceName);
            }
            tint.a = 1;

            // Assigning the same shader again revalidates the material (and its legacy colour); only switch when needed.
            if (material.shader != shader) material.shader = shader;
            material.SetColor("_BaseColor", tint);
            material.SetTexture("_SurfacePack", pack);
            material.SetFloat("_Tile", f.tile);
            material.SetFloat("_ToneVariation", f.tone);
            material.SetFloat("_MacroVariation", f.macro);
            material.SetFloat("_NormalStrength", f.relief);
            material.SetFloat("_Smoothness", Mathf.Clamp01(smooth));
            material.SetFloat("_GlossVariation", f.gloss);
            material.SetFloat("_Metallic", Mathf.Clamp01(metal));
            material.SetFloat("_Cull", cull);
            // A finish projected in world space would swim across anything that moves (the tram).
            material.SetFloat("_ObjectSpace", moves ? 1 : 0);
            if (moves) material.EnableKeyword("_PROJECTION_OBJECT"); else material.DisableKeyword("_PROJECTION_OBJECT");
            material.SetTexture("_SurfaceAlbedo", albedo);
            material.SetFloat("_UseAlbedo", albedo ? 1 : 0);
            if (albedo) material.EnableKeyword("_SURFACE_ALBEDO"); else material.DisableKeyword("_SURFACE_ALBEDO");
            material.SetVector("_ProjectionFrame", albedo ? Frame(f, curated?.YawFor(sourceName), sourceName, wearers, moves) : new Vector4(1, 0, 0, 0));
            // Kept as a vector: a colour property would pass through a colour-space conversion on every write.
            material.SetVector("_FinishSource", source);
            // z: the hall whose rules finished it (room + 1), 0 without a hall's rules (see FinishedBy).
            material.SetVector("_FinishSourceSurface", new Vector4(sourceSmooth, sourceMetal, curated != null ? room + 1 : 0, 1));
            material.renderQueue = -1;
            EditorUtility.SetDirty(material);
        }

        /// <summary>
        /// Stable 0..1 value from a material name (string.GetHashCode is not stable across runs): FNV-1a,
        /// finalised with murmur3's fmix32. Without the finaliser the low bits of FNV-1a barely move between
        /// names that differ in their last digit (Basalt_Paver_0..8 all landed within 0.03 of each other).
        /// </summary>
        private static float Spread(string text)
        {
            uint hash = 2166136261;
            foreach (char c in text) { hash ^= c; hash *= 16777619; }
            hash ^= hash >> 16; hash *= 0x85ebca6b; hash ^= hash >> 13; hash *= 0xc2b2ae35; hash ^= hash >> 16;
            return (hash & 0xffff) / 65535f;
        }

        /// <summary>
        /// The colour with this material's share of the set's spread (±amount), applied in linear light so the
        /// stated percentage is the albedo's (the colour is sRGB; scaling it would spread about 2.2 times as much).
        /// </summary>
        private static Color Spreaded(Color colour, float amount, string sourceName)
        {
            if (amount <= 0) return colour;
            var linear = colour.linear * (1f + amount * (2f * Spread(sourceName) - 1f));
            return linear.gamma;
        }

        /// <summary>The finish's own colour, or null when it keeps the model's (or the picture's).</summary>
        private static Color? Hex(FinishData f)
        {
            if (string.IsNullOrEmpty(f.color)) return null;
            if (!ColorUtility.TryParseHtmlString(f.color, out var colour))
                throw new InvalidDataException($"Finish {f.id}: colour '{f.color}' is not #rrggbb.");
            return colour;
        }

        /// <summary>
        /// Gives the renderers a split names their own copy of the source material (kept beside it as an
        /// asset, so the generated scene references it), which the finish rules then treat by its new name.
        /// Safe to run again: a renderer already wearing the copy is left alone.
        /// </summary>
        private static void SplitMaterial(Transform root, int room, MuseumLooks.Split split)
        {
            if (split == null || string.IsNullOrEmpty(split.material) || string.IsNullOrEmpty(split.name) || split.renderers == null) return;
            Material copy = null;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!split.renderers.Any(p => renderer.name.StartsWith(p, StringComparison.Ordinal))) continue;
                var list = renderer.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < list.Length; i++)
                {
                    if (!list[i] || list[i].name != split.material) continue;
                    if (!copy)
                    {
                        string from = AssetDatabase.GetAssetPath(list[i]);
                        string folder = string.IsNullOrEmpty(from) ? Stage + "/Materials" : Path.GetDirectoryName(from).Replace('\\', '/');
                        string path = $"{folder}/{room:00}_{string.Concat(split.name.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.mat";
                        copy = AssetDatabase.LoadAssetAtPath<Material>(path);
                        if (!copy) { copy = new Material(list[i]); AssetDatabase.CreateAsset(copy, path); }
                        else { if (copy.shader != list[i].shader) copy.shader = list[i].shader; copy.CopyPropertiesFromMaterial(list[i]); }
                        copy.name = split.name;
                        EditorUtility.SetDirty(copy);
                    }
                    list[i] = copy; changed = true;
                }
                if (changed) { renderer.sharedMaterials = list; EditorUtility.SetDirty(renderer); }
            }
        }

        /// <summary>
        /// Makes a material the museum's glass (a pane the model left opaque, or one whose tint a rule measures):
        /// colour and opacity from the rule. Safe to run again.
        /// </summary>
        private static void Glaze(Material material, Color colour, float alpha)
        {
            var glass = Shader.Find("Antep Museum/Archive Glass");
            if (!glass) throw new InvalidOperationException("Missing shader Antep Museum/Archive Glass.");
            if (material.shader != glass)
            {
                material.shader = glass;
                material.shaderKeywords = Array.Empty<string>();
            }
            colour.a = Mathf.Clamp01(alpha);
            material.SetColor("_BaseColor", colour);
            material.renderQueue = 3000;
            EditorUtility.SetDirty(material);
        }

        /// <summary>
        /// Gives the faces of a shell that look into it (wall and ceiling lining of the tram body) a second
        /// material: a copy of the renderer's own, named by the lining, kept beside it as an asset. The mesh
        /// gets two submeshes and is kept in the stage beside the hall's other meshes. A face is a lining face
        /// when its normal points toward the shell's centre and it lies above the shell's lowest 15 per cent
        /// (sills and skirts below the floor stay outside); a lining with "above" or "below" takes the faces by
        /// height instead (door leaves over the band, bench end blocks under the slats). Safe to run again: a
        /// split shell is left as it is.
        /// </summary>
        private static void SplitLining(Transform root, int room, MuseumLooks.Lining lining)
        {
            if (lining == null || string.IsNullOrEmpty(lining.renderer) || string.IsNullOrEmpty(lining.name)) return;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.name.StartsWith(lining.renderer, StringComparison.Ordinal)) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter ? filter.sharedMesh : null;
                var worn = renderer.sharedMaterials;
                if (!mesh || worn.Length == 0 || !worn[0]) continue;
                string suffix = " · " + lining.name;
                // Split before (saving the mesh renames it after its file): two parts, the lining second.
                if (mesh.subMeshCount == 2 && worn.Length == 2 && worn[1] && worn[1].name == lining.name)
                    continue;
                if (mesh.subMeshCount != 1 || worn.Length != 1)
                {
                    Debug.LogWarning($"Look rig: {renderer.name} has {mesh.subMeshCount} parts and {worn.Length} materials; its lining is left as modelled.");
                    continue;
                }
                Vector3[] points; int[] triangles;
                try { points = mesh.vertices; triangles = mesh.triangles; }
                catch (Exception) { points = null; triangles = null; }
                if (points == null || points.Length != mesh.vertexCount || triangles == null || triangles.Length == 0)
                {
                    Debug.LogWarning($"Look rig: the mesh of {renderer.name} is not readable; its lining is left as modelled.");
                    continue;
                }
                var bounds = mesh.bounds;
                float above = bounds.min.y + bounds.size.y * .15f;
                // By height: the faces whose centre lies above / below the given fraction of the mesh's height.
                float high = bounds.min.y + bounds.size.y * lining.above, low = bounds.min.y + bounds.size.y * (lining.below > 0 ? lining.below : 1f);
                var outer = new List<int>(triangles.Length);
                var inner = new List<int>(triangles.Length / 2);
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    Vector3 a = points[triangles[t]], b = points[triangles[t + 1]], d = points[triangles[t + 2]];
                    Vector3 centre = (a + b + d) / 3f;
                    Vector3 normal = Vector3.Cross(b - a, d - a);
                    bool inside = lining.ByHeight
                        ? (lining.above <= 0 || centre.y > high) && (lining.below <= 0 || centre.y < low)
                        : centre.y > above && Vector3.Dot(normal, bounds.center - centre) > 0;
                    var into = inside ? inner : outer;
                    into.Add(triangles[t]); into.Add(triangles[t + 1]); into.Add(triangles[t + 2]);
                }
                if (inner.Count == 0) { Debug.LogWarning($"Look rig: {renderer.name} has no faces for {lining.name}; left as modelled."); continue; }

                var split = Object.Instantiate(mesh);
                split.name = mesh.name + suffix;
                split.subMeshCount = 2;
                split.SetTriangles(outer, 0, false);
                split.SetTriangles(inner, 1, false);
                split.UploadMeshData(true);
                string folder = Stage + "/Meshes";
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Stage, "Meshes");
                string id = string.Concat((renderer.name + "_" + lining.name).Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                string meshPath = $"{folder}/Hall{room:00}_{id}.asset";
                if (AssetDatabase.LoadMainAssetAtPath(meshPath)) AssetDatabase.DeleteAsset(meshPath);
                AssetDatabase.CreateAsset(split, meshPath);
                filter.sharedMesh = split;

                // The lining wears a copy of the shell's own material, so it keeps the shell's source and space.
                string from = AssetDatabase.GetAssetPath(worn[0]);
                string matFolder = string.IsNullOrEmpty(from) ? Stage + "/Materials" : Path.GetDirectoryName(from).Replace('\\', '/');
                string matPath = $"{matFolder}/{room:00}_{string.Concat(lining.name.Select(c => char.IsLetterOrDigit(c) ? c : '_'))}.mat";
                var copy = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (!copy) { copy = new Material(worn[0]); AssetDatabase.CreateAsset(copy, matPath); }
                else { if (copy.shader != worn[0].shader) copy.shader = worn[0].shader; copy.CopyPropertiesFromMaterial(worn[0]); }
                copy.name = lining.name;
                EditorUtility.SetDirty(copy);
                renderer.sharedMaterials = new[] { worn[0], copy };
                EditorUtility.SetDirty(renderer); EditorUtility.SetDirty(filter);
                Debug.Log($"Look rig: {renderer.name} lining: {inner.Count / 3} of {triangles.Length / 3} faces wear {lining.name}.");
            }
        }

        /// <summary>
        /// Gives a pane modelled as one face its back face too (its triangles again, reversed, with turned
        /// normals), kept in the stage beside the hall's other meshes. Safe to run again.
        /// </summary>
        private static void MakeTwoSided(Transform root, int room, string prefix)
        {
            if (string.IsNullOrEmpty(prefix)) return;
            const string suffix = " · two-sided";
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter ? filter.sharedMesh : null;
                // Made before: saving renames the mesh after its file, so the file is the mark.
                if (!mesh || mesh.name.EndsWith(suffix, StringComparison.Ordinal) ||
                    AssetDatabase.GetAssetPath(mesh).EndsWith("_two_sided.asset", StringComparison.Ordinal)) continue;
                Vector3[] points, normals; int[] triangles;
                try { points = mesh.vertices; normals = mesh.normals; triangles = mesh.triangles; }
                catch (Exception) { points = null; normals = null; triangles = null; }
                if (points == null || points.Length != mesh.vertexCount || normals == null || normals.Length != points.Length || mesh.subMeshCount != 1)
                {
                    Debug.LogWarning($"Look rig: {renderer.name} cannot be made two-sided (unreadable or several parts); left as modelled.");
                    continue;
                }
                int n = points.Length;
                var both = new Mesh { name = mesh.name + suffix, indexFormat = 2 * n > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16 };
                both.vertices = points.Concat(points).ToArray();
                both.normals = normals.Concat(normals.Select(v => -v)).ToArray();
                var uv = mesh.uv;
                if (uv != null && uv.Length == n) both.uv = uv.Concat(uv).ToArray();
                var back = new int[triangles.Length];
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    back[t] = triangles[t] + n; back[t + 1] = triangles[t + 2] + n; back[t + 2] = triangles[t + 1] + n;
                }
                both.triangles = triangles.Concat(back).ToArray();
                both.RecalculateBounds();
                both.UploadMeshData(true);
                string folder = Stage + "/Meshes";
                if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Stage, "Meshes");
                string id = string.Concat(renderer.name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                string path = $"{folder}/Hall{room:00}_{id}_two_sided.asset";
                if (AssetDatabase.LoadMainAssetAtPath(path)) AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(both, path);
                filter.sharedMesh = both;
                EditorUtility.SetDirty(filter);
            }
        }

        /// <summary>The picture's projection frame: cos and sin of the yaw, offset in metres.</summary>
        private static Vector4 Frame(FinishData f, string ruleYaw, string sourceName, IReadOnlyList<MeshRenderer> wearers, bool moves)
        {
            string yaw = string.IsNullOrEmpty(ruleYaw) ? f.yaw : ruleYaw;
            float u = f.offset != null && f.offset.Length > 0 ? f.offset[0] : 0, v = f.offset != null && f.offset.Length > 1 ? f.offset[1] : 0;
            float degrees = 0;
            if (string.Equals(yaw, "auto", StringComparison.OrdinalIgnoreCase))
            {
                // Resolved where the wearers are known (DressRoom); until then the world axes.
                if (wearers != null) degrees = CourseYaw(sourceName, wearers, moves);
            }
            else if (!string.IsNullOrEmpty(yaw) && !float.TryParse(yaw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out degrees))
                throw new InvalidDataException($"Finish {f.id}: yaw '{yaw}' is neither 'auto' nor degrees.");
            float r = degrees * Mathf.Deg2Rad;
            return new Vector4(Mathf.Cos(r), Mathf.Sin(r), u, v);
        }

        /// <summary>
        /// Direction of the modelled courses, modulo 90 degrees, in the space the finish is projected in:
        /// the outline edges of the level faces a material covers, each weighted by its length
        /// (a face's own diagonals are shared by two triangles and drop out).
        /// </summary>
        private static float CourseYaw(string sourceName, IReadOnlyList<MeshRenderer> wearers, bool moves)
        {
            double c = 0, s = 0, total = 0;
            var edges = new Dictionary<(long, long, long, long, long, long), float>();
            foreach (var renderer in wearers)
            {
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter ? filter.sharedMesh : null;
                if (!mesh || mesh.vertexCount == 0) continue;
                Vector3[] points; int[] triangles;
                try { points = mesh.vertices; triangles = mesh.triangles; }
                catch (Exception) { continue; }
                if (points.Length != mesh.vertexCount) continue;
                var space = moves ? Matrix4x4.identity : renderer.localToWorldMatrix;
                for (int i = 0; i < points.Length; i++) points[i] = space.MultiplyPoint3x4(points[i]);
                edges.Clear();
                for (int t = 0; t + 2 < triangles.Length; t += 3)
                {
                    Vector3 a = points[triangles[t]], b = points[triangles[t + 1]], d = points[triangles[t + 2]];
                    var normal = Vector3.Cross(b - a, d - a);
                    if (normal.sqrMagnitude < 1e-12f || Mathf.Abs(normal.normalized.y) < .9f) continue;
                    Count(edges, a, b); Count(edges, b, d); Count(edges, d, a);
                }
                foreach (var edge in edges)
                {
                    if (edge.Value < 0) continue;           // shared: a face's inner diagonal
                    double dx = edge.Key.Item4 - edge.Key.Item1, dz = edge.Key.Item6 - edge.Key.Item3;
                    double length = Math.Sqrt(dx * dx + dz * dz);
                    if (length < 1) continue;               // millimetres
                    double angle = Math.Atan2(dz, dx) * 4;
                    c += length * Math.Cos(angle); s += length * Math.Sin(angle); total += length;
                }
            }
            if (total <= 0) { Debug.LogWarning($"Look rig: no level faces to align {sourceName}; world axes kept."); return 0; }
            double strength = Math.Sqrt(c * c + s * s) / total;
            float yaw = (float)(Math.Atan2(s, c) / 4 * Mathf.Rad2Deg);
            if (strength < .3) { Debug.Log($"Look rig: {sourceName} has no clear course direction (strength {strength:0.00}); world axes kept."); return 0; }
            Debug.Log($"Look rig: {sourceName} courses run at {yaw:0.00} degrees (strength {strength:0.00}, {total / 1000:0} m of outline).");
            return yaw;
        }

        private static void Count(Dictionary<(long, long, long, long, long, long), float> edges, Vector3 a, Vector3 b)
        {
            // Millimetre keys, the lower end first, so both triangles of a face name their shared edge alike.
            long ax = (long)Math.Round(a.x * 1000), ay = (long)Math.Round(a.y * 1000), az = (long)Math.Round(a.z * 1000);
            long bx = (long)Math.Round(b.x * 1000), by = (long)Math.Round(b.y * 1000), bz = (long)Math.Round(b.z * 1000);
            var key = (ax, ay, az).CompareTo((bx, by, bz)) <= 0 ? (ax, ay, az, bx, by, bz) : (bx, by, bz, ax, ay, az);
            edges[key] = edges.ContainsKey(key) ? -1 : 1;
        }

        /// <summary>Ceiling lamps that ride with the tram, so the opening cabin is not a silhouette.</summary>
        private static void CabinLights(Transform root)
        {
            var coach = root.Find("PT8 Tram");
            if (!coach) return;
            var old = coach.Find("Cabin lights");
            if (old) Object.DestroyImmediate(old.gameObject);
            var shell = coach.GetComponentsInChildren<MeshRenderer>(true).Where(r => r.enabled && r.name.StartsWith("PT8_", StringComparison.Ordinal)).ToArray();
            if (shell.Length == 0) return;
            var bounds = shell[0].bounds;
            foreach (var part in shell) bounds.Encapsulate(part.bounds);
            // The lamps hang just under the ceiling light strips. The bounds of every part reach up to the
            // pantograph, which put the lamps above the roof, outside the cabin they were meant to light.
            var strips = shell.Where(r => r.name.StartsWith("PT8_Interior_Ceiling_Light_Strips", StringComparison.Ordinal)).ToArray();
            float? hang = strips.Length > 0 ? strips.Min(r => r.bounds.min.y) - .14f : (float?)null;
            var holder = new GameObject("Cabin lights").transform;
            holder.SetParent(coach, true);
            bool alongX = bounds.size.x > bounds.size.z;
            Vector3 along = alongX ? Vector3.right : Vector3.forward;
            float length = alongX ? bounds.size.x : bounds.size.z;
            // The car lies about 24 degrees off the world axes: lamps follow its own axis (Layout.json tram
            // yaw, converted as InstallTram converts it), or the outer ones end up beside the car.
            var layout = JsonUtility.FromJson<Layout>(File.ReadAllText("Assets/Models/Campaign/Layout.json"));
            if (hang != null && layout.tram != null && layout.tram.origin != null && layout.tram.origin.Length == 3)
            {
                along = MuseumRoute.Convert(new[] { Mathf.Cos(layout.tram.yaw), Mathf.Sin(layout.tram.yaw), 0f });
                along.y = 0; along.Normalize();
                length = Mathf.Abs(bounds.size.x * along.x) + Mathf.Abs(bounds.size.z * along.z) - 1.7f;
            }
            int count = Mathf.Clamp(Mathf.RoundToInt(length / 4.5f), 3, 8);
            // The door headers carry the red emergency boxes at lamp height: a lamp beside one clipped it to a
            // blown pink-white. Each lamp keeps at least this far from them along the car.
            var headers = shell.Where(r => r.name.StartsWith("PT8_Interior_Emergency_Box", StringComparison.Ordinal)).Select(r => r.bounds.center).ToArray();
            const float clear = 1.2f;
            for (int i = 0; i < count; i++)
            {
                float t = (i + .5f) / count - .5f;
                var lamp = new GameObject("Cabin lamp " + (i + 1), typeof(Light)).GetComponent<Light>();
                lamp.transform.SetParent(holder, false);
                lamp.transform.position = bounds.center + along * (t * length * .92f)
                    + Vector3.up * (bounds.extents.y * .42f);
                if (hang != null) lamp.transform.position = new Vector3(lamp.transform.position.x, hang.Value, lamp.transform.position.z);
                for (int pass = 0; pass < 2; pass++)
                    foreach (var header in headers)
                    {
                        float offset = Vector3.Dot(lamp.transform.position - header, along);
                        // Toward the car's middle, so the end lamps stay inside the saloon.
                        if (Mathf.Abs(offset) < clear)
                        {
                            float toward = -Mathf.Sign(Vector3.Dot(header - bounds.center, along));
                            lamp.transform.position += along * (toward * clear - offset);
                        }
                    }
                lamp.type = LightType.Point;
                lamp.color = new Color(1f, .96f, .90f);
                lamp.intensity = 2.6f; lamp.range = 4.2f;
                Tune(lamp);
            }
        }

        /// <summary>Lowest ceiling surface above a point, read from geometry: ceilings have no colliders.</summary>
        private static float CeilingAbove(Bounds[] ceilings, Vector3 point, float eyeLevel)
        {
            float lowest = eyeLevel + 2.6f;
            bool found = false;
            foreach (var b in ceilings)
            {
                if (point.x < b.min.x || point.x > b.max.x || point.z < b.min.z || point.z > b.max.z || b.min.y < eyeLevel) continue;
                if (!found || b.min.y < lowest) { lowest = b.min.y; found = true; }
            }
            return lowest;
        }

        private static void Tune(Light lamp)
        {
            lamp.shadows = LightShadows.None;       // chosen around the viewer at run time
            lamp.shadowStrength = .82f;
            lamp.shadowBias = .03f; lamp.shadowNormalBias = .35f; lamp.shadowNearPlane = .15f;
            lamp.renderMode = LightRenderMode.ForcePixel;
            var extra = lamp.GetUniversalAdditionalLightData();
            extra.usePipelineSettings = true;
            extra.softShadowQuality = SoftShadowQuality.Medium;
        }

        private static readonly string[] Fixtures =
            { "Light_Linear", "Light_Warm", "Concealed_warm_light", "Lantern_Amber", "Step_Light", "Cinema_Light", "PT8_LED", "PT8_Light" };

        /// <summary>Fixture surfaces glow into the bloom instead of reading as grey paint.</summary>
        private static void Glow(Material material)
        {
            if (!material || !material.HasProperty("_EmissionColor")) return;
            if (!Fixtures.Any(f => material.name.IndexOf(f, StringComparison.OrdinalIgnoreCase) >= 0)) return;
            bool amber = material.name.Contains("Amber") || material.name.Contains("Warm") || material.name.Contains("warm");
            var colour = amber ? new Color(1f, .74f, .42f) : new Color(1f, .93f, .82f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor("_EmissionColor", colour * 3.4f);
            material.SetColor("_BaseColor", colour);
            EditorUtility.SetDirty(material);
        }

        private static void Set(SerializedObject target, string name, object value)
        {
            var property = target.FindProperty(name);
            if (property == null) { Debug.LogWarning("Look rig: no setting " + name + " on " + target.targetObject.name); return; }
            switch (value)
            {
                case bool flag: property.boolValue = flag; break;
                // intValue writes the enum's numeric value; enumValueIndex would pick by declaration order.
                case int number: property.intValue = number; break;
                case float real: property.floatValue = real; break;
            }
        }
    }
}
