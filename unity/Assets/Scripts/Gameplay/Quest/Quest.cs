using UnityEngine;

namespace AntepMuseum
{
    // The approved story as data. md.
    // : every id below is stored in saves or in generated
    // scenes as a number. Append at the end of an enum; never insert, reorder or remove.

    /// <summary>Every step of both levels, in the order the building is walked.</summary>
    public enum StepId
    {
        Arrive, Ticket, Film, Quiz1, BekirAsk, BekirGive, HanifeAsk, HanifeGive, SabriAsk, ZelihaMap, SabriGive, GulsumAsk, Telegram,
        Moment1, WaterLock, Quiz2, Moment2, YusufAsk, HasanCart, YusufGive, Moment3, Waves, Seal, Box, Locks, Notebook
    }

    /// <summary>Everything the visitor can hold. The three clues and the sight of the seal are held like items.</summary>
    public enum ItemId
    {
        Ticket, Camera, KeyCesme, KeyKopru, KeyEv, Pouch, Register, Strip1, Strip2, Jug, Scissors, Tools, Cloth,
        Clue1, Clue2, Clue3, Seal, Notebook, RoutePage
    }

    /// <summary>The five rope gates, in route order.</summary>
    public enum GateId { Cinema, ArchiveEntry, ArchiveExit, DioramaNeck, Tunnel }

    /// <summary>The people of the canlandırma. The number is also MuseumSite.keeper.</summary>
    public enum KeeperId { Nermin, Nuri, Zeliha, Bekir, Sabri, Hanife, Gulsum, Meryem, Yusuf, Hasan, Halil }

    /// <summary>Sites of kind SiteAction.Spot: things used or read without a person. The number is MuseumSite.number.</summary>
    public enum SpotId { StonePlaque, AlcoveFirst, AlcoveThird, AlcoveFourth, BoxLeft, BoxSeal, BoxRight, Schools, Quote }

    /// <summary>Where an answer can be seen. One bit each in Journey.seen.</summary>
    public enum SourceId { Redif, Schools, Quote, Legend, Station, Calendar, Taburlar, PouchTag, WaterNote, KastelPanel, Portraits, Relief }

    /// <summary>What can be photographed and shown to a keeper. One bit each in Journey.photos.</summary>
    public enum SubjectId { Portrait, Defender, Cannon, Relief, Documents, Register, Uniforms, Hats }

    /// <summary>The only four things that put a kandil out.</summary>
    public enum Cause { Guess, Clock, Wave, Box }

    /// <summary>
    /// Facts that are neither a step nor an item. One bit each in Journey.flags. RunLate, StoneHelp and
    /// HanifeChose are facts of one run and are cleared by every Quest.Start; FilmSeenOnce, Level1Won and
    /// Level2Won only grow and survive every restart.
    /// </summary>
    public enum Flag { RunLate, StoneHelp, HanifeChose, FilmSeenOnce, Level1Won, Level2Won }

    public enum Verb { Watch, Talk, Unlock, Answer, Photograph, Fetch, Deliver, Solve, Connect, Survive, Choose }

    /// <summary>Boards and the wave game, as the quest names them when it wraps one.</summary>
    public enum StoryBoard { Map, Water, Telegram, Supply, Waves, Locks }

    public static partial class Quest
    {
        /// <summary>
        /// The approved story is played instead of the old one. False in the seam, so the game
        /// behaves as before; the build pipeline sets it true at the end of stage 1 (story specification).
        /// Until then a private clone turns the story on with the launch flag -antep-quest or
        /// ANTEP_QUEST=1, and a phone with the tile "Hikâye" in Ayarlar (development builds).
        /// </summary>
        public static readonly bool Default = true;   // stage 1 switch, after CAMPAIGN VERIFIED on the merged tree

        /// <summary>
        /// True while the approved story is the one being played. Set once by MuseumGame.Awake, before the
        /// interface is built. For code that holds no reference to the game (a board choosing its captions).
        /// </summary>
        public static bool On { get; internal set; }

