using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AntepMuseum
{
    //     //
    // The speaker's face, in the speech box and beside the grandfather's lines on the hint line. The mouth
    // follows the voice: the manifest carries a mouth letter for every twentieth of a second of every clip
    // (MuseumVoice.MouthOf), and the face has one picture for each letter. A line without a voice (the
    // "Seslendirme" switch off, or a line that was withheld) moves the mouth from the letters being typed.
    // The eyes blink now and then.
    //
    // The pictures are built by Tools/Faces/build_faces.py from the accepted portraits of the character
    // prompt book: Resources/Faces/<slug>.png holds eight tiles (mouths A to G, then the blink) and
    // Resources/Faces/Faces.json says who can do what. A speaker whose mouth set has not been drawn yet
    // shows a still portrait (and blinks if the book has their blink); a speaker with no face shows the
    // speech box as it always was. Nothing here can stop a line from being shown or said.
    internal sealed partial class MuseumUI
    {
        private const float FaceSide = 132f;            // the portrait in the speech box, canvas units
        private const float FaceEdge = 8f;              // its gap to the box's left, top and bottom
        private const float FaceHintSide = 92f;         // the portrait beside the hint line
        private const float FaceTextFrom = 32f, FacePlateFrom = 28f;   // where the line and the name plate start without a face
        private const float FaceBlink = .13f;           // seconds the eyes stay shut
        private const float FaceTyped = .085f;          // without a voice a mouth shape is held this long

        [Serializable]
        private sealed class FaceList
        {
            public int tile = 256, columns = 4, rows = 2;
            public FaceEntry[] faces;
        }

        [Serializable]
        private sealed class FaceEntry
        {
            public string slug, speaker;
            public bool talks, blinks;
            public float[] eyes;                        // x0, y0, x1, y1 in the tile, as shares of its side from its top left corner
            [NonSerialized] public Texture2D picture;
            [NonSerialized] public bool asked;
        }

        /// <summary>One portrait on screen: its frame, the picture, and the strip that shuts the eyes.</summary>
        private sealed class FaceView
        {
            public RectTransform frame;
            public RawImage picture, eyes;
            public FaceEntry who;
            public string speaker;
            public int tile = -1;
            public float blinkAt, blinkUntil, heldUntil;
        }

        private FaceList faceList;
        private Dictionary<string, FaceEntry> faceTable;
        private FaceView faceTalk, faceHint;

        // ------------------------------------------------------------------ building

        /// <summary>HOOK at the end of BuildDialogue: the portrait of the speech box and the one beside the hint line, both hidden.</summary>
        private void BuildFaces()
        {
            faceTalk = FaceBuild(dialogueBox, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(FaceEdge + 2f, FaceEdge), FaceSide, 14f);
            // Beside the hint line: to its left, standing a little above it, fading with it.
            faceHint = FaceBuild(hint, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(-10f, 0f), FaceHintSide, 12f);
        }

        private static FaceView FaceBuild(RectTransform parent, Vector2 anchor, Vector2 pivot, Vector2 position, float side, float radius)
        {
            var view = new FaceView { frame = MuseumKit.Place(parent, "Speaker face", anchor, pivot, position, new Vector2(side, side)) };
            var window = Full(view.frame, "Window");
            MuseumKit.Fill(window, Dark, radius);
            window.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            view.picture = Full(window, "Face").gameObject.AddComponent<RawImage>();
            view.picture.raycastTarget = false;
            view.eyes = Full(window, "Eyes").gameObject.AddComponent<RawImage>();
            view.eyes.raycastTarget = false;
            view.eyes.enabled = false;
            MuseumKit.Outline(view.frame, new Color(MuseumKit.Brass.r, MuseumKit.Brass.g, MuseumKit.Brass.b, .7f), radius, 1.5f);
            MuseumKit.Shadow(view.frame, radius, 12f, 3f, .4f);
            view.frame.gameObject.SetActive(false);
            return view;
        }

        // ------------------------------------------------------------------ who has a face

        /// <summary>The face of a speaker by the name the story gives them, with its picture loaded; null when they have none.</summary>
        private FaceEntry FaceOf(string speaker)
        {
            if (string.IsNullOrEmpty(speaker)) return null;
            if (faceTable == null)
            {
                faceTable = new Dictionary<string, FaceEntry>(StringComparer.Ordinal);
                try
                {
                    var listing = Resources.Load<TextAsset>("Faces/Faces");
                    faceList = listing ? JsonUtility.FromJson<FaceList>(listing.text) : null;
                    if (faceList?.faces != null)
                        foreach (var face in faceList.faces)
                            if (face != null && !string.IsNullOrEmpty(face.speaker) && !string.IsNullOrEmpty(face.slug)) faceTable[face.speaker] = face;
                }
                catch (Exception problem) { Debug.LogException(problem); }
            }
            if (!faceTable.TryGetValue(speaker, out var found)) return null;
            if (!found.asked)
            {
                found.asked = true;
                try { found.picture = Resources.Load<Texture2D>("Faces/" + found.slug); }
                catch (Exception problem) { Debug.LogException(problem); }
            }
            return found.picture ? found : null;
        }

        /// <summary>The part of a face's picture that holds tile <paramref name="index"/>, half a texel in from its edges.</summary>
        private Rect FaceTile(FaceEntry face, int index)
        {
            int columns = Mathf.Max(1, faceList.columns), rows = Mathf.Max(1, faceList.rows);
            index = Mathf.Clamp(index, 0, columns * rows - 1);
            float w = 1f / columns, h = 1f / rows;
            float x = .5f / Mathf.Max(1, face.picture.width), y = .5f / Mathf.Max(1, face.picture.height);
            return new Rect(index % columns * w + x, 1f - (index / columns + 1) * h + y, w - 2f * x, h - 2f * y);
        }

        private void FaceSet(FaceView view, FaceEntry face, string speaker)
        {
            view.speaker = speaker;
            if (view.who == face) { Show(view.frame, face != null); return; }
            view.who = face;
            view.tile = -1;
            view.eyes.enabled = false;
            Show(view.frame, face != null);
            if (face == null) return;
            view.picture.texture = face.picture;
            view.picture.uvRect = FaceTile(face, 0);
            view.tile = 0;
            view.blinkAt = Time.unscaledTime + UnityEngine.Random.Range(1.4f, 3.2f);
            view.blinkUntil = 0f;
            bool lids = face.blinks && face.eyes != null && face.eyes.Length == 4 && face.eyes[2] > face.eyes[0] && face.eyes[3] > face.eyes[1];
            if (!lids) return;
            // The strip over the eyes shows the same part of the last tile, the one with the eyes shut.
            var e = face.eyes;
            var strip = view.eyes.rectTransform;
            strip.anchorMin = new Vector2(e[0], 1f - e[3]);
            strip.anchorMax = new Vector2(e[2], 1f - e[1]);
            strip.offsetMin = strip.offsetMax = Vector2.zero;
            Rect shut = FaceTile(face, faceList.columns * faceList.rows - 1);
            view.eyes.texture = face.picture;
            view.eyes.uvRect = new Rect(shut.x + e[0] * shut.width, shut.y + (1f - e[3]) * shut.height, (e[2] - e[0]) * shut.width, (e[3] - e[1]) * shut.height);
        }

        /// <summary>Draws the mouth shape (0 A … 6 G) and lets the eyes blink.</summary>
        private void FaceDraw(FaceView view, int mouth, float now)
        {
            var face = view.who;
            if (face == null) return;
            mouth = face.talks ? Mathf.Clamp(mouth, 0, 6) : 0;
            if (mouth != view.tile)
            {
                view.tile = mouth;
                view.picture.uvRect = FaceTile(face, mouth);
            }
            if (!face.blinks || view.eyes.texture == null) return;
            if (now >= view.blinkAt)
            {
                view.blinkUntil = now + FaceBlink;
                view.blinkAt = now + UnityEngine.Random.Range(2.4f, 5.4f);
            }
            bool shut = now < view.blinkUntil && !MuseumMotion.Reduced;
            if (view.eyes.enabled != shut) view.eyes.enabled = shut;
        }

        /// <summary>The mouth of a speaker now: from their voice while it is heard, else -1.</summary>
        private static int FaceVoiced(string speaker)
        {
            int shape = MuseumVoice.MouthOf(speaker);     // 0 rest, 1 to 7 for A to G, -1 when no voice of theirs is in hand
            return shape < 0 ? -1 : shape == 0 ? 0 : shape - 1;
        }

        /// <summary>A mouth for a letter, for a line that is typed without a voice. Turkish vowels open it, lips close it.</summary>
        private static int FaceLetter(char letter)
        {
            switch (char.ToLowerInvariant(letter))
            {
                case 'a': case 'â': return 3;                               // D, wide
                case 'e': case 'i': case 'ı': case 'î': case 'İ': return 2; // C, open
                case 'o': case 'ö': return 4;                               // E, round
                case 'u': case 'ü': case 'û': return 5;                     // F, forward
                case 'f': case 'v': return 6;                               // G, teeth on the lip
                case 'm': case 'b': case 'p': return 0;                     // A, shut
            }
            return char.IsLetter(letter) ? 1 : 0;                            // B for every other sound, shut between words
        }

        // ------------------------------------------------------------------ the speech box

        /// <summary>HOOK in Dialogue, after VoiceLine: the speech box shows this speaker's face, or closes up when they have none.</summary>
        private void FaceLine(string speaker)
        {
            if (faceTalk == null) return;
            var face = FilmSpeaks ? null : FaceOf(speaker);
            FaceSet(faceTalk, face, speaker);
            float shift = face != null ? FaceSide + FaceEdge + 8f : 0f;
            var words = lineText.rectTransform;
            if (!Mathf.Approximately(words.offsetMin.x, FaceTextFrom + shift))
            {
                words.offsetMin = new Vector2(FaceTextFrom + shift, words.offsetMin.y);
                speakerPlate.anchoredPosition = new Vector2(FacePlateFrom + shift, speakerPlate.anchoredPosition.y);
            }
        }

        /// <summary>HOOK in TickDialogue: the mouth follows the voice; without one it follows the letters as they are typed.</summary>
        private void FaceTick()
        {
            if (faceTalk?.who == null || !dialogueOn) return;
            float now = Time.unscaledTime;
            int mouth = FaceVoiced(faceTalk.speaker);
            if (mouth < 0)
            {
                // No voice of theirs: the typewriter is the speaker. A shape is held for a moment so the mouth does not flutter.
                if (now < faceTalk.heldUntil) mouth = faceTalk.tile;
                else
                {
                    string line = lineText.text;
                    int at = Mathf.FloorToInt(typed);
                    mouth = !lineComplete && at >= 0 && at < line.Length ? FaceLetter(line[at]) : 0;
                    faceTalk.heldUntil = now + FaceTyped;
                }
            }
            FaceDraw(faceTalk, mouth, now);
        }

        // ------------------------------------------------------------------ the hint line

        /// <summary>HOOK in VoiceHint: a voice says the hint line, so its speaker's face stands beside it.</summary>
        private void FaceHintBegin(string speaker)
        {
            if (faceHint == null) return;
            FaceSet(faceHint, voiceHintTicket != 0 ? FaceOf(speaker) : null, speaker);
        }

        /// <summary>HOOK in TickNotices: the face beside the hint line speaks with the voice and leaves with the line.</summary>
        private void FaceHintTick(float now)
        {
            if (faceHint?.who == null) return;
            if (!hintOn || voiceHintTicket == 0 || !HintShows(voiceHintLine)) { FaceSet(faceHint, null, null); return; }
            FaceDraw(faceHint, Mathf.Max(0, FaceVoiced(faceHint.speaker)), now);
        }
    }
}
