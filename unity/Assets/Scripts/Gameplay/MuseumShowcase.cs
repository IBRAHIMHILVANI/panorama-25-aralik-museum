using System;
using System.Collections;
using System.IO;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Unattended tour capture harness (-antep-preview): walks the recorded route across all
    /// nine halls and saves verification screenshots for visual regression checks.
    /// </summary>
    public sealed partial class MuseumGame
    {
        private bool demoPlaying, showcaseThird;
        private float demoWait = 1e10f;

        private void DemoUpdate()
        {
            if (demoPlaying || Time.unscaledTime < demoWait) return;
            demoPlaying = true;
            showcaseThird = Array.IndexOf(Environment.GetCommandLineArgs(), "-antep-third") >= 0;
            StartCoroutine(RunTourPreview());
        }

        private IEnumerator RunTourPreview()
        {
            string outDir = Path.Combine(Application.persistentDataPath, "tour-preview");
            Directory.CreateDirectory(outDir);
            Begin(true);
            yield return new WaitForSecondsRealtime(2f);
            for (int i = 0; i < Stops.Length; i++)
            {
                Jump(Stops[i].index);
                while (busy) yield return null;
                yield return new WaitForSecondsRealtime(1.5f);
                ScreenCapture.CaptureScreenshot(Path.Combine(outDir, $"stop_{i:00}.png"));
                yield return new WaitForSecondsRealtime(0.5f);
            }
            Debug.Log($"Antep tour preview: captured {Stops.Length} stops to {outDir}.");
            demoPlaying = false;
            Application.Quit();
        }
    }
}
