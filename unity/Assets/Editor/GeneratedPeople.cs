using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Brings GENERATED people into the cast: figures made from pictures by a 3D service and
    /// rigged automatically. Who exists, which role each plays, how tall each stands and how
    /// generated people stand is data: <see cref="Listing"/>. A new person needs a line there
    /// and no code (Tools/add_person.py copies a staged person in and writes that line).
    ///
    /// python3 Tools/prepare_people.py writes &lt;id&gt;/&lt;id&gt;.glb, _color and _gloss from the delivery
    /// python3 Tools/add_person.py &lt;id&gt; copies a staged, prepared person in and lists them
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.GeneratedPeople.Report
    ///
    /// For a listed person this class builds, beside the prepared files:
    /// &lt;id&gt;_Mesh.asset the skinned mesh without what the game never uses, with levels of detail, not kept in memory twice
    /// &lt;id&gt;_Avatar.asset a Unity Humanoid avatar: a T-pose reference, tuned until the person's standing clip stands them right
    /// &lt;id&gt;.mat URP Lit from the person's own colour picture
    /// &lt;id&gt;.prefab the figure <see cref="CharacterCast"/> casts, resting as delivered
    /// and, once for everybody, the standing motion of generated people (<see cref="MotionFolder"/>):
    /// the game's controller with Idle, IdleLook and the clips named in the listing replaced by a
    /// calm stance baked from the motion library. Everything is rebuilt only when what it is made
    /// from changes (<see cref="Version"/>, the build fields of the listing, the prepared files,
    /// the motion library, the mannequin avatar).
    /// </summary>
    internal static class GeneratedPeople
    {
        internal const string Folder = "Assets/Art/People";
        internal const string Listing = Folder + "/People.json";
        internal const string MotionFolder = Folder + "/Motion";
        private const string Lit = "Universal Render Pipeline/Lit";
        // Raise to rebuild every person and the standing motion after a change to this file.
        private const int Version = 11;
        // A face is read from a conversation's distance. Desktop keeps half the delivered picture;
        // phones a quarter, the house size of scanned people (a face at 1.2 m showed no difference
        // between 2048, 1024 and 512 in the review), in the phones' own block compression.
        private const int ColourSize = 2048, PhoneColourSize = 1024, GlossSize = 512;
        // Levels of detail cut into the mesh at import: the delivery, then about a half, a quarter,
        // an eighth and a sixteenth of its triangles. Unity picks one by screen size.
        private const int MeshLodLimit = 4;
        // The game's own standing clip, used when the listing names no standing motion.
        private const string GameIdle = MotionForge.Clips + "/Idle.anim";
        // Hanging arms: how far forward of straight down the upper arm swings and how much the elbow bends.
        private const float ArmForward = 4f, ElbowBend = 14f;
        private const int Rate = 30;

        [Serializable] private sealed class Roster { public Standing standing; public Entry[] people; }

        /// <summary>
        /// How generated people stand, for everybody: a clip of the motion library for the legs
        /// and the stance, with optional edits, and the game's clips that are played over those legs.
        /// </summary>
        [Serializable]
        internal sealed class Standing
        {
            /// <summary>Clip of the motion library the standing motion is made from (its name in UAL1_RM.glb).</summary>
            public string clip;
            /// <summary>Stand the trunk up about the hip joints, legs where the clip has them (takes a counter lean out).</summary>
            public bool upright;
            /// <summary>When above 0: the arms hang at the sides this many degrees out from the body.</summary>
            public float armsOut;
            /// <summary>Degrees the head is raised in the standing clip.</summary>
            public float headUp;
            /// <summary>The game's clips whose upper body is played over the standing legs (Talk, Interact).</summary>
            public string[] sameLegs;
            /// <summary>
            /// The game's clips of which only the arms, from the collar bones out, are played over the whole standing body.
            /// the library's Counter_Show, which every keeper plays on the second line of a talk, spread
            /// the arms and at the same time bent the trunk 12 degrees to one side, bowed it 10 forward and threw the face
            /// 20 to 30 degrees up toward the ceiling (PeopleCapture.Check, Logs/look/people/check-before): with its arms only,
            /// the person opens the arms upright and the look-at keeps the face on the visitor.
            /// </summary>
            public string[] armsOnly;
        }

        [Serializable]
        private sealed class Entry
        {
            public string id, name, source;
            /// <summary>Who this person plays: titles of CharacterCast's rows ("textile witness") or names of Quest.Keepers ("Sabri").</summary>
            public string[] roles;
            /// <summary>Standing height to the crown of the head, without headwear, in metres.</summary>
            public float stature;
            /// <summary>How far a hat rises above the crown, in metres. The figure's top is stature + hat.</summary>
            public float hat;
            /// <summary>Draw outer faces only. Leave false for figures with open shells such as coats.</summary>
            public bool singleSided;
            /// <summary>
            /// Degrees the arms hang closer to the body than the mannequin's in every clip. The motion
            /// set was made on a broad-chested mannequin that carries its arms wide; on a slight
            /// figure that reads as a gunfighter. 0 keeps the clips as they are.
            /// </summary>
            public float armsIn;
            /// <summary>Optional: humanoid bones the automatic mapping gets wrong or cannot find.</summary>
            public Pair[] bones;
            /// <summary>
            /// Optional: how this person stands, instead of the listing's "standing". "game" keeps the
            /// game's own clips; a clip name of the motion library is played as it is (a witness behind
            /// a case top can lean on it with "Counter_Idle_Loop").
            /// </summary>
            public string standing;
        }

        /// <summary>
        /// PEOPLE REST 22 Nov: optional "lamp" of a listing entry, read apart from <see cref="Entry"/> so that the build
        /// recipe of every person stays as it was (nothing is rebuilt): the strength of the keeper's own lamp for a person
        /// whose mark no gallery lamp reaches, a soft, shadowless spot on the face that burns with the kandil
        /// (CampaignProps.PropsKeeper builds it, MuseumKeeper.Set lights it). 0 or absent: no lamp, as for everybody else.
        /// </summary>
        [Serializable] private sealed class Lamps { public LampEntry[] people; }
        [Serializable] private sealed class LampEntry { public string id; public float lamp; }

        [Serializable] private sealed class Pair { public string human, bone; }

        /// <summary>What the cast needs to know about a generated person.</summary>
        internal sealed class Person
        {
            public string id, name, folder;
            public GameObject prefab;
            public Avatar avatar;
            /// <summary>The controller the person moves with: the standing motion of generated people, or null for the game's own.</summary>
            public RuntimeAnimatorController motion;
            /// <summary>Crown of the head, and the top of the whole figure with its hat, in metres.</summary>
            public float stature, top;
            /// <summary>What the built assets were made from; they are rebuilt when it changes.</summary>
            internal string signature;
        }

        private static readonly Dictionary<string, Person> Built = new Dictionary<string, Person>();

        // ------------------------------------------------------------------ casting

        /// <summary>
        /// The generated person who plays row <paramref name="row"/> of the cast, or null when nobody is
        /// listed for it. Throws when the listing names a role the cast does not have, or puts a person
        /// on a row the story gives to somebody else.
        /// </summary>
        internal static Person For(int row)
        {
            var people = Read(out var roster);
            var plays = Plays(people);
            var entry = people.FirstOrDefault(e => plays[e].Contains(row));
            return entry == null ? null : Take(entry, roster, false);
        }

        /// <summary>
        /// PEOPLE REST 22 Nov: the strength of the keeper's lamp the listing asks for the person who plays row
        /// <paramref name="row"/> (0 when nobody generated plays it or no lamp is asked for). Reads the listing only.
        /// </summary>
        internal static float LampFor(int row)
        {
            var people = Read(out _);
            var plays = Plays(people);
            var entry = people.FirstOrDefault(e => plays[e].Contains(row));
            if (entry == null) return 0f;
            var lamps = JsonUtility.FromJson<Lamps>(File.ReadAllText(Listing));
            float power = lamps?.people?.FirstOrDefault(l => l.id == entry.id)?.lamp ?? 0f;
            return power > 0f ? power : 0f;
        }

        /// <summary>Everybody listed, built when needed.</summary>
        internal static IEnumerable<Person> Everyone()
        {
            var people = Read(out var roster);
            Plays(people);
            return people.Select(e => Take(e, roster, false)).ToArray();
        }

        /// <summary>Imports everyone listed and logs whom each plays, the humanoid mapping and what each person costs a phone.</summary>
        public static void Report()
        {
            var people = Read(out var roster);
            var plays = Plays(people);
            var lines = new List<string>();
            foreach (var entry in people)
            {
                var person = Take(entry, roster, false);
                lines.Add(Describe(entry, person, plays[entry]));
            }
            Debug.Log("GENERATED PEOPLE\n" + (lines.Count == 0 ? "  nobody is listed in " + Listing : string.Join("\n", lines)));
        }

        /// <summary>Rebuilds everyone listed and the standing motion from the prepared files, whatever was built before.</summary>
        public static void Rebuild()
        {
            Stands.Clear();
            var people = Read(out var roster);
            Plays(people);
            foreach (var entry in people) Take(entry, roster, true);
            Report();
        }

        private static Entry[] Read(out Roster roster)
        {
            roster = File.Exists(Listing) ? JsonUtility.FromJson<Roster>(File.ReadAllText(Listing)) : null;
            var people = roster?.people ?? Array.Empty<Entry>();
            foreach (var entry in people)
            {
                if (string.IsNullOrWhiteSpace(entry.id) || entry.id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || entry.id.Contains(" "))
                    throw new InvalidDataException($"{Listing}: every person needs an id usable as a folder name (found '{entry.id}').");
                if (!(entry.stature > 1f && entry.stature < 2.2f))
                    throw new InvalidDataException($"{Listing}: {entry.id} needs a stature in metres (found {entry.stature}).");
                if (entry.hat < 0f || entry.hat > .6f)
                    throw new InvalidDataException($"{Listing}: {entry.id} has a hat of {entry.hat} m; it is the height above the crown, 0 to 0.6.");
            }
            var twice = people.GroupBy(e => e.id).FirstOrDefault(g => g.Count() > 1);
            if (twice != null) throw new InvalidDataException($"{Listing}: {twice.Key} is listed twice.");
            return people;
        }

        /// <summary>Letters and digits of a name, lower case, Turkish letters folded ("Kâtip Sabri" reads "katipsabri").</summary>
        private static string Fold(string text)
        {
            var folded = new StringBuilder();
            foreach (char c in (text ?? "").ToLowerInvariant())
            {
                char plain = c switch { 'â' => 'a', 'ı' => 'i', 'î' => 'i', 'ş' => 's', 'ğ' => 'g', 'ü' => 'u', 'û' => 'u', 'ö' => 'o', 'ç' => 'c', _ => c };
                if (char.IsLetterOrDigit(plain)) folded.Append(plain);
            }
            return folded.ToString();
        }

        /// <summary>
        /// The cast rows each listed person plays. A role is a title of CharacterCast's table or the
        /// name of a person of Quest.Keepers. A title says which row; the story says who that row is,
        /// so a person put on the row of somebody else is refused (titles were renamed and reordered
        /// when the approved story came in: "desk witness" is Hanife's row, not Sabri's).
        /// </summary>
        private static Dictionary<Entry, int[]> Plays(Entry[] people)
        {
            string[] titles = CharacterCast.Titles;
            var result = new Dictionary<Entry, int[]>();
            var taken = new Dictionary<int, string>();
            string Titles() => string.Join(", ", titles.Select((t, i) => $"{i} '{t}'"));
            foreach (var entry in people)
            {
                var rows = new List<int>();
                string who = Fold(entry.id) + " " + Fold(entry.name);
                foreach (string named in entry.roles ?? Array.Empty<string>())
                {
                    string role = (named ?? "").Trim();
                    if (role.Length == 0) continue;
                    int row = Array.FindIndex(titles, t => string.Equals(t, role, StringComparison.OrdinalIgnoreCase));
                    bool byPerson = false;
                    if (row < 0)
                    {
                        var keeper = Quest.Keepers.Where(k => Fold(k.Id.ToString()) == Fold(role)).ToArray();
                        if (keeper.Length == 1) { row = keeper[0].Role; byPerson = true; }
                    }
                    if (row < 0 || row >= titles.Length)
                        throw new InvalidDataException($"{Listing}: {entry.id} plays '{role}', which is neither a row of CharacterCast.Cast ({Titles()}) " +
                            $"nor a person of Quest.Keepers ({string.Join(", ", Quest.Keepers.Select(k => k.Id))}).");
                    var story = Quest.Keepers.Where(k => k.Role == row).Select(k => k.Id.ToString()).ToArray();
                    if (!byPerson && story.Length > 0 && !story.Any(k => who.Contains(Fold(k))))
                    {
                        var own = Quest.Keepers.Where(k => who.Contains(Fold(k.Id.ToString())))
                            .Select(k => $"{k.Id} plays row {k.Role} '{titles[k.Role]}'").ToArray();
                        throw new InvalidDataException($"{Listing}: {entry.id} ({entry.name}) is listed for '{titles[row]}', row {row}, which the story gives to " +
                            $"{string.Join(" and ", story)}{(own.Length > 0 ? "; " + string.Join(", ", own) : "")}. " +
                            "Name the role by the person (\"roles\": [\"Sabri\"]) or by the title of their own row.");
                    }
                    if (taken.TryGetValue(row, out string other) && other != entry.id)
                        throw new InvalidDataException($"{Listing}: row {row} '{titles[row]}' is given to both {other} and {entry.id}.");
                    taken[row] = entry.id;
                    if (!rows.Contains(row)) rows.Add(row);
                }
                result[entry] = rows.ToArray();
            }
            return result;
        }

        private static string Dir(Entry entry) => $"{Folder}/{entry.id}";
        private static string At(Entry entry, string suffix) => $"{Dir(entry)}/{entry.id}{suffix}";

        /// <summary>Only what changes the built assets: renaming a person or giving them another role rebuilds nothing.</summary>
        private static string Recipe(Entry e) => JsonUtility.ToJson(new Entry
        {
            id = e.id, singleSided = e.singleSided, armsIn = e.armsIn, bones = e.bones, standing = (e.standing ?? "").Trim()
        });

        private static Person Take(Entry entry, Roster roster, bool force)
        {
            string model = At(entry, ".glb");
            string prefabPath = At(entry, ".prefab"), avatarPath = At(entry, "_Avatar.asset");
            var stand = Motion(entry, roster?.standing, force);
            if (!File.Exists(model))
            {
                // The prepared model is not in this checkout (an ignored file), but what was built from it is:
                // cast the built figure and rebuild nothing.
                var builtPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                var builtAvatar = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath);
                if (builtPrefab && builtAvatar && builtAvatar.isValid && builtAvatar.isHuman && Complete(builtPrefab))
                {
                    Debug.LogWarning($"Generated people: {model} is missing; {entry.id} is cast from the figure built before ({prefabPath}). " +
                        $"Run `python3 Tools/prepare_people.py {entry.id}` to rebuild it from the delivery.");
                    return Answer(entry, new Person { prefab = builtPrefab, avatar = builtAvatar, motion = stand.controller });
                }
                throw new FileNotFoundException($"{entry.id}: {model} is missing and no complete figure was built before. Run `python3 Tools/prepare_people.py {entry.id}` to prepare the delivery" +
                    (string.IsNullOrEmpty(entry.source) ? " (and name its `source` in " + Listing + ")." : $" ({entry.source})."));
            }
            string colour = Picture(entry, "_color");
            if (colour == null)
                throw new FileNotFoundException($"{entry.id}: {Dir(entry)} has no {entry.id}_color.jpg or .png. Run Tools/prepare_people.py again.");
            string gloss = Picture(entry, "_gloss");
            string signature = string.Join("|", Version, Recipe(entry), Digest(model), Digest(colour), gloss == null ? "-" : Digest(gloss),
                stand.signature, File.Exists(MotionForge.AvatarPath) ? Digest(MotionForge.AvatarPath) : "-");

            if (!force && Built.TryGetValue(entry.id, out var known) && known.prefab && known.avatar && known.signature == signature)
                return Answer(entry, known);
            if (!force && AssetImporter.GetAtPath(prefabPath) is AssetImporter stamp && stamp.userData == signature)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath);
                if (prefab && avatar && avatar.isValid && avatar.isHuman && Complete(prefab))
                    return Answer(entry, Built[entry.id] = new Person { signature = signature, prefab = prefab, avatar = avatar, motion = stand.controller });
            }
            var made = Build(entry, model, colour, gloss, stand);
            made.signature = signature;
            made.motion = stand.controller;
            var importer = AssetImporter.GetAtPath(prefabPath);
            importer.userData = signature;
            importer.SaveAndReimport();
            made.prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            return Answer(entry, Built[entry.id] = made);
        }

        private static bool Complete(GameObject prefab) =>
            prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true) is var skins && skins.Length > 0 && skins.All(s => s.sharedMesh && s.sharedMaterials.All(m => m));

        private static Person Answer(Entry entry, Person built) => new Person
        {
            id = entry.id, name = string.IsNullOrEmpty(entry.name) ? entry.id : entry.name, folder = Dir(entry),
            prefab = built.prefab, avatar = built.avatar, motion = built.motion, stature = entry.stature, top = entry.stature + entry.hat
        };

        private static string Picture(Entry entry, string suffix) =>
            new[] { ".jpg", ".png" }.Select(e => At(entry, suffix + e)).FirstOrDefault(File.Exists);

        private static string Digest(string path)
        {
            using var md5 = MD5.Create();
            using var file = File.OpenRead(path);
            return BitConverter.ToString(md5.ComputeHash(file)).Replace("-", "").Substring(0, 16);
        }

        // ------------------------------------------------------------------ standing motion

        /// <summary>The motion a person stands, talks and glances with, and the clip their stance is tuned on.</summary>
        private sealed class Stand
        {
            public AnimatorOverrideController controller;
            public AnimationClip tuning;
            public string signature, label;
        }

        private static readonly Dictionary<string, Stand> Stands = new Dictionary<string, Stand>();

        private static Stand Motion(Entry entry, Standing shared, bool force)
        {
            string own = (entry.standing ?? "").Trim();
            if (string.Equals(own, "game", StringComparison.OrdinalIgnoreCase) || (own.Length == 0 && string.IsNullOrWhiteSpace(shared?.clip)))
            {
                var idle = AssetDatabase.LoadAssetAtPath<AnimationClip>(GameIdle);
                return new Stand { tuning = idle, label = "the game's Idle", signature = "game:" + (File.Exists(GameIdle) ? Digest(GameIdle) : "-") };
            }
            // A clip named for one person is played as it is; the listing's standing is baked with its edits.
            var recipe = own.Length > 0 ? new Standing { clip = own, sameLegs = Array.Empty<string>() } : shared;
            string key = own.Length > 0 ? own : "Standing";
            string cache = key + JsonUtility.ToJson(recipe);
            if (!force && Stands.TryGetValue(cache, out var known) && known.controller && known.tuning) return known;
            return Stands[cache] = Bake(key, recipe, force);
        }

        private static Stand Bake(string key, Standing recipe, bool force)
        {
            if (key.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                throw new InvalidDataException($"{Listing}: '{key}' cannot name a standing clip.");
            string folder = $"{MotionFolder}/{key}", controllerPath = $"{MotionFolder}/{key}.overrideController";
            foreach (string need in new[] { MotionForge.Source, MotionForge.AvatarPath, MotionForge.Index })
                if (!File.Exists(need)) throw new FileNotFoundException($"Generated people: the standing motion is baked from the motion library; {need} is missing. Run MotionForge.Run.");
            string signature = string.Join("|", Version, key, JsonUtility.ToJson(recipe), Digest(MotionForge.Source), Digest(MotionForge.AvatarPath), Digest(MotionForge.Index));
            string[] armsOnly = recipe.armsOnly ?? Array.Empty<string>();
            string[] names = new[] { "Idle" }.Concat(recipe.sameLegs ?? Array.Empty<string>()).Concat(armsOnly).Distinct().ToArray();
            string label = $"{recipe.clip}{(recipe.upright ? ", stood upright" : "")}{(recipe.armsOut > 0f ? $", arms {recipe.armsOut:0.#} deg out" : "")}" +
                $"{(recipe.headUp != 0f ? $", head {recipe.headUp:+0.#;-0.#} deg up" : "")}{((recipe.sameLegs?.Length ?? 0) > 0 ? $"; {string.Join(", ", recipe.sameLegs)} on the same legs" : "")}" +
                $"{(armsOnly.Length > 0 ? $"; the arms of {string.Join(", ", armsOnly)} on the standing body" : "")}";

            var existing = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(controllerPath);
            if (!force && existing && AssetImporter.GetAtPath(controllerPath)?.userData == signature &&
                names.All(n => AssetDatabase.LoadAssetAtPath<AnimationClip>($"{folder}/{n}.anim")))
                return new Stand { controller = existing, tuning = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{folder}/Idle.anim"), signature = signature, label = label };

            var model = AssetDatabase.LoadAssetAtPath<GameObject>(MotionForge.Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath);
            var library = AssetDatabase.LoadAllAssetsAtPath(MotionForge.Source).OfType<AnimationClip>().GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            var catalog = JsonUtility.FromJson<MotionForge.Catalog>(File.ReadAllText(MotionForge.Index)).clips.ToDictionary(c => c.name);
            if (!model || !avatar || !avatar.isValid || !avatar.isHuman) throw new InvalidDataException("Generated people: the motion library or the mannequin avatar did not load.");
            if (!library.TryGetValue(recipe.clip, out var legs))
                throw new InvalidDataException($"{Listing}: the standing clip '{recipe.clip}' is not in {MotionForge.Source}. Its clips: {string.Join(", ", library.Keys.OrderBy(k => k))}.");
            Directory.CreateDirectory(folder);

            var actor = Object.Instantiate(model);
            actor.name = "Standing motion";
            try
            {
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                var bones = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                Transform B(string name) => bones.TryGetValue(name, out var t) ? t : throw new InvalidDataException($"Generated people: the library skeleton has no bone {name}.");
                var root = B("root");
                if (library.TryGetValue("A_TPose", out var rest)) rest.SampleAnimation(actor, 0f);
                Vector3 rootPosition = root.localPosition;
                Quaternion rootRotation = root.localRotation, pelvisRest = B("pelvis").rotation;
                var collarRest = new[] { "clavicle_l", "clavicle_r" }.ToDictionary(n => n, n => B(n).localRotation);
                Vector3 ahead = B("ball_l").position - B("foot_l").position;
                ahead.y = 0f;
                ahead.Normalize();
                Vector3 right = Vector3.Cross(Vector3.up, ahead);
                // The arms as the mannequin's own T-pose has them (MotionForge.EnforceTPose): level, palms down.
                foreach (var (side, sign) in new[] { ("l", 1f), ("r", -1f) })
                {
                    Vector3 outward = (B("upperarm_" + side).position - B("upperarm_" + (side == "l" ? "r" : "l")).position).normalized;
                    foreach (var (bone, child) in new[] { ("upperarm_", "lowerarm_"), ("lowerarm_", "hand_"), ("hand_", "middle_01_") })
                    {
                        var b = B(bone + side);
                        b.rotation = Quaternion.FromToRotation((B(child + side).position - b.position).normalized, outward) * b.rotation;
                    }
                }
                var armRest = new[] { "upperarm_l", "lowerarm_l", "hand_l", "upperarm_r", "lowerarm_r", "hand_r" }.ToDictionary(n => n, n => B(n).rotation);

                float Pitch(Quaternion turned, Quaternion from)
                {
                    Vector3 up = turned * Quaternion.Inverse(from) * Vector3.up;
                    return Mathf.Atan2(Vector3.Dot(up, ahead), up.y) * Mathf.Rad2Deg;
                }
                // How far the clip leans the pelvis forward of the mannequin's rest, over the cycle.
                float lean = 0f;
                if (recipe.upright)
                {
                    for (int i = 0; i < 24; i++)
                    {
                        legs.SampleAnimation(actor, legs.length * i / 24f);
                        root.localPosition = rootPosition; root.localRotation = rootRotation;
                        lean += Pitch(B("pelvis").rotation, pelvisRest) / 24f;
                    }
                }

                void StandAt(float time, bool edits)
                {
                    legs.SampleAnimation(actor, time);
                    root.localPosition = rootPosition; root.localRotation = rootRotation;
                    if (recipe.upright && Mathf.Abs(lean) > .01f)
                    {
                        // Turn the pelvis back about the line through both hip joints; the legs keep their pose, so the feet do not move.
                        Transform pelvis = B("pelvis"), left = B("thigh_l"), rightThigh = B("thigh_r");
                        Vector3 axis = rightThigh.position - left.position;
                        if (Vector3.Dot(axis, right) < 0f) axis = -axis;
                        Vector3 pivot = (left.position + rightThigh.position) * .5f;
                        Quaternion turn = Quaternion.AngleAxis(-lean, axis.normalized), keepLeft = left.rotation, keepRight = rightThigh.rotation;
                        pelvis.SetPositionAndRotation(pivot + turn * (pelvis.position - pivot), turn * pelvis.rotation);
                        left.rotation = keepLeft; rightThigh.rotation = keepRight;
                    }
                    if (!edits) return;
                    if (recipe.armsOut > 0f)
                    {
                        foreach (string side in new[] { "l", "r" })
                        {
                            B("clavicle_" + side).localRotation = collarRest["clavicle_" + side];
                            Transform upper = B("upperarm_" + side), lower = B("lowerarm_" + side), hand = B("hand_" + side);
                            upper.rotation = armRest[upper.name]; lower.rotation = armRest[lower.name]; hand.rotation = armRest[hand.name];
                            Vector3 level = (lower.position - upper.position).normalized, outward = level;
                            outward.y = 0f;
                            outward.Normalize();
                            // Swung down from level about the forward axis, so palms that faced the floor face the thighs.
                            Vector3 hang = Vector3.down * Mathf.Cos(recipe.armsOut * Mathf.Deg2Rad) + outward * Mathf.Sin(recipe.armsOut * Mathf.Deg2Rad);
                            hang = Vector3.RotateTowards(hang, ahead, ArmForward * Mathf.Deg2Rad, 0f);
                            upper.rotation = Quaternion.FromToRotation(level, hang) * upper.rotation;
                            Vector3 fore = (hand.position - lower.position).normalized;
                            lower.rotation = Quaternion.FromToRotation(fore, Vector3.RotateTowards(fore, ahead, ElbowBend * Mathf.Deg2Rad, 0f)) * lower.rotation;
                        }
                    }
                    if (recipe.headUp != 0f)
                    {
                        Transform neck = B("neck_01"), head = B("Head");
                        neck.rotation = Quaternion.AngleAxis(-recipe.headUp * .35f, right) * neck.rotation;
                        head.rotation = Quaternion.AngleAxis(-recipe.headUp * .65f, right) * head.rotation;
                    }
                }

                // Everything from the first spine joint up: what a clip played "over the standing legs" brings.
                var above = B("spine_01").GetComponentsInChildren<Transform>(true);
                // The arms from the collar bones out: what a clip played "arms only" brings, turned with the standing chest.
                var arms = B("clavicle_l").GetComponentsInChildren<Transform>(true).Concat(B("clavicle_r").GetComponentsInChildren<Transform>(true)).ToArray();
                var made = new Dictionary<string, AnimationClip>();
                using (var handler = new HumanPoseHandler(avatar, actor.transform))
                {
                    made["Idle"] = BakeClip(actor, handler, folder, "Idle", legs.length, true, t => StandAt(t, true));
                    foreach (string name in names.Where(n => n != "Idle"))
                    {
                        if (!catalog.TryGetValue(name, out var facts) || !library.TryGetValue(facts.source, out var upper))
                            throw new InvalidDataException($"{Listing}: standing.sameLegs or standing.armsOnly names '{name}', which is not a clip of {MotionForge.Index} ({string.Join(", ", catalog.Keys)}).");
                        var carried = armsOnly.Contains(name) ? arms : above;
                        made[name] = BakeClip(actor, handler, folder, name, upper.length, facts.loop, t =>
                        {
                            upper.SampleAnimation(actor, t);
                            var kept = carried.Select(b => b.localRotation).ToArray();
                            StandAt(Mathf.Repeat(t, legs.length), false);
                            for (int i = 0; i < carried.Length; i++) carried[i].localRotation = kept[i];
                        });
                    }
                }

                // The game's controller with the standing clips put in: the look around a guide plays by
                // himself becomes more standing (the library's look-around arches back on the fighter's legs
                // and puts a hand on the head, onto a hat).
                var over = existing ? existing : new AnimatorOverrideController();
                over.runtimeAnimatorController = CharacterCast.Controller();
                var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>(over.overridesCount);
                over.GetOverrides(pairs);
                for (int i = 0; i < pairs.Count; i++)
                {
                    string original = pairs[i].Key.name;
                    var with = original == VisitorMotion.IdleLook ? made["Idle"] : made.TryGetValue(original, out var clip) ? clip : null;
                    pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(pairs[i].Key, with);
                }
                over.ApplyOverrides(pairs);
                if (!existing) AssetDatabase.CreateAsset(over, controllerPath);
                EditorUtility.SetDirty(over);
                AssetDatabase.SaveAssets();
                var importer = AssetImporter.GetAtPath(controllerPath);
                importer.userData = signature;
                importer.SaveAndReimport();
                Debug.Log($"Generated people: standing motion '{key}' baked from {label}: {string.Join(", ", made.Select(p => $"{p.Key} {p.Value.length:F2} s"))}" +
                    (recipe.upright ? $"; pelvis stood up {lean:F1} deg" : "") + ".");
                return new Stand { controller = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(controllerPath), tuning = made["Idle"], signature = signature, label = label };
            }
            finally { Object.DestroyImmediate(actor); }
        }

        /// <summary>Bakes what <paramref name="pose"/> does to the mannequin into a Humanoid clip, as MotionForge bakes the library.</summary>
        private static AnimationClip BakeClip(GameObject actor, HumanPoseHandler handler, string folder, string name, float length, bool loop, Action<float> pose)
        {
            int frames = Mathf.Max(2, Mathf.RoundToInt(length * Rate));
            var human = new HumanPose();
            int muscles = HumanTrait.MuscleCount;
            var curves = new AnimationCurve[7 + muscles];
            for (int i = 0; i < curves.Length; i++) curves[i] = new AnimationCurve();
            Quaternion previous = Quaternion.identity;
            for (int f = 0; f <= frames; f++)
            {
                float t = length * f / frames;
                pose(loop && f == frames ? 0f : t);
                handler.GetHumanPose(ref human);
                Quaternion q = human.bodyRotation;
                if (f > 0 && Quaternion.Dot(previous, q) < 0) q = new Quaternion(-q.x, -q.y, -q.z, -q.w);
                previous = q;
                float[] root = { human.bodyPosition.x, human.bodyPosition.y, human.bodyPosition.z, q.x, q.y, q.z, q.w };
                for (int i = 0; i < 7; i++) curves[i].AddKey(new Keyframe(t, root[i]));
                for (int m = 0; m < muscles; m++) curves[7 + m].AddKey(new Keyframe(t, human.muscles[m]));
            }
            string path = $"{folder}/{name}.anim";
            var output = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (!output) { output = new AnimationClip { name = name }; AssetDatabase.CreateAsset(output, path); }
            output.ClearCurves();
            output.frameRate = Rate;
            string[] rootNames = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };
            for (int i = 0; i < curves.Length; i++)
            {
                for (int k = 0; k < curves[i].length; k++) curves[i].SmoothTangents(k, 0);
                string property = i < 7 ? rootNames[i] : Muscle(HumanTrait.MuscleName[i - 7]);
                AnimationUtility.SetEditorCurve(output, EditorCurveBinding.FloatCurve("", typeof(Animator), property), curves[i]);
            }
            var settings = AnimationUtility.GetAnimationClipSettings(output);
            settings.loopTime = loop; settings.loopBlend = false;
            settings.loopBlendOrientation = true; settings.loopBlendPositionY = true; settings.loopBlendPositionXZ = true;
            settings.keepOriginalOrientation = true; settings.keepOriginalPositionY = true; settings.keepOriginalPositionXZ = true;
            settings.stopTime = length;
            AnimationUtility.SetAnimationClipSettings(output, settings);
            EditorUtility.SetDirty(output);
            return output;
        }

        /// <summary>Finger muscles are stored as "LeftHand.Index.1 Stretched" inside clips.</summary>
        private static string Muscle(string muscle)
        {
            foreach (string side in new[] { "Left", "Right" })
            foreach (string finger in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
            {
                string prefix = side + " " + finger + " ";
                if (muscle.StartsWith(prefix, StringComparison.Ordinal)) return side + "Hand." + finger + "." + muscle.Substring(prefix.Length);
            }
            return muscle;
        }

        // ------------------------------------------------------------------ building

        private static Person Build(Entry entry, string modelPath, string colourPath, string glossPath, Stand stand)
        {
            string id = entry.id;
            // The prepare script may have written this person since the editor last looked.
            AssetDatabase.ImportAsset(Dir(entry), ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
            var source = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (!source) throw new InvalidDataException($"{id}: Unity did not import {modelPath} as a model (is the glTFast package installed?).");

            var actor = Object.Instantiate(source);
            actor.name = id;
            actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            actor.transform.localScale = Vector3.one;
            try
            {
                var skins = actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
                if (skins.Length == 0) throw new InvalidDataException($"{id}: {modelPath} has no skinned mesh. Run Tools/prepare_people.py on the RIGGED delivery.");
                var all = actor.GetComponentsInChildren<Transform>(true);
                var twin = all.GroupBy(t => t.name).FirstOrDefault(g => g.Count() > 1);
                if (twin != null) throw new InvalidDataException($"{id}: two objects are called '{twin.Key}'; a humanoid needs unique names.");
                if (all.Any(t => t != actor.transform && (t.localScale - Vector3.one).sqrMagnitude > 1e-6f))
                    throw new InvalidDataException($"{id}: {modelPath} carries scaled bones; it was not written by Tools/prepare_people.py.");

                var map = Map(entry, actor.transform, skins);
                var hands = new[] { "LeftHand", "RightHand" }.ToDictionary(h => h, h => Fingers(map[h], skins));

                // 1. the mesh, as an asset of its own
                Material body = Paint(At(entry, ".mat"), colourPath, glossPath, entry.singleSided);
                int slot = 0;
                foreach (var skin in skins)
                {
                    string meshPath = At(entry, skins.Length == 1 ? "_Mesh.asset" : $"_Mesh{slot}.asset");
                    var mesh = Lean(skin.sharedMesh, Path.GetFileNameWithoutExtension(meshPath));
                    if (entry.id == "torun") FitSatchel(mesh,skin.bones);
                    var old = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                    if (old)
                    {
                        // Written into the existing asset so prefabs and scenes keep their reference.
                        EditorUtility.CopySerialized(mesh, old);
                        Object.DestroyImmediate(mesh);
                        mesh = old;
                    }
                    else AssetDatabase.CreateAsset(mesh, meshPath);
                    // The game never reads vertices back: do not keep a second copy in memory on the device.
                    var stored = new SerializedObject(mesh);
                    stored.FindProperty("m_IsReadable").boolValue = false;
                    stored.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(mesh);
                    skin.sharedMesh = mesh;
                    skin.sharedMaterials = Enumerable.Repeat(body, Mathf.Max(1, mesh.subMeshCount)).ToArray();
                    // Bounds are measured from the figure's own origin, where they are exact at rest.
                    skin.rootBone = actor.transform;
                    skin.localBounds = InSpace(mesh.bounds, skin.transform, actor.transform);
                    skin.updateWhenOffscreen = false;
                    skin.quality = SkinQuality.Bone4;
                    skin.shadowCastingMode = ShadowCastingMode.On;
                    skin.receiveShadows = true;
                    skin.skinnedMotionVectors = false;
                    slot++;
                }

                // 2. the avatar, defined from a T-pose; the figure itself keeps resting as delivered
                var rest = all.ToDictionary(t => t, t => (t.localPosition, t.localRotation));
                void Rest()
                {
                    foreach (var pair in rest) pair.Key.SetLocalPositionAndRotation(pair.Value.localPosition, pair.Value.localRotation);
                }
                var stance = new Stance();
                var standing = stand.tuning;
                var goal = Reference(standing);
                var trial = actor.AddComponent<Animator>();
                Avatar avatar = null;
                var rounds = new List<string>();
                Standing_ last = default, seen = default;
                for (int round = 0; ; round++)
                {
                    Rest();
                    TPose(id, map, hands, stance, entry.armsIn);
                    if (avatar) Object.DestroyImmediate(avatar);
                    avatar = BuildAvatar(id, actor, map);
                    Rest();
                    if (goal == null) break;
                    trial.avatar = avatar;
                    trial.Rebind();
                    seen = Measure(actor, standing, human => map.TryGetValue(human, out var bone) ? bone : null);
                    Rest();
                    // Legs, arms and soles go where the clip puts the mannequin's. The trunk keeps the pitch the
                    // person was delivered with: the mannequin's own reference pose has an arched back, so every
                    // clip carries its chest 16 to 18 degrees forward of that rest, which on a straight-backed
                    // figure is a stoop. The head is NOT tuned: the game's look-at aims the head of the reference
                    // pose, so a turned neck here makes every look miss the visitor by the same angle.
                    float legs = goal.Value.thigh - seen.thigh, arms = goal.Value.arm - seen.arm, chest = -seen.chest;
                    float feet = seen.foot - goal.Value.foot, lift = -seen.lowest;
                    rounds.Add($"round {round}: thighs {-legs:+0.00;-0.00} deg forward of the mannequin's, upper arms {-arms:+0.00;-0.00} deg, chest {-chest:+0.00;-0.00} deg forward of its delivered pitch, " +
                        $"face {-seen.head:+0.00;-0.00} deg below delivered (not tuned), soles {feet:+0.00;-0.00} deg toe-down, lowest point {seen.lowest:+0.0000;-0.0000} m");
                    if (round == 0) rounds.Add($"the mannequin in the clip: thighs {goal.Value.thigh:+0.00;-0.00} deg forward, upper arms {goal.Value.arm:+0.00;-0.00}, chest {goal.Value.chest:+0.00;-0.00} from its rest, head {goal.Value.head:+0.00;-0.00} from its rest, soles {goal.Value.foot:+0.00;-0.00} toe-down from its rest");
                    if (round > 0 && Mathf.Abs(seen.thigh - last.thigh) + Mathf.Abs(seen.foot - last.foot) + Mathf.Abs(seen.lowest - last.lowest) < 1e-5f)
                        throw new InvalidOperationException($"{id}: changing the reference pose does not change how {AssetDatabase.GetAssetPath(standing)} poses the figure; the clip is not reaching the skeleton.");
                    last = seen;
                    if (round >= 6 || (Mathf.Abs(legs) < .1f && Mathf.Abs(arms) < .15f && Mathf.Abs(chest) < .1f && Mathf.Abs(feet) < .1f && Mathf.Abs(lift) < .001f)) break;
                    stance.legs += legs; stance.arms += arms; stance.chest += chest; stance.feet += feet; stance.lift += lift;
                }
                Object.DestroyImmediate(trial);
                Debug.Log(goal == null
                    ? $"Generated people: {id} got a plain T-pose avatar; the standing clip or the mannequin avatar is missing, so its stance was not tuned (run MotionForge.Run, then GeneratedPeople.Rebuild)."
                    : $"Generated people: {id} reference pose tuned on {AssetDatabase.GetAssetPath(standing)} ({stand.label ?? "the game's Idle"}): thighs {stance.legs:+0.00;-0.00} deg forward, upper arms {stance.arms:+0.00;-0.00} deg forward, " +
                      $"trunk {stance.chest:+0.00;-0.00} deg forward, neck as delivered, feet {stance.feet:+0.00;-0.00} deg toes-up, hips {stance.lift * 100f:+0.00;-0.00} cm up; " +
                      $"standing, the face is {-seen.head:+0.0;-0.0} deg below how it was delivered" +
                      $"{(entry.armsIn != 0f ? $"; arms {entry.armsIn:F1} deg in by the listing" : "")}.\n  " + string.Join("\n  ", rounds));
                string avatarPath = At(entry, "_Avatar.asset");
                avatar.name = id + "_Avatar";
                var before = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath);
                if (before)
                {
                    EditorUtility.CopySerialized(avatar, before);
                    Object.DestroyImmediate(avatar);
                    avatar = before;
                    EditorUtility.SetDirty(avatar);
                }
                else AssetDatabase.CreateAsset(avatar, avatarPath);

                // 3. the figure
                foreach (var legacy in actor.GetComponentsInChildren<Animation>(true)) Object.DestroyImmediate(legacy);
                foreach (var other in actor.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(other);
                var animator = actor.AddComponent<Animator>();
                animator.avatar = avatar;
                animator.applyRootMotion = false;
                AssetDatabase.SaveAssets();
                PrefabUtility.SaveAsPrefabAsset(actor, At(entry, ".prefab"), out bool saved);
                if (!saved) throw new InvalidOperationException($"{id}: could not save {At(entry, ".prefab")}.");
                AssetDatabase.SaveAssets();
                Debug.Log($"Generated people: built {id} from {modelPath}.");
                return new Person { avatar = AssetDatabase.LoadAssetAtPath<Avatar>(avatarPath) };
            }
            finally { Object.DestroyImmediate(actor); }
        }

        /// <summary>
        /// The delivered mesh with only what the game draws: positions, normals, one UV set, four
        /// bone weights. Sixteen-bit indices when they fit, triangles ordered for the vertex cache,
        /// and levels of detail Unity draws by screen size (they share the vertices, so they cut
        /// drawing and shadow work, not skinning or memory).
        /// </summary>
        private static Mesh Lean(Mesh from, string name)
        {
            if (!from || !from.isReadable) throw new InvalidDataException($"{name}: the imported mesh cannot be read.");
            var mesh = new Mesh { name = name, indexFormat = from.vertexCount > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(from.vertices);
            mesh.SetNormals(from.normals);
            mesh.SetUVs(0, from.uv);
            mesh.boneWeights = from.boneWeights;
            mesh.bindposes = from.bindposes;
            mesh.subMeshCount = from.subMeshCount;
            for (int i = 0; i < from.subMeshCount; i++) mesh.SetTriangles(from.GetTriangles(i), i, false);
            mesh.RecalculateBounds();
            MeshUtility.Optimize(mesh);
            MeshLodUtility.GenerateMeshLods(mesh, MeshLodLimit);
            MeshUtility.SetMeshCompression(mesh, ModelImporterMeshCompression.Off);
            return mesh;
        }

        // Torun v2 has one continuous skin. In this mesh the pouch is behind
        // the right hip, outside the silhouette of the jeans. Feather at the
        // seam, preserving the existing four weights on the actual thigh.
        private static void FitSatchel(Mesh mesh, Transform[] bones)
        {
            if (mesh.vertexCount!=53704 || bones.Length!=24) return;
            int Index(string name) => Array.FindIndex(bones, bone=>bone.name==name);
            int hip=Index("Hips"), spine=Index("Spine"), leg=Index("RightUpLeg");
            if (hip<0 || spine<0 || leg<0) return;
            var points=mesh.vertices;
            var weights=mesh.boneWeights;
            var mask=new float[points.Length];
            int count=0;
            float Ramp(float lo,float hi,float v) => Mathf.SmoothStep(0,1,Mathf.InverseLerp(lo,hi,v));
            for(int i=0;i<points.Length;i++)
            {
                Vector3 v=points[i];
                float pocket=Ramp(.042f,.092f,v.x)*Ramp(.254f,.228f,v.x)*Ramp(.731f,.772f,v.y)*Ramp(1.08f,.978f,v.y);
                mask[i]=pocket*Mathf.Max(Ramp(.093f,.140f,-v.z),Ramp(.159f,.195f,v.x)*Ramp(.007f,.047f,-v.z));
                if(mask[i]>.55f)count++;
            }
            if(count<450 || count>6000)throw new InvalidDataException("Recheck satchel mask: "+count);
            float before=0,after=0;
            for(int i=0;i<points.Length;i++)
            {
                if(mask[i]<=0)continue;
                var w=weights[i];
                int[] ids={w.boneIndex0,w.boneIndex1,w.boneIndex2,w.boneIndex3};
                float[] ws={w.weight0,w.weight1,w.weight2,w.weight3};
                int from=Array.IndexOf(ids,leg);
                if(from<0)continue;
                before+=ws[from];
                float share=ws[from]*mask[i]*.96f;
                ws[from]-=share;
                after+=ws[from];
                var sums=new Dictionary<int,float>();
                void Add(int id,float a) => sums[id]=(sums.TryGetValue(id,out float old)?old:0f)+a;
                for(int j=0;j<4;j++)Add(ids[j],ws[j]);
                Add(hip,share*.87f);Add(spine,share*.13f);
                var sorted=sums.OrderByDescending(a=>a.Value).Take(4).ToArray();
                float norm=sorted.Sum(a=>a.Value);
                Array.Resize(ref sorted,4);
                weights[i]=new BoneWeight {
                    boneIndex0=sorted[0].Key,weight0=sorted[0].Value/norm,
                    boneIndex1=sorted[1].Key,weight1=sorted[1].Value/norm,
                    boneIndex2=sorted[2].Key,weight2=sorted[2].Value/norm,
                    boneIndex3=sorted[3].Key,weight3=sorted[3].Value/norm
                };
            }
            mesh.boneWeights=weights;
            Debug.Log($"Torun satchel: {count} central vertices, summed thigh contribution across feather {before:F1} to {after:F1}.");
        }

        // Rebuild the derived mesh from the unmodified imported geometry each time.
        public static void RefitTorun()
        {
            string dir=Folder+"/torun/torun";
            var model=AssetDatabase.LoadAssetAtPath<GameObject>(dir+".glb");
            var skin=model.GetComponentInChildren<SkinnedMeshRenderer>(true);
            var current=AssetDatabase.LoadAssetAtPath<Mesh>(dir+"_Mesh.asset");
            if(!skin || !current || skin.sharedMesh.vertexCount!=current.vertexCount)throw new InvalidDataException(dir);
            var mesh=Lean(skin.sharedMesh,current.name);
            FitSatchel(mesh,skin.bones);
            EditorUtility.CopySerialized(mesh,current);
            Object.DestroyImmediate(mesh);
            var data=new SerializedObject(current);
            data.FindProperty("m_IsReadable").boolValue=false;
            data.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(current);
            AssetDatabase.SaveAssets();
        }

        private static Bounds InSpace(Bounds box, Transform from, Transform to)
        {
            var result = new Bounds(to.InverseTransformPoint(from.TransformPoint(box.center)), Vector3.zero);
            for (int corner = 0; corner < 8; corner++)
            {
                var offset = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                result.Encapsulate(to.InverseTransformPoint(from.TransformPoint(box.center + Vector3.Scale(box.extents, offset))));
            }
            return result;
        }

        // ------------------------------------------------------------------ humanoid mapping

        private static readonly string[] FingerNames = { "Thumb", "Index", "Middle", "Ring", "Little" };
        private static readonly string[][] FingerWords =
        {
            new[] { "thumb" }, new[] { "index", "fore" }, new[] { "middle", "mid" }, new[] { "ring" }, new[] { "pinky", "little" }
        };

        private static string Plain(string name)
        {
            int cut = name.LastIndexOf(':');
            return new string((cut >= 0 ? name.Substring(cut + 1) : name).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
        }

        /// <summary>-1 for a left bone, +1 for a right bone, 0 when the name does not say.</summary>
        private static int Side(string name)
        {
            int cut = name.LastIndexOf(':');
            string n = (cut >= 0 ? name.Substring(cut + 1) : name).ToLowerInvariant();
            if (n.Contains("left")) return -1;
            if (n.Contains("right")) return 1;
            foreach (char mark in new[] { '_', '.', ' ', '-' })
            {
                if (n.EndsWith(mark + "l", StringComparison.Ordinal) || n.StartsWith("l" + mark, StringComparison.Ordinal)) return -1;
                if (n.EndsWith(mark + "r", StringComparison.Ordinal) || n.StartsWith("r" + mark, StringComparison.Ordinal)) return 1;
            }
            return 0;
        }

        /// <summary>
        /// Humanoid name to bone. Six bones are found by name (head, hands, feet and, through
        /// them, hips); every other one follows from the skeleton's own structure, so a service
        /// may call its spine and limb bones whatever it likes. The listing can overrule any bone.
        /// Whether the skeleton fits the mesh at all is Tools/prepare_people.py's fit check.
        /// </summary>
        private static Dictionary<string, Transform> Map(Entry entry, Transform root, SkinnedMeshRenderer[] skins)
        {
            var bones = new HashSet<Transform>(skins.SelectMany(s => s.bones).Where(b => b));
            foreach (var bone in bones.ToArray())
                for (var up = bone.parent; up && up != root; up = up.parent) bones.Add(up);
            var byName = root.GetComponentsInChildren<Transform>(true).ToDictionary(t => t.name);
            var map = new Dictionary<string, Transform>();
            var told = new HashSet<string>();
            foreach (var pair in entry.bones ?? Array.Empty<Pair>())
            {
                if (!byName.TryGetValue(pair.bone, out var named))
                    throw new InvalidDataException($"{entry.id}: {Listing} maps {pair.human} to '{pair.bone}', which is not in the skeleton ({string.Join(", ", bones.Select(b => b.name))}).");
                map[pair.human] = named;
                told.Add(pair.human);
            }
            string Skeleton() => string.Join(", ", bones.Select(b => b.name).OrderBy(n => n));
            Transform Named(string human, int side, string word, params string[] not)
            {
                if (map.TryGetValue(human, out var given)) return given;
                var found = bones.Where(b => Side(b.name) == side && Plain(b.name).Contains(word) && !not.Any(n => Plain(b.name).Contains(n)))
                    .OrderBy(b => Plain(b.name).Length).FirstOrDefault();
                if (!found)
                    throw new InvalidDataException($"{entry.id}: no bone is named like a {human} ({(side < 0 ? "left " : side > 0 ? "right " : "")}'{word}'). " +
                        $"Name it in {Listing} under \"bones\": [{{\"human\": \"{human}\", \"bone\": \"…\"}}]. Bones: {Skeleton()}.");
                return map[human] = found;
            }
            void Follow(string human, Transform bone, string why)
            {
                if (told.Contains(human)) return;
                if (!bone || !bones.Contains(bone))
                    throw new InvalidDataException($"{entry.id}: cannot find the {human}: {why}. Name it in {Listing} under \"bones\". Bones: {Skeleton()}.");
                map[human] = bone;
            }

            string[] fingers = { "thumb", "index", "middle", "ring", "pinky", "little", "finger" };
            var head = Named("Head", 0, "head", "end", "top", "front", "nub");
            foreach (var (side, sign) in new[] { ("Left", -1), ("Right", 1) })
            {
                var hand = Named(side + "Hand", sign, "hand", fingers);
                Follow(side + "LowerArm", hand.parent, "it is the bone above the hand");
                Follow(side + "UpperArm", map[side + "LowerArm"].parent, "it is the bone above the forearm");
                var foot = Named(side + "Foot", sign, "foot", "toe", "ball", "end");
                Follow(side + "LowerLeg", foot.parent, "it is the bone above the foot");
                Follow(side + "UpperLeg", map[side + "LowerLeg"].parent, "it is the bone above the shin");
                if (!told.Contains(side + "Toes"))
                {
                    var toes = Enumerable.Range(0, foot.childCount).Select(foot.GetChild)
                        .FirstOrDefault(c => bones.Contains(c) && (Plain(c.name).Contains("toe") || Plain(c.name).Contains("ball")));
                    if (toes) map[side + "Toes"] = toes;
                }
            }
            if (!told.Contains("Hips"))
            {
                if (map["LeftUpperLeg"].parent != map["RightUpperLeg"].parent)
                    throw new InvalidDataException($"{entry.id}: the two thighs hang from different bones ('{map["LeftUpperLeg"].parent.name}' and '{map["RightUpperLeg"].parent.name}'). Name the Hips in {Listing}.");
                Follow("Hips", map["LeftUpperLeg"].parent, "it carries both thighs");
            }

            // Hips to head: the bone under the head is the neck, the others are the spine.
            var chain = new List<Transform>();
            for (var up = head.parent; up && up != map["Hips"]; up = up.parent) chain.Add(up);
            chain.Reverse();
            if (head.parent == null || !head.IsChildOf(map["Hips"]) || chain.Count < 1)
                throw new InvalidDataException($"{entry.id}: there is no spine bone between '{map["Hips"].name}' and '{head.name}'.");
            bool neck = chain.Count >= 2 && (Plain(chain[chain.Count - 1].name).Contains("neck") || chain.Count >= 4);
            if (neck && !told.Contains("Neck")) map["Neck"] = chain[chain.Count - 1];
            var spine = neck ? chain.Take(chain.Count - 1).ToList() : chain;
            if (!told.Contains("Spine")) map["Spine"] = spine[0];
            if (spine.Count >= 2 && !told.Contains("Chest")) map["Chest"] = spine.Count == 2 ? spine[1] : spine[spine.Count / 2];
            if (spine.Count >= 3 && !told.Contains("UpperChest")) map["UpperChest"] = spine[spine.Count - 1];
            foreach (string side in new[] { "Left", "Right" })
            {
                var above = map[side + "UpperArm"].parent;
                // A collar bone sits between the spine and the upper arm; without one the arm hangs from the spine itself.
                if (!told.Contains(side + "Shoulder") && above && !chain.Contains(above) && above != map["Hips"]) map[side + "Shoulder"] = above;

                // Fingers, when the rig has them: one chain of up to three bones per finger under the hand.
                var hand = map[side + "Hand"];
                foreach (Transform first in hand)
                {
                    if (!bones.Contains(first)) continue;
                    int finger = Array.FindIndex(FingerWords, words => words.Any(w => Plain(first.name).Contains(w)));
                    if (finger < 0) continue;
                    string[] joints = { "Proximal", "Intermediate", "Distal" };
                    var bone = first;
                    for (int j = 0; j < 3 && bone; j++)
                    {
                        string human = $"{side} {FingerNames[finger]} {joints[j]}";
                        if (!map.ContainsKey(human)) map[human] = bone;
                        bone = Enumerable.Range(0, bone.childCount).Select(bone.GetChild).FirstOrDefault(bones.Contains);
                    }
                }
            }
            var shared = map.GroupBy(p => p.Value).FirstOrDefault(g => g.Count() > 1);
            if (shared != null)
                throw new InvalidDataException($"{entry.id}: the bone '{shared.Key.name}' would be both {string.Join(" and ", shared.Select(p => p.Key))}. Name these in {Listing} under \"bones\".");
            return map;
        }

        /// <summary>
        /// Which way a hand's fingers point, in the hand bone's own axes: toward the middle
        /// finger's first bone when the rig has fingers, otherwise toward the middle of the skin
        /// the hand bone carries. Null when neither can tell.
        /// </summary>
        private static Vector3? Fingers(Transform hand, SkinnedMeshRenderer[] skins)
        {
            Vector3 sum = Vector3.zero;
            int count = 0;
            foreach (var skin in skins)
            {
                int bone = Array.IndexOf(skin.bones, hand);
                if (bone < 0) continue;
                var mesh = skin.sharedMesh;
                var points = mesh.vertices;
                var weights = mesh.boneWeights;
                for (int v = 0; v < points.Length; v++)
                {
                    var w = weights[v];
                    // BoneWeight is sorted: the first bone carries the vertex most.
                    if (w.boneIndex0 != bone || w.weight0 < .5f) continue;
                    sum += skin.transform.TransformPoint(points[v]);
                    count++;
                }
            }
            if (count < 12) return null;
            Vector3 toward = sum / count - hand.position;
            return toward.sqrMagnitude < 1e-6f ? (Vector3?)null : hand.InverseTransformDirection(toward.normalized);
        }

        /// <summary>
        /// Poses the skeleton as the T-pose Unity measures every muscle from: arms level along
        /// the shoulder line with the hands flat in line with them, legs straight down, feet
        /// level and pointing ahead, neck and head as delivered. Generated figures rest in an
        /// A-pose; an avatar defined from that would make every clip hold the arms low by the same angle.
        /// </summary>
        private static void TPose(string id, Dictionary<string, Transform> map, Dictionary<string, Vector3?> hands, Stance stance, float armsIn)
        {
            Vector3 right = map["RightUpperArm"].position - map["LeftUpperArm"].position;
            right.y = 0f;
            right.Normalize();
            Vector3 ahead = Vector3.Cross(right, Vector3.up);
            if (right.x < .9f)
                throw new InvalidDataException($"{id}: the figure does not face forward at rest (its shoulder line runs along {right}). Ask for a model that faces the camera of its front picture.");
            static void Aim(Transform bone, Vector3 current, Vector3 wanted)
            {
                if (current.sqrMagnitude < 1e-10f) return;
                bone.rotation = Quaternion.FromToRotation(current.normalized, wanted) * bone.rotation;
            }
            // The tuned differences from a plain T-pose (see Stance). A turn about the shoulder line
            // by a positive angle tips what points up forward and what points down backward.
            var upright = new[] { "Neck", "Head" }.Where(map.ContainsKey).Select(h => (bone: map[h], turn: map[h].rotation)).ToArray();
            // Shared by the spine's joints from the lowest up, as the clip's own bend is.
            var spine = new[] { "Spine", "Chest", "UpperChest" }.Where(map.ContainsKey).Select(h => map[h]).ToArray();
            foreach (var joint in spine) joint.rotation = Quaternion.AngleAxis(stance.chest / spine.Length, right) * joint.rotation;
            // The trunk leans with its collar bones; neck and head stay exactly as delivered, so the
            // head Unity calls level is the head the person was made with and the look-at aims their face.
            foreach (var (bone, turn) in upright) bone.rotation = turn;
            map["Hips"].position += Vector3.up * stance.lift;
            foreach (var (side, out_) in new[] { ("Left", -right), ("Right", right) })
            {
                Transform upper = map[side + "UpperArm"], lower = map[side + "LowerArm"], hand = map[side + "Hand"];
                Aim(upper, lower.position - upper.position, out_);
                Aim(lower, hand.position - lower.position, out_);
                if (map.TryGetValue(side + " Middle Proximal", out var middle)) Aim(hand, middle.position - hand.position, out_);
                else if (hands[side + "Hand"].HasValue) Aim(hand, hand.TransformDirection(hands[side + "Hand"].Value), out_);
                // A level arm turned about the upright swings fore and aft once it hangs; lowered
                // below level it hangs that much closer to the body.
                upper.rotation = Quaternion.AngleAxis(side == "Left" ? stance.arms : -stance.arms, Vector3.up) * upper.rotation;
                if (armsIn != 0f)
                {
                    Vector3 level = (hand.position - upper.position).normalized;
                    upper.rotation = Quaternion.FromToRotation(level, (level + Vector3.down * Mathf.Tan(armsIn * Mathf.Deg2Rad)).normalized) * upper.rotation;
                }

                Transform thigh = map[side + "UpperLeg"], shin = map[side + "LowerLeg"], foot = map[side + "Foot"];
                Quaternion sole = foot.rotation;
                Aim(thigh, shin.position - thigh.position, Vector3.down);
                Aim(shin, foot.position - shin.position, Vector3.down);
                thigh.rotation = Quaternion.AngleAxis(-stance.legs, right) * thigh.rotation;
                // The sole stays as flat as it was delivered, turned about the upright only.
                foot.rotation = sole;
                if (map.TryGetValue(side + "Toes", out var toes))
                {
                    Vector3 toe = toes.position - foot.position;
                    toe.y = 0f;
                    Aim(foot, toe, ahead);
                }
                foot.rotation = Quaternion.AngleAxis(-stance.feet, right) * foot.rotation;
            }
        }

        /// <summary>
        /// How a generated skeleton's reference pose differs from a plain T-pose, in degrees and
        /// metres. Unity turns the whole body until the line from the hip joints to the shoulder
        /// joints agrees with the clip; where a rig puts its spine and shoulder joints therefore
        /// decides how far pelvis, chest, legs and feet end up from where the clip had them on
        /// the mannequin; and the mannequin's own reference pose has an arched back, so its clips
        /// stoop a straight-backed figure. These numbers, found by trying the standing clip and
        /// correcting until it stands right, take that out. They are constant turns of the
        /// reference pose: every clip is shifted by the same amount. The neck is never turned.
        /// </summary>
        private struct Stance { public float legs, arms, feet, chest, lift; }

        /// <summary>
        /// A figure in the standing clip: degrees forward of thighs, hanging upper arms, chest and
        /// head (chest and head from their own resting pitch), toe-down of the soles, and metres
        /// of the lowest point of the skin.
        /// </summary>
        private struct Standing_ { public float thigh, arm, chest, head, foot, lowest; }

        /// <summary>The library mannequin in the standing clip, or null when the motion set is not baked.</summary>
        private static Standing_? Reference(AnimationClip clip)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(MotionForge.Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath);
            if (!clip || !model || !avatar || !avatar.isValid || !avatar.isHuman) return null;
            var actor = Object.Instantiate(model);
            try
            {
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                foreach (var legacy in actor.GetComponentsInChildren<Animation>(true)) Object.DestroyImmediate(legacy);
                foreach (var other in actor.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(other);
                actor.AddComponent<Animator>().avatar = avatar;
                var byName = actor.GetComponentsInChildren<Transform>(true).GroupBy(t => t.name).ToDictionary(g => g.Key, g => g.First());
                var human = avatar.humanDescription.human.ToDictionary(b => b.humanName, b => b.boneName);
                return Measure(actor, clip, name => human.TryGetValue(name, out string bone) && byName.TryGetValue(bone, out var t) ? t : null);
            }
            finally { Object.DestroyImmediate(actor); }
        }

        /// <summary>
        /// Poses <paramref name="actor"/> (resting as delivered, at the origin, with a humanoid
        /// animator) by the standing clip and reads how it stands, averaged over the cycle.
        /// </summary>
        private static Standing_ Measure(GameObject actor, AnimationClip clip, Func<string, Transform> bone)
        {
            string[] sides = { "Left", "Right" };
            var chest = bone("UpperChest") ?? bone("Chest") ?? bone("Spine");
            var head = bone("Head");
            Quaternion chestRest = chest.rotation, headRest = head.rotation;
            var soleRest = sides.Select(s => bone(s + "Foot").rotation).ToArray();
            var toeRest = sides.Select(s =>
            {
                var toes = bone(s + "Toes");
                Vector3 toe = toes ? toes.position - bone(s + "Foot").position : Vector3.forward;
                toe.y = 0f;
                return toe.sqrMagnitude < 1e-8f ? Vector3.forward : toe.normalized;
            }).ToArray();
            var skins = actor.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            var baked = new Mesh();
            var points = new List<Vector3>();
            var seen = new Standing_();
            float[] moments = { 0f, .25f, .5f, .75f };
            foreach (float moment in moments)
            {
                clip.SampleAnimation(actor, clip.length * moment);
                actor.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                for (int i = 0; i < 2; i++)
                {
                    Vector3 leg = (bone(sides[i] + "LowerLeg").position - bone(sides[i] + "UpperLeg").position).normalized;
                    seen.thigh += Mathf.Atan2(leg.z, -leg.y) * Mathf.Rad2Deg / (2 * moments.Length);
                    Vector3 arm = (bone(sides[i] + "LowerArm").position - bone(sides[i] + "UpperArm").position).normalized;
                    seen.arm += Mathf.Atan2(arm.z, -arm.y) * Mathf.Rad2Deg / (2 * moments.Length);
                    Quaternion turned = bone(sides[i] + "Foot").rotation * Quaternion.Inverse(soleRest[i]);
                    Vector3 normal = turned * Vector3.up, toe = turned * toeRest[i];
                    toe.y = 0f;
                    seen.foot += Mathf.Atan2(Vector3.Dot(normal, toe.normalized), normal.y) * Mathf.Rad2Deg / (2 * moments.Length);
                }
                Vector3 up = chest.rotation * Quaternion.Inverse(chestRest) * Vector3.up;
                seen.chest += Mathf.Atan2(up.z, up.y) * Mathf.Rad2Deg / moments.Length;
                up = head.rotation * Quaternion.Inverse(headRest) * Vector3.up;
                seen.head += Mathf.Atan2(up.z, up.y) * Mathf.Rad2Deg / moments.Length;
                float lowest = float.PositiveInfinity;
                foreach (var skin in skins)
                {
                    skin.BakeMesh(baked, true);
                    baked.GetVertices(points);
                    var place = Matrix4x4.TRS(skin.transform.position, skin.transform.rotation, Vector3.one);
                    foreach (var point in points) lowest = Mathf.Min(lowest, place.MultiplyPoint3x4(point).y);
                }
                seen.lowest += lowest / moments.Length;
            }
            Object.DestroyImmediate(baked);
            return seen;
        }

        private static Avatar BuildAvatar(string id, GameObject actor, Dictionary<string, Transform> map)
        {
            var human = map.Select(p => new HumanBone { humanName = p.Key, boneName = p.Value.name, limit = new HumanLimit { useDefaultValues = true } }).ToArray();
            var skeleton = actor.GetComponentsInChildren<Transform>(true)
                .Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
            // The same limb settings as the mannequin the clips were baked on (MotionForge).
            var description = new HumanDescription
            {
                human = human, skeleton = skeleton,
                upperArmTwist = .5f, lowerArmTwist = .5f, upperLegTwist = .5f, lowerLegTwist = .5f,
                armStretch = .05f, legStretch = .05f, feetSpacing = 0, hasTranslationDoF = false
            };
            var avatar = AvatarBuilder.BuildHumanAvatar(actor, description);
            if (!avatar || !avatar.isValid || !avatar.isHuman)
                throw new InvalidDataException($"{id}: Unity could not build a humanoid avatar from this skeleton " +
                    $"(mapped: {string.Join(", ", map.OrderBy(p => p.Key).Select(p => p.Key + "=" + p.Value.name))}). " +
                    "The console lines above name the bone it refused.");
            return avatar;
        }

        // ------------------------------------------------------------------ material

        /// <summary>
        /// URP Lit from the person's own colour picture. Nothing is metal; how much each part
        /// shines comes from the gloss picture the prepare script derives (skin, wool, leather,
        /// felt), or is a single dull cloth value without one. Both faces are drawn unless the
        /// listing says the figure is closed: generated coats and skirts are single shells.
        /// </summary>
        private static Material Paint(string path, string colourPath, string glossPath, bool singleSided)
        {
            var shader = Shader.Find(Lit);
            if (!shader) throw new InvalidOperationException("URP Lit is required to render generated people.");
            var colour = Colour(colourPath);
            var gloss = glossPath == null ? null : Gloss(glossPath);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.shader = shader;
            material.SetFloat("_WorkflowMode", 1f);
            material.DisableKeyword("_SPECULAR_SETUP");
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_AlphaClip", 0f);
            material.SetFloat("_Cull", (float)(singleSided ? CullMode.Back : CullMode.Off));
            material.doubleSidedGI = !singleSided;
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseMap", colour);
            material.SetTexture("_BumpMap", null);
            material.DisableKeyword("_NORMALMAP");
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_SmoothnessTextureChannel", 0f);
            material.DisableKeyword("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A");
            if (gloss)
            {
                // Red of the gloss picture is metal (none), alpha is smoothness; the slider scales it.
                material.SetTexture("_MetallicGlossMap", gloss);
                material.EnableKeyword("_METALLICSPECGLOSSMAP");
                material.SetFloat("_Smoothness", 1f);
            }
            else
            {
                material.SetTexture("_MetallicGlossMap", null);
                material.DisableKeyword("_METALLICSPECGLOSSMAP");
                material.SetFloat("_Smoothness", .12f);
            }
            material.SetFloat("_SpecularHighlights", 1f);
            material.SetFloat("_EnvironmentReflections", 1f);
            material.DisableKeyword("_SPECULARHIGHLIGHTS_OFF");
            material.DisableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
            material.SetFloat("_ReceiveShadows", 1f);
            material.DisableKeyword("_RECEIVE_SHADOWS_OFF");
            material.DisableKeyword("_ALPHATEST_ON");
            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = -1;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static Texture2D Colour(string path) => Texture(path, ColourSize, PhoneColourSize, true, texture =>
        {
            texture.alphaSource = TextureImporterAlphaSource.None;
            texture.anisoLevel = 4;
        });

        private static Texture2D Gloss(string path) => Texture(path, GlossSize, GlossSize, false, texture =>
        {
            texture.alphaSource = TextureImporterAlphaSource.FromInput;
            texture.alphaIsTransparency = false;
            texture.anisoLevel = 1;
        });

        private static Texture2D Texture(string path, int size, int phoneSize, bool colour, Action<TextureImporter> more)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter texture))
                throw new InvalidDataException($"Unity did not import {path} as a texture.");
            string Signature() => string.Join("|", texture.textureType, texture.maxTextureSize, texture.mipmapEnabled, texture.streamingMipmaps, texture.anisoLevel,
                texture.wrapMode, texture.filterMode, texture.textureCompression, texture.sRGBTexture, texture.alphaSource, texture.alphaIsTransparency,
                Platform(texture, "Android"), Platform(texture, "iPhone"));
            string before = Signature();
            texture.textureType = TextureImporterType.Default;
            texture.maxTextureSize = size;
            texture.mipmapEnabled = true;
            // No quality level streams mipmaps in this project; the flag would only suggest it does.
            texture.streamingMipmaps = false;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.filterMode = FilterMode.Trilinear;
            texture.textureCompression = colour ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
            texture.sRGBTexture = colour;
            more(texture);
            foreach (string phone in new[] { "Android", "iPhone" })
            {
                var settings = texture.GetPlatformTextureSettings(phone);
                settings.overridden = true;
                settings.maxTextureSize = phoneSize;
                settings.format = TextureImporterFormat.ASTC_6x6;
                texture.SetPlatformTextureSettings(settings);
            }
            if (Signature() != before) texture.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static string Platform(TextureImporter texture, string platform)
        {
            var s = texture.GetPlatformTextureSettings(platform);
            return $"{s.overridden}/{s.maxTextureSize}/{s.format}";
        }

        // ------------------------------------------------------------------ report

        private static string Describe(Entry entry, Person person, int[] rows)
        {
            var skins = person.prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            long triangles = 0, vertices = 0, meshBytes = 0;
            int draws = 0, bones = 0, levels = 1;
            var perVertex = new int[5];
            var lods = new List<long>();
            foreach (var skin in skins)
            {
                var mesh = skin.sharedMesh;
                long indices = 0;
                levels = Mathf.Max(levels, mesh.lodCount);
                if (mesh.lodCount > 1)
                {
                    for (int level = 0; level < mesh.lodCount; level++)
                    {
                        long count = 0;
                        for (int i = 0; i < mesh.subMeshCount; i++) count += mesh.GetLod(i, level).indexCount;
                        if (lods.Count <= level) lods.Add(0);
                        lods[level] += count / 3;
                        indices += count;
                    }
                }
                else
                {
                    for (int i = 0; i < mesh.subMeshCount; i++) indices += mesh.GetIndexCount(i);
                    if (lods.Count == 0) lods.Add(0);
                    lods[0] += indices / 3;
                }
                vertices += mesh.vertexCount;
                draws += mesh.subMeshCount;
                bones = Mathf.Max(bones, skin.bones.Length);
                foreach (byte n in mesh.GetBonesPerVertex()) perVertex[Mathf.Clamp(n, 0, 4)]++;
                int stride = Enumerable.Range(0, mesh.vertexBufferCount).Sum(mesh.GetVertexBufferStride);
                meshBytes += (long)mesh.vertexCount * stride + indices * (mesh.indexFormat == IndexFormat.UInt16 ? 2 : 4);
            }
            triangles = lods.Count > 0 ? lods[0] : 0;
            var material = skins[0].sharedMaterial;
            string Size(Texture2D texture, string label)
            {
                if (!texture) return label + " none";
                var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture));
                importer.GetSourceTextureWidthAndHeight(out int wide, out int high);
                string At(int cap, int block, string name)
                {
                    float scale = Mathf.Min(1f, cap / (float)Mathf.Max(wide, high));
                    int w = Mathf.Max(1, Mathf.RoundToInt(wide * scale)), h = Mathf.Max(1, Mathf.RoundToInt(high * scale));
                    // ASTC stores 16 bytes for every block; a full mip chain adds a third.
                    double bytes = Math.Ceiling(w / (double)block) * Math.Ceiling(h / (double)block) * 16 * 4 / 3;
                    return $"{name} {w}x{h} ASTC {block}x{block} {bytes / 1048576d:F2} MB";
                }
                var android = importer.GetPlatformTextureSettings("Android");
                var iphone = importer.GetPlatformTextureSettings("iPhone");
                return $"{label} source {wide}x{high}; {At(android.maxTextureSize, 6, "Android")}; {At(iphone.maxTextureSize, 6, "iPhone")}; " +
                    $"this editor {texture.width}x{texture.height} {texture.format} {UnityEngine.Profiling.Profiler.GetRuntimeMemorySizeLong(texture) / 1048576d:F2} MB";
            }
            var mapped = person.avatar.humanDescription.human.OrderBy(b => Array.IndexOf(HumanTrait.BoneName, b.humanName)).Select(b => $"{b.humanName}={b.boneName}");
            var missing = HumanTrait.BoneName.Where((b, i) => HumanTrait.RequiredBone(i)).Except(person.avatar.humanDescription.human.Select(b => b.humanName)).ToArray();
            string[] titles = CharacterCast.Titles;
            string plays = rows.Length == 0 ? "no role of the cast" : string.Join(", ", rows.Select(r =>
                $"row {r} '{titles[r]}' ({string.Join(" and ", Quest.Keepers.Where(k => k.Role == r).Select(k => k.Id))})"));
            return $"  {entry.id} \"{person.name}\" plays {plays}; stature {entry.stature:F2} m + hat {entry.hat:F2} m\n" +
                $"    humanoid: valid {person.avatar.isValid}, human {person.avatar.isHuman}, {person.avatar.humanDescription.human.Length} bones mapped" +
                $"{(missing.Length > 0 ? ", MISSING " + string.Join(",", missing) : "")}: {string.Join(", ", mapped)}\n" +
                $"    motion: {(person.motion ? AssetDatabase.GetAssetPath(person.motion) : "the game's own controller")}\n" +
                $"    mesh: {triangles} triangles, {vertices} vertices, {skins.Length} skinned mesh(es), {draws} material slot(s) = {draws} draw call(s) per pass, " +
                $"levels of detail {string.Join(" / ", lods)} triangles, {bones} bones, bones per vertex 1:{perVertex[1]} 2:{perVertex[2]} 3:{perVertex[3]} 4:{perVertex[4]}, " +
                $"GPU buffers {meshBytes / 1048576d:F2} MB, readable copy kept: {skins.Any(s => s.sharedMesh.isReadable)}\n" +
                $"    {Size(material.GetTexture("_BaseMap") as Texture2D, "colour")}\n" +
                $"    {Size(material.GetTexture("_MetallicGlossMap") as Texture2D, "gloss")}\n" +
                $"    material: {material.shader.name}, faces {(material.GetFloat("_Cull") < .5f ? "both" : "outer only")}, keywords {string.Join(" ", material.shaderKeywords)}";
        }
    }
}