        /// <summary>
        /// The replay question pool. Off: both doors always ask their three base questions and Journey.draw
        /// stays 0. The rules behind it (Draw, Asked) are complete; it is switched on once final text review has
        /// signed the eight pool questions.
        /// </summary>
        public static readonly bool Pool = false;

        /// <summary>
        /// Jury build: "Bölüm seç" on the title screen offers both levels from the first launch. False for a
        /// release: Level 2 is then offered only once Level 1 has been won (Flag.Level1Won).
        /// </summary>
        public static readonly bool LevelsOpen = true;

        /// <summary>Journey.chapter while the quest owns the story. Arrival, Panorama, Farewell and Complete keep their old meaning.</summary>
        public const Chapter Running = Chapter.Diary;

        public const int StepCount = 26, ItemCount = 19, GateCount = 5, KeeperCount = 11, SpotCount = 9;
        public const int SourceCount = 12, SubjectCount = 8, QuestionCount = 14, FlagCount = 6;
        /// <summary>Exhibit cards once the three new ones exist (Redif 24, Güney Cephesi 25, red room 26).</summary>
        public const int CardCount = 27;
        public const int Kandil = 3;
        /// <summary>The reserve the three waves were balanced on; the editor checks assert it.</summary>
        public const int WaveReserve = 100;
        /// <summary>Seconds: the run to Kâtip Sabri, the stone room, and what each stone-room retry adds.</summary>
        public const float RunSeconds = 50f, StoneSeconds = 45f, StoneRetry = 15f;

        // Route samples (Route.json) that the story stands on.
        public const int MuseumFoot = 2786, MuseumDoor = 2853;
        public const int AfterFilm = 4452;      // outside the cinema door on the way out: where Level 1 restarts
        public const int LevelTwo = 6632;       // beside the correspondence desk: where Level 2 starts
        public const int StoneRoom = 6250;      // Kastel floor in front of the second alcove: the water lock of moment 1
        /// <summary>
        /// Kastel floor a few steps in from the foot of the five steps: 5.6, 9.0 and 5.6 m from the three (integration step, session 3: was 13.0 for BoxRight)
        /// boxes, so none is within reach. Moment 4 sets the visitor down here and the finale starts here.
        /// </summary>
        public const int StoneFoot = 6185;

        public static int Bit(StepId id) => 1 << (int)id;
        public static int Bit(ItemId id) => 1 << (int)id;
        public static int Bit(GateId id) => 1 << (int)id;
        public static int Bit(SourceId id) => 1 << (int)id;
        public static int Bit(SubjectId id) => 1 << (int)id;
        public static int Bit(Flag id) => 1 << (int)id;

        /// <summary>One row of the step table.</summary>
        public readonly struct Step
        {
            public readonly StepId Id;
            public readonly int Level;              // 1 or 2
            public readonly Verb Verb;
            public readonly int Hall, Sample;       // where: hall of the site, and the route sample the waypoint aims at
            public readonly SiteAction Site;        // the scene site that performs it; Arrive means no site (scripted)
            public readonly int Number;             // MuseumSite.number of that site
            public readonly int Moment;             // 0 played today; 1 to 4 only inside that 1920 moment
            public readonly int NeedSteps, NeedItems, NeedGates, NeedPhotos;   // bit masks, all must be held
            public readonly int Gives;              // ItemId bits handed over when done
            public readonly int Opens;              // GateId opened at once when done, -1 none
            public readonly int Starts;             // 1920 moment that begins when done, 0 none; -1 ends the running one
            public readonly int Anchor;             // "last gate" sample set when done, -1 leaves it
            public readonly int Risk;               // Cause that can cost a kandil here, -1 none
            public readonly int Keeper;             // KeeperId who speaks, -1 none
            public Step(StepId id, int level, Verb verb, int hall, int sample, SiteAction site, int number, int moment,
                int needSteps, int needItems, int needGates, int needPhotos, int gives, int opens, int starts, int anchor, int risk, int keeper)
            {
                Id = id; Level = level; Verb = verb; Hall = hall; Sample = sample; Site = site; Number = number; Moment = moment;
                NeedSteps = needSteps; NeedItems = needItems; NeedGates = needGates; NeedPhotos = needPhotos;
                Gives = gives; Opens = opens; Starts = starts; Anchor = anchor; Risk = risk; Keeper = keeper;
            }
        }

