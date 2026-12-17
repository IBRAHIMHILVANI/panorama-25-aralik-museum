using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace AntepMuseum.Editor
{
    internal static partial class CampaignScenes
    {
        private const string Assets = "Assets/Models/Campaign";
        private const string Scenes = "Assets/Scenes/Campaign";
        private const string Generated = "Assets/CampaignStage";
        private static string ScenePath(int i) => $"{Scenes}/Museum{i:00}.unity";

        [Serializable] private sealed class Layout { public Room[] rooms; public Tram tram; }
        [Serializable] private sealed class Tram { public float[] origin; public float yaw, floor; }
        [Serializable] private sealed class Room { public int id; public string source, title, subtitle, anchor; public View[] views; public Shape[] shapes; }
        [Serializable] private sealed class View { public string id; public float[] position, target; }
        [Serializable] private sealed class Shape { public string name; public bool collision, hidden, temporary; }

        /// <summary>
        /// One row of the table of sites, addressed by <c>(action, number)</c> as the game and <c>Quest.Steps</c> do.
        /// The rows of the first story are written as the old six-column tuple and convert by themselves. Rows of
        /// the approved story use the constructors: they carry no words of their own (title and summary are read
        /// from <see cref="StoryScript"/> when the hall is generated: <see cref="CastWords"/>), may stand at an
        /// explicit floor point instead of a Layout view, and may say on which side of the viewer their person
        /// stands instead of leaving it to the parity of the number (<see cref="CastRight"/>, <see cref="CastLeft"/>).
        /// Who stands at a site is never a column here: it is the row of <c>Quest.Keepers</c> with the same
        /// <c>(Site, Number)</c> (<see cref="CastKeeperAt"/>).
        /// </summary>
        private readonly struct CastSite
        {
            public readonly int room;
            /// <summary>Id of a Layout view of the room; null when <see cref="floor"/> is given.</summary>
            public readonly string view;
            public readonly SiteAction action;
            public readonly int number;
            /// <summary>Null for a row of the approved story: its words come from StoryScript.</summary>
            public readonly string title, detail;
            /// <summary>Explicit Unity floor point of a site that stands at no Layout view.</summary>
            public readonly Vector3? floor;
            /// <summary>0: the person stands on the side the number's parity gives (as before); else CastRight or CastLeft.</summary>
            public readonly int side;

            private CastSite(int room, string view, SiteAction action, int number, string title, string detail, Vector3? floor, int side)
            {
                this.room = room; this.view = view; this.action = action; this.number = number;
                this.title = title; this.detail = detail; this.floor = floor; this.side = side;
            }

            /// <summary>A site of the approved story at a Layout view.</summary>
            public CastSite(int room, string view, SiteAction action, int number, int side = 0) : this(room, view, action, number, null, null, null, side) { }

            /// <summary>A site of the approved story at an explicit Unity floor point (no view, so no person).</summary>
            public CastSite(int room, SiteAction action, int number, Vector3 floor) : this(room, null, action, number, null, null, floor, 0) { }

            public static implicit operator CastSite((int room, string view, SiteAction action, int number, string title, string detail) row) =>
                new CastSite(row.room, row.view, row.action, row.number, row.title, row.detail, null, 0);
        }

        /// <summary>The person stands on the viewer's right, as an even site number would put them.</summary>
        private const int CastRight = 1;
        /// <summary>The person stands on the viewer's left, as an odd site number would put them.</summary>
        private const int CastLeft = -1;

        /// <summary>
        /// The panel "Upper_Socioeconomic_Display" of Room02.glb (upper ring, feet 0): its face is a quad centred on
        /// Unity (-35.41, 1.80, -18.46) whose normal is (0.22, 0, 0.97), toward the walked ring. The reader stands
        /// 1.5 m in front of it; nearest route sample #3809 (hall 2), 1.84 m away.
        /// </summary>
        private static readonly Vector3 CastSchools = new Vector3(-35.08f, 0f, -17.00f);

        /// <summary>
        /// The quotation wall "Lower_City_Exhibit_7" of Room02.glb hangs in the map hall (lower storey, feet -4.20):
        /// face centred on Unity (-27.76, -2.49, -17.46), normal (-0.48, 0, 0.87), toward the route. The reader stands
        /// 1.5 m in front of it, where the route already counts the visitor in hall 3 (nearest sample #4865 of hall 3,
        /// 3.76 m; nearest hall-2 sample #4613, 9.38 m). The site is therefore generated with room 3, in scene 03.
        /// </summary>
        private static readonly Vector3 CastQuote = new Vector3(-28.48f, -4.20f, -16.16f);

        private static readonly CastSite[] Sites =
        {
            (0,"station",SiteAction.Exhibit,0,"Bir şehir, bir hat","Bugünkü 15 Temmuz durağına ait görüntüler, üç boyutlu modelin başlangıç noktasıdır. Tramvayın rengi ve gövdesi PT8 örneğinden uyarlandı."),
            (1,"courtyard",SiteAction.Exhibit,1,"Müzenin avlusu","Sergi rotası avludan başlar. Bu çağdaş mekân, Antep savunmasının anlatıldığı tarihî sahnelerden ayrıdır."),
            // Keeper 0, Nermin, under the portal canopy (team spot 1.54, 9.61).
            new CastSite(1, "portal", SiteAction.Keeper, 0),
            // Moved from "mapdetail" to the balcony rail of the upper ring; Zeliha stands at it (team spot 25.50, 9.19).
            (2,"atrium",SiteAction.Map,0,"Mahallelerin izi","Arşivde bulduğun tarifleri kullan ve defterdeki yolu yeniden kur."),
            (2,"timeline",SiteAction.Exhibit,2,"Zaman çizgisi","Şehrin savunması ve 25 Aralık 1921 birbirinden ayrı dönüm noktalarıdır. Müzedeki kronoloji, bu olayları kendi bağlamında sunar."),
            (2,"legend",SiteAction.Exhibit,3,"Harita anahtarı","Zemin haritasındaki simgeler, farklı yer ve olayları birbirinden ayırmaya yardımcı olur."),
            // Keeper 1, Nuri, on the floor map (team spot 34.15, 2.30). Number 1 is odd and would mirror him to the
            // other side of the view; the side column keeps him on the spot the team measured.
            new CastSite(2, "maphall", SiteAction.Keeper, 1, CastRight),
            new CastSite(2, "redif", SiteAction.Exhibit, 24),
            new CastSite(2, SiteAction.Spot, (int)SpotId.Schools, CastSchools),
            (8,"cinema",SiteAction.Diary,0,"Kayıp sayfa","Perdenin önündeki sırada bir defter duruyor. Sayfalarından biri eksik."),
            (8,"cinemaseats",SiteAction.Exhibit,4,"Sinevizyon salonu","Müzenin görsel anlatı bölümü, sergi nesneleri ile büyük panorama arasında bağ kurar."),
            (3,"documents",SiteAction.Clue,0,"Arşivin tanığı","“Önce çeşme işaretini bul. Köprü ancak ondan sonra gelir.”"),
            (3,"archivecases",SiteAction.Clue,1,"Bir masanın hafızası","“Köprüden sonra meydana ulaş. Çıkmaz sokak bu yolun parçası değil.”"),
            (3,"uniforms",SiteAction.Clue,2,"Kumaşların anlattığı","“Meydandan sonra eve dön. Defterin son işareti evdir.”"),
            (3,"relief",SiteAction.Exhibit,5,"Şehrin kabartması","Kabartma model, sokak dokusunun ve kentin yükseltilerinin bir arada okunmasına yardım eder."),
            (3,"hats",SiteAction.Exhibit,6,"Başlıklar","Başlıkların farklı biçimleri, müzenin giyim ve gündelik yaşam bölümünde görülebilir."),
            (3,"womenswear",SiteAction.Exhibit,7,"Gündelik giysiler","Giysiler, kent yaşamına ilişkin ayrı bir tanıklık sunar. Oyun modelindeki ayrıntılar sergi fotoğraflarından uyarlanmıştır."),
            (3,"menswear",SiteAction.Exhibit,8,"Sergi mankenleri","Bu bölümde giysi biçimleri ve katmanları sergilenir. Bunlar belirli bir kişiye ait dijital portreler değildir."),
            (3,"archivecases",SiteAction.Exhibit,9,"Belge masaları","Belge masaları ve vitrinler, ziyaretçinin sergiyi yakından ve sırayla incelemesine imkân verir."),
            new CastSite(3, "archives", SiteAction.Exhibit, 25),
            // The quotation wall hangs in the map hall, but a reader there is counted in hall 3 by the route.
            new CastSite(3, SiteAction.Spot, (int)SpotId.Quote, CastQuote),
            // Moved from "kastel" to the Kastel floor in front of the second alcove (Quest.StoneRoom, #6250).
            (4,"stonepanels",SiteAction.Water,0,"Suyun izi","Taş geçitte su üç vanadan geçiyor. Akışı çizime göre düzenle."),
            (4,"typewriter",SiteAction.Telegram,0,"İki telgraf şeridi","İki şeridi defterinde birleştir ve mesajı gönder."),
            // Keeper 2, Gulsum, beside the correspondence desk (team spot -12.79, 62.27).
            new CastSite(4, "kiosk", SiteAction.Keeper, 2),
            new CastSite(4, "kastelstairs", SiteAction.Spot, (int)SpotId.StonePlaque),
            new CastSite(4, "redroom", SiteAction.Exhibit, 26),
            (4,"stonepanels",SiteAction.Exhibit,10,"Taş geçidin dokusu","Kastel bölümü taş mimariyi ve suyla ilişkili mekânların önemini hatırlatır."),
            (4,"portraits",SiteAction.Exhibit,11,"Portreler","Sergideki portreler şehir tarihinin farklı tanıklarını bir araya getirir."),
            (5,"paintings",SiteAction.Exhibit,12,"Resim galerisi","Resimler tarihî anlatıların görsel yorumlarıdır; sahnelerin birer fotoğraf kaydı değildir."),
            (5,"council",SiteAction.Exhibit,13,"Topluluk ve karar","Galeri, şehir savunmasını yalnızca cephedeki olaylar üzerinden anlatmaz."),
            (5,"writingdesk",SiteAction.Exhibit,14,"Yazı masası","Mobilya ve yazı gereçleri, gündelik yaşamın sürekliliğini düşünmeye davet eder."),
            (5,"history",SiteAction.Exhibit,15,"Hatırlama","Görsel bir kompozisyon ile arşiv belgesini ayrı kanıt türleri olarak okumak gerekir."),
            (6,"community",SiteAction.Supply,0,"Atölye","Altı kasayı işaretli raflara yerleştir."),
            (6,"defence",SiteAction.Supply,1,"Ulaşım arabası","Arabaya gidecek üç yükü doğru bölmelere yerleştir."),
            (6,"ruin",SiteAction.Supply,2,"Sahra hastanesi","Su, sargı ve battaniyeyi istenen yere ulaştır."),
            (6,"dioramas",SiteAction.Exhibit,16,"Diorama nedir?","Üç boyutlu sergi sahneleri, ayrı mekânları bir araya getirerek günlük yaşamı canlandırır."),
            (6,"projection",SiteAction.Exhibit,17,"Yardım ve dayanışma","Canlandırmalar, ulaşım ve yardımın şehir üzerindeki etkisini görselleştirir."),
            (6,"community",SiteAction.Exhibit,18,"Atölye düzeni","Araçlar ve tezgâhlar üreten insanların mekânı nasıl kullandığını gösterir."),
            (7,"panorama",SiteAction.Panorama,0,"Dört yön, bir şehir","Panoramaya bak ve mahalleler arasında yardım paylaştır. Canlandırmayı tamamla; sonra tarihî son sözü oku."),
            (7,"rooftops",SiteAction.Exhibit,19,"Dairesel görünüm","Üst halka, zemindeki üç boyutlu nesnelerle resmedilmiş ufku aynı görüşte birleştirir."),
            (7,"hospital",SiteAction.Exhibit,20,"Sağlık bölümünün izi","Panorama yardım ve bakım için ayrılan mekânları da gösterir."),
            (7,"wagon",SiteAction.Exhibit,21,"Arabalar ve yükler","Yakındaki nesneler, panoramanın resim yüzeyine doğru yerleştirilmiş üç boyutlu katmanlardır."),
            (7,"canopydetail",SiteAction.Exhibit,22,"Gölge ve kumaş","Canlandırmada kumaş ve ahşap gibi gündelik malzemelerin izleri görünür."),
            (7,"medical",SiteAction.Exhibit,23,"Serginin çevresi","Üst yürüyüş halkası ziyaretçiyi şehrin farklı yönlerine bakmaya davet eder.")
        };

        public static void Generate()
        {
            var catalog = Load();
            if (catalog.rooms.Length != 9) throw new InvalidDataException("The museum needs nine parts.");
            Directory.CreateDirectory(Scenes);
            Directory.CreateDirectory(Generated + "/Materials");
            AssetDatabase.Refresh();
            ArchiveStage.ConfigureProject();
            LookRig.ConfigurePipeline();
            ExhibitPictures.Begin();
            for (int i = 0; i < 9; i++) GenerateRoom(catalog.rooms[i], catalog.tram);
            // A cut that found no surface means a renamed model part: say so instead of showing the old blur.
            if (ExhibitPictures.Placed < ExhibitPictures.Listed)
                throw new InvalidDataException($"Only {ExhibitPictures.Placed} of {ExhibitPictures.Listed} exhibit pictures found their surface.");
            Debug.Log($"Museum exhibits: {ExhibitPictures.Placed} surfaces show their own picture from the camera originals.");
            // Story props that need two halls at once (a gate's jambs are walls of both halls that bound its opening).
            FitStoryProps();
            GenerateMain();
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(Scenes + "/Memory.unity", true) }
                .Concat(Enumerable.Range(0, 9).Select(i => new EditorBuildSettingsScene(ScenePath(i), true))).ToArray();
            AssetDatabase.SaveAssets();
            Debug.Log("Museum campaign: persistent scene and 9 playable room scenes generated.");
        }

        private static MuseumRoute walk;
        /// <summary>The reviewed walking route: the one line through the museum that is known to be passable.</summary>
        private static MuseumRoute Walk()
        {
            if (walk != null) return walk;
            walk = JsonUtility.FromJson<MuseumRoute>(File.ReadAllText(Assets + "/Route.json"));
            walk.Prepare();
            return walk;
        }

        private static Layout Load()
        {
            var file = AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "/Layout.json");
            if (!file) throw new FileNotFoundException("Run Tools/prepare_campaign.py from this project first.");
            return JsonUtility.FromJson<Layout>(file.text);
        }

        // EXHIBITS INSTALL 22 Nov: hall 7's canvas now hangs in its true order (Assets/Art/Exhibits/Enhanced/07,
        // design notes). Four 3D props stood before their painted places only
        // on the old mirrored ring, so each is turned about the ring's axis to its bearing mirrored about the tank's
        // (53 deg): to = 106 - from, in glTF degrees as the report measures them (from = centre of the prop's footprint).
        // The well's mirrored bearing (-30.8) lies inside the hospital group (-43 to -13), so it stands at the nearest
        // clear bearing beyond it, beside the painted ox cart. Radius, height and facing toward the centre are kept;
        // the model file is not touched. The tank and the trench timbers already fit and stay.
        private static readonly (string prop, string[] parts, float was, float goes)[] PanoramaProps =
        {
            ("howitzer", new[] { "Battle_Panorama_Cannon_" }, 95.8f, 10.2f),
            ("well", new[] { "Stone_Well", "Well_Post_", "Well_Spindle", "Well_Rope", "Well_Bucket" }, 136.8f, -48f),
            ("wagon", new[] { "Panorama_Wagon_" }, 10.2f, 95.8f),
            ("chimney", new[] { "Village_Chimney" }, 177f, -71f),
        };

        // EXHIBITS INSTALL 22 Nov: turns the props of the table above, before colliders, shades and lights are made.
        private static void TurnPanoramaProps(Transform root)
        {
            var canvases = root.GetComponentsInChildren<Renderer>(true)
                .Where(r => r.name.StartsWith("Panorama_", StringComparison.Ordinal) && r.name.Contains("_Canvas_")).ToArray();
            if (canvases.Length != 8) throw new InvalidDataException($"Hall 7: {canvases.Length} panorama panels instead of 8; the props cannot be placed.");
            var ring = canvases[0].bounds;
            foreach (var panel in canvases.Skip(1)) ring.Encapsulate(panel.bounds);
            var axis = new Vector3(ring.center.x, 0f, ring.center.z);
            // The import mirrors the model's x (MuseumRoute.Convert), so a glTF bearing is measured against -x here,
            // and a turn of +d degrees about the vertical moves a glTF bearing by +d.
            float Bearing(Vector3 p) => Mathf.Atan2(p.z - axis.z, -(p.x - axis.x)) * Mathf.Rad2Deg;
            var tank = root.GetComponentsInChildren<Renderer>(true).Where(r => r.name.StartsWith("Battle_REF_Battle_Tank_", StringComparison.Ordinal)).ToArray();
            if (tank.Length == 0) throw new InvalidDataException("Hall 7: no tank; the panorama props have nothing to be mirrored about.");
            var hull = tank[0].bounds;
            foreach (var part in tank.Skip(1)) hull.Encapsulate(part.bounds);
            if (Mathf.Abs(Mathf.DeltaAngle(Bearing(hull.center), 53f)) > 1.5f)
                throw new InvalidDataException($"Hall 7: the tank stands at {Bearing(hull.center):F1} deg, not 53; the panorama props table no longer fits the model.");
            bool Named(Transform t, string[] parts) => parts.Any(p => t.name.StartsWith(p, StringComparison.Ordinal));
            foreach (var (prop, parts, was, goes) in PanoramaProps)
            {
                // The topmost part of each model node (a node with several materials arrives as children named after it).
                var movers = root.GetComponentsInChildren<Transform>(true).Where(t => Named(t, parts) && !(t.parent && Named(t.parent, parts))).ToArray();
                var shown = movers.SelectMany(t => t.GetComponentsInChildren<Renderer>(true)).ToArray();
                if (shown.Length == 0) throw new InvalidDataException($"Hall 7: no model part for the panorama prop {prop}.");
                var box = shown[0].bounds;
                foreach (var part in shown.Skip(1)) box.Encapsulate(part.bounds);
                float now = Bearing(box.center);
                if (Mathf.Abs(Mathf.DeltaAngle(now, was)) > 1.5f)
                    throw new InvalidDataException($"Hall 7: the {prop} stands at {now:F1} deg, the table expects {was}; the model changed.");
                float turn = Mathf.DeltaAngle(was, goes);
                foreach (var part in movers) part.RotateAround(axis, Vector3.up, turn);
                box = shown[0].bounds;
                foreach (var part in shown.Skip(1)) box.Encapsulate(part.bounds);
                Debug.Log($"Panorama prop {prop}: {movers.Length} part(s) turned {turn:F1} deg about the ring, from {now:F1} to {Bearing(box.center):F1} deg (r {new Vector2(box.center.x - axis.x, box.center.z - axis.z).magnitude:F2} m).");
            }
        }

        private static void GenerateRoom(Room info, Tram tram)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(Assets + $"/Room{info.id:00}.glb");
            if (!model) throw new InvalidDataException("Missing Unity museum model " + info.id);
            var root = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
            PrefabUtility.UnpackPrefabInstance(root, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            root.name = info.title;
            if (info.id == 7) TurnPanoramaProps(root.transform);   // EXHIBITS INSTALL 22 Nov
            var materials = new Dictionary<string, Material>();
            var byName = info.shapes.GroupBy(x => x.name).ToDictionary(x => x.Key, x => x.First());
            var looks = MuseumLooks.ForRoom(info.source);
            int physical = 0, shown = 0;
            var coach = info.id == 0 ? new GameObject("PT8 Tram").transform : null;
            if (coach) coach.SetParent(root.transform, false);
            var filters = root.GetComponentsInChildren<MeshFilter>(true);
            var overhead = new List<MeshCollider>();
            string linings = null;
            AssetDatabase.DeleteAsset(LiningPath(info.id));
            foreach (var filter in filters)
            {
                if (!filter.sharedMesh) continue;
                var n = filter.gameObject.name;
                byName.TryGetValue(n, out Shape source);
                if (source == null)
                {
                    string parent = filter.transform.parent.name;
                    byName.TryGetValue(parent, out source);
                }
                if (source?.temporary == true) { filter.gameObject.SetActive(false); continue; }
                if (coach && (n.StartsWith("PT8_") || n.StartsWith("Tram_Boarding_Step") || n.Contains("Tram_Boarding_Ramp")))
                    filter.transform.SetParent(coach, true);
                var renderer = filter.GetComponent<MeshRenderer>();
                if (source?.collision == true)
                {
                    var collider = filter.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = Lining(n) ? BothSides(filter.sharedMesh, info.id, ref linings) : filter.sharedMesh;
                    physical++;
                }
                else if (Overhead(n, source))
                {
                    // Added now, while the mesh is still readable (SealMeshes keeps the meshes colliders read), and
                    // switched on only once the hall is dressed, so no dressing step finds a ceiling it never had.
                    var collider = filter.gameObject.AddComponent<MeshCollider>();
                    collider.sharedMesh = filter.sharedMesh;
                    collider.enabled = false;
                    overhead.Add(collider);
                }
                if (!renderer) continue;
                if (source?.hidden == true || n.StartsWith("NAV_") || n.Contains("_NAV_"))
                {
                    renderer.enabled = false; continue;
                }
                // Parts that ride with the tram get their own materials: the same source
                // material also covers street objects, and a moving finish projects differently.
                bool rides = coach && filter.transform.IsChildOf(coach);
                renderer.sharedMaterials = renderer.sharedMaterials
                    .Select(x => ExhibitPictures.For(ConvertMaterial(x, looks, info, materials, rides), info.id, filter.transform)).ToArray();
                shown++;
            }
            if (shown < 20 || physical < 10) throw new InvalidDataException($"Room {info.id}: {shown} renderers, {physical} colliders.");
            if (info.id == 3)
            {
                var named = materials.Values.GroupBy(m => m.name).ToDictionary(g => g.Key, g => g.First());
                if (named.ContainsKey("Glass_Exhibit")) ArchiveFurnishings.AddToScene(root.transform, named, MuseumRoute.Convert);
            }
            if (info.id == 0) InstallTram(root.transform, coach, tram);
            if (info.id <= 1) BuildLeaves(root.transform, filters, info.id);
            // Only under the open sky: a flag shown inside a hall hangs still.
            if (info.id <= 1) BuildFlags(root.transform, filters, info.id);
            SealMeshes(root.transform, info.id);
            Physics.SyncTransforms();
            // No invisible rectangular site fence. Perimeter follows the modelled facade.
            foreach(var col in root.GetComponentsInChildren<Collider>(true))
                if(col.name.StartsWith("NAV_Boundary_Site_"))col.enabled=false;
            Physics.SyncTransforms();
            foreach (var item in Sites.Where(x => x.room == info.id))
            {
                var (title, detail) = CastWords(item);
                Vector3 floor, forward = Vector3.zero;
                if (item.floor is Vector3 point) floor = point;
                else
                {
                    var v = info.views.Single(x => x.id == item.view);
                    floor = MuseumRoute.Convert(v.position) - Vector3.up * 1.65f;
                    forward = MuseumRoute.Convert(v.target) - MuseumRoute.Convert(v.position);
                }
                var obj = new GameObject(title, typeof(MuseumSite));
                obj.transform.position = floor;
                var site = obj.GetComponent<MuseumSite>();
                site.room = info.id; site.action = item.action; site.number = item.number;
                site.title = title; site.summary = detail;
                // Whoever Quest.Keepers puts at this (action, number) is placed here; nobody else.
                if (CastKeeperAt(item.action, item.number) >= 0) PlaceGuide(site, floor, forward);
            }
            // Gates, boxes, plaques and lamps of the approved story: after the people, so no prop can take a guide's place.
            BuildStoryProps(root.transform, info);
            Physics.SyncTransforms();
            // Every site of the hall, also the ones the props created, gets its route sample and its hall from the route.
            StampSites(scene, info);
            // The finish of the hall: gallery lamps and shadows, set dressing, then the
            // hall's own surroundings captured for glossy reflections.
            LookRig.DressRoom(root.transform, info.id);
            MuseumScenery.Dress(root.transform, info.id);
            if (info.id <= 1) MuseumScenery.Arrival(root.transform, info.id);
            LookRig.CaptureReflection(root.transform, info.id);
            // the visitors of today who stroll through the hall. After the reflections, so nobody is caught in a mirror standing still.
            BuildStrollers(scene, info.id);
            foreach (var ceiling in overhead) ceiling.enabled = true;
            EditorSceneManager.SaveScene(scene, ScenePath(info.id));
            Debug.Log($"Museum {info.id}: {shown} visible renderers, {physical} walk/block surfaces, {materials.Count} materials.");
        }

        /// <summary>
        /// The walls that line a stair flight. A mesh collider stops the visitor's capsule only from the side
        /// its faces look to; the panorama stair's curved outer wall faces away from the stair, so a visitor pressing outward
        /// in the curve walked through it and dropped beside the stair, under the flight (Assets/Editor/MoveProbe.cs, "stair":
        /// every run from the inner side of the flight at #7820 ended outside the enclosure, 1.3 to 1.5 m down). These
        /// walls collide from both sides, which also stops the camera's boom on them from inside.
        /// </summary>
        private static bool Lining(string name) =>
            name.Contains("Stair_Wall", StringComparison.Ordinal) || name.Contains("Stair_Foot_Enclosure", StringComparison.Ordinal) ||
            name.Contains("Stair_Parapet", StringComparison.Ordinal);

        private static string LiningPath(int room) => $"{Generated}/Meshes/Hall{room:00}-Linings.asset";

        /// <summary>A collision copy of <paramref name="mesh"/> with every triangle also facing the other way, kept in the hall's linings asset.</summary>
        private static Mesh BothSides(Mesh mesh, int room, ref string asset)
        {
            var triangles = mesh.triangles;
            var both = new int[triangles.Length * 2];
            triangles.CopyTo(both, 0);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                both[triangles.Length + i] = triangles[i];
                both[triangles.Length + i + 1] = triangles[i + 2];
                both[triangles.Length + i + 2] = triangles[i + 1];
            }
            var lining = new Mesh { name = mesh.name + " (both sides)", indexFormat = mesh.indexFormat };
            lining.vertices = mesh.vertices;
            lining.triangles = both;
            lining.RecalculateBounds();
            if (!AssetDatabase.IsValidFolder(Generated + "/Meshes")) AssetDatabase.CreateFolder(Generated, "Meshes");
            if (asset == null) { asset = LiningPath(room); AssetDatabase.CreateAsset(lining, asset); }
            else AssetDatabase.AddObjectToAsset(lining, asset);
            return lining;
        }

        /// <summary>
        /// A drawn ceiling or the drawn
        /// underside of a stair flight that the layout gives no collision: the shoulder camera's boom is stopped only by
        /// colliders, so on the panorama stair it rose straight through Panorama_Stair_Ceiling and showed the top of the
        /// stair's enclosure instead of the visitor (Assets/Editor/MoveProbe.cs, "view": 167 of 755 frames). Such a surface
        /// gets a collider; lights, vents, beams and canopies hanging from a ceiling keep none.
        /// </summary>
        private static bool Overhead(string name, Shape source) =>
            source?.hidden != true && !name.StartsWith("NAV_", StringComparison.Ordinal) && !name.Contains("_NAV_") &&
            (name.EndsWith("Ceiling", StringComparison.Ordinal) || name.EndsWith("Underside", StringComparison.Ordinal));

        /// <summary>
        /// Imported meshes keep a CPU copy for scripts, which doubles their memory on a phone.
        /// Meshes that are only drawn are replaced by GPU-only copies in one asset per hall;
        /// meshes a collider reads stay as imported, and hidden helper shapes drop theirs.
        /// </summary>
        private static void SealMeshes(Transform root, int room)
        {
            string folder = Generated + "/Meshes";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(Generated, "Meshes");
            string path = $"{folder}/Hall{room:00}.asset";
            if (AssetDatabase.LoadMainAssetAtPath(path)) AssetDatabase.DeleteAsset(path);
            var copies = new Dictionary<Mesh, Mesh>();
            int sealedCount = 0, dropped = 0;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                if (!mesh || filter.GetComponent<MeshCollider>()) continue;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (!renderer || !renderer.enabled || !filter.gameObject.activeSelf) { filter.sharedMesh = null; dropped++; continue; }
                if (!copies.TryGetValue(mesh, out var copy))
                {
                    copy = UnityEngine.Object.Instantiate(mesh);
                    copy.name = mesh.name;
                    copy.UploadMeshData(true);
                    if (copies.Count == 0) AssetDatabase.CreateAsset(copy, path); else AssetDatabase.AddObjectToAsset(copy, path);
                    copies.Add(mesh, copy);
                }
                filter.sharedMesh = copy;
                sealedCount++;
            }
            Debug.Log($"Museum {room}: {sealedCount} renderers on {copies.Count} GPU-only meshes, {dropped} hidden shapes released.");
        }

        /// <summary>
        /// SEAM, body owned by the module. Called once per hall after BuildStoryProps: for every
        /// MuseumSite in the scene (sites are scene roots, not children of the hall root) set
        /// MuseumSite.sample to the nearest route sample on the site's own storey. A story site whose
        /// sample is counted in another hall than MuseumSite.room would never be offered (SelectSite
        /// compares the room with the hall the visitor is counted in), so that is an error here.
        /// </summary>
        private static void StampSites(UnityEngine.SceneManagement.Scene scene, Room info)
        {
            var route = Walk();
            // The sites of the table are scene roots; the ones the props make hang under the hall root. Inactive ones count too.
            var sites = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MuseumSite>(true)).ToArray();
            int elsewhere = 0;
            foreach (var site in sites)
            {
                Vector3 at = site.transform.position;
                int best = -1, any = -1;
                float bestDistance = float.MaxValue, anyDistance = float.MaxValue;
                for (int i = 0; i < route.samples.Length; i++)
                {
                    Vector3 feet = route.samples[i].Eye - Vector3.up * route.eyeHeight;
                    float distance = (feet - at).sqrMagnitude;
                    if (distance < anyDistance) { anyDistance = distance; any = i; }
                    // The visitor reads a site from its own storey: samples whose feet are within 1.2 m of the site's height.
                    if (Mathf.Abs(feet.y - at.y) <= 1.2f && distance < bestDistance) { bestDistance = distance; best = i; }
                }
                string name = $"{site.action} {site.number} \"{site.title}\" in scene {info.id:00} at ({at.x:F2}, {at.y:F2}, {at.z:F2})";
                if (best < 0)
                {
                    if (site.action != SiteAction.Exhibit)
                        throw new InvalidDataException($"Cast: no route sample lies on the storey of the story site {name}.");
                    Debug.LogWarning($"Cast: no route sample lies on the storey of the exhibit {name}; it takes the nearest of any storey, #{any}.");
                    best = any;
                }
                site.sample = best;
                int hall = route.samples[best].room;
                if (hall == site.room) continue;
                // SelectSite offers a site only in the hall the visitor is counted in: a story site counted elsewhere could never be used.
                string reason = $"Cast: {name} has room {site.room}, but its nearest route sample #{best} " +
                    $"({Mathf.Sqrt(best == any ? anyDistance : bestDistance):F2} m) is counted in hall {hall}.";
                if (site.action != SiteAction.Exhibit) throw new InvalidDataException(reason + " A story site there would never be offered.");
                Debug.LogWarning(reason + " The card is offered only from the side of the hall it belongs to.");
                elsewhere++;
            }
            Debug.Log($"Museum {info.id}: {sites.Length} sites stamped with their route sample" +
                (elsewhere > 0 ? $", {elsewhere} exhibit card(s) counted in another hall." : "; each is counted in its own hall."));
        }

        private static void PlaceGuide(MuseumSite site, Vector3 floor, Vector3 forward)
        {
            int keeper = CastKeeperAt(site.action, site.number);
            if (keeper < 0) throw new InvalidDataException($"Cast: Quest.Keepers names nobody for {site.action} {site.number} (\"{site.title}\").");
            int role = Quest.Keepers[keeper].Role;
            forward.y = 0;
            if (forward.sqrMagnitude < 1e-6f) throw new InvalidDataException($"Cast: {site.action} {site.number} has no view to face, so no side to stand on.");
            forward.Normalize();
            var side = Vector3.Cross(Vector3.up, forward) * CastSideOf(site);
            Vector3[] positions =
            {
                1.15f * side + .8f * forward, -1.15f * side + .8f * forward,
                1.45f * side - .25f * forward, -1.45f * side - .25f * forward,
                .8f * side - .95f * forward, -.8f * side - .95f * forward,
                1.65f * forward, -1.65f * forward
            };
            for (int candidate = 0; candidate < positions.Length; candidate++)
            {
                var offset = positions[candidate];
                var origin = floor + offset;
                if (!Physics.Raycast(origin + .35f * Vector3.up, Vector3.down, out var hit, .90f) || hit.normal.y < .82f) continue;
                Vector3 point = hit.point;
                if (Physics.CheckCapsule(point + .34f * Vector3.up, point + 1.49f * Vector3.up, .27f)) continue;
                if (OnWalk(point, .95f)) continue;      // a guide must not stand in the visitor's way
                if (Physics.Linecast(floor + 1.36f * Vector3.up, point + 1.36f * Vector3.up)) continue;
                var anchor = new GameObject("Guide position").transform;
                anchor.SetParent(site.transform);
                anchor.SetPositionAndRotation(point + Vector3.up * .015f, Quaternion.LookRotation(-offset.normalized, Vector3.up));
                site.guide = VisitorSetup.AddGuide(anchor, role);
                CastKeep(site, keeper);
                CastReport(site, keeper, role, anchor.position, candidate);
                return;
            }
            throw new InvalidDataException("No clear standing area for " + site.title);
        }

        /// <summary>
        /// The <see cref="KeeperId"/> who stands at the site <paramref name="action"/> <paramref name="number"/>, read from
        /// <c>Quest.Keepers</c>; -1 when nobody does. A keeper whose site is <see cref="SiteAction.Arrive"/> (young Halil)
        /// stands at no site.
        /// </summary>
        private static int CastKeeperAt(SiteAction action, int number)
        {
            if (action == SiteAction.Arrive) return -1;
            foreach (var person in Quest.Keepers)
                if (person.Site == action && person.Number == number) return (int)person.Id;
            return -1;
        }

        /// <summary>
        /// +1 when the person of <paramref name="site"/> stands on the viewer's right, -1 on the left: the side column of
        /// the site's row when it has one, otherwise the parity of the number, as every guide stood before the column.
        /// </summary>
        private static int CastSideOf(MuseumSite site)
        {
            foreach (var row in Sites)
                if (row.room == site.room && row.action == site.action && row.number == site.number && row.side != 0) return row.side;
            return site.number % 2 == 0 ? CastRight : CastLeft;
        }

        /// <summary>Marks who stands at the site: <see cref="MuseumSite.keeper"/> and a <see cref="MuseumKeeper"/> whose figure is the guide.
        /// Its lamp, flame and plate are left empty here: the module gives the flame and the plate.</summary>
        private static void CastKeep(MuseumSite site, int keeper)
        {
            site.keeper = keeper;
            var mark = site.GetComponent<MuseumKeeper>();
            if (!mark) mark = site.gameObject.AddComponent<MuseumKeeper>();
            mark.keeper = keeper;
            mark.figure = site.guide.gameObject;
        }

        /// <summary>
        /// Where the team measured each person, Unity (x, z), indexed by <see cref="KeeperId"/> (design layout x, y become
        /// Unity -x, -y). For the six people of the first story this is also the place they stood before the approved
        /// story. NaN: young Halil, who stands at no site.
        /// </summary>
        private static readonly Vector2[] CastSpots =
        {
            new Vector2(-1.54f, -9.61f),    // Nermin, under the portal canopy
            new Vector2(-34.15f, -2.30f),   // Nuri, on the floor map
            new Vector2(-25.50f, -9.19f),   // Zeliha, at the balcony rail
            new Vector2(-34.48f, -33.16f),  // Bekir (the Clue 0 guide of today)
            new Vector2(-32.72f, -39.67f),  // Sabri (the Clue 1 guide of today)
            new Vector2(-30.45f, -43.39f),  // Hanife (the Clue 2 guide of today)
            new Vector2(12.79f, -62.27f),   // Gulsum, beside the correspondence desk
            new Vector2(39.29f, -39.68f),   // Meryem (the Supply 1 guide of today)
            new Vector2(36.88f, -44.41f),   // Yusuf (the Supply 0 guide of today)
            new Vector2(40.47f, -37.00f),   // Hasan (the Supply 2 guide of today)
            new Vector2(float.NaN, float.NaN)
        };

        /// <summary>One line per person in the generation log: who, which role, where, and how far from the measured spot.</summary>
        private static void CastReport(MuseumSite site, int keeper, int role, Vector3 at, int candidate)
        {
            var spot = keeper < CastSpots.Length ? CastSpots[keeper] : new Vector2(float.NaN, float.NaN);
            float off = Vector2.Distance(spot, new Vector2(at.x, at.z));
            string line = $"Cast: {site.action} {site.number} {(KeeperId)keeper} (role {role}) stands at ({at.x:F2}, {at.y:F2}, {at.z:F2}), " +
                $"candidate {candidate}, {(float.IsNaN(off) ? "no measured spot" : $"{off:F2} m from the measured spot")}.";
            if (off > 1f) Debug.LogWarning(line + " That is more than 1 m: look at this place.");
            else Debug.Log(line);
        }

        /// <summary>
        /// Title and summary of a site. A row of the first story keeps its own words. A row of the approved story reads
        /// them from StoryScript: a person's site the keeper's name, a Spot its button label and card body, an exhibit
        /// card its entry of <c>StoryScript.Cards</c> when listed, else the placeholder mark.
        /// </summary>
        private static (string title, string detail) CastWords(CastSite row)
        {
            if (row.title != null) return (row.title, row.detail ?? "");
            int keeper = CastKeeperAt(row.action, row.number);
            if (keeper >= 0) return (StoryScript.Keepers[keeper].Name, "");
            switch (row.action)
            {
                case SiteAction.Spot:
                    var spot = StoryScript.Spots[row.number];
                    return (spot.Label, spot.Body ?? "");
                case SiteAction.Exhibit:
                    foreach (var card in StoryScript.Cards)
                        if (card.number == row.number) return (card.title, card.body);
                    return (StoryScript.Todo, StoryScript.Todo);
                default:
                    return (StoryScript.Todo, "");
            }
        }

        /// <summary>True when a point lies within <paramref name="reach"/> metres of the walking route on the same floor.</summary>
        private static bool OnWalk(Vector3 point, float reach)
        {
            var route = Walk();
            float limit = reach * reach;
            foreach (var sample in route.samples)
            {
                float dx = sample.Eye.x - point.x, dz = sample.Eye.z - point.z;
                if (dx * dx + dz * dz < limit && Mathf.Abs(sample.Eye.y - route.eyeHeight - point.y) < 1.2f) return true;
            }
            return false;
        }

        // How much of a picture's brightness is its own (seen anywhere) and how much answers the lamps.
        private const float PictureGlow = .40f, PictureLit = .24f;

        private static Material ConvertMaterial(Material input, MuseumLooks look, Room room, Dictionary<string, Material> known, bool rides = false)
        {
            if (!input) return null;
            string key = rides ? input.name + "|tram" : input.name;
            if (known.TryGetValue(key, out var before)) return before;
            string id = string.Concat(input.name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
            string path = $"{Generated}/Materials/{room.id:00}_{id}{(rides ? "__PT8" : "")}.mat";
            string colors = $"{Assets}/Textures/{room.id:00}/{id}";
            Texture texture = AssetDatabase.LoadAssetAtPath<Texture2D>(colors + ".jpg");
            if (!texture) texture = AssetDatabase.LoadAssetAtPath<Texture2D>(colors + ".png");
            if (!texture && input.HasProperty("baseColorTexture")) texture = input.GetTexture("baseColorTexture");
            if (!texture && input.HasProperty("_BaseMap")) texture = input.GetTexture("_BaseMap");
            if (!texture && input.HasProperty("_MainTex")) texture = input.GetTexture("_MainTex");
            var tint = input.HasProperty("baseColorFactor") ? input.GetColor("baseColorFactor") :
                input.HasProperty("_BaseColor") ? input.GetColor("_BaseColor") : Color.white;
            bool glass = input.name.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0 &&
                tint.a < .94f && !input.name.EndsWith("Edge", StringComparison.OrdinalIgnoreCase);
            bool image = texture;
            bool mural = room.id == 7 && image && input.name.StartsWith("Photo_", StringComparison.Ordinal);
            var shader = Shader.Find(glass ? "Antep Museum/Archive Glass" : mural ? "Universal Render Pipeline/Unlit" : "Universal Render Pipeline/Lit");
            var result = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (!result) { result = new Material(shader); AssetDatabase.CreateAsset(result, path); }
            result.shader = shader; result.name = input.name;
            if (glass)
            {
                tint.a = Mathf.Clamp(tint.a * .7f, .035f, .29f);
                result.SetColor("_BaseColor", tint); result.renderQueue = 3000;
            }
            else if (mural)
            {
                result.DisableKeyword("_EMISSION");
                // the panorama hall is exposed brighter for its walkway and foreground; the painting gives the gain back.
                // A material colour is stored in sRGB; the share is linear light, as the exposure is.
                float share = MuseumAtmosphere.PanoramaCanvasShare;
                result.SetColor("_BaseColor", new Color(share, share, share, 1f).gamma);
                result.SetTexture("_BaseMap", texture);
                result.SetFloat("_Cull", (float)CullMode.Off);
            }
            else
            {
                tint.a = 1;
                result.SetColor("_BaseColor", tint);
                result.SetTexture("_BaseMap", texture);
                float rough = input.HasProperty("roughnessFactor") ? input.GetFloat("roughnessFactor") : .73f;
                result.SetFloat("_Smoothness", 1 - Mathf.Clamp01(rough));
                result.SetFloat("_Cull", (float)CullMode.Off);
                bool picture = image && (input.name.Contains("Photo_") || input.name.Contains("Screen") || input.name.Contains("Canvas"));
                if (picture)
                {
                    // A picture is mostly its own light and only partly the lamp's: it stays legible
                    // away from a spot and does not burn out to white under one. The flag keeps
                    // the keyword when Unity revalidates the material on the next import.
                    result.EnableKeyword("_EMISSION");
                    result.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    result.SetTexture("_EmissionMap", texture);
                    result.SetColor("_EmissionColor", Color.white * PictureGlow);
                    result.SetColor("_BaseColor", new Color(tint.r * PictureLit, tint.g * PictureLit, tint.b * PictureLit, 1));
                }
                else
                {
                    result.DisableKeyword("_EMISSION");
                    result.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
                }
                if (image) look.Apply(result, input.name, true, true);
                else LookRig.Finish(result, input.name, room.id, look, rides);
                if (picture)
                {
                    // No lamp glare across a painting or a page.
                    result.SetFloat("_Smoothness", Mathf.Min(result.GetFloat("_Smoothness"), .16f));
                    result.SetFloat("_SpecularHighlights", 0); result.EnableKeyword("_SPECULARHIGHLIGHTS_OFF");
                }
            }
            EditorUtility.SetDirty(result);
            known.Add(key, result);
            return result;
        }

        private static GameObject Cube(string name, Transform parent, Vector3 position, Vector3 scale, Material material, bool collider)
        {
            var result = GameObject.CreatePrimitive(PrimitiveType.Cube);
            result.name = name; result.transform.SetParent(parent, false);
            result.transform.localPosition = position; result.transform.localScale = scale;
            result.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (!collider) UnityEngine.Object.DestroyImmediate(result.GetComponent<Collider>());
            return result;
        }

        private static void InstallTram(Transform root, Transform coach, Tram data)
        {
            // In review coordinates the tram is stopped. Its entire incoming
            // assembly moves as one; only the visible passenger doors animate.
            var direction = MuseumRoute.Convert(new[] { Mathf.Cos(data.yaw), Mathf.Sin(data.yaw), 0f });
            var center = MuseumRoute.Convert(data.origin);
            var facing = Vector3.Cross(direction, Vector3.up).normalized;
            var frame = new GameObject("Passenger doors").transform;
            frame.SetParent(coach, false);
            frame.SetPositionAndRotation(center + direction * 10.70f - facing * 1.16f + Vector3.up * 1.86f,
                Quaternion.LookRotation(facing, Vector3.up));
            var metal = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "PT8 door enamel" };
            metal.SetColor("_BaseColor", new Color(.72f, .30f, .14f));
            metal.SetFloat("_Smoothness", .51f);
            var color = new Material(Shader.Find("Antep Museum/Archive Glass")) { name = "PT8 door panes" };
            color.SetColor("_BaseColor", new Color(.36f, .57f, .58f, .23f));
            string metalPath = Generated + "/PT8Enamel.mat", glassPath = Generated + "/PT8Panes.mat";
            var previousMetal = AssetDatabase.LoadAssetAtPath<Material>(metalPath);
            if (previousMetal) { UnityEngine.Object.DestroyImmediate(metal); metal = previousMetal; }
            else AssetDatabase.CreateAsset(metal, metalPath);
            var previousGlass = AssetDatabase.LoadAssetAtPath<Material>(glassPath);
            if (previousGlass) { UnityEngine.Object.DestroyImmediate(color); color = previousGlass; }
            else AssetDatabase.CreateAsset(color, glassPath);
            Transform Door(int side)
            {
                var leaf = new GameObject(side < 0 ? "Left passenger leaf" : "Right passenger leaf").transform;
                leaf.SetParent(frame, false); leaf.localPosition = new Vector3(side * .309f, 0, 0);
                Cube("Painted door base", leaf, new Vector3(0, -.70f, 0), new Vector3(.602f, .60f, .075f), metal, false);
                Cube("Window", leaf, new Vector3(0, .18f, 0), new Vector3(.49f, 1.12f, .023f), color, false);
                Cube("Cap", leaf, new Vector3(0, .85f, 0), new Vector3(.602f, .25f, .08f), metal, false);
                for (int edge = -1; edge <= 1; edge += 2)
                    Cube("Sealed upright", leaf, new Vector3(edge * .285f, .16f, 0), new Vector3(.045f, 1.27f, .08f), metal, false);
                return leaf;
            }
            var gate = new GameObject("Passenger gate", typeof(BoxCollider)).GetComponent<BoxCollider>();
            gate.transform.SetParent(frame, false); gate.size = new Vector3(1.24f, 1.88f, .12f);
            gate.transform.localPosition = new Vector3(0, -.12f, 0);
            var route = new GameObject("Approaching tram").transform;
            route.SetParent(root, false); route.position = coach.position - direction * 26f;
            var stop = new GameObject("Stopped tram").transform;
            stop.SetParent(root, false); stop.SetPositionAndRotation(coach.position, coach.rotation);
            var tram = root.gameObject.AddComponent<TramArrival>();
            tram.Configure(coach, route, stop, Door(-1), Door(1), gate);
            // A ride long enough to read the opening card and watch the platform arrive.
            var ride = new SerializedObject(tram);
            var seconds = ride.FindProperty("approachTime");
            if (seconds != null) { seconds.floatValue = 9.5f; ride.ApplyModifiedPropertiesWithoutUndo(); }
        }

        private static void BuildLeaves(Transform root, MeshFilter[] filters, int room)
        {
            var swaying = Shader.Find("Antep Museum/Courtyard Leaves");
            if (!swaying) return;
            root.gameObject.AddComponent<CourtyardBreeze>();
            foreach (var mf in filters)
            {
                if (!mf || !mf.sharedMesh) continue;
                var node = mf.gameObject.name;
                if (!(node.StartsWith("Tree_Leaves") || node.StartsWith("Street_Tree_Foliage") ||
                      node.StartsWith("Plant_Leaves") || node.Contains("Foliage__"))) continue;
                var renderer = mf.GetComponent<MeshRenderer>();
                var original = mf.sharedMesh;
                if (!renderer || !renderer.enabled || !original.isReadable) continue;
                string id = string.Concat(node.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                string name = $"{Generated}/{room:00}_{id}_breeze.asset";
                var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(name);
                if (!mesh)
                {
                    mesh = UnityEngine.Object.Instantiate(original);
                    var p = mesh.vertices; var color = new Color[p.Length];
                    for (int i = 0; i < p.Length; i++)
                    {
                        var world = mf.transform.TransformPoint(p[i]);
                        color[i] = new Color(Mathf.Clamp01((world.y - .45f) / 3.8f), Mathf.Repeat(world.x * .17f + world.z * .09f, 1), 0, 1);
                    }
                    mesh.colors = color; AssetDatabase.CreateAsset(mesh, name);
                }
                mf.sharedMesh = mesh;
                string path = $"{Generated}/{room:00}_{id}_foliage.mat";
                var foliage = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!foliage)
                {
                    foliage = new Material(swaying);
                    foliage.SetColor("_BaseColor", renderer.sharedMaterial ? renderer.sharedMaterial.GetColor("_BaseColor") : new Color(.38f,.55f,.26f));
                    foliage.SetFloat("_Bend", .19f); AssetDatabase.CreateAsset(foliage, path);
                }
                renderer.sharedMaterial = foliage;
            }
        }

        /// <summary>One hanging flag of a cloth mesh: where it hangs and how it faces, in world space.</summary>
        private struct FlagFrame
        {
            public Vector3 centre, face, across;
            public float top, height, from, width, phase;
        }

        /// <summary>The vertices of a mesh grouped into its separate pieces (pieces that share no corner).</summary>
        private static List<List<int>> MeshParts(Vector3[] points, int[] triangles)
        {
            var parent = new int[points.Length];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int i) { while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; } return i; }
            // Corners split for shading still sit on one spot: they belong to one piece.
            var spots = new Dictionary<Vector3Int, int>();
            for (int i = 0; i < points.Length; i++)
            {
                var key = Vector3Int.RoundToInt(points[i] * 2000f);
                if (spots.TryGetValue(key, out int other)) parent[Find(i)] = Find(other); else spots[key] = i;
            }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                parent[Find(triangles[t])] = Find(triangles[t + 1]);
                parent[Find(triangles[t + 1])] = Find(triangles[t + 2]);
            }
            var parts = new Dictionary<int, List<int>>();
            for (int i = 0; i < points.Length; i++)
            {
                int key = Find(i);
                if (!parts.TryGetValue(key, out var list)) parts[key] = list = new List<int>();
                list.Add(i);
            }
            return parts.Values.ToList();
        }

        /// <summary>
        ///         /// The hanging flags of a hall ("…Flag_Cloth…" and the "…Flag_Emblem…" sewn on them) are one mesh each. Every
        /// vertex is told where it sits on its own flag (how far below the cable, how far across, the flag's phase and
        /// facing), and both get the flag material, whose vertex stage waves them in the courtyard breeze. The emblem
        /// takes its numbers from the flag it lies on, so cloth and emblem move as one piece.
        /// </summary>
        private static void BuildFlags(Transform root, MeshFilter[] filters, int room)
        {
            var waving = Shader.Find("Antep Museum/Flag Cloth");
            if (!waving) return;
            bool Cloth(MeshFilter mf) => mf && mf.sharedMesh && mf.gameObject.name.Contains("Flag_Cloth");
            bool Emblem(MeshFilter mf) => mf && mf.sharedMesh && mf.gameObject.name.Contains("Flag_Emblem");
            var frames = new List<FlagFrame>();
            var parted = new Dictionary<MeshFilter, (Vector3[] points, List<List<int>> parts)>();
            foreach (var mf in filters)
            {
                if (!Cloth(mf) && !Emblem(mf)) continue;
                var renderer = mf.GetComponent<MeshRenderer>();
                if (!renderer || !renderer.enabled) continue;
                var local = mf.sharedMesh.vertices;
                var points = new Vector3[local.Length];
                for (int i = 0; i < local.Length; i++) points[i] = mf.transform.TransformPoint(local[i]);
                var parts = MeshParts(points, mf.sharedMesh.triangles);
                parted[mf] = (points, parts);
                if (!Cloth(mf)) continue;
                var normals = mf.sharedMesh.normals;
                foreach (var part in parts)
                {
                    Vector3 min = points[part[0]], max = min, facing = Vector3.zero;
                    foreach (int i in part)
                    {
                        min = Vector3.Min(min, points[i]); max = Vector3.Max(max, points[i]);
                        if (i < normals.Length) facing += mf.transform.TransformDirection(normals[i]);
                    }
                    facing.y = 0f;
                    if (facing.sqrMagnitude < 1e-6f) facing = Vector3.forward;
                    facing.Normalize();
                    var across = Vector3.Cross(Vector3.up, facing).normalized;
                    float low = float.PositiveInfinity, high = float.NegativeInfinity;
                    foreach (int i in part) { float at = Vector3.Dot(points[i], across); low = Mathf.Min(low, at); high = Mathf.Max(high, at); }
                    var centre = (min + max) * .5f;
                    frames.Add(new FlagFrame
                    {
                        centre = centre, face = facing, across = across, top = max.y, height = Mathf.Max(.05f, max.y - min.y),
                        from = low, width = Mathf.Max(.05f, high - low),
                        // A gust travels down each line of flags; no two neighbours are quite in step.
                        phase = Mathf.Repeat(centre.x * .13f + centre.z * .21f + .35f * Mathf.Abs(Mathf.Sin(centre.x * 12.9898f + centre.z * 78.233f) * 43758.5453f % 1f), 1f)
                    });
                }
            }
            if (frames.Count == 0) return;
            if (!root.GetComponent<CourtyardBreeze>()) root.gameObject.AddComponent<CourtyardBreeze>();
            float flagWidth = frames.Average(f => f.width), flagHeight = frames.Average(f => f.height);
            int moved = 0;
            foreach (var pair in parted)
            {
                var mf = pair.Key;
                var (points, parts) = pair.Value;
                var hang = new List<Vector4>(new Vector4[points.Length]);
                var face = new List<Vector3>(new Vector3[points.Length]);
                foreach (var part in parts)
                {
                    Vector3 middle = Vector3.zero;
                    foreach (int i in part) middle += points[i];
                    middle /= part.Count;
                    int best = 0; float nearest = float.PositiveInfinity;
                    for (int f = 0; f < frames.Count; f++)
                    {
                        float gap = (frames[f].centre - middle).sqrMagnitude;
                        if (gap < nearest) { nearest = gap; best = f; }
                    }
                    var frame = frames[best];
                    var facing = mf.transform.InverseTransformDirection(frame.face).normalized;
                    foreach (int i in part)
                    {
                        hang[i] = new Vector4(Mathf.Clamp01((frame.top - points[i].y) / frame.height),
                            Mathf.Clamp01((Vector3.Dot(points[i], frame.across) - frame.from) / frame.width), frame.phase, 0f);
                        face[i] = facing;
                    }
                }
                var mesh = UnityEngine.Object.Instantiate(mf.sharedMesh);
                mesh.name = mf.sharedMesh.name;
                mesh.SetUVs(1, hang);
                mesh.SetUVs(2, face);
                // The cloth leaves the box of the hanging mesh when it swings.
                var box = mesh.bounds; box.Expand(1f); mesh.bounds = box;
                mf.sharedMesh = mesh;       // SealMeshes keeps the copy with the hall
                var renderer = mf.GetComponent<MeshRenderer>();
                string id = string.Concat(mf.gameObject.name.Select(c => char.IsLetterOrDigit(c) ? c : '_'));
                string path = $"{Generated}/{room:00}_{id}_flag.mat";
                var cloth = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (!cloth) { cloth = new Material(waving); AssetDatabase.CreateAsset(cloth, path); }
                var source = renderer.sharedMaterial;
                cloth.shader = waving;
                cloth.SetColor("_BaseColor", source && source.HasProperty("_BaseColor") ? source.GetColor("_BaseColor") : new Color(.78f, .05f, .08f));
                cloth.SetVector("_Size", new Vector4(flagWidth, flagHeight, 0f, 0f));
                EditorUtility.SetDirty(cloth);
                renderer.sharedMaterial = cloth;
                moved++;
            }
            Debug.Log($"Museum {room}: {frames.Count} flags in the breeze on {moved} meshes ({flagWidth:F2} m wide, {flagHeight:F2} m long).");
        }

        private static void GenerateMain()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var sun = new GameObject("Gaziantep daylight", typeof(Light)).GetComponent<Light>();
            sun.type = LightType.Directional;
            RenderSettings.sun = sun;
            string skyPath = Generated + "/GaziantepSky.mat";
            var sky = AssetDatabase.LoadAssetAtPath<Material>(skyPath);
            var skyShader = Shader.Find("Antep Museum/Exterior/Gaziantep Sky") ?? Shader.Find("Skybox/Procedural");
            if (!sky)
            {
                sky = new Material(skyShader);
                AssetDatabase.CreateAsset(sky, skyPath);
            }
            else if (skyShader && sky.shader != skyShader)
            {
                sky.shader = skyShader;
                EditorUtility.SetDirty(sky);
            }
            RenderSettings.skybox = sky;
            var owner = new GameObject("Museum visitor", typeof(CharacterController), typeof(MuseumGame));
            owner.layer = LayerMask.NameToLayer("Ignore Raycast");
            var controller = owner.GetComponent<CharacterController>(); controller.height = 1.77f;
            controller.radius = .28f; controller.skinWidth = .03f; controller.center = Vector3.up * (1.77f * .5f + .03f);
            controller.stepOffset = .25f; controller.slopeLimit = 46f; controller.minMoveDistance = 0f;
            var visitor = VisitorSetup.AddVisitor(owner.transform);
            var camera = new GameObject("Museum camera", typeof(Camera), typeof(AudioListener), typeof(VisitorCamera));
            var eyes = camera.GetComponent<Camera>(); eyes.clearFlags = CameraClearFlags.SolidColor;
            eyes.backgroundColor = new Color(.43f,.57f,.65f); eyes.nearClipPlane = .06f; eyes.farClipPlane = 460f;
            // Camera.main is how runtime systems (gallery lamps, air and dust) find the viewer.
            camera.tag = "MainCamera";
            var rig = camera.GetComponent<VisitorCamera>();
            rig.Configure(owner.transform, visitor.GetComponentsInChildren<SkinnedMeshRenderer>(true));
            owner.GetComponent<MuseumGame>().Configure(eyes, rig, visitor, sun,
                AssetDatabase.LoadAssetAtPath<TextAsset>(Assets + "/Route.json"),
                AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Art/Story/diary.jpg"),
                Enumerable.Range(0, 9).Select(i => AssetDatabase.LoadAssetAtPath<Texture2D>($"Assets/Art/Story/Room{i:00}.jpg")).ToArray());
            ConfigureStoryArt(owner.GetComponent<MuseumGame>());
            // Daylight, sky, colour grade and camera post-processing; then the outdoor mood
            // as the saved default so the title screen opens correctly lit.
            LookRig.DressMain();
            MuseumAtmosphere.Apply(0, sun, eyes);
            EditorSceneManager.SaveScene(scene, Scenes + "/Memory.unity");
        }

        public static void BuildMac() => Build(BuildTarget.StandaloneOSX, "Builds/Campaign/macOS/Antep Museum.app");
        /// <summary>integration step: the same player for the showcase and the walk test, kept apart from the release build (ANTEP_APP in Tools/Review).</summary>
        public static void BuildMacReview() => Build(BuildTarget.StandaloneOSX, "Builds/Review/macOS/Antep Museum.app");
        public static void BuildIos() => Build(BuildTarget.iOS, "Builds/Campaign/iOS");
        public static void BuildAndroid() => Build(BuildTarget.Android, "Builds/Campaign/Android/AntepMuseum.apk");
        /// <summary>
        /// the museum visit alone (MuseumEdition.TourOnly), compiled in with ANTEP_TOUR for this
        /// build only and kept apart from the campaign builds. The project's own defines are not touched.
        /// </summary>
        public static void BuildMacTour() => Build(BuildTarget.StandaloneOSX, "Builds/Tour/macOS/Antep Museum Tour.app", "ANTEP_TOUR");
        public static void BuildAndroidTour() => Build(BuildTarget.Android, "Builds/Tour/Android/Antep_Museum_Tour_Android.apk", "ANTEP_TOUR");
        private static void Build(BuildTarget target, string path, params string[] defines)
        {
            if (!File.Exists(Scenes + "/Memory.unity")) Generate();
            if (target == BuildTarget.iOS) { PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK; PlayerSettings.iOS.appleEnableAutomaticSigning = true; }
            if (target == BuildTarget.Android)
            {
                ConfigureAndroidTools();
                PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "org.antepmuseum.memory");
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel26;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            // PHONE BUILDS 24 Nov: phones skin the generated people with compute shaders (Metal, Vulkan);
            // the setting is one value for the whole project, so it is switched for the phone build only
            // and put back, and the Mac player keeps CPU skinning. design notes
            var deformation = PlayerSettings.meshDeformation;
            if (target == BuildTarget.iOS || target == BuildTarget.Android) PlayerSettings.meshDeformation = MeshDeformation.GPU;
            Debug.Log($"Antep campaign {target}: mesh deformation {PlayerSettings.meshDeformation} for this build (project value {deformation}).");
            BuildReport r;
            try
            {
                // The campaign builds keep the call they always used; only an edition with defines of its own takes the other one.
                r = defines.Length == 0
                    ? BuildPipeline.BuildPlayer(EditorBuildSettings.scenes, path, target, BuildOptions.StrictMode)
                    : BuildPipeline.BuildPlayer(new BuildPlayerOptions
                    {
                        scenes = EditorBuildSettingsScene.GetActiveSceneList(EditorBuildSettings.scenes),
                        locationPathName = path, target = target, options = BuildOptions.StrictMode,
                        extraScriptingDefines = defines
                    });
                if (defines.Length > 0) Debug.Log($"Antep campaign {target}: edition defines {string.Join(" ", defines)}.");
            }
            finally { PlayerSettings.meshDeformation = deformation; }
            if (r.summary.result != BuildResult.Succeeded) throw new InvalidOperationException(target + " campaign build failed.");
            Debug.Log($"Antep campaign {target}: {r.summary.totalSize} bytes.");
        }

        private static void ConfigureAndroidTools()
        {
            // Use the editor's supported API when this module is installed.
            // Reflection keeps macOS project generation independent of it.
            var settings = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.Android.AndroidExternalToolsSettings"))
                .FirstOrDefault(t => t != null)
                ?? throw new InvalidOperationException("Android Build Support must be installed in Unity.");
            var sdk = Environment.GetEnvironmentVariable("ANTEP_ANDROID_SDK");
            if (string.IsNullOrEmpty(sdk)) sdk = Environment.GetEnvironmentVariable("ANDROID_HOME") ?? Environment.GetEnvironmentVariable("ANDROID_SDK_ROOT");
            var jdk = Environment.GetEnvironmentVariable("ANTEP_ANDROID_JDK");
            if (string.IsNullOrEmpty(jdk)) jdk = "/Applications/Android Studio.app/Contents/jbr/Contents/Home";
            var ndk = Path.Combine(sdk, "ndk/27.2.12479018");
            foreach (var entry in new[] { ("sdkRootPath", sdk), ("ndkRootPath", ndk), ("jdkRootPath", jdk) })
            {
                if (!Directory.Exists(entry.Item2)) throw new DirectoryNotFoundException(entry.Item2);
                settings.GetProperty(entry.Item1)?.SetValue(null, entry.Item2);
            }
        }
    }
}
