using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace AntepMuseum.Editor
{
    internal static class ArchiveFurnishings
    {
        private const string Folder = "Assets/ArchiveStage/Materials/";
        private const string LayoutPath = ArchiveAssetImport.Folder + "/FurnishingLayout.json";

        [Serializable]
        private sealed class Layout
        {
            public Fixture[] cases;
            public Fixture[] frames;
        }

        [Serializable]
        private sealed class Fixture
        {
            public string name;
            public float[] center, across, front;
        }

        internal static void AddToScene(Transform archive, IDictionary<string, Material> materials,
            Func<float[], Vector3> convert)
        {
            var source = AssetDatabase.LoadAssetAtPath<TextAsset>(LayoutPath);
            if (!source)
                throw new InvalidOperationException("Prepare the archive furnishings before creating this scene.");
            var fittings = JsonUtility.FromJson<Layout>(source.text);
            if (fittings?.cases?.Length != 3 || fittings.frames?.Length != 22)
                throw new InvalidOperationException("The archive expects three cases and 22 document mounts.");
            var installs = new GameObject("Hand-finished archive furnishings").transform;
            installs.SetParent(archive, true);
            var walnut = MakeFinish("Oiled walnut", new Color(.235f, .122f, .063f), .42f, 0, .04f, "Walnut.jpg");
            var bronze = MakeFinish("Patinated bronze", new Color(.44f, .315f, .185f), .48f, .42f, .045f, "Metal.jpg");
            var steel = MakeFinish("Graphite steel", new Color(.105f, .124f, .118f), .52f, .35f, .065f, "Metal.jpg");
            var felt = MakeFinish("Archive felt", new Color(.23f, .27f, .24f), .1f, 0, .075f, "Felt.jpg");
            var rail = MakeFinish("Concealed warm light", new Color(.85f, .64f, .35f), .27f, 0, .9f);
            var seal = MakeFinish("Rubber glazing seal", new Color(.059f, .069f, .066f), .23f, 0, .06f);
            // Preserve the original glass panes and their colliders; lower the tint
            // slightly and let the new seals and edge caps show their construction.
            var glass = materials["Glass_Exhibit"];
            var glassShader = Shader.Find("Antep Museum/Archive Glass");
            if (!glassShader)
                throw new InvalidOperationException("The archive glass shader is missing.");
            glass.shader = glassShader;
            glass.SetColor("_BaseColor", new Color(.72f, .85f, .80f, .034f));
            EditorUtility.SetDirty(glass);

            var local = new List<Detail>(150);
            var sourceRenderers = archive.GetComponentsInChildren<MeshRenderer>();
            foreach (var fixture in fittings.cases)
            {
                var origin = convert(fixture.center);
                var heading = Quaternion.LookRotation(convert(fixture.front), Vector3.up);
                local.Clear();
                local.Add(new Detail(walnut, new Vector3(0, -.445f, 0),
                    new Vector3(1.22f, .77f, .68f), .027f));
                local.Add(new Detail(steel, new Vector3(0, -.857f, 0),
                    new Vector3(1.14f, .075f, .635f), .012f));
                local.Add(new Detail(walnut, Vector3.zero, new Vector3(2.06f, .14f, .859f), .014f));
                local.Add(new Detail(felt, new Vector3(0, .0835f, 0),
                    new Vector3(1.96f, .009f, .749f), .003f));
                local.Add(new Detail(bronze, new Vector3(0, -.79f, .332f),
                    new Vector3(1.12f, .009f, .014f), .0025f));
                foreach (float side in new[] { -1f, 1f })
                {
                    foreach (float x in new[] { -1.025f, 1.025f })
                    {
                        local.Add(new Detail(bronze,
                            new Vector3(x, .245f, side * .425f), new Vector3(.020f, .373f, .020f), .0035f));
                    }
                    local.Add(new Detail(seal, new Vector3(0, .425f, side * .422f),
                        new Vector3(2.064f, .021f, .024f), .004f));
                    local.Add(new Detail(bronze, new Vector3(0, .448f, side * .425f),
                        new Vector3(2.076f, .029f, .027f), .0045f));
                    local.Add(new Detail(bronze, new Vector3(side * 1.025f, .447f, 0),
                        new Vector3(.027f, .026f, .858f), .0045f));
                    local.Add(new Detail(rail, new Vector3(0, .406f, side * .393f),
                        new Vector3(1.99f, .007f, .012f), .0025f));
                }
                local.Add(new Detail(bronze, new Vector3(.40f, -.30f, .347f),
                    new Vector3(.14f, .068f, .016f), .010f));
                local.Add(new Detail(steel, new Vector3(.40f, -.30f, .358f),
                    new Vector3(.078f, .013f, .015f), .004f));
                string prefix = fixture.name.Replace("_Tray_Rim", "_");
                foreach (var renderer in sourceRenderers)
                {
                    if (renderer.name == prefix + "Pedestal" || renderer.name == prefix + "Tray_Rim" ||
                        renderer.name == prefix + "Interior" || renderer.name.StartsWith(prefix + "Top_Edge_", StringComparison.Ordinal) ||
                        renderer.name.StartsWith(prefix + "Long_Edge_", StringComparison.Ordinal))
                        renderer.enabled = false;
                }
                AddCombined("Display case " + fixture.name.Split('_')[3], installs, origin, heading, local);
            }

            local.Clear();
            foreach (var fixture in fittings.frames)
            {
                var heading = Quaternion.LookRotation(convert(fixture.front), Vector3.up);
                var center = convert(fixture.center);
                AddFrame(local, center, heading, bronze, steel);
            }
            AddCombined("Document mounts", installs, Vector3.zero, Quaternion.identity, local);
        }

        private static void AddFrame(List<Detail> details, Vector3 p, Quaternion yaw, Material bronze, Material steel)
        {
            const float halfW = .355f, halfH = .499f;
            foreach (float sign in new[] { -1f, 1f })
            {
                details.Add(new Detail(steel, p + yaw * new Vector3(0, sign * halfH, .013f),
                    new Vector3(halfW * 2, .026f, .057f), .006f, yaw));
                details.Add(new Detail(steel, p + yaw * new Vector3(sign * halfW, 0, .013f),
                    new Vector3(.026f, halfH * 2 + .026f, .057f), .006f, yaw));
                details.Add(new Detail(bronze, p + yaw * new Vector3(0, sign * (halfH - .017f), .029f),
                    new Vector3(halfW * 2 - .022f, .006f, .020f), .0025f, yaw));
            }
        }

        private static Material MakeFinish(string name, Color color, float gloss, float metallic, float emission,
            string textureName = null)
        {
            string fileName = Folder + name.Replace(' ', '_') + ".mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(fileName);
            if (!m)
            {
                m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name };
                AssetDatabase.CreateAsset(m, fileName);
            }
            m.SetColor("_BaseColor", color);
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", gloss);
            if (!string.IsNullOrEmpty(textureName))
            {
                var map = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Archive/" + textureName);
                if (!map)
                    throw new InvalidOperationException("Missing furnishing finish " + textureName);
                m.SetTexture("_BaseMap", map);
                m.SetTextureScale("_BaseMap", new Vector2(2.1f, 2.1f));
            }
            if (emission > 0)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", color * emission);
            }
            EditorUtility.SetDirty(m);
            return m;
        }

        private readonly struct Detail
        {
            public readonly Material material;
            public readonly Vector3 center, size;
            public readonly Quaternion rotation;
            public readonly float bevel;
            public Detail(Material material, Vector3 center, Vector3 size, float bevel, Quaternion? rotation = null)
            {
                this.material = material;
                this.center = center;
                this.size = size;
                this.bevel = bevel;
                this.rotation = rotation ?? Quaternion.identity;
            }
        }

        // Each display case and the complete wall use one mesh, with one
        // material pass per finish instead of one draw for every little part.
        private static void AddCombined(string name, Transform parent, Vector3 origin, Quaternion turn, List<Detail> details)
        {
            var positions = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var materialIndices = new List<Material>();
            var submeshes = new List<List<int>>();
            foreach (var d in details)
            {
                int submesh = materialIndices.IndexOf(d.material);
                if (submesh < 0)
                {
                    submesh = materialIndices.Count;
                    materialIndices.Add(d.material);
                    submeshes.Add(new List<int>());
                }
                EmitBeveledBox(d, positions, normals, uv, submeshes[submesh]);
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(positions);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uv);
            mesh.subMeshCount = submeshes.Count;
            for (int i = 0; i < submeshes.Count; i++)
                mesh.SetTriangles(submeshes[i], i);
            mesh.RecalculateBounds();
            const string path = "Assets/ArchiveStage/Fittings/";
            if (!AssetDatabase.IsValidFolder(path.TrimEnd('/')))
                AssetDatabase.CreateFolder("Assets/ArchiveStage", "Fittings");
            string asset = path + name.Replace(' ', '_') + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(asset);
            if (existing)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                mesh = existing;
            }
            else
                AssetDatabase.CreateAsset(mesh, asset);
            var obj = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            obj.transform.SetParent(parent, true);
            obj.transform.SetPositionAndRotation(origin, turn);
            obj.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = obj.GetComponent<MeshRenderer>();
            renderer.sharedMaterials = materialIndices.ToArray();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        private static void EmitBeveledBox(Detail d, List<Vector3> vertices, List<Vector3> normals,
            List<Vector2> uv, List<int> triangles)
        {
            var half = d.size * .5f;
            float radius = Mathf.Min(d.bevel, Mathf.Min(half.x, Mathf.Min(half.y, half.z)) * .67f);
            var core = half - Vector3.one * radius;
            var basis = new[] { Vector3.right, Vector3.up, Vector3.forward };

            float Component(Vector3 v, int axis) => v[axis];
            void Face(Vector3[] points, Vector3 normal)
            {
                int start = vertices.Count;
                Vector3 u = (points[1] - points[0]).normalized;
                Vector3 v = Vector3.Cross(normal, u);
                foreach (var point in points)
                {
                    vertices.Add(d.center + d.rotation * point);
                    normals.Add(d.rotation * normal);
                    uv.Add(new Vector2(Vector3.Dot(point, u), Vector3.Dot(point, v)));
                }
                // Unity treats clockwise triangles as front-facing.
                bool reverse = Vector3.Dot(Vector3.Cross(points[1] - points[0], points[2] - points[0]), normal) > 0;
                for (int i = 1; i < points.Length - 1; i++)
                {
                    triangles.Add(start);
                    triangles.Add(start + (reverse ? i + 1 : i));
                    triangles.Add(start + (reverse ? i : i + 1));
                }
            }

            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3, k = (i + 2) % 3;
                var u = basis[j] * Component(core, j);
                var v = basis[k] * Component(core, k);
                foreach (float sign in new[] { -1f, 1f })
                {
                    var n = basis[i] * sign;
                    var center = n * Component(half, i);
                    Face(new[] { center - u - v, center + u - v, center + u + v, center - u + v }, n);
                }
                foreach (float a in new[] { -1f, 1f })
                foreach (float b in new[] { -1f, 1f })
                {
                    var n1 = basis[j] * a;
                    var n2 = basis[k] * b;
                    var inset = n1 * Component(core, j) + n2 * Component(core, k);
                    var length = basis[i] * Component(core, i);
                    Face(new[] { inset - length + n1 * radius, inset + length + n1 * radius,
                        inset + length + n2 * radius, inset - length + n2 * radius }, (n1 + n2).normalized);
                }
            }
            foreach (float x in new[] { -1f, 1f })
            foreach (float y in new[] { -1f, 1f })
            foreach (float z in new[] { -1f, 1f })
            {
                var center = Vector3.Scale(core, new Vector3(x, y, z));
                Face(new[] { center + Vector3.right * (x * radius), center + Vector3.up * (y * radius),
                    center + Vector3.forward * (z * radius) }, new Vector3(x, y, z).normalized);
            }
        }
    }
}