        private const int None = -1;
        private static int S(params StepId[] ids) { int bits = 0; foreach (var id in ids) bits |= Bit(id); return bits; }
        private static int I(params ItemId[] ids) { int bits = 0; foreach (var id in ids) bits |= Bit(id); return bits; }
        private static int G(GateId id) => Bit(id);
        private static int P(SubjectId id) => Bit(id);

        public static readonly int Keys = I(ItemId.KeyCesme, ItemId.KeyKopru, ItemId.KeyEv);
        public static readonly int Clues = I(ItemId.Clue1, ItemId.Clue2, ItemId.Clue3);

        /// <summary>The step table, indexed by <see cref="StepId"/>.</summary>
        public static readonly Step[] Steps =
        {
            // id lvl verb hall sample site no moment needSteps needItems needGates needPhotos gives opens starts anchor risk keeper
            new(StepId.Arrive,     1, Verb.Watch,       1, MuseumDoor, SiteAction.Arrive,   0, 0, 0,                         0,                                0,                     0,                    0,                                      None,                     0, MuseumFoot, None,              None),
            new(StepId.Ticket,     1, Verb.Talk,        1, 3154, SiteAction.Keeper,         0, 0, S(StepId.Arrive),          0,                                0,                     0,                    I(ItemId.Ticket),                       None,                     0, None,       None,              (int)KeeperId.Nermin),
            new(StepId.Film,       1, Verb.Watch,       8, 4184, SiteAction.Diary,          0, 0, S(StepId.Arrive),          0,                                G(GateId.Cinema),      0,                    I(ItemId.RoutePage),                    None,                     0, AfterFilm,  None,              None),
            new(StepId.Quiz1,      1, Verb.Answer,      2, 4554, SiteAction.Keeper,         1, 0, S(StepId.Film),            0,                                0,                     0,                    I(ItemId.Camera),                       (int)GateId.ArchiveEntry, 0, None,       (int)Cause.Guess,  (int)KeeperId.Nuri),
            new(StepId.BekirAsk,   1, Verb.Talk,        3, 5063, SiteAction.Clue,           0, 0, 0,                         0,                                G(GateId.ArchiveEntry),0,                    0,                                      None,                     0, None,       None,              (int)KeeperId.Bekir),
            new(StepId.BekirGive,  1, Verb.Photograph,  3, 5063, SiteAction.Clue,           0, 0, S(StepId.BekirAsk),        I(ItemId.Camera),                 0,                     P(SubjectId.Portrait),I(ItemId.KeyCesme),                     None,                     0, None,       None,              (int)KeeperId.Bekir),
            new(StepId.HanifeAsk,  1, Verb.Talk,        3, 5390, SiteAction.Clue,           2, 0, 0,                         0,                                G(GateId.ArchiveEntry),0,                    0,                                      None,                     0, None,       None,              (int)KeeperId.Hanife),
            new(StepId.HanifeGive, 1, Verb.Photograph,  3, 5390, SiteAction.Clue,           2, 0, S(StepId.HanifeAsk),       I(ItemId.Camera),                 0,                     P(SubjectId.Cannon),  I(ItemId.KeyEv, ItemId.Pouch),          None,                     0, None,       None,              (int)KeeperId.Hanife),
            new(StepId.SabriAsk,   1, Verb.Talk,        3, 5102, SiteAction.Clue,           1, 0, 0,                         0,                                G(GateId.ArchiveEntry),0,                    0,                                      None,                     0, None,       None,              (int)KeeperId.Sabri),
            new(StepId.ZelihaMap,  1, Verb.Solve,       2, 3602, SiteAction.Map,            0, 0, S(StepId.SabriAsk),        I(ItemId.RoutePage),              0,                     0,                    I(ItemId.Register, ItemId.Strip1),      None,                     0, None,       None,              (int)KeeperId.Zeliha),
            new(StepId.SabriGive,  1, Verb.Deliver,     3, 5102, SiteAction.Clue,           1, 0, S(StepId.ZelihaMap),       I(ItemId.Register),               0,                     0,                    I(ItemId.KeyKopru),                     None,                     0, None,       (int)Cause.Clock,  (int)KeeperId.Sabri),
            new(StepId.GulsumAsk,  1, Verb.Talk,        4, LevelTwo, SiteAction.Keeper,     2, 0, 0,                         0,                                G(GateId.ArchiveExit), 0,                    I(ItemId.Strip2),                       None,                     0, None,       None,              (int)KeeperId.Gulsum),
            new(StepId.Telegram,   1, Verb.Connect,     4, 6610, SiteAction.Telegram,       0, 0, S(StepId.GulsumAsk),       I(ItemId.Strip1, ItemId.Strip2),  0,                     0,                    I(ItemId.Jug),                          None,                     0, LevelTwo,   None,              (int)KeeperId.Gulsum),

            new(StepId.Moment1,    2, Verb.Unlock,      4, 6119, SiteAction.Spot,           (int)SpotId.StonePlaque, 0, S(StepId.Telegram), I(ItemId.KeyCesme), 0,                    0,                    0,                                      None,                     1, 6119,       None,              None),
            new(StepId.WaterLock,  2, Verb.Solve,       4, StoneRoom, SiteAction.Water,     0, 1, S(StepId.Moment1),         0,                                0,                     0,                    I(ItemId.Clue1),                        None,                    -1, None,       (int)Cause.Clock,  None),
            new(StepId.Quiz2,      2, Verb.Answer,      6, 7382, SiteAction.Supply,         1, 0, S(StepId.WaterLock),       0,                                G(GateId.DioramaNeck), 0,                    0,                                      None,                     0, None,       (int)Cause.Guess,  (int)KeeperId.Meryem),
            new(StepId.Moment2,    2, Verb.Unlock,      6, 7382, SiteAction.Supply,         1, 0, S(StepId.Quiz2),           I(ItemId.KeyKopru),               0,                     0,                    0,                                      None,                     2, 7382,       None,              (int)KeeperId.Meryem),
            new(StepId.YusufAsk,   2, Verb.Talk,        6, 7319, SiteAction.Supply,         0, 2, S(StepId.Moment2),         0,                                0,                     0,                    0,                                      None,                     0, None,       None,              (int)KeeperId.Yusuf),
            new(StepId.HasanCart,  2, Verb.Solve,       6, 7438, SiteAction.Supply,         2, 2, S(StepId.YusufAsk),        0,                                0,                     0,                    I(ItemId.Scissors, ItemId.Tools),       None,                     0, None,       None,              (int)KeeperId.Hasan),
            new(StepId.YusufGive,  2, Verb.Deliver,     6, 7319, SiteAction.Supply,         0, 2, S(StepId.HasanCart),       I(ItemId.Scissors),               0,                     0,                    I(ItemId.Cloth, ItemId.Clue2),          None,                    -1, None,       None,              (int)KeeperId.Yusuf),
            new(StepId.Moment3,    2, Verb.Unlock,      7, 8134, SiteAction.Panorama,       0, 0, S(StepId.YusufGive),       I(ItemId.KeyEv),                  G(GateId.Tunnel),      0,                    0,                                      None,                     3, 8134,       None,              None),
            new(StepId.Waves,      2, Verb.Survive,     7, 8134, SiteAction.Panorama,       0, 3, S(StepId.Moment3),         0,                                0,                     0,                    I(ItemId.Clue3),                        None,                     4, StoneFoot,  (int)Cause.Wave,   None),
            new(StepId.Seal,       2, Verb.Watch,       4, StoneFoot, SiteAction.Arrive,    0, 4, S(StepId.Waves),           0,                                0,                     0,                    I(ItemId.Seal),                         None,                    -1, StoneFoot,  None,              (int)KeeperId.Halil),
            new(StepId.Box,        2, Verb.Choose,      4, StoneFoot, SiteAction.Spot,      (int)SpotId.BoxSeal, 0, S(StepId.Seal), I(ItemId.Seal, ItemId.Clue1, ItemId.Clue2, ItemId.Clue3), 0, 0,            0,                                      None,                     0, None,       (int)Cause.Box,    None),
            new(StepId.Locks,      2, Verb.Unlock,      4, StoneRoom, SiteAction.Spot,      (int)SpotId.BoxSeal, 0, S(StepId.Box), I(ItemId.KeyCesme, ItemId.KeyKopru, ItemId.KeyEv), 0, 0,                   0,                                      None,                     0, None,       None,              None),
            new(StepId.Notebook,   2, Verb.Watch,       4, StoneRoom, SiteAction.Spot,      (int)SpotId.BoxSeal, 0, S(StepId.Locks), 0,                       0,                     0,                    I(ItemId.Notebook),                     None,                     0, None,       None,              (int)KeeperId.Halil)
        };

