using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using System.IO;

namespace AntepMuseum.Editor
{
    internal static class ArchiveDiagnostics
    {
        public static void CheckVisitor()
        {
            EditorSceneManager.OpenScene(ArchiveStage.ScenePath);
            var visitor = GameObject.Find("Museum visitor");
            var rig = UnityEngine.Object.FindFirstObjectByType<VisitorCamera>();
            if (!visitor || !rig)
                throw new InvalidOperationException("Archive visitor and camera were not found.");
            Physics.SyncTransforms();
            var cam = rig.GetComponent<Camera>();
            var skin = visitor.GetComponentsInChildren<SkinnedMeshRenderer>();
            var animator = visitor.GetComponentInChildren<Animator>();
            if (skin.Length < 1 || !animator || !animator.runtimeAnimatorController ||
                skin.SelectMany(s => s.sharedMaterials).Any(m => !m || m.shader.name != "Universal Render Pipeline/Lit"))
                throw new InvalidOperationException("Visitor must have its skinned mesh, locomotion, and URP materials.");
            var cp = GameObject.Find("Document checkpoint").transform;
            var entry = GameObject.Find("Archive entry").transform;
            for (int i = 0; i < 3; i++)
            {
                Transform anchor = i == 0 ? entry : cp;
                visitor.transform.SetPositionAndRotation(anchor.position + (i == 2 ? anchor.right * 1.4f : Vector3.zero),
                    anchor.rotation);
                Physics.SyncTransforms();
                var yaw = visitor.transform.eulerAngles.y;
                rig.SetThirdPerson(true);
                rig.Aim(yaw, 0, .04f, true);
                var pos = cam.WorldToViewportPoint(visitor.transform.position + Vector3.up * .87f);
                if (pos.z <= 0 || pos.x <= 0 || pos.x >= 1 || pos.y <= 0 || pos.y >= 1)
                    throw new InvalidOperationException($"Third camera excluded visitor at sample {i}.");
                Debug.Log($"Archive diagnostic {i}: visitor {visitor.transform.position:F2}, camera {cam.transform.position:F2}; " +
                          $"viewport {pos:F3}; renderers {skin.Length}; animator {(animator ? animator.runtimeAnimatorController.name : "missing")}.");
                foreach (var item in skin)
                {
                    var m = new Mesh();
                    item.BakeMesh(m);
                    var center = cam.WorldToViewportPoint(item.transform.TransformPoint(m.bounds.center));
                    string finish = string.Join(",", item.sharedMaterials.Select(mat => mat ? mat.shader.name : "missing"));
                    Debug.Log($"Archive skin: {item.name}, enabled {item.enabled && !item.forceRenderingOff}, " +
                              $"size {m.bounds.size:F2}, viewport {center:F3}, finish {finish}.");
                    UnityEngine.Object.DestroyImmediate(m);
                }
            }
            rig.SetThirdPerson(false);
            rig.Aim(visitor.transform.eulerAngles.y, 0, .04f, true);
            if (skin.Any(s => !s.forceRenderingOff))
                throw new InvalidOperationException("The first-person view did not hide the avatar.");
            Debug.Log("Archive visitor checks passed.");
        }

        public static void RenderVisitor()
        {
            EditorSceneManager.OpenScene(ArchiveStage.ScenePath);
            var visitor = GameObject.Find("Museum visitor");
            var rig = UnityEngine.Object.FindFirstObjectByType<VisitorCamera>();
            var camera = rig.GetComponent<Camera>();
            var entry = GameObject.Find("Archive entry").transform;
            visitor.transform.SetPositionAndRotation(entry.position + entry.forward * 3.8f, entry.rotation);
            Physics.SyncTransforms();
            string directory = Path.GetFullPath("Logs/CameraProof");
            Directory.CreateDirectory(directory);

            using (var target = new RenderTargetScope(1280, 640))
            {
                for (int i = 0; i < 2; i++)
                {
                    bool third = i == 0;
                    rig.SetThirdPerson(third);
                    rig.Aim(visitor.transform.eulerAngles.y, 0f, .04f, true);
                    camera.aspect = 2f;
                    var capture = new UnityEngine.Rendering.Universal.UniversalRenderPipeline.SingleCameraRequest
                    {
                        destination = target.texture
                    };
                    if (!RenderPipeline.SupportsRenderRequest(camera, capture))
                        throw new InvalidOperationException("Current pipeline does not support render requests.");
                    // Give URP a frame to initialise its lighting and renderer state
                    // before recording each view in the batch editor.
                    RenderPipeline.SubmitRenderRequest(camera, capture);
                    RenderPipeline.SubmitRenderRequest(camera, capture);
                    target.Write(Path.Combine(directory, third ? "third-person.png" : "first-person.png"));
                    Debug.Log($"Archive proof exported for {(third ? "third" : "first")} person.");
                }
            }
        }

        private sealed class RenderTargetScope : IDisposable
        {
            public readonly RenderTexture texture;

            public RenderTargetScope(int width, int height)
            {
                texture = new RenderTexture(width, height, 24);
                texture.Create();
            }

            public void Write(string path)
            {
                var previous = RenderTexture.active;
                RenderTexture.active = texture;
                var pixels = new Texture2D(texture.width, texture.height, TextureFormat.RGB24, false);
                try
                {
                    pixels.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                    pixels.Apply();
                    File.WriteAllBytes(path, pixels.EncodeToPNG());
                }
                finally
                {
                    RenderTexture.active = previous;
                    UnityEngine.Object.DestroyImmediate(pixels);
                }
            }

            public void Dispose()
            {
                texture.Release();
                UnityEngine.Object.DestroyImmediate(texture);
            }
        }
    }
}
