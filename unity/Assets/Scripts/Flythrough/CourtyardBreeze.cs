using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Shared breeze for the courtyard foliage. Scene time stops with gameplay. While the
    /// outdoor room tone is playing, the leaves follow the very gusts the visitor hears.
    /// </summary>
    public sealed class CourtyardBreeze : MonoBehaviour
    {
        [SerializeField] private Vector2 worldDirection = new(0.83f, 0.56f);
        [Range(0f, 1f)] [SerializeField] private float strength = .65f;
        private static readonly int Breeze = Shader.PropertyToID("_AntepBreeze");
        private static readonly int BreezeTime = Shader.PropertyToID("_AntepBreezeTime");
        private const string ReduceMotionSetting = "antep-reduce-motion";
        private bool reduceMotion;
        private float gust = .68f;

        private void OnEnable() => reduceMotion = PlayerPrefs.GetInt(ReduceMotionSetting, 0) != 0;

        public void SetReducedMotion(bool reduced) => reduceMotion = reduced;

        private void LateUpdate()
        {
            float now = Time.time;
            float heard = SoundRig.Gust;
            // With no wind sounding (indoors, or before the tone is ready) the breeze keeps its own slow rhythm.
            float target = heard >= 0f ? .38f + .62f * heard : .68f + .23f * Mathf.Sin(now * .64f) + .09f * Mathf.Sin(now * 1.23f + .7f);
            gust = Mathf.Lerp(gust, target, 1f - Mathf.Exp(-3f * Time.deltaTime));

            // A gust also swings the wind a few degrees, so the trees do not all lean along one line.
            var heading = worldDirection.sqrMagnitude > .0001f ? worldDirection.normalized : Vector2.right;
            float veer = reduceMotion ? 0f : .14f * (gust - .68f) + .05f * Mathf.Sin(now * .31f);
            float cos = Mathf.Cos(veer), sin = Mathf.Sin(veer);
            var direction = new Vector2(heading.x * cos - heading.y * sin, heading.x * sin + heading.y * cos);

            float amplitude = reduceMotion ? .25f : 1f;
            Shader.SetGlobalVector(Breeze, new Vector4(direction.x, direction.y, strength * gust * amplitude, 0f));
            Shader.SetGlobalFloat(BreezeTime, now);
        }

        private void OnDisable() => Shader.SetGlobalVector(Breeze, Vector4.zero);
    }
}