        /// <summary>One rope gate at a single chokepoint of the walked route.</summary>
        public readonly struct Gate
        {
            public readonly GateId Id;
            public readonly int Hall;               // the hall scene that holds the gate object
            public readonly int First, Last;        // route samples inside the opening
            public readonly int BehindFrom, BehindTo;   // samples that lie beyond it; closed, none of them may be stood on
            public readonly int Stand;              // landing sample in front, two metres of route before First
            public readonly int Resume;             // landing sample beyond, two metres after Last: the "last gate" checkpoint
            public readonly int Clear;              // first sample after BehindTo that is two metres clear of the opening again
            public readonly int NeedItems, NeedSteps;   // what opens it
            public readonly bool AtOnce;            // true: opens the moment its needs are met; false: when the visitor walks up to it
            public Gate(GateId id, int hall, int first, int last, int behindFrom, int behindTo, int stand, int resume, int clear, int needItems, int needSteps, bool atOnce)
            {
                Id = id; Hall = hall; First = first; Last = last; BehindFrom = behindFrom; BehindTo = behindTo; Stand = stand; Resume = resume; Clear = clear;
                NeedItems = needItems; NeedSteps = needSteps; AtOnce = atOnce;
            }
        }

        public const int RouteEnd = 9414;

        /// <summary>
        /// The gates, indexed by <see cref="GateId"/>. Sample numbers were measured in Route.json.
        /// The cinema door is crossed twice (4078-4086 in, 4421-4429 out): what lies behind it is
        /// the hall interior only, and the samples after 4429 are outside again. Clear is where a body
        /// set down outside is two metres from the rope again: 4452 at the cinema, nothing for the
        /// other four, whose far side runs to the end of the route.
        /// The gate object stands in the hall the visitor comes from (Hall), so it is always loaded
        /// when it is approached; the opening samples of the last three lie in the next hall's range.
        /// </summary>
        public static readonly Gate[] Gates =
        {
            new(GateId.Cinema,       8, 4078, 4086, 4078, 4429,     4055, 4109, AfterFilm,    I(ItemId.Ticket), 0,                false),
            new(GateId.ArchiveEntry, 3, 4932, 4945, 4932, RouteEnd, 4909, 4968, RouteEnd + 1, 0,                S(StepId.Quiz1),  true),
            new(GateId.ArchiveExit,  3, 5784, 5792, 5784, RouteEnd, 5761, 5815, RouteEnd + 1, Keys,             0,                false),
            new(GateId.DioramaNeck,  5, 7288, 7292, 7288, RouteEnd, 7185, 7315, RouteEnd + 1, I(ItemId.Clue1),  0,                false),
            new(GateId.Tunnel,       6, 7596, 7604, 7596, RouteEnd, 7573, 7627, RouteEnd + 1, I(ItemId.Clue2),  0,                false)
        };

