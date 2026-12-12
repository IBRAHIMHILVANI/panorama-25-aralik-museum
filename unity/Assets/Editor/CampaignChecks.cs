using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    internal static partial class CampaignScenes
    {
        /// <summary>
        /// PART B of the module: the approved story's scene checks and the inverse gate proof
        /// (<see cref="ProofsCheckStory"/>). They need the scenes of the cast and props modules (sites, people,
        /// gates, boxes, the 1920 sets, the pictures). For a merge without those, set this to false.
        /// </summary>
        private static readonly bool ProofsPartB = true;

        public static void Verify()
        {
            CheckRules();
            CheckQuest();
            CheckControls();
            Generate();
            CheckMuseum();
            CheckAvatar();
            CheckVoice();
            Debug.Log("CAMPAIGN VERIFIED: museum routes, lighting rigs, camera and cast, story gates, recovery, three aid waves and credits.");
        }

        private static void Need(bool yes, string message)
        {
            if (!yes) throw new InvalidDataException("Campaign verification: " + message);
        }

        private static void CheckRules()
        {
            var dir = Path.Combine(Path.GetTempPath(), "antep-verification-" + Guid.NewGuid().ToString("N"));
            try
            {
                var bank = new JourneyStore(dir);
                var story = Journey.New();
                Need(bank.Write(story), "initial save");
                Need(!story.Read() && !story.Listen(0) && !story.SolveMap(Journey.MapSolution), "chapter ordering");
                Need(story.Arrive() && story.Read() && story.Listen(2) && !story.Listen(2) && story.Listen(0) && story.Listen(1), "arrival, diary and three distinct clues");
                Need(!story.SolveMap(new[] { 0, 1, 3, 5 }) && story.SolveMap(Journey.MapSolution), "map verification");
                Need(!story.SolveWater(new[] { true,true,true }) && story.SolveWater(new[] { true,false,true }), "water verification");
                Need(!story.Send(new[] { 4, 1, 3, 2 }) && story.Send(Journey.Code), "telegram verification");
                Need(!story.Deliver(0, new[] { 0,0,0,0,0,0 }, 1), "incorrect supply order");
                for (int i = 0; i < 3; i++) Need(story.Deliver(i, Journey.Deliveries[i], 4), "supply " + i);
                Need(!story.Deliver(0, Journey.Deliveries[0], 0) && story.waveReserve == 100 && story.chapter == Chapter.Panorama, "cannot double-count supplies");
                Need(bank.Write(story) && new JourneyStore(dir).Read().chapter == Chapter.Panorama, "checkpoint before panorama");
                File.WriteAllText(Path.Combine(dir, "memory-0.json"), "{malformed}");
                Need(new JourneyStore(dir).Read().chapter == Chapter.Arrival, "previous save survives corruption");
                var unwinnable = JsonUtility.FromJson<Journey>(JsonUtility.ToJson(story));
                unwinnable.waveStart[0] = 1;
                var failed = new PanoramaGame(unwinnable);
                for (int frame = 0; frame < 1000 && !failed.Failed; frame++) failed.Tick(.05f);
                Need(failed.Failed && new PanoramaGame(unwinnable).Health[0] == 1, "wave fail/retry resets intact");
                // The finale is a pressure game: standing still must lose, attentive play must win.
                var idle = new PanoramaGame(story);
                for (int frame = 0; frame < 2400 && !idle.Passed && !idle.Failed; frame++) idle.Tick(.05f);
                Need(idle.Failed, "an idle defence loses wave 1");
                for (int i = 0; i < 3; i++)
                {
                    var game = new PanoramaGame(story);
                    for (int frame = 0; frame < 2400 && !game.Passed && !game.Failed; frame++)
                    {
                        game.Tick(.05f);
                        if (game.Advise(out int sector, out int order)) game.Order(order, sector);
                    }
                    Need(game.Passed && story.EndWave(game.Health, game.Reserve), "unassisted wave " + (i + 1));
                }
                Need(story.Finish() && story.completedBefore && !story.Finish(), "ending and credits");
                Need(bank.Write(story) && bank.Read().chapter == Chapter.Complete, "completed save");
                Debug.Log("Rules verification: chapter locks and failures, duplicate prevention, save fallback, unassisted completion.");
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        private static void CheckControls()
        {
            var root = new GameObject("Touch verification canvas", typeof(Canvas), typeof(ArchiveTouch));
            var existing = UnityEngine.Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>();
            var events = existing ? existing : new GameObject("Touch verification input", typeof(UnityEngine.EventSystems.EventSystem))
                .GetComponent<UnityEngine.EventSystems.EventSystem>();
            try
            {
                var control = root.GetComponent<ArchiveTouch>();
                control.SetMode(root.GetComponent<Canvas>(), false, null);
                var finger = new UnityEngine.EventSystems.PointerEventData(events) { pointerId = 1, position = Vector2.zero };
                control.OnPointerDown(finger);
                finger.position = new Vector2(0, 18); control.OnDrag(finger);
                float gentle = control.Movement.y;
                finger.position = new Vector2(0, 400); control.OnDrag(finger);
                float full = control.Movement.y;
                Need(gentle > 0 && full > gentle && control.Movement.magnitude <= 1.001f, "stick is analog: a short drag strolls, a long drag walks");
                finger.position = new Vector2(400, 0); control.OnDrag(finger);
                Need(control.Movement.x > .5f && Mathf.Abs(control.Movement.y) < .2f, "sideways drag sidesteps");
                control.OnPointerUp(finger);
                Need(control.Movement == Vector2.zero, "release stops the visitor");
                Need(PanoramaGame.SectorAt(-91) == 3 && PanoramaGame.SectorAt(92) == 1 && PanoramaGame.SectorAt(359) == 0,
                    "panning turns to the appropriate neighborhood");
                Need(VisitorMotor.WalkSpeed is > 1.3f and < 1.9f && VisitorMotor.RunSpeed is > 3.2f and < 4.6f,
                    "walk and run stay in a human range");
                Debug.Log("Touch verification: analog drag, sidestep, release, panorama panning, gait speeds.");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
                if (!existing) UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        }

        private static void CheckMuseum()
        {
            var route = JsonUtility.FromJson<MuseumRoute>(AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "/Route.json").text);
            route.Prepare();
            var loaded = new List<Scene>();
            EditorSceneManager.OpenScene(Scenes + "/Memory.unity", OpenSceneMode.Single);
            for (int i=0;i<9;i++)
            {
                var scene=EditorSceneManager.OpenScene(ScenePath(i),OpenSceneMode.Additive);
                Need(scene.IsValid(), "missing scene " + i);
                var groups=scene.GetRootGameObjects();
                Need(groups.SelectMany(x=>x.GetComponentsInChildren<MeshCollider>()).Count()>10,$"room {i} colliders");
                loaded.Add(scene);
            }
            Physics.SyncTransforms();
            var stations=loaded.SelectMany(s=>s.GetRootGameObjects()).SelectMany(r=>r.GetComponentsInChildren<MuseumSite>()).ToArray();
            // One number for the cards: the table of sites and the device's card log must agree (24 today, Quest.CardCount once the three new cards exist).
            Need(stations.Count(s=>s.action==SiteAction.Exhibit)==ExhibitLog.Total,"museum exhibit cards");
            Need(stations.Count(s=>s.action==SiteAction.Clue)==3 && stations.Count(s=>s.action==SiteAction.Supply)==3,"story checkpoints");
            Need(stations.Where(s => s.action is SiteAction.Clue or SiteAction.Supply)
                .All(s => s.guide && s.guide.GetComponent<Animator>().runtimeAnimatorController), "three witness and three supply guides");
            int actual=0, count=0, finalTry=0;
            var missed=new Dictionary<int,int>();
            for (int i=0;i<route.samples.Length;i+=19)
            {
                var p=route.samples[i]; var eye=p.Eye;
                count++;
                if (Physics.RaycastAll(eye + .18f*Vector3.up,Vector3.down,2.22f,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)
                    .Any(h=>h.normal.y > .35f && Mathf.Abs(h.point.y - (eye.y-route.eyeHeight)) < .46f))
                    actual++;
                else missed[p.room]=missed.TryGetValue(p.room,out var n)?n+1:1;
                finalTry=i;
            }
            Debug.Log($"Collision verification: {actual}/{count} walking samples have a matching Unity floor (last sample {finalTry}). Misses: {string.Join(",",missed.Select(kv => $"{kv.Key}:{kv.Value}"))}.");
            Need(actual >= count*.925f,"continuous route lost reliable floor support");
            // A floor under every sample is not enough: the visitor's body must fit along the whole walk.
            // The tram's passenger gate is the one obstacle that belongs there; it opens with the doors.
            RouteProbe.Scan();
            var inTheWay = RouteProbe.LastBlockers.Where(name => !name.Contains("Passenger gate")).ToArray();
            Need(inTheWay.Length == 0, "the walking route is blocked by " + string.Join("; ", inTheWay));
            Debug.Log("Passage verification: the visitor's capsule fits along the whole walking route.");
            if (ProofsPartB) ProofsCheckStory(loaded, route, stations);
            Need(loaded[0].GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<TramArrival>()).Count()==1,"working tram prefab");
            var canvases = loaded[7].GetRootGameObjects().SelectMany(x=>x.GetComponentsInChildren<MeshRenderer>())
                .Where(r=>r.name.StartsWith("Panorama_") && r.name.Contains("_Canvas_")).ToArray();
            Need(canvases.Length == 8 && canvases.All(r=>r.enabled && r.sharedMaterial.GetTexture("_BaseMap")), "all eight visible panorama mural textures");
            Debug.Log("Panorama verification: 8/8 mural panels have their source image bound.");
        }

        /// <summary>
        /// The scenes of the approved story (proofs, part B), with Memory.unity and the nine halls open:
        /// the sites the story opens exist once, in the hall its step table names, each counted by the route
        /// in its own hall; every person has a guide, an animator and a MuseumKeeper; gates 0 to 4 once each
        /// in their hall with a blocker saved disabled, and the inverse gate proof; the three boxes on their
        /// benches; the four 1920 moments; the pictures in Memory.unity.
        /// </summary>
        private static void ProofsCheckStory(List<Scene> loaded, MuseumRoute route, MuseumSite[] stations)
        {
            int HallOf(Component c) => loaded.FindIndex(scene => scene == c.gameObject.scene);
            MuseumSite[] Find(SiteAction action, int number) => stations.Where(s => s.action == action && s.number == number).ToArray();
            string Where(MuseumSite s) => $"{s.action} {s.number} \"{s.title}\" (hall scene {HallOf(s)}, room {s.room}, sample #{s.sample})";

            // The sites the approved story opens, once each; the first alcove takes nothing fictional.
            for (int k = 0; k < 3; k++) Need(Find(SiteAction.Keeper, k).Length == 1, $"story sites: Keeper site {k} exists {Find(SiteAction.Keeper, k).Length} times, not once");
            foreach (var spot in new[] { SpotId.StonePlaque, SpotId.Schools, SpotId.Quote, SpotId.BoxLeft, SpotId.BoxSeal, SpotId.BoxRight, SpotId.AlcoveThird, SpotId.AlcoveFourth })
                Need(Find(SiteAction.Spot, (int)spot).Length == 1, $"story sites: Spot {spot} exists {Find(SiteAction.Spot, (int)spot).Length} times, not once");
            Need(Find(SiteAction.Spot, (int)SpotId.AlcoveFirst).Length == 0, "story sites: the first alcove (real names) holds a Spot");
            Need(Find(SiteAction.Spot, (int)SpotId.Quote).All(s => s.room == 3), "story sites: the quotation wall is not generated with room 3");

            // Every site a row of the step table names exists in the hall that row names.
            foreach (var step in Quest.Steps)
            {
                if (step.Site == SiteAction.Arrive) continue;
                var found = Find(step.Site, step.Number);
                Need(found.Any(s => s.room == step.Hall && HallOf(s) == step.Hall),
                    $"story sites: step {step.Id} names ({step.Site}, {step.Number}) in hall {step.Hall}; found {(found.Length == 0 ? "none" : string.Join("; ", found.Select(Where)))}");
            }
            // Every source an answer can be read at has its site, so a wrong guess can always be repaired by looking.
            foreach (var source in Quest.Sources)
                if (source.Site != SiteAction.Arrive)
                    Need(Find(source.Site, source.Number).Length >= 1, $"story sites: source {source.Id} ({source.Site} {source.Number}) has no site");

            // Every site knows its route sample, and a story site is counted by the route in its own hall: one that is not is never offered.
            foreach (var site in stations)
            {
                Need(site.sample >= 0 && site.sample < route.samples.Length, $"story sites: {Where(site)} has no route sample");
                if (site.action != SiteAction.Exhibit)
                    Need(route.samples[site.sample].room == site.room, $"story sites: {Where(site)} is counted in hall {route.samples[site.sample].room} by the route, so it is never offered");
            }

            // Every person: a guide with an animator, a MuseumKeeper for that person with its figure.
            foreach (var keeper in Quest.Keepers)
            {
                if (keeper.Site == SiteAction.Arrive) continue;
                var at = Find(keeper.Site, keeper.Number);
                Need(at.Length == 1, $"story people: {keeper.Id} has {at.Length} sites ({keeper.Site} {keeper.Number})");
                var site = at[0];
                var animator = site.guide ? site.guide.GetComponent<Animator>() : null;
                Need(animator && animator.runtimeAnimatorController, $"story people: {keeper.Id} at {Where(site)} has no guide with an animator");
                // On the site (cast's brief); a component on the guide is accepted too. Unity's null is not C#'s: no "??" here.
                var role = site.GetComponent<MuseumKeeper>();
                if (!role) role = site.guide.GetComponentInParent<MuseumKeeper>();
                Need(role && role.keeper == (int)keeper.Id && role.figure && site.keeper == (int)keeper.Id,
                    $"story people: {keeper.Id} at {Where(site)} has no MuseumKeeper of their own with a figure (site.keeper {site.keeper})");
            }

            // every subject a step asks a photograph of stands in that step's hall and can be framed from
            // the walk: some route sample of that hall, on the same side of every gate as the step's own sample, has the subject
            // within MuseumSubject.Range of its eye and in sight by the game's own rule (MuseumSubject.Sighted, the glass rule
            // included). Without it a step that needs a picture would be a dead end once the stand-in photograph is off.
            var subjects = loaded.SelectMany(s => s.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<MuseumSubject>(true)).ToArray();
            int allGates = (1 << Quest.GateCount) - 1;
            foreach (var step in Quest.Steps)
                for (int s = 0; s < Quest.SubjectCount; s++)
                {
                    if ((step.NeedPhotos & 1 << s) == 0) continue;
                    var these = subjects.Where(x => x.subject == s && HallOf(x) == step.Hall).ToArray();
                    Need(these.Length >= 1, $"story photographs: step {step.Id} asks for {(SubjectId)s}, and hall {step.Hall} holds no MuseumSubject for it");
                    int seenFrom = -1;
                    for (int i = 0; i < route.samples.Length && seenFrom < 0; i++)
                    {
                        if (route.samples[i].room != step.Hall) continue;
                        bool sameSide = true;
                        for (int g = 0; g < Quest.GateCount && sameSide; g++)
                            sameSide = Quest.Behind(allGates & ~(1 << g), i) == Quest.Behind(allGates & ~(1 << g), step.Sample);
                        if (!sameSide) continue;
                        Vector3 eye = route.samples[i].Eye;
                        foreach (var subject in these)
                            if ((subject.Centre - eye).magnitude < MuseumSubject.Range && MuseumSubject.Sighted(eye, subject.Centre, subject.radius)) { seenFrom = i; break; }
                    }
                    Need(seenFrom >= 0, $"story photographs: {(SubjectId)s} for step {step.Id} cannot be framed from any route eye of hall {step.Hall} within {MuseumSubject.Range} m");
                    Debug.Log($"Story photographs: {(SubjectId)s} for {step.Id} is in sight from route sample #{seenFrom}.");
                }

            // The five gates: ids 0 to 4 once each, in the hall the table names, each with a blocker saved disabled; then the inverse proof.
            var gates = loaded.SelectMany(s => s.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<MuseumGate>(true)).ToArray();
            Need(gates.All(g => g.gate >= 0 && g.gate < Quest.GateCount), "story gates: a MuseumGate without a GateId: " + string.Join(", ", gates.Where(g => g.gate < 0 || g.gate >= Quest.GateCount).Select(g => g.name)));
            for (int g = 0; g < Quest.GateCount; g++)
            {
                var these = gates.Where(x => x.gate == g).ToArray();
                Need(these.Length == 1, $"story gates: gate {(GateId)g} exists {these.Length} times, not once");
                Need(HallOf(these[0]) == Quest.Gates[g].Hall, $"story gates: gate {(GateId)g} stands in hall scene {HallOf(these[0])}, not {Quest.Gates[g].Hall}");
                Need(these[0].blocker && !these[0].blocker.enabled && these[0].rope && these[0].plaque,
                    $"story gates: gate {(GateId)g} has no blocker saved disabled, rope and plaque");
            }
            Debug.Log(RouteProbe.ProveGates());

            // The three boxes: BoxLeft, BoxSeal, BoxRight on the benches Quest.BoxBenches names (alcoves 2, 3, 2 since the build pipeline's session 3); the seal box nearest the third bench.
            var boxes = loaded.SelectMany(s => s.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<MuseumBox>(true)).ToArray();
            Need(boxes.Length == 3, $"story boxes: {boxes.Length} MuseumBox, not three");
            for (int i = 0; i < 3; i++)
            {
                int spot = (int)SpotId.BoxLeft + i;
                var box = boxes.FirstOrDefault(b => b.spot == spot);
                Need(box && box.lid && box.mark && HallOf(box) == 4, $"story boxes: {(SpotId)spot} is missing, or has no lid or mark, or is not in hall 4");
                var bench = Enumerable.Range(0, Quest.Benches.Length).OrderBy(b => Vector3.Distance(box.transform.position, Quest.Benches[b])).First();
                Need(bench == Quest.BoxBenches[i], $"story boxes: {(SpotId)spot} stands nearest bench {bench + 1}, not bench {Quest.BoxBenches[i] + 1}");
                var site = box.GetComponent<MuseumSite>();
                Need(site && site.action == SiteAction.Spot && site.number == spot && site.room == 4, $"story boxes: {(SpotId)spot} carries no Spot site of its own");
            }
            var nearest = boxes.OrderBy(b => Vector3.Distance(b.transform.position, Quest.Benches[2])).First();
            Need(nearest.spot == (int)Quest.SealBox, $"story boxes: the box nearest the third bench is {(SpotId)nearest.spot}, not the seal box");

            // The four 1920 moments once each, in their halls; only the fourth has a set, saved inactive, with its shot.
            var pasts = loaded.SelectMany(s => s.GetRootGameObjects()).SelectMany(r => r.GetComponentsInChildren<MuseumPast>(true)).ToArray();
            int[] pastHalls = { 0, 4, 6, 7, 4 };
            for (int m = 1; m <= 4; m++)
            {
                var these = pasts.Where(p => p.moment == m).ToArray();
                Need(these.Length == 1, $"story moments: MuseumPast {m} exists {these.Length} times, not once");
                Need(HallOf(these[0]) == pastHalls[m] && these[0].hearth, $"story moments: MuseumPast {m} is not in hall {pastHalls[m]} or has no hearth");
            }
            Need(pasts.All(p => p.moment >= 1 && p.moment <= 4), "story moments: a MuseumPast with no moment");
            var sealSet = pasts.First(p => p.moment == 4);
            Need(sealSet.set && !sealSet.set.activeSelf && sealSet.shot, "story moments: the set of moment 4 is missing, saved active, or has no shot");

            // Memory.unity: the game holds the seal and the three marks (left, seal, right).
            var game = UnityEngine.Object.FindFirstObjectByType<MuseumGame>();
            Need(game, "story pictures: Memory.unity holds no MuseumGame");
            var art = new SerializedObject(game);
            var seal = art.FindProperty("sealArt");
            var marks = art.FindProperty("boxMarks");
            Need(seal != null && seal.objectReferenceValue, "story pictures: the game holds no seal picture");
            Need(marks != null && marks.isArray && marks.arraySize == 3 && Enumerable.Range(0, 3).All(i => marks.GetArrayElementAtIndex(i).objectReferenceValue),
                "story pictures: the game does not hold three box marks");
            var stills = art.FindProperty("filmStills");
            Debug.Log($"Story scene verification: Keeper sites 0-2, nine spots, every step's site in its hall, every site counted in its own hall, " +
                      $"{Quest.Keepers.Length - 1} people with guide and MuseumKeeper, five gates and their blockers, three boxes, four 1920 moments, " +
                      $"seal, three marks and {(stills != null && stills.isArray ? stills.arraySize : 0)} film stills.");
        }

        private static void CheckAvatar()
        {
            var player=UnityEngine.Object.FindFirstObjectByType<MuseumGame>();
            var avatar=player.GetComponentInChildren<Animator>();
            // Humanoid avatar, shared controller, visible materials, required clips, feet that move.
            CharacterCast.Validate(avatar);
            foreach (var site in UnityEngine.Object.FindObjectsByType<MuseumSite>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (site.guide) CharacterCast.Validate(site.guide.GetComponent<Animator>());
            var skins=avatar.GetComponentsInChildren<SkinnedMeshRenderer>();
            Need(skins.Length>0,"the visitor has a visible body");
            var camera=UnityEngine.Object.FindFirstObjectByType<VisitorCamera>();
            var route=JsonUtility.FromJson<MuseumRoute>(AssetDatabase.LoadAssetAtPath<TextAsset>(Assets+"/Route.json").text);
            route.Prepare();
            player.transform.position=route.samples[5050].Eye-Vector3.up*(route.eyeHeight-.05f);
            camera.SetThirdPerson(false); camera.Aim(180,0,0,true);
            Need(!camera.AvatarVisible,"first person hides the visitor's body");
            camera.SetThirdPerson(true); camera.Aim(180,0,0,true);
            Need(camera.AvatarVisible,"third person shows the visitor");
            Need(Camera.main && Camera.main.GetComponent<VisitorCamera>(),"the game camera is the main camera");
            var hall=UnityEngine.Object.FindObjectsByType<MuseumLighting>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            Need(hall.Length==9 && hall.All(h=>h.Reflection),"every hall carries its lighting rig and captured surroundings");
        }
    }
}
