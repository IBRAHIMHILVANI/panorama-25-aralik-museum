using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace AntepMuseum
{
    /// <summary>
    /// Picks what the device can afford once at start-up: frame rate, resolution
    /// scale, anti-aliasing, shadow reach, contact shading and how many gallery
    /// lamps cast shadows. The look is authored once; this only trims its cost.
    /// </summary>
    public static class MuseumQuality
    {
        public enum Tier { Low, Medium, High }
        public static Tier Current { get; private set; } = Tier.High;

        // PHONE BUILDS 24 Nov: the generated people carry five Mesh LODs (about 95k, 49k, 25k, 13k and 7k
        // triangles). Unity adds a renderer's bias AFTER its own screen-size choice, so +2 makes the middle
        // level the most a phone ever draws: a keeper in conversation, the visitor's own figure and its shadow.
        // How fast they drop further is the phones' quality level ("Medium", Mesh LOD Threshold 2).
        // The numbers are in design notes Desktop players are not touched.
        private const float PhonePeopleLodBias = 2f;

        public static void Apply()
        {
            Current = Detect();
            if (Application.isMobilePlatform)
            {
                SceneManager.sceneLoaded -= PeopleDetail;
                SceneManager.sceneLoaded += PeopleDetail;
                for (int i = 0; i < SceneManager.sceneCount; i++) PeopleDetail(SceneManager.GetSceneAt(i), LoadSceneMode.Additive);
            }
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = Current == Tier.Low ? 30 : 60;
            // Even the lightest tier keeps one shadowed lamp: without it figures float on the floor.
            MuseumLighting.ShadowBudget = Current == Tier.High ? 4 : Current == Tier.Medium ? 2 : 1;
            MuseumLighting.LampBudget = !Application.isMobilePlatform ? 64 : Current == Tier.High ? 26 : Current == Tier.Medium ? 20 : 14;
            if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset pipeline) return;
            lastWidth=lastHeight=0;
            UpdateResolution();
            pipeline.shadowDistance = Current == Tier.High ? 70f : Current == Tier.Medium ? 42f : 28f;
            pipeline.shadowCascadeCount = Current == Tier.High ? 3 : Current == Tier.Medium ? 2 : 1;
            ContactShading(pipeline, Current != Tier.Low);
        }

        private static int lastWidth,lastHeight;
        // Full-screen Retina can quadruple the scene workload in a single
        // resize. Keep the UI native and change the 3D buffer only on resize.
        public static void UpdateResolution()
        {
            int w=Screen.width,h=Screen.height;
            if(w<1 || h<1 || (w==lastWidth && h==lastHeight))return;
            if(GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset p)return;
            lastWidth=w;lastHeight=h;
            float preferred=Current==Tier.High?1f:Current==Tier.Medium?.85f:.72f;
            float budget=Application.isMobilePlatform ? 2304000f : 3686400f;
            float scale=Mathf.Clamp(Mathf.Min(preferred,Mathf.Sqrt(budget/(w*(float)h))),.5f,1f);
            int msaa=Current==Tier.Low ? 1 : Current==Tier.High && w*(long)h<=2600000L ? 4 : 2;
            if(!Mathf.Approximately(p.renderScale,scale))p.renderScale=scale;
            if(p.msaaSampleCount!=msaa)p.msaaSampleCount=msaa;
            Debug.Log($"Antep render {w}x{h}: scene {Mathf.RoundToInt(w*scale)}x{Mathf.RoundToInt(h*scale)}, MSAA {msaa}");
        }

        private static Tier Detect()
        {
            string forced = PlayerPrefs.GetString("antep-quality", "");
            if (forced == "low") return Tier.Low;
            if (forced == "medium") return Tier.Medium;
            if (forced == "high") return Tier.High;
            if (!Application.isMobilePlatform) return Tier.High;
            int memory = SystemInfo.systemMemorySize;
            bool modern = SystemInfo.graphicsDeviceType == GraphicsDeviceType.Metal || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Vulkan;
            if (!modern || memory < 3600) return Tier.Low;
            if (Application.platform == RuntimePlatform.IPhonePlayer && memory >= 5400) return Tier.High;
            return memory >= 7400 ? Tier.High : Tier.Medium;
        }

        /// <summary>Every skinned figure with Mesh LODs in a loaded scene (the halls come in additively) gets the phone bias.</summary>
        private static void PeopleDetail(Scene scene, LoadSceneMode mode)
        {
            if (!scene.isLoaded) return;
            foreach (var root in scene.GetRootGameObjects())
                foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (skin.sharedMesh && skin.sharedMesh.lodCount > 1) skin.meshLodSelectionBias = PhonePeopleLodBias;
        }

        /// <summary>The ambient-occlusion pass is a renderer feature; it has no public runtime switch per device.</summary>
        private static void ContactShading(UniversalRenderPipelineAsset pipeline, bool on)
        {
            var field = typeof(UniversalRenderPipelineAsset).GetField("m_RendererDataList", BindingFlags.NonPublic | BindingFlags.Instance);
            if (field?.GetValue(pipeline) is not ScriptableRendererData[] list) return;
            foreach (var data in list)
            {
                if (!data) continue;
                foreach (var feature in data.rendererFeatures)
                    if (feature is ScreenSpaceAmbientOcclusion) feature.SetActive(on);
            }
        }
    }
}