        /// <summary>Who plays whom, and where they stand.</summary>
        public readonly struct Keeper
        {
            public readonly KeeperId Id;
            public readonly SiteAction Site;        // Arrive: no site of their own
            public readonly int Number;
            public readonly int Role;               // row of CharacterCast.Cast
            public readonly bool AfterFilm;         // not in the hall until the film has been watched
            public Keeper(KeeperId id, SiteAction site, int number, int role, bool afterFilm) { Id = id; Site = site; Number = number; Role = role; AfterFilm = afterFilm; }
        }

        /// <summary>Indexed by <see cref="KeeperId"/>. Roles 7 to 11 are new rows of the cast.</summary>
        public static readonly Keeper[] Keepers =
        {
            new(KeeperId.Nermin, SiteAction.Keeper, 0, 7, false),
            new(KeeperId.Nuri,   SiteAction.Keeper, 1, 8, true),
            new(KeeperId.Zeliha, SiteAction.Map,    0, 9, true),
            new(KeeperId.Bekir,  SiteAction.Clue,   0, 1, true),
            new(KeeperId.Sabri,  SiteAction.Clue,   1, 3, true),
            new(KeeperId.Hanife, SiteAction.Clue,   2, 2, true),
            new(KeeperId.Gulsum, SiteAction.Keeper, 2, 4, true),
            new(KeeperId.Meryem, SiteAction.Supply, 1, 6, true),
            new(KeeperId.Yusuf,  SiteAction.Supply, 0, 10, true),
            new(KeeperId.Hasan,  SiteAction.Supply, 2, 5, true),
            new(KeeperId.Halil,  SiteAction.Arrive, 0, 11, true)
        };

