using System;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Keeps the interface alive from the engine's own loop. It runs after other scripts,
    /// so world pins are placed once the camera has finished moving for the frame.
    /// </summary>
    [DefaultExecutionOrder(30000)]
    internal sealed class MuseumUIDriver : MonoBehaviour
    {
        private Action tick, beforeDraw;

        public void Bind(Action everyFrame, Action afterCamera)
        {
            tick = everyFrame;
            beforeDraw = afterCamera;
        }

        private void Update() => tick?.Invoke();
        private void LateUpdate() => beforeDraw?.Invoke();
    }
}
