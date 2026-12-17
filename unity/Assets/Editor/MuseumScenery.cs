using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Set dressing added on top of the reconstructed halls at generation time:
    /// distant skyline, street and courtyard life, gallery atmosphere.
    /// Scene generation and the headless look review both call <see cref="Dress"/>.
    ///
    /// Everything is placed by rule, never by hand: a prop only appears where a
    /// ray finds the right kind of ground, a capsule finds room, and the walked
    /// route and the reviewed viewpoints stay clear. Geometry is merged into one
    /// mesh per material and saved under Assets/CampaignStage/Scenery.
    /// Run it after the hall's lighting and finishes are in place.
    /// </summary>
    internal static partial class MuseumScenery
    {
        private const string Folder = "Assets/CampaignStage/Scenery";
        private const string Container = "Scenery";
        private const string SurfaceShader = "Antep Museum/Surface";
        private const string Packs = "Assets/Art/SurfaceLibrary/";
        private const int Blocking = Physics.DefaultRaycastLayers;
        private const QueryTriggerInteraction NoTriggers = QueryTriggerInteraction.Ignore;

        // The distant city keeps this far from anything modelled, and is only built where the
        // walked route comes close enough to see it through the haze.
        private const float SkylineClearance = 42f, SkylineNearest = 125f, SkylineFurthest = 300f;
        // Width of one window bay and height of one storey on the skyline, and the texture's grid.
        private const float Bay = 3.2f, Storey = 3f;
        private const int FacadeCells = 8;
        // The far ground: size of one cell of the sheet, how many rays read each cell along one
        // side, how far the sheet lies under the modelled ground, and the rings that carry it
        // from the model's bounds out to the horizon.
        private const float GroundCell = 10f, GroundDrop = .12f;
        private const int GroundProbes = 5;
        private static readonly float[] GroundRings = { 60f, 200f, 480f };
        private const string Models = "Assets/Models/Campaign";

        [Serializable] private sealed class Layout { public Room[] rooms; }
        [Serializable] private sealed class Room { public int id; public View[] views; }
        [Serializable] private sealed class View { public string id, mode; public float[] position, target; }

        // Per hall: shaft brightness, dust brightness. Paintings stay almost clear; stone and cinema carry the most air.
        private static readonly (float shaft, float dust)[] Air =
        {
            (0, 0), (0, 0),
            (.018f, .45f),   // map hall
            (.026f, .60f),   // archive
            (.030f, .65f),   // kastel
            (.014f, .40f),   // paintings
            (.024f, .55f),   // dioramas
            (.020f, .50f),   // panorama
            (.028f, .60f)    // cinema
        };

        // Free-standing things that should sit in a soft shade where they meet the floor.
        private static readonly string[] Standing =
        {
            "Bench", "Planter", "Bin_", "Pedestal", "Plinth", "Column", "_Pier", "Black_Base", "wear_Base", "Carriage",
            "Kiosk_Stand", "Writing_Desk", "_Trunk", "Stone_Well", "Wagon_Wood", "Cart_Wood", "Treatment_Table", "Display_Block"
        };
        private static readonly string[] NotStanding = { "Light", "Glass", "NAV_", "Collar", "Soil", "Slats", "Leaves", "Handles", "Lid", "Cap" };
        // Roofs over open paving that carry no collider; a lamp must not stand up through one.
        private static readonly string[] Overhangs = { "Canopy", "Header", "Awning", "Soffit", "Eave" };

        private enum Land { None, Pavement, Road, Verge, Other }

        // How far posts and pads continue below the surface they stand on.
        private const float Footing = .1f;

        /// <summary>The footprint an object leaves on the floor, for its contact shade.</summary>
        private struct Footprint
        {
            public Vector3 centre;      // on the floor
            public float halfX, halfZ;  // along the footprint's own axes
            public float yaw;           // degrees
            public float strength;
        }

        private struct Spot { public Vector3 point, facing, along, seenFrom; }

        /// <summary>What the placement rules need to know about the hall and its walked path.</summary>
        private sealed class Site
        {
            public int room;
            public Transform root, scenery;
            public Bounds bounds;
            public MuseumRoute route;
            public View[] views = Array.Empty<View>();
            public Random dice;
            public readonly List<Bounds> overhangs = new();
            // The other halls as they stand in the shared world. They are separate scenes, so
            // nothing of them can be seen or hit while this hall is dressed.
            public readonly List<Bounds> neighbours = new();
            public bool Outside => room <= 1;
        }

        /// <summary>Adds scenery to one generated hall (0 station … 8 cinema). Safe to run repeatedly.</summary>
        public static void Dress(Transform root, int room)
        {
            if (!root) return;
            var previous = root.Find(Container);
            if (previous) Object.DestroyImmediate(previous.gameObject);
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/CampaignStage", "Scenery");

            var scenery = new GameObject(Container).transform;
            scenery.SetParent(root, false);
            scenery.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            Vector3 scale = root.lossyScale;
            scenery.localScale = new Vector3(1f / Mathf.Max(scale.x, 1e-4f), 1f / Mathf.Max(scale.y, 1e-4f), 1f / Mathf.Max(scale.z, 1e-4f));
            Physics.SyncTransforms();

            var site = Survey(root, scenery, room);
            var grounded = new List<Footprint>();
            int far = 0, street = 0;
            if (room == 0) far = FarGround(site) + Skyline(site);
            if (room == 0) street = StreetLife(site, grounded);
            if (room == 1) street = CourtyardLamps(site, grounded);
            if (room >= 2) Atmosphere(site);
            int shade = ContactShade(site, grounded);

            EditorUtility.SetDirty(root.gameObject);
            AssetDatabase.SaveAssets();
            Debug.Log($"Museum scenery {room}: {far + street + shade} triangles added (distant city {far}, street life {street}, contact shade {shade}).");
        }

        private static Site Survey(Transform root, Transform scenery, int room)
        {
            var site = new Site { room = room, root = root, scenery = scenery, dice = new Random(9100 + room * 37) };
            bool first = true;
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.enabled) continue;
                if (first) { site.bounds = renderer.bounds; first = false; }
                else site.bounds.Encapsulate(renderer.bounds);
                foreach (var word in Overhangs)
                    if (renderer.name.IndexOf(word, StringComparison.Ordinal) >= 0) { site.overhangs.Add(renderer.bounds); break; }
            }
            if (File.Exists(Models + "/Route.json"))
            {
                site.route = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText(Models + "/Route.json"));
                if (site.route?.samples != null) site.route.Prepare(); else site.route = null;
            }
            if (File.Exists(Models + "/Layout.json"))
            {
                var layout = JsonUtility.FromJson<Layout>(File.ReadAllText(Models + "/Layout.json"));
                if (layout?.rooms != null)
                    foreach (var entry in layout.rooms)
                    {
                        if (entry.id == room && entry.views != null) site.views = entry.views;
                        // Only the street scene builds far beyond its own paving and needs to know the rest.
                        if (room == 0 && entry.id != room && ModelBounds(entry.id, out Bounds other)) site.neighbours.Add(other);
                    }
            }
            return site;
        }

        /// <summary>
        /// Where another hall's model stands in the shared world, read from its source asset:
        /// every hall is generated at the position it was modelled in.
        /// </summary>
        private static bool ModelBounds(int room, out Bounds bounds)
        {
            bounds = default;
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"{Models}/Room{room:00}.glb");
            if (!model) return false;
            bool any = false;
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!filter.sharedMesh) continue;
                var box = filter.sharedMesh.bounds;
                var pose = filter.transform.localToWorldMatrix;
                for (int corner = 0; corner < 8; corner++)
                {
                    Vector3 point = pose.MultiplyPoint3x4(box.center + Vector3.Scale(box.extents,
                        new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1)));
                    if (any) bounds.Encapsulate(point); else { bounds = new Bounds(point, Vector3.zero); any = true; }
                }
            }
            return any;
        }

        // ───────────────────────────── Outside: the world beyond the model ─────────────────────────────

        /// <summary>
        /// The ground beyond the modelled streets. The model ends in a ragged outline
        /// well inside its own bounds, so the sheet is laid cell by cell: wherever no
        /// modelled surface is found from the open edge inwards, and on in widening
        /// rings to the horizon. It wears the hall's own ground finish and lies just
        /// under street level, so the two read as one surface.
        /// It stays out of anything that reaches below street level (the canal) and
        /// out of the other halls, whose lower floors lie under the street.
        /// </summary>
        private static int FarGround(Site site)
        {
            float level = GroundLevel(site, out Material ground);
            if (!ground)
                ground = Finish("Far ground", "earth", new Color(.54f, .54f, .49f), 2.4f, .35f, .30f, 1.3f, .08f, .08f, 0f);
            var b = site.bounds;
            float y = level - GroundDrop;
            int nx = Mathf.Max(1, Mathf.CeilToInt(b.size.x / GroundCell)), nz = Mathf.Max(1, Mathf.CeilToInt(b.size.z / GroundCell));

            // How much of each cell is open: no walkable or built surface above the sheet.
            const int all = GroundProbes * GroundProbes;
            var open = new int[nx, nz];
            float top = b.max.y + 1f;
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            for (int u = 0; u < GroundProbes; u++)
            for (int v = 0; v < GroundProbes; v++)
            {
                var from = new Vector3(b.min.x + (i + (u + .5f) / GroundProbes) * GroundCell, top, b.min.z + (j + (v + .5f) / GroundProbes) * GroundCell);
                if (!Physics.Raycast(from, Vector3.down, top - y, Blocking, NoTriggers)) open[i, j]++;
            }

            var reserved = new bool[nx, nz];
            void Reserve(Bounds area, float margin)
            {
                int i0 = Mathf.Max(0, Mathf.FloorToInt((area.min.x - margin - b.min.x) / GroundCell)), i1 = Mathf.Min(nx - 1, Mathf.FloorToInt((area.max.x + margin - b.min.x) / GroundCell));
                int j0 = Mathf.Max(0, Mathf.FloorToInt((area.min.z - margin - b.min.z) / GroundCell)), j1 = Mathf.Min(nz - 1, Mathf.FloorToInt((area.max.z + margin - b.min.z) / GroundCell));
                for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++) reserved[i, j] = true;
            }
            foreach (var renderer in site.root.GetComponentsInChildren<MeshRenderer>(false))
                if (renderer.enabled && !renderer.transform.IsChildOf(site.scenery) && renderer.bounds.min.y < y - .3f) Reserve(renderer.bounds, 1f);
            foreach (var hall in site.neighbours) Reserve(hall, 3f);

            // Flood inwards from the bounds through fully open cells. Courtyards and other
            // holes enclosed by the model are never reached, so they stay as modelled.
            var laid = new bool[nx, nz];
            var frontier = new Queue<(int i, int j)>();
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                bool edge = i == 0 || j == 0 || i == nx - 1 || j == nz - 1;
                if (!edge || reserved[i, j] || open[i, j] == 0) continue;
                laid[i, j] = true; frontier.Enqueue((i, j));
            }
            int[] di = { 1, -1, 0, 0 }, dj = { 0, 0, 1, -1 };
            while (frontier.Count > 0)
            {
                var (ci, cj) = frontier.Dequeue();
                for (int k = 0; k < 4; k++)
                {
                    int i = ci + di[k], j = cj + dj[k];
                    if (i < 0 || j < 0 || i >= nx || j >= nz || laid[i, j] || reserved[i, j] || open[i, j] < all) continue;
                    laid[i, j] = true; frontier.Enqueue((i, j));
                }
            }
            // The half-covered cells along the outline close the gap; the sheet runs on under the model's edge there.
            var rim = new List<(int i, int j)>();
            for (int i = 0; i < nx; i++)
            for (int j = 0; j < nz; j++)
            {
                if (laid[i, j] || reserved[i, j] || open[i, j] == 0) continue;
                bool beside = false;
                for (int p = Mathf.Max(0, i - 1); p <= Mathf.Min(nx - 1, i + 1) && !beside; p++)
                for (int q = Mathf.Max(0, j - 1); q <= Mathf.Min(nz - 1, j + 1) && !beside; q++) beside = laid[p, q];
                if (beside) rim.Add((i, j));
            }
            foreach (var (i, j) in rim) laid[i, j] = true;

            // One lattice for the cells and the rings around them: every vertex is shared, so no seam can open.
            int rings = GroundRings.Length;
            float[] Lines(float from, int cells)
            {
                var lines = new float[cells + 1 + 2 * rings];
                for (int k = 0; k <= cells; k++) lines[rings + k] = from + k * GroundCell;
                for (int k = 0; k < rings; k++)
                {
                    lines[rings - 1 - k] = from - GroundRings[k];
                    lines[rings + cells + 1 + k] = from + cells * GroundCell + GroundRings[k];
                }
                return lines;
            }
            float[] xs = Lines(b.min.x, nx), zs = Lines(b.min.z, nz);
            var shape = new Shape();
            var corners = new Dictionary<int, int>();
            int Corner(int p, int q)
            {
                int key = q * xs.Length + p;
                if (corners.TryGetValue(key, out int at)) return at;
                at = shape.points.Count;
                shape.points.Add(new Vector3(xs[p], y, zs[q]));
                shape.normals.Add(Vector3.up); shape.colours.Add(Color.white); shape.uv.Add(Vector2.zero);
                corners.Add(key, at);
                return at;
            }
            for (int p = 0; p < xs.Length - 1; p++)
            for (int q = 0; q < zs.Length - 1; q++)
            {
                int i = p - rings, j = q - rings;
                bool inside = i >= 0 && j >= 0 && i < nx && j < nz;
                if (inside && !laid[i, j]) continue;
                int a = Corner(p, q), c = Corner(p + 1, q + 1);
                shape.triangles.Add(a); shape.triangles.Add(Corner(p, q + 1)); shape.triangles.Add(c);
                shape.triangles.Add(a); shape.triangles.Add(c); shape.triangles.Add(Corner(p + 1, q));
            }
            Piece(site.scenery, "Far ground", Store(shape, "Hall00 far ground"), ground, false, true);
            return shape.Triangles;
        }

        /// <summary>Height of the open ground the streets are laid on, and the material it wears.</summary>
        private static float GroundLevel(Site site, out Material ground)
        {
            ground = null;
            float level = float.NegativeInfinity;
            foreach (var renderer in site.root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.enabled || !Named(renderer.transform, "Outdoor_Ground")) continue;
                level = Mathf.Max(level, renderer.bounds.max.y);
                if (!ground) ground = renderer.sharedMaterial;
            }
            return float.IsNegativeInfinity(level) ? site.bounds.min.y : level;
        }

        /// <summary>
        /// The city beyond the modelled streets: two staggered rows of apartment
        /// blocks, a few mosques with slender minarets, and the citadel mound to the
        /// south. Pieces stand well clear of the model and only where the walked
        /// route passes close enough for them to be seen.
        /// </summary>
        private static int Skyline(Site site)
        {
            // Every piece is footed a little way into the far ground, never on top of it.
            float ground = GroundLevel(site, out _) - GroundDrop - .3f;
            var path = RouteOutside(site);
            var hall = site.bounds;
            var shape = new Shape();
            var dice = site.dice;

            // The citadel sits south of the station, where the opening view looks.
            Vector3 station = hall.center;
            foreach (var view in site.views)
                if (view.id == "station" && view.position != null) station = MuseumRoute.Convert(view.position);
            const float moundRadius = 58f;
            var mound = new Vector3(Mathf.Clamp(station.x - 40f, hall.min.x + moundRadius, hall.max.x - moundRadius), ground,
                hall.max.z + SkylineClearance + moundRadius);
            bool citadel = Nearest(path, mound) - moundRadius < SkylineFurthest;
            if (citadel) Citadel(shape, mound, moundRadius);

            var mosques = new List<(Vector3 centre, Vector3 outward, float seen)>();
            int blocks = 0;
            for (int row = 0; row < 2; row++)
            {
                float t = (float)dice.NextDouble() * .01f;
                int slot = 0;
                while (t < 1f)
                {
                    float width = Range(dice, 24f, 46f), depth = Range(dice, 14f, 22f);
                    bool tower = dice.NextDouble() < .25;
                    if (tower) { width = Range(dice, 17f, 23f); depth = width * Range(dice, .85f, 1.1f); }
                    float radius = .5f * Mathf.Sqrt(width * width + depth * depth);
                    float grow = SkylineClearance + radius + (row == 0 ? Range(dice, 0f, 10f) : Range(dice, 58f, 84f));
                    Vector3 centre = Perimeter(hall, grow, t, out Vector3 outward, out float length);
                    centre.y = ground;
                    t += (width + Range(dice, 7f, 26f)) / length;
                    slot++;

                    float seen = Nearest(path, centre);
                    if (seen < SkylineNearest || seen > SkylineFurthest) continue;
                    if (citadel && Flat(centre - mound).magnitude < moundRadius + radius + 14f) continue;
                    // Every sixth place in the front row is kept for a mosque, as long as few stand already.
                    if (row == 0 && slot % 6 == 2 && mosques.Count < 4) { mosques.Add((centre, outward, seen)); continue; }

                    float yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg + Range(dice, -11f, 11f);
                    int floors = row == 0 ? dice.Next(5, 10) : dice.Next(8, 15);
                    if (tower) floors += 3;
                    float haze = Mathf.InverseLerp(SkylineNearest, SkylineFurthest, seen) * .30f + row * .08f;
                    Block(shape, dice, centre, width, depth, floors, yaw, haze, !tower && dice.NextDouble() < .3);
                    blocks++;
                }
            }
            foreach (var place in mosques)
                Mosque(shape, dice, place.centre, place.outward, Mathf.InverseLerp(SkylineNearest, SkylineFurthest, place.seen) * .25f);
            if (shape.Triangles == 0) return 0;

            var shader = Shader.Find("Antep Museum/Scenery/Skyline");
            if (!shader) throw new InvalidOperationException("Museum scenery shaders are missing.");
            var material = Asset<Material>("Skyline.mat", () => new Material(shader));
            material.shader = shader;
            material.SetTexture("_Facade", FacadeTexture());
            material.SetFloat("_Haze", .32f);
            material.SetFloat("_HazeHeight", 26f);
            material.SetFloat("_GroundLevel", ground);
            material.SetFloat("_Glint", .28f);
            EditorUtility.SetDirty(material);
            Piece(site.scenery, "Skyline", Store(shape, "Hall00 skyline"), material, false, false);
            Debug.Log($"Museum scenery 0: skyline of {blocks} blocks, {mosques.Count} mosques{(citadel ? " and the citadel" : "")}.");
            return shape.Triangles;
        }

        /// <summary>One apartment block: a windowed body with a parapet, a stair core on the roof and sometimes a lower wing.</summary>
        private static void Block(Shape shape, Random dice, Vector3 foot, float width, float depth, int floors, float yaw, float haze, bool wing)
        {
            Color[] walls =
            {
                new(.80f, .76f, .66f), new(.74f, .70f, .60f), new(.86f, .83f, .76f), new(.70f, .66f, .58f),
                new(.82f, .72f, .56f), new(.80f, .70f, .64f), new(.82f, .84f, .84f), new(.66f, .68f, .66f)
            };
            var air = new Color(.80f, .85f, .90f);
            Color wall = Color.Lerp(walls[dice.Next(walls.Length)], air, haze);
            Color roof = Color.Lerp(dice.NextDouble() < .3 ? new Color(.56f, .37f, .28f) : new Color(.55f, .54f, .51f), air, haze);
            float height = floors * Storey + 1f;
            var turn = Quaternion.Euler(0, yaw, 0);
            Vector2 window = new Vector2(dice.Next(FacadeCells), dice.Next(FacadeCells)) / FacadeCells;

            shape.Facade(foot + Vector3.up * (height * .5f), new Vector3(width * .5f, height * .5f, depth * .5f), yaw, wall, roof, window);
            // Stair and lift core breaking the roof line.
            float core = Range(dice, 4f, 6.5f);
            Vector3 coreAt = foot + turn * new Vector3(Range(dice, -.3f, .3f) * width, 0, Range(dice, -.2f, .2f) * depth) + Vector3.up * (height + 1.4f);
            shape.Box(coreAt, new Vector3(core * .5f, 1.4f, core * .4f), yaw, Plain(Color.Lerp(wall, roof, .5f)), Plain(roof), false);
            if (!wing) return;
            int lower = Mathf.Max(3, floors - dice.Next(2, 5));
            float wingWidth = width * Range(dice, .35f, .5f), wingHeight = lower * Storey + 1f;
            float side = dice.NextDouble() < .5 ? -1f : 1f;
            Vector3 wingAt = foot + turn * new Vector3(side * (width * .5f + wingWidth * .5f - .4f), 0, depth * .12f) + Vector3.up * (wingHeight * .5f);
            shape.Facade(wingAt, new Vector3(wingWidth * .5f, wingHeight * .5f, depth * .44f), yaw, wall, roof, window);
        }

        /// <summary>A neighbourhood mosque: prayer hall, lead dome and one or two pencil minarets.</summary>
        private static void Mosque(Shape shape, Random dice, Vector3 foot, Vector3 outward, float haze)
        {
            var air = new Color(.80f, .85f, .90f);
            Color stone = Plain(Color.Lerp(new Color(.80f, .75f, .64f), air, haze));
            Color lead = Plain(Color.Lerp(new Color(.47f, .51f, .55f), air, haze));
            float yaw = Mathf.Atan2(outward.x, outward.z) * Mathf.Rad2Deg + Range(dice, -20f, 20f);
            var turn = Quaternion.Euler(0, yaw, 0);
            const float half = 9.5f, wall = 10f, dome = 7.6f;
            shape.Box(foot + Vector3.up * (wall * .5f), new Vector3(half, wall * .5f, half), yaw, stone, stone, false);
            shape.Frustum(foot, dome + .5f, wall, dome + .2f, wall + 2.4f, 12, stone, true, false);
            const int rings = 4;
            for (int i = 0; i < rings; i++)
            {
                float a0 = i * Mathf.PI * .5f / rings, a1 = (i + 1) * Mathf.PI * .5f / rings;
                shape.Frustum(foot, dome * Mathf.Cos(a0), wall + 2.4f + dome * Mathf.Sin(a0), dome * Mathf.Cos(a1), wall + 2.4f + dome * Mathf.Sin(a1), 12, lead, true, false);
            }
            int minarets = dice.NextDouble() < .45 ? 2 : 1;
            for (int i = 0; i < minarets; i++)
            {
                float height = Range(dice, 38f, 50f);
                Vector3 at = foot + turn * new Vector3((i == 0 ? 1 : -1) * (half + 1.2f), 0, -half + 1f);
                shape.Frustum(at, 1.9f, 0, 1.45f, 4f, 8, stone, true, false);
                shape.Frustum(at, 1.25f, 4f, 1.10f, height * .62f, 8, stone, true, false);
                shape.Frustum(at, 1.10f, height * .62f, 2.0f, height * .62f + .9f, 8, stone, true, false);   // balcony corbel
                shape.Frustum(at, 2.0f, height * .62f + .9f, 2.0f, height * .62f + 1.9f, 8, stone, true, true);
                shape.Frustum(at, .95f, height * .62f + 1.9f, .85f, height * .84f, 8, stone, true, false);
                shape.Frustum(at, 1.05f, height * .84f, 0.02f, height, 8, lead, true, false);                // spire
            }
        }

        /// <summary>The castle hill: an earth mound ringed by a pale wall with squat towers.</summary>
        private static void Citadel(Shape shape, Vector3 foot, float radius)
        {
            Color slopeLow = Plain(new Color(.46f, .45f, .33f)), slopeHigh = Plain(new Color(.56f, .50f, .38f));
            Color wall = Plain(new Color(.78f, .72f, .60f)), walk = Plain(new Color(.60f, .56f, .47f));
            const float hill = 22f, rampart = 8f;
            float crown = radius * .70f;
            shape.Frustum(foot, radius, 0, radius * .86f, hill * .45f, 24, slopeLow, true, false);
            shape.Frustum(foot, radius * .86f, hill * .45f, crown + 1.5f, hill, 24, slopeHigh, true, false);
            shape.Frustum(foot, crown, hill - .5f, crown - .6f, hill + rampart, 24, wall, true, false);
            shape.Frustum(foot, crown - .6f, hill + rampart, crown - 3f, hill + rampart, 24, walk, true, true);
            const int towers = 12;
            for (int i = 0; i < towers; i++)
            {
                float angle = (i + .5f) * Mathf.PI * 2f / towers;
                Vector3 at = foot + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (crown + .8f);
                shape.Frustum(at, 4.2f, hill - 3f, 3.6f, hill + rampart + 3.2f, 6, wall, true, true);
            }
        }

        /// <summary>
        /// A small tiling window grid: one cell is one bay of one storey. Tone lives
        /// in RGB (white wall, darker glass, curtains and balcony lines); alpha marks
        /// glass so it can pick up the sky.
        /// </summary>
        private static Texture2D FacadeTexture()
        {
            const int cell = 32, size = cell * FacadeCells;
            string path = Folder + "/Skyline facade.asset";
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            if (!texture)
            {
                texture = new Texture2D(size, size, TextureFormat.RGBA32, true, false);
                AssetDatabase.CreateAsset(texture, path);
            }
            else if (texture.width != size || texture.height != size || texture.format != TextureFormat.RGBA32)
                texture.Reinitialize(size, size, TextureFormat.RGBA32, true);
            var dice = new Random(1921);
            var pixels = new Color32[size * size];
            for (int row = 0; row < FacadeCells; row++)
            for (int column = 0; column < FacadeCells; column++)
            {
                // Glass tone varies; some windows show a pale curtain, some bays carry a balcony.
                int tone = 58 + dice.Next(40);
                bool curtain = dice.NextDouble() < .22, balcony = dice.NextDouble() < .35, shut = dice.NextDouble() < .08;
                var glass = shut ? new Color32(196, 190, 178, 0)
                    : curtain ? new Color32(168, 164, 150, 120)
                    : new Color32((byte)tone, (byte)(tone + 14), (byte)(tone + 28), 255);
                int left = 6 + dice.Next(3), right = 25 - dice.Next(3);
                for (int y = 0; y < cell; y++)
                for (int x = 0; x < cell; x++)
                {
                    var c = new Color32(238, 238, 238, 0);
                    if (y < 2) c = new Color32(205, 205, 205, 0);                                   // floor slab
                    else if (balcony && y >= 2 && y < 10 && x >= 3 && x < 29) c = new Color32(214, 214, 214, 0);
                    if (y >= 11 && y < 27 && x >= left && x < right)
                    {
                        c = glass;
                        if (x == left || x == right - 1 || y == 11 || y == 26 || x == (left + right) / 2) c = new Color32(150, 150, 150, 0);
                    }
                    pixels[(row * cell + y) * size + column * cell + x] = c;
                }
            }
            texture.SetPixels32(pixels);
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            texture.name = "Skyline facade";
            texture.Apply(true, false);
            EditorUtility.SetDirty(texture);
            return texture;
        }

        // ───────────────────────────── Outside: street life ─────────────────────────────

        /// <summary>The merged meshes of everything placed along the streets, one per material.</summary>
        private sealed class Furniture
        {
            public readonly Shape steel = new(), timber = new(), stone = new(), hedge = new(), glow = new();
            public readonly List<Vector3> lamps = new(), seats = new(), posts = new();
            public Transform solids;
            public int Triangles => steel.Triangles + timber.Triangles + stone.Triangles + hedge.Triangles + glow.Triangles;
        }

        /// <summary>
        /// Lamp posts along the kerbs, bollards where the route crosses a road, and
        /// benches with planters on the verge behind the pavement, all found by
        /// reading the ground to both sides of the walked route.
        /// </summary>
        private static int StreetLife(Site site, List<Footprint> grounded)
        {
            if (site.route?.samples == null) return 0;
            var kerbs = new List<Spot>();
            var verges = new List<Spot>();
            var crossings = new List<Spot>();
            var samples = site.route.samples;
            float eye = site.route.eyeHeight;
            Vector3 last = Vector3.zero; bool started = false;
            Land before = Land.None;

            for (int i = 0; i < samples.Length; i++)
            {
                if (samples[i].room != site.room) continue;
                Vector3 at = samples[i].Eye;
                if (started && Flat(at - last).magnitude < 3f) continue;
                Vector3 ahead = Flat(samples[Mathf.Min(i + 10, samples.Length - 1)].Eye - samples[Mathf.Max(i - 10, 0)].Eye);
                if (ahead.magnitude < .3f) continue;
                ahead.Normalize();
                float floor = at.y - eye;
                Land here = Read(at, floor, out var under);
                // Inside the tram there is no street to read.
                if (here == Land.None || (under.collider && Beneath(under.collider.transform, "PT8 Tram"))) { before = Land.None; continue; }
                last = at; started = true;
                Vector3 chest = new Vector3(at.x, floor + 1f, at.z);

                bool leaving = before == Land.Pavement && here == Land.Road, arriving = before == Land.Road && here == Land.Pavement;
                if (leaving || arriving) crossings.Add(new Spot { point = new Vector3(at.x, floor, at.z), facing = leaving ? -ahead : ahead, along = ahead, seenFrom = chest });
                before = here;

                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 lateral = Vector3.Cross(Vector3.up, ahead) * side;
                    Land previous = here;
                    for (float reach = .35f; reach <= 15f; reach += .35f)
                    {
                        Vector3 probe = at + lateral * reach;
                        Land land = Read(probe, floor, out _);
                        if (land != previous)
                        {
                            Vector3 edge = new Vector3(probe.x, floor, probe.z);
                            if (previous == Land.Pavement && land == Land.Road) kerbs.Add(new Spot { point = edge - lateral * .85f, facing = lateral, along = ahead, seenFrom = chest });
                            if (previous == Land.Road && land == Land.Pavement) kerbs.Add(new Spot { point = edge + lateral * .50f, facing = -lateral, along = ahead, seenFrom = chest });
                            if (previous == Land.Pavement && land == Land.Verge) verges.Add(new Spot { point = edge + lateral * .85f, facing = -lateral, along = ahead, seenFrom = chest });
                            if (previous == Land.Verge && land == Land.Pavement) verges.Add(new Spot { point = edge - lateral * 1.2f, facing = lateral, along = ahead, seenFrom = chest });
                        }
                        previous = land;
                    }
                }
            }

            var set = new Furniture { solids = new GameObject("Street solids").transform };
            set.solids.SetParent(site.scenery, false);

            foreach (var spot in kerbs)
            {
                if (set.lamps.Count >= 16) break;
                if (!Settle(spot.point, Land.Pavement, out Vector3 foot)) continue;
                if (!Apart(foot, set.lamps, 21f) || !OffRoute(site, foot, 2f) || !OffViews(site, foot, 1.5f)) continue;
                if (!Space(foot, .3f, 3f) || !OpenSky(foot, 8f) || UnderTrees(foot, 3.2f) || Hidden(spot.seenFrom, foot)) continue;
                if (Elsewhere(site, foot, 1f)) continue;
                StreetLamp(set, foot, spot.facing, grounded);
            }

            foreach (var spot in crossings)
            {
                if (set.posts.Count >= 30) break;
                if (!Apart(spot.point, set.posts, 12f)) continue;
                // Find the kerb itself: the last pavement before the road, walking the way the route goes.
                Vector3 kerb = spot.point; bool found = false;
                for (float step = -3f; step <= 3f; step += .2f)
                {
                    Vector3 probe = spot.point - spot.facing * step;
                    if (Read(probe, spot.point.y, out _) == Land.Road) { found = true; break; }
                    kerb = probe;
                }
                if (!found) continue;
                Vector3 across = Vector3.Cross(Vector3.up, spot.facing);
                var row = new List<Vector3>();
                for (int side = -1; side <= 1; side += 2)
                for (int n = 0; n < 3; n++)
                {
                    Vector3 place = kerb + spot.facing * .45f + across * (side * (1.7f + 1.35f * n));
                    if (!Settle(place, Land.Pavement, out Vector3 foot)) continue;
                    if (Read(foot - spot.facing * 1.1f, foot.y, out _) != Land.Road) continue;
                    if (!OffRoute(site, foot, 1.4f) || !Apart(foot, set.lamps, 1.2f) || !Space(foot, .14f, .9f)) continue;
                    if (Elsewhere(site, foot, .5f)) continue;
                    row.Add(foot);
                }
                if (row.Count < 2) continue;
                foreach (var foot in row) Bollard(set, foot, grounded);
            }

            foreach (var spot in verges)
            {
                if (set.seats.Count >= 6) break;
                if (!Apart(spot.point, set.seats, 32f) || !Apart(spot.point, set.lamps, 4f) || !Apart(spot.point, set.posts, 3f)) continue;
                if (Hidden(spot.seenFrom, spot.point) || Elsewhere(site, spot.point, 3.5f)) continue;
                SeatingPocket(site, set, spot, grounded);
            }

            Physics.SyncTransforms();
            Furnish(site, set);
            Debug.Log($"Museum scenery {site.room}: {set.lamps.Count} lamp posts, {set.posts.Count} bollards, {set.seats.Count} benches.");
            return set.Triangles;
        }

        /// <summary>
        /// Pedestrian lanterns for the museum's own ground: a pair flanking the
        /// entrance axis on the forecourt, then a few spread evenly round the edge of
        /// the courtyard. A courtyard lantern stands on open paving a stride or two
        /// off a wall, with walking room on every side so no shop front or door is
        /// blocked, clear of tree crowns and canopies, off the route and the reviewed
        /// views, and where a walker on the route can actually see it.
        /// </summary>
        private static int CourtyardLamps(Site site, List<Footprint> grounded)
        {
            var set = new Furniture { solids = new GameObject("Street solids").transform };
            set.solids.SetParent(site.scenery, false);
            var b = site.bounds;
            const float lanternHeight = 4.2f;

            // The arrival view looks straight down the entrance axis: one lantern to each side of it.
            foreach (var view in site.views)
            {
                if (view.id != "arrival" || view.position == null || view.target == null) continue;
                Vector3 eye = MuseumRoute.Convert(view.position), axis = Flat(MuseumRoute.Convert(view.target) - eye);
                if (axis.sqrMagnitude < .01f) continue;
                axis.Normalize();
                Vector3 across = Vector3.Cross(Vector3.up, axis);
                for (int side = -1; side <= 1; side += 2)
                {
                    // Place the left (+X, side==-1 since across=Cross(up,-Z)=-X -> -1*across=+X) lantern
                    // clear of the PANORAMA 25 ARALIK facade signage while framing the entrance symmetrically.
                    float[] asides = side < 0
                        ? new[] { 8.3f, 8.6f, 7.9f, 8.8f }
                        : new[] { 5.8f, 6.2f, 5.5f, 6.6f };
                    bool placed = false;
                    foreach (float forward in new[] { 2.4f, 3f, 1.8f, 1.2f })
                    {
                        foreach (float aside in asides)
                        {
                            Vector3 probe = eye + axis * forward + across * (side * aside);
                            if (!Physics.Raycast(new Vector3(probe.x, b.max.y + 2f, probe.z), Vector3.down, out var ground, b.size.y + 6f, Blocking, NoTriggers)) continue;
                            if (ground.normal.y < .97f || !Named(ground.collider.transform, "NAV_Arrival") || Named(ground.collider.transform, "NAV_Arrival_Step")) continue;
                            if (!Space(ground.point, .45f, 3f) || Sheltered(site, ground.point, lanternHeight) || UnderTrees(ground.point, 3.2f)) continue;
                            if (!OffRoute(site, ground.point, 2.6f) || !OffViews(site, ground.point, 2f)) continue;
                            Lantern(set, ground.point, grounded);
                            placed = true; break;
                        }
                        if (placed) break;
                    }
                }
            }

            // Every place in the courtyard a lantern could stand.
            Vector3[] around =
            {
                Vector3.forward, Vector3.back, Vector3.left, Vector3.right,
                new Vector3(.707f, 0, .707f), new Vector3(-.707f, 0, .707f), new Vector3(.707f, 0, -.707f), new Vector3(-.707f, 0, -.707f)
            };
            var places = new List<Vector3>();
            for (float x = Mathf.Ceil(b.min.x); x <= b.max.x; x += 1f)
            for (float z = Mathf.Ceil(b.min.z); z <= b.max.z; z += 1f)
            {
                // The first thing under the open sky must be the courtyard paving itself.
                if (!Physics.Raycast(new Vector3(x, b.max.y + 2f, z), Vector3.down, out var hit, b.size.y + 6f, Blocking, NoTriggers)) continue;
                if (hit.normal.y < .97f || !Named(hit.collider.transform, "NAV_Court")) continue;
                Vector3 foot = hit.point;
                // Room to walk all the way round it, so it never narrows a doorway.
                if (!Space(foot, 1.1f, 3f) || Sheltered(site, foot, lanternHeight) || UnderTrees(foot, 3.2f)) continue;
                bool wall = false;
                foreach (var way in around)
                {
                    if (!Physics.Raycast(foot + Vector3.up, way, out var side, 2.6f, Blocking, NoTriggers)) continue;
                    var seen = side.collider.GetComponent<MeshRenderer>();
                    if (seen && seen.enabled && seen.bounds.size.y >= 2f) { wall = true; break; }
                }
                if (!wall || !OffRoute(site, foot, 2.6f) || !OffViews(site, foot, 2f) || !SeenFromRoute(site, foot, 32f)) continue;
                places.Add(foot);
            }
            // Take the place furthest from every lantern already standing, until they would crowd.
            while (set.lamps.Count < 8)
            {
                int best = -1; float widest = 9.5f;
                for (int i = 0; i < places.Count; i++)
                {
                    float gap = float.MaxValue;
                    foreach (var lamp in set.lamps) gap = Mathf.Min(gap, Flat(lamp - places[i]).magnitude);
                    if (gap > widest) { widest = gap; best = i; }
                }
                if (best < 0) break;
                Lantern(set, places[best], grounded);
                places.RemoveAt(best);
            }
            Physics.SyncTransforms();
            Furnish(site, set);
            Debug.Log($"Museum scenery {site.room}: {set.lamps.Count} courtyard lanterns.");
            return set.Triangles;
        }

        /// <summary>Turns the collected furniture into renderers, one mesh per material.</summary>
        private static void Furnish(Site site, Furniture set)
        {
            string tag = $"Hall{site.room:00} street ";
            if (set.steel.Triangles > 0)
                Piece(site.scenery, "Street metalwork", Store(set.steel, tag + "metalwork"),
                    Finish("Street metalwork", "steel", new Color(.10f, .11f, .12f), .6f, .10f, .08f, .35f, .46f, .25f, .35f), true, true);
            if (set.timber.Triangles > 0)
                Piece(site.scenery, "Street timber", Store(set.timber, tag + "timber"),
                    Finish("Street timber", "walnut", new Color(.30f, .22f, .14f), .9f, .30f, .12f, .60f, .40f, .25f, 0f), true, true);
            if (set.stone.Triangles > 0)
                Piece(site.scenery, "Street stone", Store(set.stone, tag + "stone"),
                    Finish("Street stone", "paver", new Color(.58f, .57f, .53f), 1.2f, .22f, .18f, .90f, .22f, .15f, 0f), true, true);
            if (set.hedge.Triangles > 0)
                Piece(site.scenery, "Street planting", Store(set.hedge, tag + "planting"),
                    Finish("Street planting", "grass", new Color(.21f, .31f, .15f), .7f, .40f, .35f, 1.2f, .10f, .08f, 0f), true, true);
            if (set.glow.Triangles > 0)
                Piece(site.scenery, "Street lamp glass", Store(set.glow, tag + "lamp glass"), LampGlass(), false, false);
        }

        /// <summary>Opal lamp glass that reads as lit even at midday.</summary>
        private static Material LampGlass()
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var material = Asset<Material>("Street lamp glass.mat", () => new Material(shader));
            material.shader = shader;
            var colour = new Color(1f, .94f, .82f);
            material.SetColor("_BaseColor", colour);
            material.SetFloat("_Smoothness", .55f);
            material.SetFloat("_Metallic", 0f);
            material.EnableKeyword("_EMISSION");
            material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            material.SetColor("_EmissionColor", colour * 2.2f);
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>A roadside lamp: tapered pole, short arm over the carriageway, flat head with a glowing lens.</summary>
        private static void StreetLamp(Furniture set, Vector3 foot, Vector3 toward, List<Footprint> grounded)
        {
            Color c = Color.white;
            const float top = 6.6f;
            // Every post starts under the paving, so its base never shows a gap on a slight fall.
            set.steel.Frustum(foot, .16f, -Footing, .11f, .5f, 8, c, true, false);
            set.steel.Frustum(foot, .078f, .5f, .055f, top, 8, c, true, true);
            float yaw = Mathf.Atan2(toward.x, toward.z) * Mathf.Rad2Deg;
            Vector3 arm = foot + Vector3.up * (top - .08f);
            set.steel.Box(arm + toward * .72f, new Vector3(.035f, .035f, .76f), yaw, c, c, true);
            Vector3 head = arm + toward * 1.72f;
            set.steel.Box(head, new Vector3(.14f, .05f, .34f), yaw, c, c, false);
            Vector3 right = Vector3.Cross(Vector3.up, toward) * .11f, front = toward * .29f, lens = head + Vector3.down * .055f;
            set.glow.Quad(lens - right - front, lens + right - front, lens + right + front, lens - right + front, Color.white,
                Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            Obstacle(set, "Lamp post", foot, .13f, 2.4f);
            set.lamps.Add(foot);
            grounded.Add(new Footprint { centre = foot, halfX = .17f, halfZ = .17f, strength = .8f });
        }

        /// <summary>A courtyard lantern at walking scale: slim post, opal drum, shallow cap.</summary>
        private static void Lantern(Furniture set, Vector3 foot, List<Footprint> grounded)
        {
            Color c = Color.white;
            set.steel.Frustum(foot, .13f, -Footing, .09f, .45f, 8, c, true, false);
            set.steel.Frustum(foot, .06f, .45f, .045f, 3.55f, 8, c, true, false);
            set.steel.Frustum(foot, .05f, 3.55f, .20f, 3.63f, 10, c, true, false);
            set.glow.Frustum(foot, .17f, 3.63f, .17f, 4.03f, 10, c, true, false);
            set.steel.Frustum(foot, .25f, 4.03f, .06f, 4.17f, 10, c, true, true);
            Obstacle(set, "Lantern post", foot, .12f, 2.4f);
            set.lamps.Add(foot);
            grounded.Add(new Footprint { centre = foot, halfX = .15f, halfZ = .15f, strength = .8f });
        }

        /// <summary>A short black bollard like the ones in front of the museum entrance.</summary>
        private static void Bollard(Furniture set, Vector3 foot, List<Footprint> grounded)
        {
            Color c = Color.white;
            set.steel.Frustum(foot, .078f, -Footing, .07f, .62f, 8, c, true, false);
            set.steel.Frustum(foot, .07f, .62f, .03f, .70f, 8, c, true, true);
            Obstacle(set, "Bollard", foot, .09f, .7f);
            set.posts.Add(foot);
            grounded.Add(new Footprint { centre = foot, halfX = .09f, halfZ = .09f, strength = .7f });
        }

        /// <summary>
        /// A bench on a paved pad with a clipped-hedge planter at each end, set on the
        /// verge behind the pavement and facing it. Each part is checked on its own;
        /// a pocket without a level, empty place for the bench is not built.
        /// </summary>
        private static void SeatingPocket(Site site, Furniture set, Spot spot, List<Footprint> grounded)
        {
            Vector3 along = Vector3.Cross(Vector3.up, spot.facing);
            float yaw = Mathf.Atan2(-along.z, along.x) * Mathf.Rad2Deg;   // the footprint's X axis runs along the bench
            if (!Settle(spot.point, Land.Verge, out Vector3 centre)) return;
            if (!Level(centre, along, spot.facing, 1.15f, .62f) || !OffRoute(site, centre, 2.6f) || !OffViews(site, centre, 2f)) return;
            if (Physics.CheckBox(centre + Vector3.up * .5f, new Vector3(1.1f, .35f, .5f), Quaternion.Euler(0, yaw, 0), Blocking, NoTriggers)) return;

            float from = -1.15f, to = 1.15f;
            var planters = new List<Vector3>();
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 place = centre + along * (side * 1.85f);
                if (!Level(place, along, spot.facing, .6f, .62f) || !OffRoute(site, place, 2.2f)) continue;
                if (Physics.CheckBox(place + Vector3.up * .5f, new Vector3(.6f, .35f, .35f), Quaternion.Euler(0, yaw, 0), Blocking, NoTriggers)) continue;
                planters.Add(place);
                if (side < 0) from = -2.5f; else to = 2.5f;
            }

            const float pad = .045f;
            Vector3 padAt = centre + along * ((from + to) * .5f);
            float padHalf = (to - from) * .5f;
            // The pad's edge runs on into the ground: the verge may fall away a little under its corners.
            set.stone.Box(padAt + Vector3.up * ((pad - Footing) * .5f), new Vector3(padHalf, (pad + Footing) * .5f, .62f), yaw, Color.white, Color.white, false);

            // Bench: four timber slats on two steel frames, like the platform benches.
            Vector3 seat = centre + Vector3.up * pad;
            for (int slat = 0; slat < 4; slat++)
                set.timber.Box(seat + spot.facing * (-.165f + slat * .11f) + Vector3.up * .445f, new Vector3(.9f, .018f, .047f), yaw, Color.white, Color.white, true);
            for (int leg = -1; leg <= 1; leg += 2)
                set.steel.Box(seat + along * (leg * .7f) + Vector3.up * .213f, new Vector3(.025f, .213f, .2f), yaw, Color.white, Color.white, false);
            set.steel.Box(seat + Vector3.up * .405f, new Vector3(.7f, .02f, .03f), yaw, Color.white, Color.white, true);
            Obstacle(set, "Bench", seat + Vector3.up * .23f, new Vector3(1.8f, .46f, .46f), yaw);
            set.seats.Add(centre);
            grounded.Add(new Footprint { centre = seat, halfX = .9f, halfZ = .22f, yaw = yaw, strength = .9f });

            foreach (var place in planters)
            {
                Vector3 at = place + Vector3.up * pad;
                set.stone.Box(at + Vector3.up * .26f, new Vector3(.5f, .26f, .28f), yaw, Color.white, Color.white, false);
                set.hedge.Box(at + Vector3.up * .70f, new Vector3(.44f, .19f, .22f), yaw, Color.white, Color.white, false);
                Obstacle(set, "Planter", at + Vector3.up * .44f, new Vector3(1f, .88f, .56f), yaw);
                grounded.Add(new Footprint { centre = at, halfX = .5f, halfZ = .28f, yaw = yaw, strength = .9f });
            }
        }

        private static void Obstacle(Furniture set, string name, Vector3 foot, float radius, float height)
        {
            var solid = new GameObject(name, typeof(CapsuleCollider)).GetComponent<CapsuleCollider>();
            solid.transform.SetParent(set.solids, false);
            solid.transform.position = foot + Vector3.up * (height * .5f);
            solid.radius = radius; solid.height = height; solid.direction = 1;
        }

        private static void Obstacle(Furniture set, string name, Vector3 centre, Vector3 size, float yaw)
        {
            var solid = new GameObject(name, typeof(BoxCollider)).GetComponent<BoxCollider>();
            solid.transform.SetParent(set.solids, false);
            solid.transform.SetPositionAndRotation(centre, Quaternion.Euler(0, yaw, 0));
            solid.size = size;
        }

        // ───────────────────────────── Placement rules ─────────────────────────────

        /// <summary>What kind of ground lies under a point near the given floor height.</summary>
        private static Land Read(Vector3 at, float floor, out RaycastHit hit)
        {
            if (!Physics.Raycast(new Vector3(at.x, floor + 1.2f, at.z), Vector3.down, out hit, 2.2f, Blocking, NoTriggers)) return Land.None;
            if (hit.normal.y < .94f) return Land.Other;
            var ground = hit.collider.transform;
            if (Named(ground, "Sidewalk_Floor") || Named(ground, "Entrance_Frontage_Floor")) return Land.Pavement;
            if (Named(ground, "Outdoor_Ground")) return Land.Verge;
            if (Carriageway(ground.name) || (ground.parent && Carriageway(ground.parent.name))) return Land.Road;
            return Land.Other;
        }

        /// <summary>Road surfaces are named Street_&lt;number&gt;…; street trees share the prefix and are not roads.</summary>
        private static bool Carriageway(string name) =>
            name.StartsWith("Street_", StringComparison.Ordinal) && name.Length > 7 && char.IsDigit(name[7]);

        /// <summary>Drops a point onto the ground and confirms it is the expected kind.</summary>
        private static bool Settle(Vector3 near, Land wanted, out Vector3 foot)
        {
            foot = near;
            if (Read(near, near.y, out var hit) != wanted) return false;
            foot = hit.point;
            return true;
        }

        /// <summary>True when a rectangle around a point lies on one level stretch of pavement or verge.</summary>
        private static bool Level(Vector3 centre, Vector3 along, Vector3 facing, float halfLength, float halfDepth)
        {
            for (int a = -1; a <= 1; a += 2)
            for (int f = -1; f <= 1; f += 2)
            {
                Land land = Read(centre + along * (a * halfLength) + facing * (f * halfDepth), centre.y, out var hit);
                if (land != Land.Verge && land != Land.Pavement) return false;
                if (Mathf.Abs(hit.point.y - centre.y) > .06f) return false;
            }
            return true;
        }

        /// <summary>Room for an upright object of this size standing on the point.</summary>
        private static bool Space(Vector3 foot, float radius, float height) =>
            !Physics.CheckCapsule(foot + Vector3.up * (radius + .12f), foot + Vector3.up * Mathf.Max(height - radius, radius + .13f), radius, Blocking, NoTriggers);

        private static bool OpenSky(Vector3 foot, float height) =>
            !Physics.Raycast(foot + Vector3.up * .4f, Vector3.up, height, Blocking, NoTriggers);

        /// <summary>
        /// True where a tree stands close enough for its crown to swallow a lamp head.
        /// Crowns have no collider; the trunk, or the blocker around it, marks the tree.
        /// </summary>
        private static bool UnderTrees(Vector3 foot, float radius)
        {
            foreach (var near in Physics.OverlapSphere(foot + Vector3.up * 1.5f, radius, Blocking, NoTriggers))
            {
                var item = near.transform;
                if (item.name.IndexOf("Tree", StringComparison.Ordinal) >= 0) return true;
                if (item.parent && item.parent.name.IndexOf("Tree", StringComparison.Ordinal) >= 0) return true;
            }
            return false;
        }

        /// <summary>True under a canopy or door head that an upright object of this height would stand up through.</summary>
        private static bool Sheltered(Site site, Vector3 foot, float height)
        {
            foreach (var roof in site.overhangs)
            {
                if (roof.min.y < foot.y + 1.5f || roof.min.y > foot.y + height + .4f) continue;
                if (foot.x > roof.min.x - .5f && foot.x < roof.max.x + .5f && foot.z > roof.min.z - .5f && foot.z < roof.max.z + .5f) return true;
            }
            return false;
        }

        /// <summary>True on ground that belongs to another hall: the museum's own site is dressed with that hall.</summary>
        private static bool Elsewhere(Site site, Vector3 point, float margin)
        {
            foreach (var hall in site.neighbours)
                if (point.x > hall.min.x - margin && point.x < hall.max.x + margin && point.z > hall.min.z - margin && point.z < hall.max.z + margin) return true;
            return false;
        }

        /// <summary>
        /// True when a walker on the open-air route, no further away than <paramref name="within"/>,
        /// has a clear line to the spot: it lies in the open, not behind glazing or inside a building.
        /// </summary>
        private static bool SeenFromRoute(Site site, Vector3 foot, float within)
        {
            if (site.route == null) return false;
            var samples = site.route.samples;
            for (int i = 0; i < samples.Length; i += 4)
            {
                if (samples[i].room > 1) continue;
                Vector3 chest = samples[i].Eye + Vector3.down * (site.route.eyeHeight - 1f);
                if (Mathf.Abs(chest.y - 1f - foot.y) > 1.5f || Flat(foot - chest).sqrMagnitude > within * within) continue;
                if (!Physics.Linecast(chest, new Vector3(foot.x, chest.y, foot.z), Blocking, NoTriggers)) return true;
            }
            return false;
        }

        /// <summary>True when something solid stands between the walker and the spot: behind a wall or inside a building.</summary>
        private static bool Hidden(Vector3 chest, Vector3 foot) =>
            Physics.Linecast(chest, new Vector3(foot.x, chest.y, foot.z), Blocking, NoTriggers);

        private static bool Apart(Vector3 point, List<Vector3> others, float distance)
        {
            foreach (var other in others)
                if (Flat(other - point).sqrMagnitude < distance * distance) return false;
            return true;
        }

        /// <summary>Keeps a corridor around the walked route (every hall's part of it) free.</summary>
        private static bool OffRoute(Site site, Vector3 point, float clearance)
        {
            if (site.route?.samples == null) return true;
            var samples = site.route.samples;
            float limit = clearance * clearance;
            for (int i = 0; i < samples.Length; i += 2)
            {
                Vector3 gap = samples[i].Eye - point;
                if (Mathf.Abs(gap.y - site.route.eyeHeight) < 3.5f && gap.x * gap.x + gap.z * gap.z < limit) return false;
            }
            return true;
        }

        /// <summary>Keeps the first metres of every reviewed sight line (also the story sites) free.</summary>
        private static bool OffViews(Site site, Vector3 point, float clearance)
        {
            foreach (var view in site.views)
            {
                if (view.mode == "fly" || view.position == null || view.target == null) continue;
                Vector3 eye = MuseumRoute.Convert(view.position), sight = Flat(MuseumRoute.Convert(view.target) - eye);
                float length = Mathf.Min(sight.magnitude, 12f);
                Vector3 direction = sight.sqrMagnitude > 1e-4f ? sight.normalized : Vector3.zero;
                Vector3 offset = Flat(point - eye);
                float along = Mathf.Clamp(Vector3.Dot(offset, direction), 0, length);
                if ((offset - direction * along).sqrMagnitude < clearance * clearance) return false;
            }
            return true;
        }

        /// <summary>Route positions walked in the open air, thinned out, for distance tests.</summary>
        private static List<Vector3> RouteOutside(Site site)
        {
            var path = new List<Vector3>();
            if (site.route?.samples != null)
                for (int i = 0; i < site.route.samples.Length; i += 8)
                    if (site.route.samples[i].room <= 1) path.Add(site.route.samples[i].Eye);
            if (path.Count == 0) path.Add(site.bounds.center);
            return path;
        }

        private static float Nearest(List<Vector3> path, Vector3 point)
        {
            float best = float.MaxValue;
            foreach (var p in path) best = Mathf.Min(best, Flat(p - point).sqrMagnitude);
            return Mathf.Sqrt(best);
        }

        /// <summary>A point on the rectangle around the hall, pushed outward, by fraction of its perimeter.</summary>
        private static Vector3 Perimeter(Bounds hall, float grow, float t, out Vector3 outward, out float length)
        {
            float x0 = hall.min.x - grow, x1 = hall.max.x + grow, z0 = hall.min.z - grow, z1 = hall.max.z + grow;
            float width = x1 - x0, depth = z1 - z0;
            length = 2f * (width + depth);
            float d = Mathf.Repeat(t, 1f) * length;
            if (d < width) { outward = Vector3.back; return new Vector3(x0 + d, 0, z0); }
            d -= width;
            if (d < depth) { outward = Vector3.right; return new Vector3(x1, 0, z0 + d); }
            d -= depth;
            if (d < width) { outward = Vector3.forward; return new Vector3(x1 - d, 0, z1); }
            d -= width;
            outward = Vector3.left;
            return new Vector3(x0, 0, z1 - d);
        }

        // ───────────────────────────── Inside: air and light ─────────────────────────────

        /// <summary>
        /// Gives a hall its visible air: the runtime component that lays light shafts
        /// under the strongest spots near the viewer and lets dust drift through them.
        /// </summary>
        private static void Atmosphere(Site site)
        {
            var shaftShader = Shader.Find("Antep Museum/Scenery/Light Shaft");
            var dustShader = Shader.Find("Antep Museum/Scenery/Dust Mote");
            if (!shaftShader || !dustShader) throw new InvalidOperationException("Museum scenery shaders are missing.");
            var shaft = Asset<Material>("Light shaft.mat", () => new Material(shaftShader));
            shaft.shader = shaftShader;
            shaft.SetColor("_Color", Color.black);
            shaft.SetFloat("_EdgePower", 2.2f);
            shaft.SetFloat("_Falloff", 1.5f);
            shaft.SetFloat("_SoftDepth", .6f);
            shaft.SetFloat("_NearFade", 1.4f);
            EditorUtility.SetDirty(shaft);
            var dust = Asset<Material>("Dust mote.mat", () => new Material(dustShader));
            dust.shader = dustShader;
            dust.SetFloat("_Strength", .55f);
            dust.SetFloat("_SoftDepth", .25f);
            dust.SetFloat("_NearFade", .9f);
            EditorUtility.SetDirty(dust);

            var tuning = Air[Mathf.Clamp(site.room, 0, Air.Length - 1)];
            var air = site.scenery.gameObject.AddComponent<GalleryAir>();
            air.Configure(shaft, dust, ShaftCone(), tuning.shaft, tuning.dust, 20f);
            EditorUtility.SetDirty(air);
        }

        /// <summary>Unit cone for the shafts: apex at the origin, axis +Z, radius 1 at z = 1, UV.y = distance along the axis.</summary>
        private static Mesh ShaftCone()
        {
            const int sides = 24;
            float[] rings = { 0f, .12f, .45f, 1f };
            var shape = new Shape();
            for (int ring = 0; ring < rings.Length; ring++)
            for (int i = 0; i <= sides; i++)
            {
                float angle = i * Mathf.PI * 2f / sides;
                float c = Mathf.Cos(angle), s = Mathf.Sin(angle);
                shape.points.Add(new Vector3(c * rings[ring], s * rings[ring], rings[ring]));
                shape.normals.Add(new Vector3(c, s, -1f).normalized);
                shape.colours.Add(Color.white);
                shape.uv.Add(new Vector2((float)i / sides, rings[ring]));
            }
            for (int ring = 0; ring < rings.Length - 1; ring++)
            for (int i = 0; i < sides; i++)
            {
                int a = ring * (sides + 1) + i, b = a + sides + 1;
                if (ring > 0) { shape.triangles.Add(a); shape.triangles.Add(b); shape.triangles.Add(a + 1); }
                shape.triangles.Add(a + 1); shape.triangles.Add(b); shape.triangles.Add(b + 1);
            }
            return Store(shape, "Shaft cone");
        }

        // ───────────────────────────── Grounding ─────────────────────────────

        /// <summary>
        /// One merged mesh of soft shades under cases, plinths, benches, columns and
        /// the street furniture. An object only gets one when it truly rests on a
        /// floor found directly beneath it.
        /// </summary>
        private static int ContactShade(Site site, List<Footprint> placed)
        {
            float strength = site.Outside ? .34f : .5f;
            var prints = new List<Footprint>();
            foreach (var renderer in site.root.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!renderer.enabled || renderer.transform.IsChildOf(site.scenery) || !Stands(renderer.name)) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                if (!filter || !filter.sharedMesh) continue;
                var box = renderer.bounds;
                if (box.size.y < .18f) continue;
                var print = Measure(filter, box);
                float small = Mathf.Min(print.halfX, print.halfZ), large = Mathf.Max(print.halfX, print.halfZ);
                // Too thin to shade, or a whole row of things merged into one mesh.
                if (small < .11f || large > 3f) continue;
                if (!Floor(renderer.transform, print.centre, box.min.y, out float floor)) continue;
                print.centre.y = floor; print.strength = 1f;
                bool merged = false;
                for (int i = 0; i < prints.Count; i++)
                {
                    // Stacked parts of one object (base and plinth) share a single shade.
                    if (Flat(prints[i].centre - print.centre).magnitude > .35f * small || Mathf.Abs(prints[i].centre.y - floor) > .1f) continue;
                    if (print.halfX * print.halfZ > prints[i].halfX * prints[i].halfZ) prints[i] = print;
                    merged = true; break;
                }
                if (!merged) prints.Add(print);
            }
            prints.AddRange(placed);
            if (prints.Count == 0) return 0;

            var shape = new Shape();
            foreach (var print in prints)
            {
                float small = Mathf.Min(print.halfX, print.halfZ);
                float spread = Mathf.Clamp(small * .55f, .10f, .34f), corner = small * .55f;
                var turn = Quaternion.Euler(0, print.yaw, 0);
                Vector3 right = turn * Vector3.right * (print.halfX + spread), front = turn * Vector3.forward * (print.halfZ + spread);
                Vector3 centre = print.centre + Vector3.up * .012f;
                float x = print.halfX + spread, z = print.halfZ + spread;
                var tint = new Color(1, 1, 1, strength * (print.strength > 0 ? print.strength : 1f));
                int start = shape.points.Count;
                shape.Quad(centre - right - front, centre - right + front, centre + right + front, centre + right - front, tint,
                    new Vector2(-x, -z), new Vector2(-x, z), new Vector2(x, z), new Vector2(x, -z));
                for (int i = start; i < shape.points.Count; i++)
                {
                    shape.uv2.Add(new Vector2(print.halfX, print.halfZ));
                    shape.uv3.Add(new Vector2(spread, corner));
                }
            }
            var shader = Shader.Find("Antep Museum/Scenery/Contact Shade");
            if (!shader) throw new InvalidOperationException("Museum scenery shaders are missing.");
            var material = Asset<Material>("Contact shade.mat", () => new Material(shader));
            material.shader = shader;
            material.SetColor("_Tint", new Color(.07f, .06f, .06f));
            EditorUtility.SetDirty(material);
            Piece(site.scenery, "Contact shade", Store(shape, $"Hall{site.room:00} contact shade"), material, false, false);
            return shape.Triangles;
        }

        private static bool Stands(string name)
        {
            foreach (var word in NotStanding) if (name.IndexOf(word, StringComparison.Ordinal) >= 0) return false;
            foreach (var word in Standing) if (name.IndexOf(word, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        /// <summary>The tightest rectangle around an object seen from above, tried at five-degree turns.</summary>
        private static Footprint Measure(MeshFilter filter, Bounds box)
        {
            var mesh = filter.sharedMesh;
            var print = new Footprint { centre = box.center, halfX = box.extents.x, halfZ = box.extents.z };
            if (!mesh.isReadable || mesh.vertexCount < 3) return print;
            var local = mesh.vertices;
            int step = Mathf.Max(1, local.Length / 1500);
            var points = new List<Vector2>();
            var pose = filter.transform;
            for (int i = 0; i < local.Length; i += step)
            {
                Vector3 world = pose.TransformPoint(local[i]);
                points.Add(new Vector2(world.x, world.z));
            }
            float best = float.MaxValue;
            for (int degrees = 0; degrees < 90; degrees += 5)
            {
                float c = Mathf.Cos(degrees * Mathf.Deg2Rad), s = Mathf.Sin(degrees * Mathf.Deg2Rad);
                float uMin = float.MaxValue, uMax = float.MinValue, wMin = float.MaxValue, wMax = float.MinValue;
                foreach (var p in points)
                {
                    float u = p.x * c + p.y * s, w = -p.x * s + p.y * c;
                    uMin = Mathf.Min(uMin, u); uMax = Mathf.Max(uMax, u); wMin = Mathf.Min(wMin, w); wMax = Mathf.Max(wMax, w);
                }
                float area = (uMax - uMin) * (wMax - wMin);
                if (area >= best - 1e-4f) continue;
                best = area;
                float u0 = (uMin + uMax) * .5f, w0 = (wMin + wMax) * .5f;
                print.centre = new Vector3(u0 * c - w0 * s, box.center.y, u0 * s + w0 * c);
                print.halfX = (uMax - uMin) * .5f; print.halfZ = (wMax - wMin) * .5f;
                print.yaw = -degrees;
            }
            return print;
        }

        /// <summary>Finds the floor an object rests on: a level surface no more than a hand's width under its base.</summary>
        private static bool Floor(Transform self, Vector3 centre, float bottom, out float floor)
        {
            floor = bottom;
            var origin = new Vector3(centre.x, bottom + .15f, centre.z);
            float nearest = float.MaxValue; bool found = false;
            foreach (var hit in Physics.RaycastAll(origin, Vector3.down, .45f, Blocking, NoTriggers))
            {
                if (hit.collider.transform == self || hit.normal.y < .9f || hit.distance >= nearest) continue;
                nearest = hit.distance; floor = hit.point.y; found = true;
            }
            return found;
        }

        // ───────────────────────────── Assets ─────────────────────────────

        /// <summary>Loads a generated asset or creates it, so regeneration keeps references and never duplicates.</summary>
        private static T Asset<T>(string file, Func<T> create) where T : Object
        {
            string path = Folder + "/" + file;
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = create();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        /// <summary>A projected museum finish for generated props; values mean the same as in the look rig.</summary>
        private static Material Finish(string name, string pack, Color colour, float tile, float tone, float macro, float relief, float smooth, float gloss, float metal)
        {
            var shader = Shader.Find(SurfaceShader);
            var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(Packs + pack + "-pack.png");
            if (!shader || !texture) throw new InvalidOperationException("Missing museum finish: " + pack);
            var material = Asset<Material>(name + ".mat", () => new Material(shader));
            material.shader = shader;
            material.SetColor("_BaseColor", colour);
            material.SetTexture("_SurfacePack", texture);
            material.SetFloat("_Tile", tile);
            material.SetFloat("_ToneVariation", tone);
            material.SetFloat("_MacroVariation", macro);
            material.SetFloat("_NormalStrength", relief);
            material.SetFloat("_Smoothness", smooth);
            material.SetFloat("_GlossVariation", gloss);
            material.SetFloat("_Metallic", metal);
            material.SetFloat("_Cull", (float)CullMode.Back);
            material.renderQueue = -1;
            EditorUtility.SetDirty(material);
            return material;
        }

        /// <summary>Saves a generated mesh, reusing the asset from an earlier run.</summary>
        private static Mesh Store(Shape shape, string name)
        {
            string path = $"{Folder}/{name}.asset";
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            bool fresh = !mesh;
            if (fresh) mesh = new Mesh(); else mesh.Clear();
            mesh.name = name;
            mesh.indexFormat = shape.points.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(shape.points);
            mesh.SetNormals(shape.normals);
            mesh.SetColors(shape.colours);
            mesh.SetUVs(0, shape.uv);
            if (shape.uv2.Count == shape.points.Count) mesh.SetUVs(1, shape.uv2);
            if (shape.uv3.Count == shape.points.Count) mesh.SetUVs(2, shape.uv3);
            mesh.SetTriangles(shape.triangles, 0);
            mesh.RecalculateBounds();
            if (fresh) AssetDatabase.CreateAsset(mesh, path); else EditorUtility.SetDirty(mesh);
            return mesh;
        }

        private static void Piece(Transform parent, string name, Mesh mesh, Material material, bool castsShadow, bool takesShadow)
        {
            var piece = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            piece.transform.SetParent(parent, false);
            piece.GetComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = piece.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            renderer.shadowCastingMode = castsShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            renderer.receiveShadows = takesShadow;
            renderer.lightProbeUsage = LightProbeUsage.Off;
            renderer.reflectionProbeUsage = takesShadow ? ReflectionProbeUsage.BlendProbes : ReflectionProbeUsage.Off;
        }

        // ───────────────────────────── Small helpers ─────────────────────────────

        private static Vector3 Flat(Vector3 v) => new(v.x, 0, v.z);
        private static float Range(Random dice, float from, float to) => from + (float)dice.NextDouble() * (to - from);
        /// <summary>A vertex colour that shows no window grid.</summary>
        private static Color Plain(Color colour) { colour = colour.linear; colour.a = 0; return colour; }

        /// <summary>True when an object, or the node it was split from, carries this name.</summary>
        private static bool Named(Transform item, string prefix) =>
            item.name.StartsWith(prefix, StringComparison.Ordinal) || (item.parent && item.parent.name.StartsWith(prefix, StringComparison.Ordinal));

        private static bool Beneath(Transform item, string ancestor)
        {
            for (var t = item; t; t = t.parent) if (t.name == ancestor) return true;
            return false;
        }

        /// <summary>Collects the triangles of one merged mesh, in world space.</summary>
        private sealed class Shape
        {
            public readonly List<Vector3> points = new(), normals = new();
            public readonly List<Color> colours = new();
            public readonly List<Vector2> uv = new(), uv2 = new(), uv3 = new();
            public readonly List<int> triangles = new();
            public int Triangles => triangles.Count / 3;

            /// <summary>A flat quad; corners run clockwise as seen from its front.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color colour, Vector2 ua, Vector2 ub, Vector2 uc, Vector2 ud)
            {
                Vector3 normal = Vector3.Cross(b - a, c - a).normalized;
                int start = points.Count;
                points.Add(a); points.Add(b); points.Add(c); points.Add(d);
                uv.Add(ua); uv.Add(ub); uv.Add(uc); uv.Add(ud);
                for (int i = 0; i < 4; i++) { normals.Add(normal); colours.Add(colour); }
                triangles.Add(start); triangles.Add(start + 1); triangles.Add(start + 2);
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 3);
            }

            /// <summary>A box turned about the vertical axis: four sides, a top, and a base when asked.</summary>
            public void Box(Vector3 centre, Vector3 half, float yaw, Color side, Color top, bool withBase)
            {
                var turn = Quaternion.Euler(0, yaw, 0);
                Vector3 right = turn * Vector3.right, front = turn * Vector3.forward, up = Vector3.up * half.y;
                Wall(centre, front, half.z, half.x, up, side, Vector2.zero, Vector2.zero);
                Wall(centre, -front, half.z, half.x, up, side, Vector2.zero, Vector2.zero);
                Wall(centre, right, half.x, half.z, up, side, Vector2.zero, Vector2.zero);
                Wall(centre, -right, half.x, half.z, up, side, Vector2.zero, Vector2.zero);
                Vector3 x = right * half.x, z = front * half.z;
                Quad(centre + up - x - z, centre + up - x + z, centre + up + x + z, centre + up + x - z, top, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
                if (withBase)
                    Quad(centre - up - x + z, centre - up - x - z, centre - up + x - z, centre - up + x + z, side, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }

            /// <summary>A building body: walls mapped with whole window bays and storeys, and a plain roof.</summary>
            public void Facade(Vector3 centre, Vector3 half, float yaw, Color wall, Color roof, Vector2 window)
            {
                var turn = Quaternion.Euler(0, yaw, 0);
                Vector3 right = turn * Vector3.right, front = turn * Vector3.forward, up = Vector3.up * half.y;
                Color tint = wall.linear; tint.a = 1;
                float storeys = half.y * 2f / Storey / FacadeCells;
                Vector2 Span(float width) => new(Mathf.Max(1, Mathf.RoundToInt(width * 2f / Bay)) / (float)FacadeCells, storeys);
                Wall(centre, front, half.z, half.x, up, tint, window, Span(half.x));
                Wall(centre, -front, half.z, half.x, up, tint, window + new Vector2(.375f, .25f), Span(half.x));
                Wall(centre, right, half.x, half.z, up, tint, window + new Vector2(.125f, .5f), Span(half.z));
                Wall(centre, -right, half.x, half.z, up, tint, window + new Vector2(.625f, .125f), Span(half.z));
                Vector3 x = right * half.x, z = front * half.z;
                Quad(centre + up - x - z, centre + up - x + z, centre + up + x + z, centre + up + x - z, Plain(roof), Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            }

            /// <summary>One upright face of a box, looking along <paramref name="outward"/>.</summary>
            private void Wall(Vector3 centre, Vector3 outward, float distance, float halfWidth, Vector3 up, Color colour, Vector2 from, Vector2 span)
            {
                Vector3 across = Vector3.Cross(outward, Vector3.up) * halfWidth, face = centre + outward * distance;
                Quad(face - across - up, face - across + up, face + across + up, face + across - up, colour,
                    from, from + new Vector2(0, span.y), from + span, from + new Vector2(span.x, 0));
            }

            /// <summary>
            /// A ring of faces between two circles about a vertical axis through
            /// <paramref name="foot"/>: poles, drums, domes and cones. Heights are measured from the foot.
            /// </summary>
            public void Frustum(Vector3 foot, float lowRadius, float low, float highRadius, float high, int sides, Color colour, bool smooth, bool cap)
            {
                float slope = lowRadius - highRadius, rise = Mathf.Max(high - low, 1e-4f);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    Vector3 r0 = new(Mathf.Cos(a0), 0, Mathf.Sin(a0)), r1 = new(Mathf.Cos(a1), 0, Mathf.Sin(a1));
                    Vector3 a = foot + r0 * lowRadius + Vector3.up * low, b = foot + r0 * highRadius + Vector3.up * high;
                    Vector3 c = foot + r1 * highRadius + Vector3.up * high, d = foot + r1 * lowRadius + Vector3.up * low;
                    int start = points.Count;
                    Quad(a, b, c, d, colour, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
                    if (smooth)
                    {
                        Vector3 n0 = (r0 * rise + Vector3.up * slope).normalized, n1 = (r1 * rise + Vector3.up * slope).normalized;
                        normals[start] = n0; normals[start + 1] = n0; normals[start + 2] = n1; normals[start + 3] = n1;
                    }
                    if (!cap) continue;
                    int centre = points.Count;
                    points.Add(foot + Vector3.up * high); points.Add(c); points.Add(b);
                    for (int k = 0; k < 3; k++) { normals.Add(Vector3.up); colours.Add(colour); uv.Add(Vector2.zero); }
                    triangles.Add(centre); triangles.Add(centre + 1); triangles.Add(centre + 2);
                }
            }
        }
    }
}