        /// <summary>A place where an answer is written: the site that shows it.</summary>
        public readonly struct Source
        {
            public readonly SourceId Id;
            public readonly SiteAction Site;        // Exhibit (a card), Spot (a panel read in place) or Arrive (no site: marked seen by a rule or by the notebook)
            public readonly int Number;
            public Source(SourceId id, SiteAction site, int number) { Id = id; Site = site; Number = number; }
        }

        /// <summary>
        /// Indexed by <see cref="SourceId"/>. The quotation wall (Spot Quote) hangs on the lower storey of
        /// the map hall, but a visitor who reads it is counted in hall 3 by the route (nearest sample #4867),
        /// so its site is generated with room 3. Station is seen when the visitor arrives; PouchTag and
        /// WaterNote are seen at the Level 2 start and again when the notebook shows the tag or the note.
        /// A question none of whose sources has a site is never closed by a wrong guess (Quest.Answer).
        /// </summary>
        public static readonly Source[] Sources =
        {
            new(SourceId.Redif,       SiteAction.Exhibit, 24),
            new(SourceId.Schools,     SiteAction.Spot,    (int)SpotId.Schools),
            new(SourceId.Quote,       SiteAction.Spot,    (int)SpotId.Quote),
            new(SourceId.Legend,      SiteAction.Exhibit, 3),
            new(SourceId.Station,     SiteAction.Arrive,  0),
            new(SourceId.Calendar,    SiteAction.Exhibit, 25),
            new(SourceId.Taburlar,    SiteAction.Exhibit, 15),
            new(SourceId.PouchTag,    SiteAction.Arrive,  0),
            new(SourceId.WaterNote,   SiteAction.Arrive,  0),
            new(SourceId.KastelPanel, SiteAction.Exhibit, 10),
            new(SourceId.Portraits,   SiteAction.Exhibit, 11),
            new(SourceId.Relief,      SiteAction.Exhibit, 5)
        };

        /// <summary>One question of a keeper's set. The words are StoryScript.Questions with the same index; answer 0 is the right one.</summary>
        public readonly struct Question
        {
            public readonly KeeperId Keeper;
            public readonly SourceId Source;        // seeing it reopens the question after a wrong guess
            public readonly int Other;              // a second SourceId that also reopens it, -1 none
            public readonly bool Base;              // asked on a first play
            public readonly bool NeedsCard;         // pool question drawn only when its source has been seen
            public Question(KeeperId keeper, SourceId source, int other, bool isBase, bool needsCard) { Keeper = keeper; Source = source; Other = other; Base = isBase; NeedsCard = needsCard; }
        }

