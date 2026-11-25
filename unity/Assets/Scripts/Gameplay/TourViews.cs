using System;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    /// <summary>
    /// Modular settings grid builder assembled from the runtime interface kit.
    /// Layout adapts proportionally to the panel width.
    /// </summary>
    internal static class TourViews
    {
        /// <summary>One settings tile: label, live value callback, and toggle action.</summary>
        public readonly struct Setting
        {
            public readonly string Name;
            public readonly Func<string> Value;
            public readonly Action Change;
            public Setting(string name, Func<string> value, Action change) { Name = name; Value = value; Change = change; }
        }

        private const float TileHeight = 56f;

        public static float SettingsHeight(int count) => (count + 1) / 2 * (TileHeight + 8f) - 8f;

        /// <summary>
        /// Builds a two-column grid of setting tiles that update their labels in place on tap.
        /// </summary>
        public static void Settings(RectTransform stage, Setting[] settings)
        {
            const float gap = 8f;
            float width = stage.rect.width > 120f ? stage.rect.width : 560f;
            float tileWidth = (width - gap) * .5f;
            for (int i = 0; i < settings.Length; i++)
            {
                var setting = settings[i];
                Text value = null;
                Button tile = null;
                tile = MuseumKit.Tap(stage, "Setting " + setting.Name, "", Vector2.up, Vector2.up,
                    new Vector2(i % 2 * (tileWidth + gap), -(i / 2) * (TileHeight + gap)), new Vector2(tileWidth, TileHeight), () =>
                    {
                        setting.Change();
                        value.text = setting.Value();
                        MuseumKit.Pulse((RectTransform)tile.transform);
                    });
                var name = MuseumKit.Box(tile.transform, "Name", Vector2.zero, new Vector2(.56f, 1), new Vector2(16, 0), Vector2.zero);
                Shrink(MuseumKit.Label(name, setting.Name, 15, MuseumKit.Parchment), 11);
                var state = MuseumKit.Box(tile.transform, "Value", new Vector2(.56f, 0), Vector2.one, Vector2.zero, new Vector2(-16, 0));
                value = Shrink(MuseumKit.Label(state, setting.Value(), 15, MuseumKit.Brass, TextAnchor.MiddleRight, true), 11);
            }
        }

        private static Text Shrink(Text text, int minSize)
        {
            MuseumKit.Fit(text, minSize);
            return text;
        }
    }
}
