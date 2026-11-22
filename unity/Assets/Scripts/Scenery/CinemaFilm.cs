using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The Sinevizyon screen as a place to show the film's stills. OWNER: workstream "film"
    /// (behaviour); fields frozen by the seam because the generator fills them.
    ///
    /// The hall's shared material is never edited: a still is laid on the screen with a property
    /// block and taken off by dropping that block. A change of picture passes through dark, the
    /// way a slide projector changes slides: the screen dims, the picture is exchanged while
    /// nothing can be seen, and the light comes back. The component sleeps (it disables itself)
    /// whenever the screen shows the hall's own picture.
    /// </summary>
    public sealed class CinemaFilm : MonoBehaviour
    {
        /// <summary>The renderer that carries 08_Photo_Cinema_Screen.</summary>
        public Renderer screen;

        private const float ClearSeconds = .6f;
        private const float SameShape = 1.03f;      // a still this close to the screen's proportions simply fills it
        private static readonly int BaseMap = Shader.PropertyToID("_BaseMap");
        private static readonly int BasePlacement = Shader.PropertyToID("_BaseMap_ST");
        private static readonly int BaseColor = Shader.PropertyToID("_BaseColor");
        private static readonly int GlowMap = Shader.PropertyToID("_EmissionMap");
        private static readonly int GlowColor = Shader.PropertyToID("_EmissionColor");
        private static readonly Vector2[] FrameUv = { new(0f, 0f), new(0f, 1f), new(1f, 1f), new(1f, 0f) };
        private static readonly int[] Clockwise = { 0, 1, 2, 0, 2, 3 }, Counter = { 0, 2, 1, 0, 3, 2 };

        private Texture shown, wanted;    // on the screen now, and on its way there; null is the hall's own picture
        private float level = 1f;           // how much of the screen's light is up: 0 dark, 1 as the hall lit it
        private float pace;                 // change of level per second
        private bool worn;                  // a property block of this component is on the screen
        private bool framed;                // the screen wears the flat frame instead of the hall's mesh
        private bool glows;                 // the material lights the picture itself (it has an emission map that is on)
        private Color lit = Color.white, glow = Color.black;
        private MaterialPropertyBlock block;
        private MeshFilter body;
        private Mesh hallMesh, frame;
        private readonly Vector3[] corners = new Vector3[4], normals = new Vector3[4];

        /// <summary>
        /// Cross-fades the screen to a still over <paramref name="seconds"/>: half of it down to dark,
        /// half of it up again. A null still, like <see cref="Clear"/>, brings the hall's own picture back.
        /// </summary>
        public void Show(Texture still, float seconds)
        {
            if (!screen) return;
            wanted = still ? still : null;
            bool resting = !worn && !framed && shown == null;
            if (resting && wanted == null) return;
            if (resting) Measure();
            // Nothing can fade where no frame is drawn: with no time given, outside play, or on a hall that is put away.
            if (seconds <= 0f || !Application.isPlaying || !gameObject.activeInHierarchy)
            {
                level = 1f;
                Exchange();
                if (shown == null) { Restore(); enabled = false; return; }
                Wear();
            }
            else pace = 2f / seconds;
            enabled = true;
        }

        /// <summary>Back to the screen's own picture, and then to exactly what the hall generated: its mesh, its material, no property block.</summary>
        public void Clear() => Show(null, ClearSeconds);

        private void Update()
        {
            if (!screen) { enabled = false; return; }
            float step = pace * Mathf.Min(Time.unscaledDeltaTime, .1f);
            if (shown != wanted)
            {
                level = Mathf.MoveTowards(level, 0f, step);
                // The exchange happens in the dark.
                if (level <= 0f) Exchange();
            }
            else if (level < 1f) level = Mathf.MoveTowards(level, 1f, step);
            else if (shown == null) { Restore(); enabled = false; return; }
            // A still at rest needs nothing, unless something else dropped the screen's block (the 1920 look does when it ends).
            else if (worn && screen.HasPropertyBlock()) return;
            Wear();
        }

        // The hall is put away or unloaded: nothing of the film stays on it.
        private void OnDisable() => Restore();

        private void OnDestroy()
        {
            if (!frame) return;
            if (Application.isPlaying) Destroy(frame); else DestroyImmediate(frame);
        }

        /// <summary>What the hall's material gives the screen at rest. Read, never written.</summary>
        private void Measure()
        {
            var material = screen.sharedMaterial;
            lit = material && material.HasProperty(BaseColor) ? material.GetColor(BaseColor) : Color.white;
            glows = material && material.HasProperty(GlowMap) && material.HasProperty(GlowColor) && material.IsKeywordEnabled("_EMISSION");
            glow = glows ? material.GetColor(GlowColor) : Color.black;
        }

        private void Exchange()
        {
            shown = wanted;
            if (shown) Frame(shown); else Unframe();
        }

        /// <summary>
        /// Lays the picture and the light level on the screen. The lit shader reads its glow with the
        /// base picture's placement, and on this screen the glow carries most of the picture, so a
        /// still goes on both maps.
        /// </summary>
        private void Wear()
        {
            block ??= new MaterialPropertyBlock();
            block.Clear();
            if (shown)
            {
                block.SetTexture(BaseMap, shown);
                if (glows) block.SetTexture(GlowMap, shown);
                if (framed) block.SetVector(BasePlacement, new Vector4(1f, 1f, 0f, 0f));
            }
            block.SetColor(BaseColor, new Color(lit.r * level, lit.g * level, lit.b * level, lit.a));
            // The glow is an HDR colour, which the material hands over as it stands. SetColor would take it
            // for an sRGB colour and darken it (0.28 becomes 0.064), so it goes in as plain numbers.
            if (glows) block.SetVector(GlowColor, new Vector4(glow.r * level, glow.g * level, glow.b * level, glow.a));
            screen.SetPropertyBlock(block);
            worn = true;
        }

        /// <summary>
        /// The hall's screen shows a slanted cut-out of a photograph of the real room: its mesh
        /// addresses about a quarter of that picture, tilted by some five degrees, and its data cannot
        /// be read at run time. A still laid on that mesh would be cropped and crooked. While a still
        /// shows, the screen therefore wears a flat rectangle of its own: the same place and size (taken
        /// from the mesh's bounds), the picture upright, whole, and fitted to its own proportions.
        /// A screen that cannot be framed keeps its mesh and shows the still as that mesh maps it.
        /// </summary>
        private void Frame(Texture still)
        {
            // A statically batched screen draws a combined mesh: its own cannot be exchanged.
            if (screen.isPartOfStaticBatch) return;
            if (!body) body = screen.GetComponent<MeshFilter>();
            if (!body) return;
            if (!framed) hallMesh = body.sharedMesh;
            if (!hallMesh) return;
            Bounds box = hallMesh.bounds;
            Vector3 size = box.size;
            int thin = size.x <= size.y && size.x <= size.z ? 0 : size.y <= size.z ? 1 : 2, first = (thin + 1) % 3, second = (thin + 2) % 3;
            Transform place = screen.transform;
            Vector3 one = Axis(first), other = Axis(second), face = Axis(thin);
            Vector3 worldOne = place.TransformVector(one), worldOther = place.TransformVector(other);
            // Width and height as they stand in the hall, whatever scale the model was placed with.
            float reachOne = worldOne.magnitude * size[first], reachOther = worldOther.magnitude * size[second];
            // Only a flat sheet is a screen.
            if (reachOne < .05f || reachOther < .05f || size[thin] > .1f * Mathf.Min(size[first], size[second])) { Unframe(); return; }
            // Of the sheet's two directions, the one nearer the vertical is the picture's height.
            bool stands = Mathf.Abs(worldOne.normalized.y) >= Mathf.Abs(worldOther.normalized.y);
            Vector3 up = stands ? one : other, across = stands ? other : one;
            float high = stands ? size[first] : size[second], wide = stands ? size[second] : size[first];
            float shape = (stands ? reachOther : reachOne) / (stands ? reachOne : reachOther);
            if (place.TransformVector(up).y < 0f) up = -up;
            // The picture reads from left to right, and faces, whoever is looking at it.
            var viewer = Camera.main;
            if (viewer)
            {
                Vector3 away = place.TransformPoint(box.center) - viewer.transform.position;
                if (Vector3.Dot(place.TransformVector(across), Vector3.Cross(Vector3.up, away)) < 0f) across = -across;
                if (Vector3.Dot(place.TransformVector(face), away) > 0f) face = -face;
            }
            float picture = still.height > 0 ? (float)still.width / still.height : shape, fitWide = 1f, fitHigh = 1f;
            if (picture > shape * SameShape) fitHigh = shape / picture;         // dark above and below
            else if (picture < shape / SameShape) fitWide = picture / shape;    // dark to the left and right
            Vector3 centre = box.center, right = across * (wide * .5f * fitWide), rise = up * (high * .5f * fitHigh);
            corners[0] = centre - right - rise; corners[1] = centre - right + rise;
            corners[2] = centre + right + rise; corners[3] = centre + right - rise;
            for (int i = 0; i < 4; i++) normals[i] = face;
            if (!frame) frame = new Mesh { name = "Film still", hideFlags = HideFlags.DontSave };
            frame.Clear();
            frame.vertices = corners; frame.normals = normals; frame.uv = FrameUv;
            // Front faces wind clockwise for the eye they are turned to.
            frame.triangles = Vector3.Dot(Vector3.Cross(corners[1] - corners[0], corners[2] - corners[0]), face) > 0f ? Clockwise : Counter;
            body.sharedMesh = frame;
            framed = true;
        }

        private static Vector3 Axis(int index) => index == 0 ? Vector3.right : index == 1 ? Vector3.up : Vector3.forward;

        private void Unframe()
        {
            if (framed && body) body.sharedMesh = hallMesh;
            framed = false;
        }

        /// <summary>Exactly what the hall generated: its own mesh, its shared material and no property block.</summary>
        private void Restore()
        {
            Unframe();
            if (worn && screen) screen.SetPropertyBlock(null);
            worn = false;
            shown = wanted = null;
            level = 1f;
        }
    }
}
