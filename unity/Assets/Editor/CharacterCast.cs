using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace AntepMuseum.Editor
{
    /// <summary>
    /// Casts the twelve figures of the game: the visitor (role 0) and the eleven people of the
    /// approved story (1..11; <c>Quest.Keepers</c> names the role of each, young Halil is 11).
    /// Every figure is a Unity Humanoid, so one set of motion clips and one animator
    /// controller serve any model.
    ///
    /// A role is played by a scanned person when its folder exists under
    /// <see cref="People"/> (prepared by Tools/prepare_characters.py), otherwise by
    /// the motion library's mannequin in that role's own museum finish.
    ///
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.CharacterCast.Report
    /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.CharacterCast.Lineup
    /// </summary>
    internal static class CharacterCast
    {
        internal const string People = "Assets/Art/Characters";
        internal const string ControllerPath = MotionForge.Folder + "/Visitor.controller";
        private const string Finishes = MotionForge.Folder + "/Finishes";
        private const string Lit = "Universal Render Pipeline/Lit";
        // Height of the base of the skull as a share of standing height, measured on the mannequin.
        private const float HeadShare = .858f;
        private const float EyeShare = .935f;
        private const float HairCutoff = .38f;

        /// <summary>One role: who plays it, how tall they stand, and the mannequin finish used without a person.</summary>
        private readonly struct Role
        {
            public readonly string person, title, finish;
            public readonly float height, satin, jointMetal, jointGloss;
            public readonly Color shell, joints;

            public Role(string person, string title, float height, string finish, Color shell, float satin, Color joints, float jointMetal, float jointGloss)
            {
                this.person = person; this.title = title; this.height = height; this.finish = finish;
                this.shell = shell; this.satin = satin; this.joints = joints; this.jointMetal = jointMetal; this.jointGloss = jointGloss;
            }

            // PEOPLE PORT 22 Nov (generated people, hook v2): a generated person stands at their own listed height.
            /// <summary>The same role played by someone of another height.</summary>
            public Role Standing(float metres) => new Role(person, title, metres, finish, shell, satin, joints, jointMetal, jointGloss);
        }

        // PEOPLE PORT 22 Nov (generated people, hook v2): GeneratedPeople checks the roles of Assets/Art/People/People.json against these.
        /// <summary>The title of every row, in row order: what Assets/Art/People/People.json may name as a role.</summary>
        internal static string[] Titles => Cast.Select(r => r.title).ToArray();

        private static readonly Color Brass = new Color(.71f, .54f, .27f), AgedBrass = new Color(.56f, .44f, .25f), Iron = new Color(.23f, .23f, .24f),
            Steel = new Color(.78f, .80f, .83f);

        // The visitor is an ivory museum mannequin with brass joints. The archive
        // witnesses wear the cool and earthen tones of their hall with aged brass;
        // the diorama crew wear workshop tones with dark iron. Which site each row
        // stands at is Quest.Keepers' business, not this table's.
        private static readonly Role[] Cast =
        {
            new Role("Male_Adult_07", "visitor", 1.76f, "Ivory", new Color(.86f, .82f, .73f), .38f, Brass, .92f, .64f),
            new Role("Male_Adult_03", "archive witness", 1.78f, "Slate", new Color(.27f, .34f, .41f), .30f, AgedBrass, .9f, .55f),
            new Role("Female_Adult_06", "desk witness", 1.66f, "Madder", new Color(.47f, .25f, .20f), .30f, AgedBrass, .9f, .55f),
            new Role("Male_Adult_14", "textile witness", 1.74f, "Olive", new Color(.34f, .37f, .24f), .30f, AgedBrass, .9f, .55f),
            new Role("Female_Adult_09", "workshop hand", 1.63f, "Walnut", new Color(.38f, .28f, .19f), .28f, Iron, .85f, .48f),
            new Role("Male_Adult_08", "carter", 1.80f, "Indigo", new Color(.23f, .25f, .34f), .28f, Iron, .85f, .48f),
            new Role("Female_Adult_15", "field nurse", 1.68f, "Sage", new Color(.31f, .42f, .38f), .28f, Iron, .85f, .48f),
            // Rows 7 to 11, the people the approved story adds (Quest.Keepers names the row of each). Each has a
            // person of their own, so a scanned cast never doubles anyone, and a finish of their own, so no two
            // rows share a material file. The one person of today wears a saturated, glossy colour with bright
            // steel joints; the people of 1920 keep the matt earth tones and aged metals of the first six.
            new Role("Female_Adult_02", "museum attendant of today", 1.66f, "Cobalt", new Color(.15f, .29f, .53f), .46f, Steel, .95f, .82f),
            new Role("Male_Adult_05", "schoolteacher", 1.76f, "Charcoal", new Color(.21f, .21f, .23f), .26f, AgedBrass, .9f, .55f),
            new Role("Female_Adult_11", "keeper at the balcony", 1.64f, "Plum", new Color(.38f, .24f, .32f), .30f, AgedBrass, .9f, .55f),
            new Role("Male_Adult_11", "weaver", 1.74f, "Saffron", new Color(.60f, .44f, .17f), .26f, Iron, .85f, .48f),
            // A boy of twelve: short, in undyed wheat that a lantern picks out, and never the visitor's ivory.
            new Role("Male_Child_01", "young messenger, twelve years old", 1.46f, "Wheat", new Color(.70f, .60f, .43f), .30f, Brass, .9f, .6f)
        };

        private sealed class Model
        {
            public GameObject prefab;
            public Avatar avatar;
            public string folder;
            public bool person;
            // PEOPLE PORT 22 Nov (generated people, hook v2)
            /// <summary>Set for a person from <see cref="GeneratedPeople"/>: arrives dressed, with their own height and motion.</summary>
            public GeneratedPeople.Person generated;
        }

        private static readonly Dictionary<int, Model> Resolved = new Dictionary<int, Model>();
        private static AnimatorController controller;
        private static VisitorGait gait;

        // ------------------------------------------------------------------ casting

        /// <summary>
        /// Adds the figure for <paramref name="role"/> under <paramref name="parent"/>, standing on the
        /// parent's origin and facing its forward axis, on the parent's layer.
        /// </summary>
        /// <param name="asGuide">Stands in a hall like a guide whatever the role (a stroller in the visitor's body); null: every role but the visitor.</param>
        /// <param name="seed">What sets this figure's own rhythm of breath and glances; null: the role.</param>
        /// <param name="walks">A figure that walks the halls in another body than the grandson's (a stroller): it walks upright.</param>
        internal static VisitorWalk Add(Transform parent, int role, bool? asGuide = null, int? seed = null, bool walks = false)
        {
            if (!parent) throw new ArgumentNullException(nameof(parent));
            if (role < 0 || role >= Cast.Length) throw new ArgumentOutOfRangeException(nameof(role), $"Roles run from 0 to {Cast.Length - 1}.");
            var part = Cast[role];
            var motion = Controller();
            var model = Resolve(role);
            // PEOPLE PORT 22 Nov: a generated person stands as tall as their listing says, hat included.
            if (model.generated != null) part = part.Standing(model.generated.top);
            bool guide = asGuide ?? role > 0;

            var figure = (GameObject)PrefabUtility.InstantiatePrefab(model.prefab, parent);
            figure.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (var child in figure.GetComponentsInChildren<Transform>(true))
                child.gameObject.layer = parent.gameObject.layer;
            foreach (var legacy in figure.GetComponentsInChildren<Animation>(true))
                Object.DestroyImmediate(legacy);

            var skins = figure.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            if (skins.Length == 0)
                throw new InvalidDataException($"{AssetDatabase.GetAssetPath(model.prefab)} imported without a skinned mesh.");
            // PEOPLE PORT 22 Nov: a generated person arrives wearing their own material; everyone else is dressed or finished as before.
            if (model.generated != null) { }
            else if (model.person) Dress(skins, model.folder, part);
            else Finish(skins, role);

            float stature = Stature(figure, model.avatar, skins);
            figure.transform.localScale *= part.height / stature;
            // PEOPLE PORT 22 Nov: the scene generator lifts a guide's anchor 1.5 cm off the floor. A generated person's soles
            // are tuned to their origin, so they are put down on the floor under the anchor itself (generated guides only;
            // the mannequins keep the generator's lift exactly as before).
            if (guide && model.generated != null && Physics.Raycast(parent.position + Vector3.up * .3f, Vector3.down, out var ground, .6f,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) && parent.position.y - ground.point.y is float lifted && lifted > 0f && lifted < .05f)
                figure.transform.position -= Vector3.up * lifted;
            foreach (var skin in skins)
            {
                skin.shadowCastingMode = ShadowCastingMode.On;
                skin.receiveShadows = true;
                skin.quality = SkinQuality.Bone4;
                skin.lightProbeUsage = LightProbeUsage.BlendProbes;
                skin.reflectionProbeUsage = ReflectionProbeUsage.BlendProbes;
                // The player is always near the camera and its limbs travel far from the
                // rest pose, so its bounds follow the skeleton. Guides stand in place:
                // a roomy fixed box costs nothing per frame and lets them be culled.
                skin.updateWhenOffscreen = !guide;
                if (guide) skin.localBounds = Reach(skin, figure.transform, part.height);
            }

            var animator = figure.GetComponent<Animator>();
            if (!animator) animator = figure.AddComponent<Animator>();
            // One animator poses the figure. A model importer may leave its own further down
            // the hierarchy, playing the first clip of the file on the same bones.
            foreach (var other in figure.GetComponentsInChildren<Animator>(true))
                if (other != animator) Object.DestroyImmediate(other);
            animator.avatar = model.avatar;
            // PEOPLE PORT 22 Nov: a generated person stands, talks and glances with the standing motion of generated people:
            // the same controller with some clips replaced (GeneratedPeople.MotionFolder). Everyone else keeps the shared one.
            animator.runtimeAnimatorController = model.generated != null && model.generated.motion ? model.generated.motion : motion;
            // whoever walks in the grandson's body (the player, and the strollers dressed in it) walks his calmer walk.
            // the strollers in other bodies walk with their heads up, and every walker's playback follows
            // the ground its own walk's feet cover (VisitorGait.walkCover).
            var own = gait;
            if (role == 0) animator.runtimeAnimatorController = Walker(animator.runtimeAnimatorController, CalmWalkControllerPath, "Grandson", MotionForge.CalmWalk, out own.walkCover);
            else if (walks) animator.runtimeAnimatorController = Walker(animator.runtimeAnimatorController, UprightWalkControllerPath, "Stroller", MotionForge.UprightWalk, out own.walkCover);
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.Normal;
            animator.cullingMode = guide ? AnimatorCullingMode.CullUpdateTransforms : AnimatorCullingMode.AlwaysAnimate;

            if (guide)
            {
                // A guide is a person in the room: the visitor walks round them
                // and the camera boom does not pass through them.
                float scale = Mathf.Max(.01f, figure.transform.lossyScale.y);
                var body = figure.AddComponent<CapsuleCollider>();
                body.direction = 1;
                body.height = part.height / scale;
                body.radius = .24f / scale;
                body.center = Vector3.up * (part.height * .5f / scale);
            }

            var walk = figure.GetComponent<VisitorWalk>();
            if (!walk) walk = figure.AddComponent<VisitorWalk>();
            // PEOPLE PORT 22 Nov: a generated person's eyes sit at their listed stature (crown, without the hat), not at the hat's top.
            walk.Configure(guide, seed ?? role, own, (model.generated?.stature ?? part.height) * EyeShare);
            EditorUtility.SetDirty(figure);
            return walk;
        }

        /// <summary>
        /// Lists who plays each role and whom each role plays in the approved story (from Quest.Keepers).
        /// Also the quickest way to import and validate new people.
        /// </summary>
        public static void Report()
        {
            Controller();
            var lines = new List<string>();
            for (int role = 0; role < Cast.Length; role++)
            {
                var model = Resolve(role);
                // PEOPLE PORT 22 Nov: a generated person is named as such.
                lines.Add($"  {role} {Cast[role].title}, {Cast[role].height:F2} m, plays {Plays(role)}: " + (model.generated != null
                    ? $"{model.generated.name}, generated ({model.folder}), {model.generated.top:F2} m" : model.person
                    ? $"{Cast[role].person} ({model.folder})"
                    : $"library mannequin in {Cast[role].finish} ({People}/{Cast[role].person} is not on disk)"));
            }
            var unplayed = Quest.Keepers.Where(k => k.Role <= 0 || k.Role >= Cast.Length).Select(k => k.Id.ToString()).ToArray();
            if (unplayed.Length > 0)
                throw new InvalidDataException("Character cast: Quest.Keepers names roles the cast does not have for " + string.Join(", ", unplayed) + ".");
            Debug.Log("CHARACTER CAST\n" + string.Join("\n", lines));
        }

        /// <summary>The people of Quest.Keepers that a role plays, with their site; the visitor for role 0.</summary>
        private static string Plays(int role)
        {
            if (role == 0) return "the visitor";
            var people = Quest.Keepers.Where(k => k.Role == role)
                .Select(k => k.Site == SiteAction.Arrive ? $"{k.Id} (no site)" : $"{k.Id} ({k.Site} {k.Number})").ToArray();
            return people.Length == 0 ? "nobody in the approved story" : string.Join(" and ", people);
        }

        /// <summary>
        /// Renders the twelve figures side by side (the people in the order the story meets them,
        /// the visitor in the middle), and the visitor alone in mid-stride, to Logs/look/cast so
        /// models, finishes and retargeting can be judged before any hall is generated. Needs a
        /// graphics device: run without -nographics.
        ///
        /// Unity -batchmode -quit -projectPath . -executeMethod AntepMuseum.Editor.CharacterCast.Lineup
        /// </summary>
        public static void Lineup()
        {
            // Review frames must use the final shaders, never a compile placeholder.
            ShaderUtil.allowAsyncCompilation = false;
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(.42f, .41f, .40f);
            var key = new GameObject("Key light", typeof(Light)).GetComponent<Light>();
            key.type = LightType.Directional;
            key.color = new Color(1f, .95f, .86f);
            key.intensity = 1.25f;
            key.shadows = LightShadows.Soft;
            key.transform.rotation = Quaternion.Euler(38f, 152f, 0f);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Studio floor";
            floor.transform.localScale = new Vector3(3f, 1f, 3f);
            var stone = new Material(Shader.Find(Lit));
            stone.SetColor("_BaseColor", new Color(.55f, .53f, .50f));
            stone.SetFloat("_Smoothness", .25f);
            floor.GetComponent<MeshRenderer>().sharedMaterial = stone;

            // The visitor walks in the middle; the people stand in the order the story meets them
            // (Nermin, Nuri, Zeliha, the three archive keepers | Gulsum, Meryem, Yusuf, Hasan, young Halil).
            // Poses are indexed by role.
            string[] poses = { "Walk", "Idle", "Talk", "Idle", "Interact", "Idle", "Talk", "Talk", "Idle", "Idle", "Interact", "Idle" };
            int[] order = { 7, 8, 9, 1, 3, 2, 0, 4, 6, 10, 5, 11 };
            if (poses.Length != Cast.Length || order.Length != Cast.Length || order.Distinct().Count() != Cast.Length)
                throw new InvalidDataException("Character lineup: poses and order must name every role of the cast once.");
            float middle = (order.Length - 1) * .5f;
            Transform visitor = null;
            for (int place = 0; place < order.Length; place++)
            {
                int role = order[place];
                var mark = new GameObject("Mark " + role).transform;
                mark.SetPositionAndRotation(new Vector3((place - middle) * .82f, 0f, 0f), Quaternion.Euler(0f, 180f + (middle - place) * 5f, 0f));
                var figure = Add(mark, role);
                var clip = figure.GetComponent<Animator>().runtimeAnimatorController.animationClips.First(c => c && c.name == poses[role]);
                clip.SampleAnimation(figure.gameObject, clip.length * Mathf.Repeat(.31f + .09f * role, 1f));
                if (role == 0) visitor = mark;
            }

            string folder = Path.Combine(Directory.GetCurrentDirectory(), "Logs", "look", "cast");
            Directory.CreateDirectory(folder);
            var camera = new GameObject("Studio camera", typeof(Camera)).GetComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(.17f, .18f, .19f);
            camera.nearClipPlane = .1f;
            void Shoot(string name, Vector3 from, Vector3 at, float fieldOfView, int width, int height)
            {
                camera.fieldOfView = fieldOfView;
                camera.transform.SetPositionAndRotation(from, Quaternion.LookRotation(at - from, Vector3.up));
                var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                var before = RenderTexture.active;
                camera.targetTexture = target;
                camera.Render();    // the first pass settles the shadow atlas
                camera.Render();
                RenderTexture.active = target;
                var image = new Texture2D(width, height, TextureFormat.RGB24, false);
                image.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                image.Apply();
                RenderTexture.active = before;
                camera.targetTexture = null;
                File.WriteAllBytes(Path.Combine(folder, name + ".jpg"), image.EncodeToJPG(90));
                Object.DestroyImmediate(image);
                RenderTexture.ReleaseTemporary(target);
            }
            // Twelve figures .82 m apart: far enough back that the row (about 9.6 m) fits the 2.4:1 frame.
            Shoot("lineup", new Vector3(0f, 1.3f, -9.2f), new Vector3(0f, .9f, 0f), 30f, 1920, 800);
            Vector3 centre = visitor.position;
            Shoot("visitor_front", centre + new Vector3(-.9f, 1.25f, -3.1f), centre + Vector3.up * .92f, 34f, 960, 1280);
            Shoot("visitor_back", centre + new Vector3(.9f, 1.25f, 3.1f), centre + Vector3.up * .92f, 34f, 960, 1280);
            Shoot("visitor_face", centre + new Vector3(-.35f, 1.62f, -1.05f), centre + Vector3.up * 1.52f, 30f, 960, 960);
            Debug.Log("CHARACTER LINEUP written to " + folder);
        }

        /// <summary>
        /// Throws with a precise reason when a cast figure in a generated scene is not a complete,
        /// animated humanoid. Scene verification calls this for the visitor and for each guide.
        /// </summary>
        internal static void Validate(Animator figure)
        {
            void Need(bool yes, string message)
            {
                if (!yes) throw new InvalidDataException("Character check: " + (figure ? figure.name + ": " : "") + message);
            }
            Need(figure, "there is no animator.");
            Need(figure.avatar && figure.avatar.isValid && figure.avatar.isHuman, "the animator has no valid humanoid avatar.");
            Need(figure.GetComponent<VisitorWalk>(), "the walk driver is not on the animator's object.");
            // PEOPLE PORT 22 Nov: a generated person's controller is the shared one with some clips replaced (an AnimatorOverrideController).
            var shared = figure.runtimeAnimatorController is AnimatorOverrideController replaced ? replaced.runtimeAnimatorController : figure.runtimeAnimatorController;
            Need(AssetDatabase.GetAssetPath(shared) == ControllerPath, "the animator does not use " + ControllerPath + ".");
            var skins = figure.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Need(skins.Length > 0 && skins.All(s => s.sharedMaterials.All(m => m && m.shader && m.shader.name == Lit)), "a skinned mesh is missing a URP Lit material.");
            var clips = figure.runtimeAnimatorController.animationClips.Where(c => c).GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());
            // the grandson's body walks the calm walk in the walk's place (CalmWalk); a
            // stroller in another body walks the upright walk there.
            if (!clips.ContainsKey("Walk") && clips.TryGetValue("WalkCalm", out var calm)) clips["Walk"] = calm;
            if (!clips.ContainsKey("Walk") && clips.TryGetValue("WalkUpright", out var upright)) clips["Walk"] = upright;
            foreach (string name in new[] { "Idle", "Walk", "Jog", "Talk", "Sit" }.Concat(Enum.GetNames(typeof(VisitorGesture))))
                Need(clips.TryGetValue(name, out var clip) && clip.length > .6f, "motion clip " + name + " is missing from the controller.");
            Transform left = Bone(figure.gameObject, figure.avatar, "LeftFoot"), right = Bone(figure.gameObject, figure.avatar, "RightFoot");
            Need(left && right, "the avatar's foot bones are not in the hierarchy.");
            var walk = clips["Walk"];
            // The left foot lands at the start of the walk cycle and trails half a cycle later.
            walk.SampleAnimation(figure.gameObject, 0f);
            Vector3 landed = left.position;
            float apart = Vector3.Distance(left.position, right.position);
            walk.SampleAnimation(figure.gameObject, walk.length * .5f);
            Vector3 trailing = left.position;
            clips["Idle"].SampleAnimation(figure.gameObject, 0f);
            Need(apart > .25f && Vector3.Distance(landed, trailing) > .25f, "the walk clip does not move the feet: humanoid retargeting is not reaching the skeleton.");
        }

        /// <summary>
        /// Gives every skinned slot under <paramref name="owner"/> that is not URP Lit the visitor's
        /// mannequin finish and returns how many slots changed. Lets a scene generated with an
        /// older cast still build with drawable materials.
        /// </summary>
        internal static int Repair(Transform owner)
        {
            var shell = Shell(0);
            var joints = Joints(0);
            int changed = 0;
            foreach (var skin in owner.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var materials = skin.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    if (materials[i] && materials[i].shader && materials[i].shader.name == Lit) continue;
                    materials[i] = IsJoint(materials[i]) ? joints : shell;
                    changed++;
                }
                skin.sharedMaterials = materials;
                EditorUtility.SetDirty(skin);
            }
            return changed;
        }

        // ------------------------------------------------------------------ models

        private static Model Resolve(int role)
        {
            if (Resolved.TryGetValue(role, out var known) && known.prefab && known.avatar) return known;
            // PEOPLE PORT 22 Nov: a row resolves to a generated person first (Assets/Art/People/People.json), then a scanned person, then the mannequin.
            var model = Generated(role) ?? Person(Cast[role]) ?? Mannequin();
            Resolved[role] = model;
            return model;
        }

        private static Model Mannequin()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(MotionForge.Source);
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath);
            if (!prefab || !avatar || !avatar.isValid || !avatar.isHuman)
                throw new InvalidOperationException($"The library mannequin needs {MotionForge.Source} and a valid humanoid {MotionForge.AvatarPath}. " +
                    "Run AntepMuseum.Editor.MotionForge.Run to bake them.");
            return new Model { prefab = prefab, avatar = avatar, folder = MotionForge.Folder, person = false };
        }

        // PEOPLE PORT 22 Nov (generated people, hook v2)
        /// <summary>The generated person listed for this row in <see cref="GeneratedPeople.Listing"/>, if any.</summary>
        private static Model Generated(int role)
        {
            var who = GeneratedPeople.For(role);
            return who == null ? null : new Model { prefab = who.prefab, avatar = who.avatar, folder = who.folder, person = true, generated = who };
        }

        private static Model Person(Role part)
        {
            string folder = $"{People}/{part.person}";
            if (!Directory.Exists(folder)) return null;
            string path = $"{folder}/{part.person}.fbx";
            if (!File.Exists(path))
                throw new FileNotFoundException($"{part.person}: {folder} exists but {path} does not. " +
                    "Run Tools/prepare_characters.py again, or remove the folder to cast the library mannequin for this role.");
            // The prepare script may have copied this person in since the editor last looked.
            if (!AssetImporter.GetAtPath(path))
                AssetDatabase.ImportAsset(folder, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
            if (!(AssetImporter.GetAtPath(path) is ModelImporter importer))
                throw new InvalidDataException($"{part.person}: Unity did not import {path} as a model.");
            string before = Rules(importer);
            Rig(importer);
            if (Rules(importer) != before) importer.SaveAndReimport();
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            var avatar = AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (!prefab || !avatar || !avatar.isValid || !avatar.isHuman)
                throw new InvalidDataException($"{part.person}: Unity could not build a valid humanoid avatar from {path} " +
                    $"(avatar {(avatar ? "present" : "missing")}, valid {avatar && avatar.isValid}, human {avatar && avatar.isHuman}). " +
                    "Automatic mapping expects the 3ds Max Biped skeleton (Bip01 Pelvis, Bip01 Spine, Bip01 L Thigh, Bip01 L UpperArm …) " +
                    "with every required bone present. Open the model's Rig tab to see which bone failed, " +
                    $"or remove {folder} to cast the library mannequin for this role.");
            var mapped = avatar.humanDescription.human;
            string Mapped(string human) => mapped.FirstOrDefault(b => b.humanName == human).boneName ?? "unmapped";
            Debug.Log($"Character cast: {part.person} mapped {mapped.Length} humanoid bones " +
                $"(Hips '{Mapped("Hips")}', Head '{Mapped("Head")}', LeftHand '{Mapped("LeftHand")}', LeftFoot '{Mapped("LeftFoot")}').");
            return new Model { prefab = prefab, avatar = avatar, folder = folder, person = true };
        }

        /// <summary>
        /// Import rules for a scanned person: a Humanoid rig mapped automatically from the model's
        /// own skeleton, no embedded animation, four bone weights. Imported materials are only
        /// read for their names, which tell body, head and hair slots apart.
        /// </summary>
        private static void Rig(ModelImporter model)
        {
            model.animationType = ModelImporterAnimationType.Human;
            model.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            model.optimizeGameObjects = false;
            model.importAnimation = false;
            model.importBlendShapes = false;
            model.importCameras = false;
            model.importLights = false;
            model.importVisibility = false;
            model.useFileScale = true;
            model.globalScale = 1f;
            model.isReadable = false;
            model.meshCompression = ModelImporterMeshCompression.Low;
            model.skinWeights = ModelImporterSkinWeights.Standard;
            model.importNormals = ModelImporterNormals.Import;
            model.importTangents = ModelImporterTangents.CalculateMikk;
            model.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription;
            model.materialName = ModelImporterMaterialName.BasedOnMaterialName;
            model.materialSearch = ModelImporterMaterialSearch.Local;
        }

        private static string Rules(ModelImporter m) => string.Join("|", m.animationType, m.avatarSetup, m.optimizeGameObjects,
            m.importAnimation, m.importBlendShapes, m.importCameras, m.importLights, m.importVisibility, m.useFileScale, m.globalScale,
            m.isReadable, m.meshCompression, m.skinWeights, m.importNormals, m.importTangents, m.materialImportMode, m.materialName, m.materialSearch);

        /// <summary>Loads a prepared texture with the import rules its suffix calls for.</summary>
        private static Texture2D Prepared(string path)
        {
            if (!(AssetImporter.GetAtPath(path) is TextureImporter texture)) return null;
            string Signature() => string.Join("|", texture.textureType, texture.maxTextureSize, texture.mipmapEnabled, texture.anisoLevel,
                texture.wrapMode, texture.textureCompression, texture.sRGBTexture, texture.alphaSource, texture.alphaIsTransparency,
                texture.mipMapsPreserveCoverage, texture.alphaTestReferenceValue);
            string before = Signature();
            string name = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
            bool normal = name.EndsWith("_normal", StringComparison.Ordinal), gloss = name.EndsWith("_specular", StringComparison.Ordinal);
            bool hair = name.EndsWith("_opacity_color", StringComparison.Ordinal);
            texture.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            texture.maxTextureSize = 1024;
            texture.mipmapEnabled = true;
            texture.anisoLevel = 4;
            texture.wrapMode = TextureWrapMode.Repeat;
            texture.textureCompression = TextureImporterCompression.Compressed;
            // Gloss is data; everything else is colour.
            texture.sRGBTexture = !normal && !gloss;
            texture.alphaSource = gloss || hair ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            texture.alphaIsTransparency = hair;
            // Keep thin strands of hair from dissolving in the smaller mip levels.
            texture.mipMapsPreserveCoverage = hair;
            texture.alphaTestReferenceValue = HairCutoff;
            if (Signature() != before) texture.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        private static Transform Bone(GameObject figure, Avatar avatar, string human)
        {
            string bone = avatar.humanDescription.human.FirstOrDefault(b => b.humanName == human).boneName;
            return string.IsNullOrEmpty(bone) ? null : figure.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == bone);
        }

        /// <summary>
        /// Standing height of a freshly instantiated figure in world metres: the top of its
        /// meshes, cross-checked against the head bone because skinned bounds are only as good
        /// as the importer that wrote them.
        /// </summary>
        private static float Stature(GameObject figure, Avatar avatar, SkinnedMeshRenderer[] skins)
        {
            float ground = figure.transform.position.y;
            float top = skins.Max(Top) - ground;
            var head = Bone(figure, avatar, "Head");
            float estimate = head ? (head.position.y - ground) / HeadShare : 0f;
            bool plausible = top > .5f && top < 3f;
            if (estimate > .5f && (!plausible || Mathf.Abs(top - estimate) > .15f * estimate)) return estimate;
            if (!plausible)
                throw new InvalidDataException($"{figure.name}: cannot measure the figure's height (mesh top {top:F2} m, no usable head bone).");
            return top;
        }

        /// <summary>
        /// Highest world point of a skinned mesh's rest-pose box. Read from the stored box rather
        /// than <see cref="Renderer.bounds"/>, which is only refreshed when the mesh is drawn.
        /// </summary>
        private static float Top(SkinnedMeshRenderer skin)
        {
            var space = skin.rootBone ? skin.rootBone : skin.transform;
            var box = skin.localBounds;
            float top = float.NegativeInfinity;
            for (int corner = 0; corner < 8; corner++)
            {
                var offset = new Vector3((corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1);
                top = Mathf.Max(top, space.TransformPoint(box.center + Vector3.Scale(box.extents, offset)).y);
            }
            return top;
        }

        /// <summary>
        /// Culling box for a figure that stands in place: a cube round everything its arms can
        /// reach, centred at half its height. It is built from the figure's own size instead of
        /// the box the importer stored, and expressed in the space the renderer measures bounds
        /// in (its root bone when it has one).
        /// </summary>
        private static Bounds Reach(SkinnedMeshRenderer skin, Transform figure, float height)
        {
            var space = skin.rootBone ? skin.rootBone : skin.transform;
            Vector3 scale = space.lossyScale;
            float smallest = Mathf.Max(1e-4f, Mathf.Min(Mathf.Abs(scale.x), Mathf.Min(Mathf.Abs(scale.y), Mathf.Abs(scale.z))));
            Vector3 centre = space.InverseTransformPoint(figure.position + Vector3.up * (height * .5f));
            // A cube of this half-size holds a sphere of the same radius however the bone is turned.
            return new Bounds(centre, Vector3.one * (2f * height * .8f / smallest));
        }

        // ------------------------------------------------------------------ materials

        private static Material Paint(string path, Action<Material> paint)
        {
            var shader = Shader.Find(Lit);
            if (!shader) throw new InvalidOperationException("URP Lit is required to render the cast.");
            string folder = Path.GetDirectoryName(path).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(folder))
                AssetDatabase.CreateFolder(Path.GetDirectoryName(folder).Replace('\\', '/'), Path.GetFileName(folder));
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!material)
            {
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            // Painted from scratch every time: the code is the single source of the look.
            material.shader = shader;
            material.SetFloat("_WorkflowMode", 1f);
            material.SetFloat("_Surface", 0f);
            material.SetFloat("_AlphaClip", 0f);
            material.SetFloat("_Cull", (float)CullMode.Back);
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BaseMap", null);
            material.SetTexture("_BumpMap", null);
            material.SetTexture("_MetallicGlossMap", null);
            material.SetFloat("_Metallic", 0f);
            material.DisableKeyword("_NORMALMAP");
            material.DisableKeyword("_METALLICSPECGLOSSMAP");
            material.DisableKeyword("_ALPHATEST_ON");
            material.SetFloat("_AlphaToMask", 0f);
            material.SetOverrideTag("RenderType", "Opaque");
            material.renderQueue = -1;
            paint(material);
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        private static bool IsJoint(Material source) =>
            source && source.name.IndexOf("joint", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Satin resin shell of the mannequin in a role's colour.</summary>
        private static Material Shell(int role) => Paint($"{Finishes}/{Cast[role].finish}Shell.mat", m =>
        {
            m.SetColor("_BaseColor", Cast[role].shell);
            m.SetFloat("_Smoothness", Cast[role].satin);
            // The library model declares its shells double-sided; honour it so no seam opens.
            m.SetFloat("_Cull", (float)CullMode.Off);
        });

        /// <summary>Metal ball joints of the mannequin.</summary>
        private static Material Joints(int role) => Paint($"{Finishes}/{Cast[role].finish}Joints.mat", m =>
        {
            m.SetColor("_BaseColor", Cast[role].joints);
            m.SetFloat("_Metallic", Cast[role].jointMetal);
            m.SetFloat("_Smoothness", Cast[role].jointGloss);
            m.SetFloat("_Cull", (float)CullMode.Off);
        });

        private static void Finish(SkinnedMeshRenderer[] skins, int role)
        {
            var shell = Shell(role);
            var joints = Joints(role);
            foreach (var skin in skins)
            {
                var materials = skin.sharedMaterials;
                for (int i = 0; i < materials.Length; i++) materials[i] = IsJoint(materials[i]) ? joints : shell;
                skin.sharedMaterials = materials;
            }
        }

        /// <summary>
        /// Rebuilds a scanned person's three materials from the prepared textures: clothed body,
        /// head, and the alpha-cut cards that carry hair and lashes.
        /// </summary>
        private static void Dress(SkinnedMeshRenderer[] skins, string folder, Role part)
        {
            var files = Directory.GetFiles(folder).Select(f => f.Replace('\\', '/'))
                .Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)).ToArray();
            Texture2D Map(string suffix)
            {
                string file = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
                return file == null ? null : Prepared(file);
            }
            bool HasAlpha(Texture2D map) => map && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(map)) is TextureImporter t && t.DoesSourceTextureHaveAlpha();

            Texture2D bodyColor = Map("_body_color"), headColor = Map("_head_color"), hairColor = Map("_opacity_color");
            if (!bodyColor || !headColor)
                throw new FileNotFoundException($"{part.person}: {folder} has no *_body_color / *_head_color texture. Run Tools/prepare_characters.py again.");

            void Skin(Material m, Texture2D color, Texture2D normal, Texture2D gloss, float smoothness)
            {
                m.SetTexture("_BaseMap", color);
                if (normal)
                {
                    m.SetTexture("_BumpMap", normal);
                    m.SetFloat("_BumpScale", 1f);
                    m.EnableKeyword("_NORMALMAP");
                }
                // The prepared specular map carries gloss in its alpha and no metal in its
                // colour; a map without alpha would be read as metal, so it is left out.
                if (HasAlpha(gloss))
                {
                    m.SetTexture("_MetallicGlossMap", gloss);
                    m.EnableKeyword("_METALLICSPECGLOSSMAP");
                    m.SetFloat("_Smoothness", smoothness * 2f);
                }
                else m.SetFloat("_Smoothness", smoothness);
            }

            var body = Paint($"{folder}/{part.person}_Body.mat",
                m => Skin(m, bodyColor, Map("_body_normal"), Map("_body_specular"), .2f));
            var head = Paint($"{folder}/{part.person}_Head.mat",
                m => Skin(m, headColor, Map("_head_normal"), Map("_head_specular"), .24f));
            var hair = !hairColor ? head : Paint($"{folder}/{part.person}_Hair.mat", m =>
            {
                m.SetTexture("_BaseMap", hairColor);
                m.SetFloat("_Smoothness", .22f);
                m.SetFloat("_Cull", (float)CullMode.Off);
                if (!HasAlpha(hairColor)) return;
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", HairCutoff);
                m.EnableKeyword("_ALPHATEST_ON");
                // With multisampling on, coverage softens the cut edge of each strand.
                m.SetFloat("_AlphaToMask", 1f);
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)RenderQueue.AlphaTest;
            });
            if (hairColor && !HasAlpha(hairColor))
                Debug.LogWarning($"Character cast: {part.person} hair texture has no alpha channel; hair and lashes will draw as solid cards.");

            // Slots are told apart by the names the model gives its materials, their
            // textures and its meshes: "…_opacity" for hair cards, "…_head", "…_body".
            var seen = new List<string>();
            var unknown = new List<string>();
            bool faced = false;
            foreach (var skin in skins)
            {
                var materials = skin.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    var source = materials[i];
                    Texture picture = !source ? null : source.HasProperty("_BaseMap") ? source.GetTexture("_BaseMap")
                        : source.HasProperty("_MainTex") ? source.GetTexture("_MainTex") : null;
                    string label = $"{(source ? source.name : "unnamed")} {(picture ? picture.name : "")} on {skin.name}";
                    bool Says(string word) => label.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0;
                    seen.Add(label);
                    if (Says("opacity") || Says("hair") || Says("lash")) materials[i] = hair;
                    else if (Says("head") || Says("face"))
                    {
                        materials[i] = head;
                        faced = true;
                    }
                    else
                    {
                        if (!Says("body")) unknown.Add(label);
                        materials[i] = body;
                    }
                }
                skin.sharedMaterials = materials;
            }
            // Without a recognised head slot the face would wear the clothing texture.
            if (!faced)
                throw new InvalidDataException($"{part.person}: no material slot names the head, so the face cannot be textured. " +
                    $"Slots found: {string.Join("; ", seen.Distinct())}. Expected Rocketbox names such as m001_body, m001_head, m001_opacity.");
            if (unknown.Count > 0)
                Debug.LogWarning($"Character cast: {part.person} has material slots that name neither body, head nor opacity " +
                    $"and were given the body material: {string.Join("; ", unknown.Distinct())}.");
        }

        // ------------------------------------------------------------------ motion

        internal const string CalmWalkControllerPath = MotionForge.Folder + "/Grandson.overrideController";
        internal const string UprightWalkControllerPath = MotionForge.Folder + "/Stroller.overrideController";
        private static readonly Dictionary<string, (AnimatorOverrideController asset, RuntimeAnimatorController from, float cover)> walkers = new();

        /// <summary>
        /// <paramref name="current"/> (the
        /// shared controller, or the standing motion of generated people built on it) with its walk replaced by the clip
        /// <paramref name="make"/> writes (MotionForge.CalmWalk or UprightWalk), stored at <paramref name="path"/> and rebuilt
        /// once per editor session. The new walk keeps the library walk's timing, so the blend thresholds stay valid;
        /// <paramref name="cover"/> is the ground its feet cover at unit playback (MotionForge.Cover), which the figure's
        /// playback follows.
        /// </summary>
        private static AnimatorOverrideController Walker(RuntimeAnimatorController current, string path, string name, Func<AnimationClip> make, out float cover)
        {
            if (walkers.TryGetValue(path, out var made) && made.asset && made.from == current) { cover = made.cover; return made.asset; }
            var clip = make();
            cover = MotionForge.Cover(clip);
            var shared = current is AnimatorOverrideController replaced ? replaced.runtimeAnimatorController : current;
            var kept = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            if (current is AnimatorOverrideController standing) standing.GetOverrides(kept);
            var asset = AssetDatabase.LoadAssetAtPath<AnimatorOverrideController>(path);
            if (!asset)
            {
                asset = new AnimatorOverrideController(shared) { name = name };
                AssetDatabase.CreateAsset(asset, path);
            }
            asset.runtimeAnimatorController = shared;
            var pairs = new List<KeyValuePair<AnimationClip, AnimationClip>>();
            asset.GetOverrides(pairs);
            bool walkFound = false;
            for (int i = 0; i < pairs.Count; i++)
            {
                var key = pairs[i].Key;
                bool walk = key && key.name == "Walk";
                walkFound |= walk;
                pairs[i] = new KeyValuePair<AnimationClip, AnimationClip>(key, walk ? clip : kept.FirstOrDefault(p => p.Key == key).Value);
            }
            if (!walkFound) throw new InvalidDataException($"{ControllerPath} has no Walk clip for the {name} walk to replace.");
            asset.ApplyOverrides(pairs);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            walkers[path] = (asset, current, cover);
            return asset;
        }

        /// <summary>
        /// The one animator controller every figure shares, rebuilt from the baked Humanoid clips
        /// and their measured speeds once per editor session. It is rebuilt inside the same asset,
        /// so scenes generated earlier keep their reference.
        /// </summary>
        internal static AnimatorController Controller()
        {
            if (controller) return controller;
            if (!File.Exists(MotionForge.Index))
                throw new FileNotFoundException($"{MotionForge.Index} is missing. Run AntepMuseum.Editor.MotionForge.Run to bake the motion clips.");
            var entries = JsonUtility.FromJson<MotionForge.Catalog>(File.ReadAllText(MotionForge.Index)).clips.ToDictionary(e => e.name);
            (AnimationClip clip, MotionForge.Entry facts) Take(string name)
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{MotionForge.Clips}/{name}.anim");
                if (!clip || !entries.TryGetValue(name, out var facts))
                    throw new FileNotFoundException($"Motion clip {name} is missing from {MotionForge.Clips} or {MotionForge.Index}. Run AntepMuseum.Editor.MotionForge.Run.");
                return (clip, facts);
            }
            var idle = Take("Idle"); var walk = Take("Walk"); var jog = Take("Jog");
            if (!(walk.facts.speed > .2f && jog.facts.speed > walk.facts.speed + .5f))
                throw new InvalidDataException($"{MotionForge.Index}: walk ({walk.facts.speed:F2} m/s) and jog ({jog.facts.speed:F2} m/s) speeds cannot order a locomotion blend.");

            var asset = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (!asset) asset = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            // Empty the asset and drop every state, tree and transition stored inside it.
            asset.layers = Array.Empty<AnimatorControllerLayer>();
            asset.parameters = Array.Empty<AnimatorControllerParameter>();
            foreach (var leftover in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                if (leftover && leftover != asset) Object.DestroyImmediate(leftover, true);

            asset.AddParameter(VisitorMotion.Speed, AnimatorControllerParameterType.Float);
            asset.AddParameter(new AnimatorControllerParameter { name = VisitorMotion.Cadence, type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            asset.AddParameter(VisitorMotion.Talking, AnimatorControllerParameterType.Bool);
            asset.AddParameter(VisitorMotion.Seated, AnimatorControllerParameterType.Bool);
            asset.AddParameter(VisitorMotion.Glance, AnimatorControllerParameterType.Trigger);
            asset.AddLayer("Body");
            var layers = asset.layers;
            // The head look is applied in the IK pass.
            layers[0].iKPass = true;
            asset.layers = layers;
            var machine = layers[0].stateMachine;

            AnimatorState State(string name, Motion motion)
            {
                var state = machine.AddState(name);
                state.motion = motion;
                // The baked clips carry muscles only, no foot goal curves, so the
                // state-level foot IK has nothing valid to pull the feet toward.
                state.iKOnFeet = false;
                return state;
            }
            AnimatorStateTransition Link(AnimatorState from, AnimatorState to, float seconds, float exitTime = -1f)
            {
                var link = from.AddTransition(to);
                link.hasFixedDuration = true;
                link.duration = seconds;
                link.offset = 0f;
                link.hasExitTime = exitTime >= 0f;
                link.exitTime = Mathf.Max(0f, exitTime);
                link.canTransitionToSelf = false;
                return link;
            }
            void When(AnimatorStateTransition link, string flag, bool on) =>
                link.AddCondition(on ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, flag);

            // Thresholds are the ground speeds the clips really cover, so the blend
            // position reads in metres per second.
            var tree = new BlendTree
            {
                name = "Idle, walk and jog by ground speed", hideFlags = HideFlags.HideInHierarchy,
                blendType = BlendTreeType.Simple1D, blendParameter = VisitorMotion.Speed, useAutomaticThresholds = false
            };
            AssetDatabase.AddObjectToAsset(tree, asset);
            tree.AddChild(idle.clip, 0f);
            tree.AddChild(walk.clip, walk.facts.speed);
            tree.AddChild(jog.clip, jog.facts.speed);

            var locomotion = State(VisitorMotion.Locomotion, tree);
            locomotion.speedParameterActive = true;
            locomotion.speedParameter = VisitorMotion.Cadence;
            machine.defaultState = locomotion;
            var look = Take("IdleLook");
            var idleLook = State(VisitorMotion.IdleLook, look.clip);
            var talk = State(VisitorMotion.Talk, Take("Talk").clip);
            var sit = State(VisitorMotion.Sit, Take("Sit").clip);
            var sitTalk = State(VisitorMotion.SitTalk, Take("SitTalk").clip);
            var nod = Take("SitNod");
            var sitNod = State(VisitorMotion.SitNod, nod.clip);

            // Standing: sit down, talk, or break a long idle with a look around.
            When(Link(locomotion, sit, .35f), VisitorMotion.Seated, true);
            var speak = Link(locomotion, talk, .25f);
            When(speak, VisitorMotion.Talking, true); When(speak, VisitorMotion.Seated, false);
            var glance = Link(locomotion, idleLook, .4f);
            When(glance, VisitorMotion.Glance, true); When(glance, VisitorMotion.Talking, false); When(glance, VisitorMotion.Seated, false);
            glance.AddCondition(AnimatorConditionMode.Less, .05f, VisitorMotion.Speed);
            // Setting off must not wait for the look around to finish blending in.
            glance.interruptionSource = TransitionInterruptionSource.Destination;
            When(Link(idleLook, sit, .35f), VisitorMotion.Seated, true);
            When(Link(idleLook, talk, .25f), VisitorMotion.Talking, true);
            Link(idleLook, locomotion, .15f).AddCondition(AnimatorConditionMode.Greater, .1f, VisitorMotion.Speed);
            Link(idleLook, locomotion, .45f, 1f - .45f / look.facts.length);
            When(Link(talk, sitTalk, .35f), VisitorMotion.Seated, true);
            When(Link(talk, locomotion, .3f), VisitorMotion.Talking, false);

            // Seated: talk, nod now and then, stand up.
            When(Link(sit, locomotion, .35f), VisitorMotion.Seated, false);
            When(Link(sit, sitTalk, .25f), VisitorMotion.Talking, true);
            var agree = Link(sit, sitNod, .35f);
            When(agree, VisitorMotion.Glance, true); When(agree, VisitorMotion.Talking, false);
            When(Link(sitTalk, locomotion, .35f), VisitorMotion.Seated, false);
            When(Link(sitTalk, sit, .3f), VisitorMotion.Talking, false);
            When(Link(sitNod, locomotion, .35f), VisitorMotion.Seated, false);
            When(Link(sitNod, sitTalk, .25f), VisitorMotion.Talking, true);
            Link(sitNod, sit, .35f, 1f - .35f / nod.facts.length);

            // One-shot gestures are entered from code and leave by themselves, back to
            // whatever the figure was doing. A looping source plays twice.
            string[] gestures = Enum.GetNames(typeof(VisitorGesture));
            var holds = new float[gestures.Length];
            for (int i = 0; i < gestures.Length; i++)
            {
                var item = Take(gestures[i]);
                var state = State(gestures[i], item.clip);
                float length = Mathf.Max(.1f, item.facts.length);
                float blend = Mathf.Min(.35f, length * .3f);
                float exit = (item.facts.loop ? 2f : 1f) - blend / length;
                holds[i] = exit * length + blend * .5f;
                When(Link(state, sit, blend, exit), VisitorMotion.Seated, true);
                var resume = Link(state, talk, blend, exit);
                When(resume, VisitorMotion.Talking, true); When(resume, VisitorMotion.Seated, false);
                var rest = Link(state, locomotion, blend, exit);
                When(rest, VisitorMotion.Talking, false); When(rest, VisitorMotion.Seated, false);
            }

            // the jump. Entered and left from code (VisitorWalk.Leap and Land); a landing nobody
            // takes over leaves by itself, back to standing.
            var leapStart = State(VisitorMotion.JumpStart, Take("JumpStart").clip);
            var leapLoop = State(VisitorMotion.JumpLoop, Take("JumpLoop").clip);
            var landed = Take("JumpLand");
            var leapLand = State(VisitorMotion.JumpLand, landed.clip);
            Link(leapStart, leapLoop, .1f, .9f);
            Link(leapLand, locomotion, .25f, 1f - .25f / Mathf.Max(.3f, landed.facts.length));

            gait = new VisitorGait
            {
                walkSpeed = walk.facts.speed, jogSpeed = jog.facts.speed,
                idleLength = idle.facts.length, walkLength = walk.facts.length, jogLength = jog.facts.length,
                measuredScale = MeasuredScale(), gestureLengths = holds
            };
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            controller = asset;
            return controller;
        }

        /// <summary>Humanoid scale of the mannequin the clip speeds were measured on.</summary>
        private static float MeasuredScale()
        {
            var avatar = AssetDatabase.LoadAssetAtPath<Avatar>(MotionForge.AvatarPath);
            var scale = avatar ? new SerializedObject(avatar).FindProperty("m_Avatar.m_Human.data.m_Scale") : null;
            float value = scale != null ? scale.floatValue : 0f;
            return value > .5f && value < 2f ? value : 1.026f;
        }
    }
}
