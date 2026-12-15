using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace AntepMuseum
{
    /// <summary>
    /// One mood per hall: ambient light, haze, exposure and colour temperature.
    /// The game and the headless look review both call <see cref="Apply"/>, so a
    /// review image shows exactly what the player sees.
    /// </summary>
    public static class MuseumAtmosphere
    {
        public readonly struct Mood
        {
            public readonly bool outside;
            public readonly Color sky, horizon, ground, haze, backdrop;
            public readonly float hazeDensity, exposure, temperature, contrast, reflections;
            public Mood(bool outside, Color sky, Color horizon, Color ground, Color haze, float hazeDensity,
                Color backdrop, float exposure, float temperature, float contrast, float reflections)
            {
                this.outside = outside; this.sky = sky; this.horizon = horizon; this.ground = ground;
                this.haze = haze; this.hazeDensity = hazeDensity; this.backdrop = backdrop;
                this.exposure = exposure; this.temperature = temperature; this.contrast = contrast; this.reflections = reflections;
            }
        }

        private static Color C(float r, float g, float b) => new(r, g, b, 1);

        /// <summary>stops of exposure the panorama hall gains over the painting (see Moods).</summary>
        public const float PanoramaLift = .6f;
        /// <summary>The unlit panorama canvas's own brightness, which takes the exposure the hall gained back off the painting.</summary>
        public static float PanoramaCanvasShare => Mathf.Pow(2f, -PanoramaLift);

        // 0 station, 1 courtyard, 2 map hall, 3 archive, 4 kastel, 5 paintings, 6 dioramas, 7 panorama, 8 cinema
        // The
        // painted canvas is unlit, so the hall's exposure stays where the painting reads without burning out; its ambient is
        // about 40 % brighter (sky .62 to .86), which lifts the walkway, the rail, the people and the foreground set: the top of
        // the stair went from 63 % to 27 % of the picture dark, the ring views from 22-33 % to 11-17 % (HallLightProbe, iPhone lamp budget).
        // The hall's exposure
        // is raised by PanoramaLift as well, and the generator tints the unlit canvas down by the same amount
        // (PanoramaCanvasShare, CampaignScenes.ConvertMaterial), so the painting reads exactly as before while everything the
        // lamps and the ambient light reach is that much brighter.
        public static readonly Mood[] Moods =
        {
            new(true,  C(.69f,.82f,1.00f), C(.81f,.83f,.85f), C(.44f,.43f,.39f), C(.77f,.85f,.94f), .0021f, C(.42f,.68f,.92f), .23f, -7f, 12f, .78f),
            new(true,  C(.69f,.82f,1.00f), C(.81f,.83f,.85f), C(.44f,.43f,.39f), C(.77f,.85f,.94f), .0021f, C(.42f,.68f,.92f), .23f, -7f, 12f, .78f),
            new(false, C(.62f,.60f,.57f), C(.46f,.44f,.42f), C(.24f,.22f,.20f), C(.16f,.16f,.16f), .0040f, C(.05f,.05f,.055f), .55f,  5f, 12f, .70f),
            new(false, C(.40f,.385f,.37f), C(.31f,.30f,.285f), C(.17f,.16f,.15f), C(.08f,.08f,.085f), .0070f, C(.03f,.03f,.035f), .75f, 10f, 14f, .75f),
            new(false, C(.46f,.42f,.36f), C(.36f,.32f,.27f), C(.19f,.17f,.14f), C(.11f,.10f,.08f), .0080f, C(.04f,.035f,.03f), .70f, 14f, 13f, .50f),
            new(false, C(.40f,.38f,.36f), C(.31f,.29f,.27f), C(.17f,.16f,.15f), C(.08f,.075f,.07f), .0065f, C(.03f,.03f,.03f),  .70f, 10f, 14f, .75f),
            new(false, C(.40f,.38f,.36f), C(.31f,.29f,.27f), C(.17f,.16f,.15f), C(.08f,.08f,.08f), .0070f, C(.03f,.03f,.03f), .70f,  8f, 14f, .65f),
            new(false, C(.86f,.79f,.69f), C(.68f,.61f,.51f), C(.36f,.30f,.24f), C(.72f,.62f,.50f), .0040f, C(.42f,.36f,.30f),  .35f + PanoramaLift, 12f, 12f, .40f),
            new(false, C(.26f,.25f,.24f), C(.20f,.19f,.185f), C(.10f,.095f,.09f), C(.04f,.04f,.045f), .0100f, C(.015f,.015f,.02f), .70f,  6f, 16f, .55f)
        };

        private static Volume grade;
        private static ColorAdjustments tone;
        private static WhiteBalance balance;
        private static Vignette edge;
        private static FilmGrain grain;
        private static LiftGammaGain print;
        private static int lastRoom = -1;
        private static Light lastSun;
        private static Camera lastCamera;
        private static Texture lastSurroundings;
        private static float restEdge = -1f;
        private static Color restEdgeColour = Color.black;

        // 1920 memory-transition look calibration: keep architectural details readable rather than crushing
        // the scene to near-black. The hall previously sank into a
        // moonlit night in which only the lantern's circle could be seen: at the stone plaque 80 % of the picture was
        // near black, on the panorama ring 97 % of everything but the painting (HallLightProbe, Logs/look/light/before).
        // Now it is today's hall remembered as an old hand-tinted photograph lit by oil lamps: the same light toned to
        // amber and ember, the colours faded toward sepia, the blacks lifted like old paper, a soft brown edge and a
        // little grain, and the lantern still the warmest light where the story happens.
        private const float PastAmbient = 1.05f;       // the ambient light keeps its strength and turns to amber
        private const float PastHaze = 1.35f;          // warm dust in the air, a little thicker than today's haze
        private const float PastExposure = .14f;       // added to the hall's exposure: the lamps burn lower (MuseumLighting)
        private const float PastContrast = -2f;        // added to the hall's contrast: an old print is soft
        private const float PastSaturation = -26f;     // the colours fade …
        private static readonly Color PastFilter = new(1f, .9f, .74f, 1);   // … and what is left is toned to amber
        private const float PastWarmth = 7f;           // added to the hall's colour temperature
        private const float PastLift = .009f;          // the darkest tones rise to brown, never to black
        private static readonly Color PastEdge = new(.16f, .08f, .03f, 1);  // the vignette of an old photograph, brown, not black
        private const float PastEdgeStrength = .38f;
        private const float PastGrain = .25f;

        /// <summary>0 while the hall is the museum of today; 1 while it stands in 1920.</summary>
        public static float Memory { get; private set; }

        public static Mood For(int room) => Moods[Mathf.Clamp(room, 0, Moods.Length - 1)];

        /// <summary>A colour as an old print shows it: about as bright as before, its hue turned to amber.</summary>
        private static Color Sepia(Color c, float gain = 1f)
        {
            float y = (.30f * c.r + .59f * c.g + .11f * c.b) * gain;
            return new Color(y * 1.14f, y * .94f, y * .70f, 1);
        }

        /// <summary>
        /// Slides the hall the visitor is in toward its 1920 memory, or back. The gallery lamps
        /// burn lower as oil lamps, and around <paramref name="hearth"/> a lantern takes over.
        /// Call it every frame while the amount is changing.
        /// </summary>
        public static void Remember(float amount, Vector3 hearth)
        {
            // Story props and dialogue still follow the saved moment. Neither
            // the sun nor the gallery lamps should dim into a night-time state.
            amount = 0f;
            MuseumLighting.Hearth = hearth;
            if (Mathf.Approximately(amount, Memory)) return;
            Memory = MuseumLighting.Memory = amount;
            if (lastRoom >= 0) Apply(lastRoom, lastSun, lastCamera);
        }

        public static void Apply(int room, Light sun, Camera camera)
        {
            MuseumLighting.VisibleHall=room;
            var mood = For(room);
            float m = Memory;
            if (sun) sun.enabled = mood.outside;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = Color.Lerp(mood.sky, Sepia(mood.sky, PastAmbient), m);
            RenderSettings.ambientEquatorColor = Color.Lerp(mood.horizon, Sepia(mood.horizon, PastAmbient), m);
            RenderSettings.ambientGroundColor = Color.Lerp(mood.ground, Sepia(mood.ground, PastAmbient), m);
            RenderSettings.reflectionIntensity = mood.reflections * Mathf.Lerp(1f, .6f, m);
            // Glossy surfaces mirror their own hall, never the sky outside it.
            if (room != lastRoom || !lastSurroundings)
            {
                lastSurroundings = null;
                foreach (var hall in Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (hall.Hall == room && hall.Reflection) { lastSurroundings = hall.Reflection; break; }
            }
            lastRoom = room; lastSun = sun; lastCamera = camera;
            if (lastSurroundings)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = lastSurroundings;
            }
            else if (!mood.outside) RenderSettings.reflectionIntensity = 0;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = Color.Lerp(mood.haze, Sepia(mood.haze), m);
            RenderSettings.fogDensity = mood.hazeDensity * Mathf.Lerp(1f, PastHaze, m);
            if (camera)
            {
                // The mapped outer ramparts are 620 m from the tram.
                camera.farClipPlane = mood.outside ? 735f : 460f;
                camera.clearFlags = mood.outside && RenderSettings.skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.Lerp(mood.backdrop, Sepia(mood.backdrop), m);
            }
            Grade(mood, m);
        }

        private static void Grade(Mood mood, float memory)
        {
            if (!grade)
            {
                foreach (var volume in Object.FindObjectsByType<Volume>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                    if (volume.isGlobal) { grade = volume; break; }
                if (!grade) return;
                // A private copy: per-hall grading never touches the asset.
                var copy = grade.profile;
                copy.TryGet(out tone);
                copy.TryGet(out balance);
                copy.TryGet(out edge);
                if (!copy.TryGet(out grain)) grain = copy.Add<FilmGrain>(true);
                grain.type.Override(FilmGrainLookup.Medium1);
                // Grain shows mostly in the darker tones, as on an old print.
                grain.response.Override(.8f);
                // Lift, gamma and gain are part of the colour lookup every frame already builds: no shader variant of its own.
                if (!copy.TryGet(out print)) print = copy.Add<LiftGammaGain>(true);
                restEdge = edge ? edge.intensity.value : -1f;
                restEdgeColour = edge ? edge.color.value : Color.black;
            }
            if (tone)
            {
                tone.postExposure.overrideState = true; tone.postExposure.value = mood.exposure + PastExposure * memory;
                tone.contrast.overrideState = true; tone.contrast.value = mood.contrast + PastContrast * memory;
                tone.saturation.overrideState = true; tone.saturation.value = Mathf.Lerp(8f, PastSaturation, memory);
                tone.colorFilter.overrideState = true; tone.colorFilter.value = Color.Lerp(Color.white, PastFilter, memory);
            }
            if (balance)
            {
                balance.temperature.overrideState = true; balance.temperature.value = mood.temperature + PastWarmth * memory;
            }
            if (print)
            {
                print.active = memory > .01f;
                // The darkest tones rise and turn brown: the colour of the lift is warm, its offset lifts all three channels.
                print.lift.overrideState = true; print.lift.value = new Vector4(1f, 1f - .04f * memory, 1f - .12f * memory, PastLift * memory);
            }
            if (edge && restEdge >= 0)
            {
                edge.intensity.overrideState = true; edge.intensity.value = Mathf.Lerp(restEdge, PastEdgeStrength, memory);
                edge.color.overrideState = true; edge.color.value = Color.Lerp(restEdgeColour, PastEdge, memory);
            }
            if (grain)
            {
                grain.active = memory > .01f;
                grain.intensity.overrideState = true; grain.intensity.value = PastGrain * memory;
            }
        }
    }
}