        /// <summary>0-6 Nuri Hoca (0 is always asked), 7-13 Meryem Abla.</summary>
        public static readonly Question[] Questions =
        {
            new(KeeperId.Nuri,   SourceId.Redif,       None,                      true,  false),
            new(KeeperId.Nuri,   SourceId.Schools,     None,                      true,  false),
            new(KeeperId.Nuri,   SourceId.Quote,       None,                      true,  false),
            new(KeeperId.Nuri,   SourceId.Quote,       None,                      false, false),
            new(KeeperId.Nuri,   SourceId.Legend,      None,                      false, false),
            new(KeeperId.Nuri,   SourceId.Redif,       None,                      false, false),
            new(KeeperId.Nuri,   SourceId.Station,     None,                      false, false),
            new(KeeperId.Meryem, SourceId.Taburlar,    None,                      true,  false),
            new(KeeperId.Meryem, SourceId.PouchTag,    (int)SourceId.KastelPanel, true,  false),
            new(KeeperId.Meryem, SourceId.WaterNote,   (int)SourceId.KastelPanel, true,  false),
            new(KeeperId.Meryem, SourceId.KastelPanel, None,                      false, true),
            new(KeeperId.Meryem, SourceId.Calendar,    None,                      false, true),
            new(KeeperId.Meryem, SourceId.Portraits,   None,                      false, true),
            new(KeeperId.Meryem, SourceId.Relief,      None,                      false, true)
        };

        /// <summary>The box that carries Halil's seal, and the order its three locks take the keys.</summary>
        public const SpotId SealBox = SpotId.BoxSeal;
        /// <summary>
        /// Which bench of <see cref="Benches"/> carries BoxLeft, BoxSeal and BoxRight. was
        /// { 1, 2, 3 }. The fourth alcove's "Askerler" panel names Kılıç Ali and Özdemir Bey, and a fictional box may not
        /// stand beside real names (story script), so BoxRight shares the second alcove's bench with BoxLeft (each 0.32 m
        /// to one side of its middle, <see cref="BoxShift"/>). The seal box stays on the third bench, 9 m from where the
        /// finale starts and never the first one met; the two others are 5.6 m away.
        /// </summary>
        public static readonly int[] BoxBenches = { 1, 2, 1 };
        /// <summary>how far each box stands from its bench's middle, along the bench (metres; + is the bench's right as seen from the room).</summary>
        public static readonly float[] BoxShift = { -.32f, 0f, .32f };
        public static readonly ItemId[] LockOrder = { ItemId.KeyCesme, ItemId.KeyKopru, ItemId.KeyEv };

        /// <summary>The clue each 1920 moment reveals, indexed by moment 1 to 3; moment 4 shows the seal.</summary>
        public static readonly ItemId[] MomentGives = { ItemId.Clue1, ItemId.Clue1, ItemId.Clue2, ItemId.Clue3, ItemId.Seal };
        /// <summary>The key that starts each moment, indexed by moment 1 to 3.</summary>
        public static readonly ItemId[] MomentKey = { ItemId.KeyCesme, ItemId.KeyCesme, ItemId.KeyKopru, ItemId.KeyEv };

        /// <summary>
        /// Unity positions the generator and the moments share. Benches were measured in Room04.glb
        /// (top at -4.49, floor at -4.95); the alcove of the first bench shows a photograph with
        /// real names and takes no prop.
        /// </summary>
        public static readonly Vector3[] Benches =
        {
            new(-5.48f, -4.49f, -66.34f), new(-.18f, -4.49f, -67.42f), new(4.46f, -4.49f, -67.83f), new(9.09f, -4.49f, -67.74f)
        };
    }
}
