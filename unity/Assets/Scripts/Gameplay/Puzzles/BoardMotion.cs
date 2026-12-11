using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Per-frame clock for one board. It lives on the board's own object, so it runs while the panel
    /// is open (the game loop is idle then), stops with the board, and uses unscaled time.
    /// </summary>
    internal sealed class BoardMotion : MonoBehaviour
    {
        /// <summary>Called every frame with the unscaled frame time in seconds.</summary>
        public Action<float> Frame;
        /// <summary>True when the player asked for reduced motion; boards then skip decorative movement.</summary>
        public bool Reduced { get; private set; }
        private Action later;
        private float wait;

        private void Awake() => Reduced = PlayerPrefs.GetInt("antep-reduce-motion", 0) != 0;

        /// <summary>Runs an action once after a pause. A second call replaces the first.</summary>
        public void After(float seconds, Action action) { wait = seconds; later = action; }

        private void Update()
        {
            float seconds = Mathf.Min(Time.unscaledDeltaTime, .1f);
            Frame?.Invoke(seconds);
            if (later == null) return;
            wait -= seconds;
            if (wait > 0) return;
            var action = later; later = null;
            action();
        }
    }
}
