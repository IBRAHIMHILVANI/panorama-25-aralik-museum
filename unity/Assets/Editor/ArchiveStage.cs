using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    public static class ArchiveStage
    {
        public const string ScenePath = "Assets/Scenes/Archive.unity";
        private const string Generated = "Assets/ArchiveStage";
        private const string Product = "Antep'in Hafızası";
        private const string BuildId = "org.antepmuseum.memory";

        [Serializable]
        private sealed class ArchiveData
        {
            public string sourceSha256;
            public float[] spawn, spawnTarget, exhibit, exhibitView, endCenter, endLeft, endRight;
            public string[] collisionNames;
            public MaterialInfo[] materials;
            public RendererInfo[] rendererMaterials;
            public LightInfo[] lights;
        }

        [Serializable]
        private sealed class MaterialInfo
        {
            public string name, texture;
            public float[] rgba;
            public float smoothness, metallic, emission;
        }

        [Serializable]
        private sealed class LightInfo
        {
            public float[] position, color;
        }

        [Serializable]
        private sealed class RendererInfo
        {
            public string name, material;
        }

        [MenuItem("Gaziantep/Stage 1/Open archive")]
        public static void OpenArchive()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (File.Exists(ScenePath))
                EditorSceneManager.OpenScene(ScenePath);
            else
                CreateArchive();
        }

        public static void CreateArchive()
        {
            if (File.Exists(ScenePath))
                throw new InvalidOperationException("Archive scene already exists. Open it rather than replacing it.");
            var info = AssetDatabase.LoadAssetAtPath<TextAsset>(ArchiveAssetImport.Folder + "/ArchiveImport.json");
            if (!info)
                throw new FileNotFoundException("Run unity/Tools/prepare_archive.py before importing the archive.");
            var data = JsonUtility.FromJson<ArchiveData>(info.text);
            if (data?.materials == null || data.rendererMaterials == null ||
                data.collisionNames == null || data.sourceSha256?.Length != 64)
                throw new InvalidDataException("ArchiveImport.json is incomplete.");

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(ArchiveAssetImport.Model);
            if (!model)
                throw new InvalidOperationException("Unity did not import the archive FBX.");
            ConfigureProject();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.56f, .54f, .50f);
            RenderSettings.reflectionIntensity = .24f;
            RenderSettings.fog = false;
            var gallery = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            PrefabUtility.UnpackPrefabInstance(gallery, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            gallery.name = "Part 03 - archive gallery";
            var materials = MakeMaterials(data.materials);
            var layout = data.rendererMaterials.ToDictionary(entry => entry.name, entry => entry.material);
            var collisionNames = new HashSet<string>(data.collisionNames, StringComparer.Ordinal);
            int matchedMaterials = 0, meshColliders = 0;
            foreach (var renderer in gallery.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!layout.TryGetValue(renderer.gameObject.name, out string sourceMaterial) ||
                    !materials.TryGetValue(sourceMaterial, out var mapped))
                    throw new InvalidDataException($"No matching source material for {renderer.gameObject.name}.");
                renderer.sharedMaterial = mapped;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                matchedMaterials++;
            }

            foreach (var filter in gallery.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!collisionNames.Remove(filter.name) || !filter.sharedMesh)
                    continue;
                var collider = filter.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                meshColliders++;
            }

            if (matchedMaterials < 400 || meshColliders < 100 || collisionNames.Count != 0)
                throw new InvalidDataException($"Archive import did not match geometry: {matchedMaterials} renderers, " +
                    $"{meshColliders} colliders; unmapped: {string.Join(", ", collisionNames)}");

            // Match the imported floor against the source coordinates. Unity's FBX
            // importer converts from the Z-up source to an upright Y-up room.
            var floor = gallery.GetComponentsInChildren<MeshRenderer>()
                .Single(r => r.name == "Archives_Gallery_Floor").bounds;
            var axis = FindAxes(gallery, floor);
            Vector3 Convert(float[] p) => new(axis.x * p[0], p[2], axis.y * p[1]);
            ArchiveFurnishings.AddToScene(gallery.transform, materials, Convert);
            Vector3 spawnEye = Convert(data.spawn);
            Vector3 exhibitEye = Convert(data.exhibitView);
            Vector3 exhibit = Convert(data.exhibit);
            var entry = Point("Archive entry", spawnEye - Vector3.up * 1.62f, Convert(data.spawnTarget));
            var check = Point("Document checkpoint", exhibitEye - Vector3.up * 1.62f, exhibit);
            var marker = Point("Document wall target", exhibit, exhibit + Vector3.forward);

            var ends = new GameObject("Stage-one room boundaries");
            AddBarrier(ends.transform, new Vector3(axis.x * 30.05f, -2.35f, axis.y * 22.48f),
                new Vector3(axis.x * 39.05f, -2.35f, axis.y * 22.48f));
            var end = Convert(data.endCenter);
            AddBarrier(ends.transform, new Vector3(axis.x * data.endLeft[0], end.y, axis.y * data.endLeft[1]),
                new Vector3(axis.x * data.endRight[0], end.y, axis.y * data.endRight[1]));
            var lights = new GameObject("Archive lighting");
            // Subsample the reviewed light positions. The full light bake is a later stage.
            for (int i = 0; i < data.lights.Length; i++)
            {
                if (i % 2 != 0 && i != 1)
                    continue;
                var point = Convert(data.lights[i].position);
                var lamp = new GameObject("Warm ceiling light").AddComponent<Light>();
                lamp.transform.SetParent(lights.transform, false);
                lamp.transform.position = point;
                lamp.transform.rotation = Quaternion.Euler(90, 0, 0);
                lamp.type = LightType.Spot;
                lamp.spotAngle = 127;
                lamp.innerSpotAngle = 70;
                lamp.range = 8;
                var tint = data.lights[i].color;
                lamp.color = new Color(tint[0], tint[1], tint[2]);
                lamp.intensity = 4.1f;
                lamp.shadows = LightShadows.None;
            }

            var walker = new GameObject("Museum visitor", typeof(CharacterController), typeof(ArchiveTour));
            walker.layer = LayerMask.NameToLayer("Ignore Raycast");
            walker.transform.SetPositionAndRotation(entry.position, entry.rotation);
            var controller = walker.GetComponent<CharacterController>();
            controller.height = 1.78f;
            controller.radius = .30f;
            controller.center = new Vector3(0, .89f, 0);
            controller.stepOffset = .24f;
            controller.skinWidth = .045f;
            var appearance = VisitorSetup.AddVisitor(walker.transform);
            var eyes = new GameObject("View", typeof(Camera), typeof(AudioListener), typeof(VisitorCamera)).GetComponent<Camera>();
            eyes.transform.SetPositionAndRotation(walker.transform.position + 1.65f * Vector3.up, walker.transform.rotation);
            eyes.clearFlags = CameraClearFlags.SolidColor;
            eyes.backgroundColor = new Color(.054f, .061f, .054f);
            eyes.nearClipPlane = .06f;
            eyes.farClipPlane = 85f;
            eyes.fieldOfView = 62f;
            var views = eyes.GetComponent<VisitorCamera>();
            views.Configure(walker.transform, appearance.GetComponentsInChildren<Renderer>(true));
            var overlay = new GameObject("Visitor interface", typeof(ArchiveInterface)).GetComponent<ArchiveInterface>();
            var tour = walker.GetComponent<ArchiveTour>();
            tour.Configure(eyes, entry, check, marker, overlay, views, appearance);
            var photo = AssetDatabase.LoadAssetAtPath<Sprite>(ArchiveAssetImport.Folder + "/Textures/part03-original-documents-atlas.jpg");
            if (!photo)
                throw new InvalidOperationException("The archive exhibit card image did not import as a sprite.");
            overlay.Configure(tour, photo);
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
                throw new IOException("Could not save the archive scene.");
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log($"Archive scene saved: {matchedMaterials} renderers, {meshColliders} colliders, " +
                      $"FBX {data.sourceSha256}; floor at {floor.center}, axes {axis}.");
        }

        internal static void ConfigureProject()
        {
            Directory.CreateDirectory(Generated + "/Materials");
            AssetDatabase.Refresh();
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Generated + "/Renderer.asset");
            if (!renderer)
            {
                renderer = ScriptableObject.CreateInstance<UniversalRendererData>();
                AssetDatabase.CreateAsset(renderer, Generated + "/Renderer.asset");
            }
            var pipeline = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(Generated + "/MuseumRP.asset");
            if (!pipeline)
            {
                pipeline = UniversalRenderPipelineAsset.Create(renderer);
                AssetDatabase.CreateAsset(pipeline, Generated + "/MuseumRP.asset");
            }
            GraphicsSettings.defaultRenderPipeline = pipeline;
            QualitySettings.renderPipeline = pipeline;
            EditorUtility.SetDirty(pipeline);
            // Render quality (HDR, shadows, contact shading, post-processing) is set in one place.
            LookRig.ConfigurePipeline();

            PlayerSettings.productName = Product;
            PlayerSettings.companyName = "Antep Museum";
            PlayerSettings.bundleVersion = "0.1.0";
            PlayerSettings.colorSpace = ColorSpace.Linear;
            // Collision data is cooked at build time: no stall while a hall loads on a phone.
            PlayerSettings.bakeCollisionMeshes = true;
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 600;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, BuildId);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.iOS, BuildId);
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
            PlayerSettings.iOS.targetOSVersionString = "15.0";
            // The stick and the action buttons live at the screen edges: one swipe there must
            // reach the game before the system's home and control-centre gestures.
            PlayerSettings.iOS.hideHomeButton = true;
            PlayerSettings.iOS.deferSystemGesturesMode = UnityEngine.iOS.SystemGestureDeferMode.BottomEdge |
                UnityEngine.iOS.SystemGestureDeferMode.LeftEdge | UnityEngine.iOS.SystemGestureDeferMode.RightEdge;
        }

        private static Dictionary<string, Material> MakeMaterials(IEnumerable<MaterialInfo> source)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (!shader)
                throw new InvalidOperationException("The URP Lit shader is not installed.");
            var output = new Dictionary<string, Material>(StringComparer.Ordinal);
            var finish = MuseumLooks.ForRoom("part03");
            foreach (var entry in source)
            {
                string fileName = string.Concat(entry.name.Select(c => char.IsLetterOrDigit(c) || c == '_' ? c : '_'));
                string path = $"{Generated}/Materials/{fileName}.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!mat)
                {
                    mat = new Material(shader) { name = entry.name };
                    AssetDatabase.CreateAsset(mat, path);
                }
                var rgba = entry.rgba;
                mat.SetColor("_BaseColor", new Color(rgba[0], rgba[1], rgba[2], rgba[3]));
                mat.SetFloat("_Metallic", entry.metallic);
                mat.SetFloat("_Smoothness", entry.smoothness);
                mat.SetFloat("_Cull", (float)CullMode.Off);
                if (!string.IsNullOrEmpty(entry.texture))
                {
                    var image = AssetDatabase.LoadAssetAtPath<Texture2D>(ArchiveAssetImport.Folder + "/Textures/" + entry.texture);
                    if (!image)
                        throw new InvalidDataException($"Missing mobile texture {entry.texture}.");
                    mat.SetTexture("_BaseMap", image);
                }
                if (entry.emission > 0)
                {
                    mat.EnableKeyword("_EMISSION");
                    mat.SetColor("_EmissionColor", new Color(rgba[0], rgba[1], rgba[2]) * entry.emission);
                }
                if (rgba[3] < .99f)
                {
                    mat.SetFloat("_Surface", 1);
                    mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                    mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                    mat.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                    mat.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                    mat.SetFloat("_ZWrite", 0);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.renderQueue = (int)RenderQueue.Transparent;
                }
                finish.Apply(mat, entry.name, !string.IsNullOrEmpty(entry.texture), rgba[3] >= .99f);
                EditorUtility.SetDirty(mat);
                output.Add(entry.name, mat);
            }
            return output;
        }

        private static Vector2 FindAxes(GameObject gallery, Bounds floor)
        {
            if (Mathf.Abs(floor.center.y + 4.2f) > .1f ||
                Mathf.Abs(floor.size.x - 29.507f) > .15f ||
                Mathf.Abs(floor.size.z - 39.733f) > .15f)
                throw new InvalidDataException($"Unexpected scale or axes in the archive model: {floor}.");
            var coordinates = new Vector2(Mathf.Sign(floor.center.x), Mathf.Sign(floor.center.z));
            var doc = gallery.GetComponentsInChildren<MeshRenderer>()
                .Single(r => r.name == "Document_Wall_Back").bounds.center;
            if (Mathf.Abs(doc.x - coordinates.x * 37.112f) > .2f ||
                Mathf.Abs(doc.z - coordinates.y * 35.052f) > .2f)
                throw new InvalidDataException("The document wall did not import at the expected coordinates.");
            return coordinates;
        }

        private static Transform Point(string name, Vector3 origin, Vector3 target)
        {
            var obj = new GameObject(name);
            obj.transform.position = origin;
            var heading = target - origin;
            heading.y = 0;
            obj.transform.rotation = Quaternion.LookRotation(heading, Vector3.up);
            return obj.transform;
        }

        private static void AddBarrier(Transform parent, Vector3 a, Vector3 b)
        {
            var wall = new GameObject("Closed gallery exit", typeof(BoxCollider));
            wall.transform.SetParent(parent, false);
            wall.transform.SetPositionAndRotation((a + b) * .5f, Quaternion.LookRotation(b - a, Vector3.up));
            wall.GetComponent<BoxCollider>().size = new Vector3(.24f, 3.7f, Vector3.Distance(a, b) + .35f);
        }

        public static void BuildMac() => BuildPlayer(BuildTarget.StandaloneOSX, "Builds/macOS/Antep Museum.app");

        public static void ExportIPhone()
        {
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
            PlayerSettings.iOS.appleEnableAutomaticSigning = true;
            PlayerSettings.iOS.iOSManualProvisioningProfileID = "";
            BuildPlayer(BuildTarget.iOS, "Builds/iOS");
        }

        public static void ExportSimulator()
        {
            PlayerSettings.iOS.sdkVersion = iOSSdkVersion.SimulatorSDK;
            PlayerSettings.iOS.simulatorSdkArchitecture = AppleMobileArchitectureSimulator.ARM64;
            try { BuildPlayer(BuildTarget.iOS, "Builds/iOS-Simulator"); }
            finally { PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK; }
        }

        private static void BuildPlayer(BuildTarget target, string destination)
        {
            if (!File.Exists(ScenePath))
                CreateArchive();
            else
                UpdateVisitorMaterials();
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                target = target,
                locationPathName = destination,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Stage 1 {target} failed: {report.summary.result}");
            Debug.Log($"Archive {target} build: {report.summary.totalSize} bytes at {destination}.");
        }

        private static void UpdateVisitorMaterials()
        {
            var scene = EditorSceneManager.OpenScene(ScenePath);
            var visitor = GameObject.Find("Museum visitor");
            if (!visitor)
                throw new InvalidOperationException("The archive scene is missing the museum visitor.");
            int converted = VisitorSetup.UseUniversalMaterials(visitor.transform);
            if (converted <= 0)
                return;
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            AssetDatabase.SaveAssets();
            Debug.Log($"Visitor: replaced {converted} material slots with URP Lit.");
        }
    }
}
