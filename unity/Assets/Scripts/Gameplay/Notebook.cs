using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Everything the visitor reads on a panel: title and tour menus, pause, settings, the
    /// notebook, museum cards, the reward that follows each solved step, credits and replays.
    /// </summary>
    public sealed partial class MuseumGame
    {
        private Texture2D ImageFor(int room) => frontispieces != null && room >= 0 && room < frontispieces.Length ? frontispieces[room] : null;
        private static readonly string[] RouteNames = { "Başlangıç", "Köprü", "Çeşme", "Meydan", "Çıkmaz", "Ev" };
        private static readonly string[] ClueNotes =
        { "01  " + StoryScript.Notes[0], "02  " + StoryScript.Notes[1], "03  " + StoryScript.Notes[2] };
        private static readonly (string name, string note, string source, string url)[] Memorials =
        {
            ("Kâmil", "Gaziantep’te 21 Ocak 1920’de yaşamını yitiren Kâmil, şehrin anma kültüründe savunmanın simge isimlerinden biri oldu.",
                "Gaziantep Büyükşehir Belediyesi · Ayıntab Haberleri", "https://www.gaziantep.bel.tr/en/haberler/ayintab-haberleri-ile-antep-savunmasinda-yasananlar-hatirlatilacak"),
            ("Şahin Bey", "Antep savunmasında yer alan Şahin Bey, 28 Mart 1920’de Elmalı Köprüsü’nde yaşamını yitirdi.",
                "Gaziantep Valiliği · Gaziantep Tarihi", "https://www.gaziantep.gov.tr/gaziantep-tarihi"),
            ("Karayılan", "Molla Mehmet adıyla da tanınan Karayılan, Antep savunmasına katıldı. 24 Mayıs 1920’de yaşamını yitirdi.",
                "Gaziantep Büyükşehir Belediyesi · Gaziantep Karayılan’ı Unutmadı", "https://www.gaziantep.bel.tr/tr/haberler/gaziantep-karayilani-unutmadi")
        };
        private static readonly string[] MemorialNames = { Memorials[0].name, Memorials[1].name, Memorials[2].name };

        /// <summary>The station directory: where each stop begins on the route.</summary>
        private static readonly (int index, string title)[] Stops =
        {
            (0, "Tramvay"), (322, "İstasyon"), (2840, "Müze avlusu"), (3530, "Atriyum"), (4140, "Sinevizyon"), (4620, "Harita"),
            (4950, "Arşiv"), (5340, "Giysiler"), (6250, "Kastel"), (7020, "Resimler"), (7430, "Dioramalar"), (8080, "Panorama")
        };
        private static readonly string[] StopTitles = Array.ConvertAll(Stops, stop => stop.title);

        /// <summary>Chapters that can be played again once the diary is complete, and where each one starts.</summary>
        private static readonly (Chapter chapter, int sample)[] Replays =
        {
            (Chapter.Diary, 4140), (Chapter.Voices, 4950), (Chapter.Map, 4620), (Chapter.Water, 6100),
            (Chapter.Telegram, 6560), (Chapter.Supply, 7290), (Chapter.Panorama, 8080)
        };
        private static readonly string[] ReplayTitles = Array.ConvertAll(Replays, entry => StoryScript.ChapterNames[(int)entry.chapter]);

        private static readonly float[] LookSpeeds = { .6f, .8f, 1f, 1.3f, 1.7f };
        private static readonly string[] LookNames = { "Çok yavaş", "Yavaş", "Orta", "Hızlı", "Çok hızlı" };
        private static readonly string[] QualityKeys = { "auto", "low", "medium", "high" };
        private static readonly string[] QualityNames = { "Otomatik", "Düşük", "Orta", "Yüksek" };

        private bool launching;   // a session start is fading out the menu; further taps are ignored

        // ------------------------------------------------------------------ menus

        private void ShowMenu()
        {
            AbandonStory();
            running = false; arrival = false; body.enabled = false; wave = null; launching = false;
            if (tram) tram.SkipArrival();
            ui.Wave(false); ui.ShowHud(false); ui.Hint(null, 0);
            // The title screen has its own sound: the hall tone stays behind and the music comes forward.
            // This also ends the panorama's battle bed if the menu was opened in the middle of a wave.
            MuseumSound.EnterRoom(-1);
            if (replaying) { story = suspendedStory; suspendedStory = null; replaying = false; }
            ui.Fade(0, .3f);
            TitleShot();
            if (MuseumEdition.TourOnly) { ShowTourTitle(); return; }
            bool saved = story != null, finished = saved && story.chapter == Chapter.Complete;
            string text = "Dedenden kalan 1920 tarihli defterin son sayfası kayıp. Müzeyi adım adım gez, yarım kalan yolu tamamla.";
            if (saved)
                text += $"\nKayıt: {StoryScript.ChapterNames[(int)story.chapter]}   ·   Müze kartları {Cards.Count}/{ExhibitLog.Total}";
            if (questOn) QuestMenu(saved, ref text);
            ui.Panel("PANORAMA 25 ARALIK MÜZESİ", "Antep’in Hafızası", text, diary, null, true);
            if (finished)
            {
                ui.WideAction("Tamamlanan defter", () => Begin(false, false, true), 0, true);
                ui.WideAction("Yeni hikâye", ConfirmNewStory, 1);
            }
            else if (saved)
            {
                ui.WideAction("Devam et", () => Launch(() => Begin(false, false, true)), 0, true);
                ui.WideAction("Yeni hikâye", ConfirmNewStory, 1);
            }
            else
            {
                ui.WideAction("Hikâyeye başla", () => Launch(() => Begin(false)), 0, true);
                ui.WideAction("Rehberli müze turu", () => Launch(() => Begin(true, true)), 1);
            }
            if (questOn) QuestMenuActions(saved);
            ui.Action("Müze turu", ShowTourMenu);
            ui.Action("Ayarlar", ShowSettings);
            if (!Application.isMobilePlatform && !Application.isEditor) ui.Action("Oyundan çık", Application.Quit);
        }

        /// <summary>
        /// the title screen of the build that is the museum visit alone.
        /// Both tours start from here; nothing on it names the story or leads to it.
        /// </summary>
        private void ShowTourTitle()
        {
            ui.Panel("PANORAMA 25 ARALIK MÜZESİ", "Antep’in Hafızası",
                "Avludan veya tramvaydan başlayıp kendi hızında gez. Rehberli gezide yürüyüşü istediğin an devralabilirsin.\n" +
                $"Bu sürüm yalnızca müze gezisini içerir.   ·   Müze kartları {Cards.Count}/{ExhibitLog.Total}", TourPicture, null, true);
            ui.WideAction("Serbest gezi", () => Launch(() => Begin(true)), 0, true);
            ui.WideAction("Rehberli gezi", () => Launch(() => Begin(true, true)), 1);
            ui.Action("Tramvaydan başla", () => Launch(() => Begin(true, fromTram: true)));
            ui.Action("Ayarlar", ShowSettings);
            if (!Application.isMobilePlatform && !Application.isEditor) ui.Action("Oyundan çık", Application.Quit);
        }

        /// <summary>The picture beside the title: the grandfather's notebook in the whole game, the panorama hall in the tour edition.</summary>
        private Texture2D TitlePicture => MuseumEdition.TourOnly ? TourPicture : diary;
        private Texture2D TourPicture => ImageFor(7) ? ImageFor(7) : ImageFor(1);

        /// <summary>Leaves the menu through ink, then starts the session.</summary>
        /// <summary>
        /// The title's backdrop: the tram standing at 15 Temmuz station in evening light, seen
        /// from the platform. Any session start releases the camera again (StartSession).
        /// </summary>
        private void TitleShot()
        {
            if (!rooms.ContainsKey(0)) return;
            var eye = new Vector3(-135.40f, .46f, 167.06f);
            var target = new Vector3(-139.47f, .55f, 183.84f);
            MuseumAtmosphere.Apply(0, sun, eyes);
            rig.Cinematic(eye, Quaternion.LookRotation(target - eye, Vector3.up), 50f, 0f);
        }

        private void Launch(Action begin)
        {
            if (launching || busy) return;
            launching = true;
            MuseumSound.Play(Cue.Confirm);
            ui.Fade(1, .45f, () =>
            {
                begin();
                if (busy) return;
                // No session started (a panel opened instead), so the screen must clear again.
                launching = false;
                ui.Fade(0, .3f);
            });
        }

        /// <summary>A new story replaces the saved one, finished or not, so the menu asks first.</summary>
        private void ConfirmNewStory()
        {
            bool finished = story != null && story.chapter == Chapter.Complete;
            ui.Panel("YENİ HİKÂYE", "Yeni bir defter?",
                (finished ? "Tamamlanan defterin" : "Devam eden hikâyenin") + " yerine yeni bir kayıt açılır. Müze kartların sende kalır.", null, ShowMenu);
            ui.Action("Yeni hikâyeye başla", () => Launch(() => { story = null; Begin(false); }), true);
            ui.Action("Vazgeç", ShowMenu);
        }

        private void ShowTourMenu()
        {
            // the guided ride has a speed button and gives the walk back at a touch of the stick; the free
            // tour starts in the courtyard (MuseumGame.TourStart).
            ui.Panel("MÜZE TURU", "Gezini seç",
                "Serbest gezide müze avlusundan veya tramvaydan başlayabilirsin. Rehberli turda hızı seçebilir, yürüyüşü istediğin an devralabilirsin.", ImageFor(1), ShowMenu);
            ui.WideAction("Rehberli tur", () => Launch(() => Begin(true, true)), 0, true);
            ui.WideAction("Avludan başla", () => Launch(() => Begin(true)), 1);
            ui.WideAction("Tramvaydan başla", () => Launch(() => Begin(true, fromTram: true)), 2);
            ui.Action("Ana menü", ShowMenu);
        }

        public void ShowPause()
        {
            if (!running || busy) return;
            InterruptStory();
            string controls = Application.isMobilePlatform
                ? "Sol çubuk: yürü   ·   Çubuğu yukarı it: koş   ·   Koşu işaretinde bırak: sürekli koş   ·   Sağ alan: etrafına bak   ·   İşarete dokun: incele"
                // the pause panel of a computer does not list keys there.
                : MuseumEdition.TourOnly ? ""
                : "W A S D: yürü   ·   Shift: koş   ·   Sağ fare tuşu: bak   ·   E: incele   ·   V: kamera   ·   Tab: defter";
            string status = "Görev  ·  " + Objective();
            if (tour) status += $"   ·   Müze kartları {Cards.Count}/{ExhibitLog.Total}";
            ui.Panel("GEZİ DURAKLATILDI", RoomTitles[currentRoom], controls.Length > 0 ? status + "\n\n" + controls : status, null, ui.Dismiss);
            ui.Action("Devam et", ui.Close, true);
            // On the tram and at the panorama rail there is no walk to recover.
            if (wave == null && !arrival) ui.Action("Güvenli noktaya dön", () => { ui.Close(); AbandonStory(); Restore(); });
            if (questOn && !tour && story != null) QuestPause();
            ui.Action("Ayarlar", ShowSettings);
            if (tour)
            {
                ui.Action("Duraklar", () => ShowStops(true));
                ui.Action(guiding ? "Serbest gez" : "Rehberli gez", () => { ui.Close(); SwitchTour(); });
            }
            // leaving a running wave of the approved story for the menu counts as losing it.
            ui.Action("Ana menü", () => { if (questOn && !tour) LivesLeaveWave(); Save(); ShowMenu(); });
        }

        /// <summary>The station directory. Closing it returns to wherever it was opened from: the pause panel or the tour itself.</summary>
        private void ShowStops(bool fromPause)
        {
            ui.Panel("MÜZE REHBERİ", "Bir durak seç", "Vardığın duraktan sonra yürümeyi kendin devralabilirsin.", null,
                fromPause ? (Action)ShowPause : ui.Dismiss);
            ui.Directory(StopTitles, stop => { AbandonStory(); Jump(Stops[stop].index); });
        }

        // ------------------------------------------------------------------ settings

        private void ShowSettings()
        {
            void Back() { if (running) ShowPause(); else ShowMenu(); }
            steerAssist = PlayerPrefs.GetInt(AssistSetting, 1) != 0;
            ui.Panel("AYARLAR", "Ses, hareket ve görüntü",
                $"Görüntü kalitesi bir sonraki açılışta uygulanır. Şu an: {TierName(MuseumQuality.Current)}.", null, Back);
            var tiles = new List<StoryViews.Setting>
            {
                new StoryViews.Setting("Ses", () => AudioListener.volume > 0 ? "Açık" : "Kapalı", ToggleSound),
                new StoryViews.Setting("Hareket", () => PlayerPrefs.GetInt("antep-reduce-motion", 0) == 0 ? "Tam" : "Azaltılmış", ToggleMotion),
                new StoryViews.Setting("Bakış hızı", () => LookNames[LookStep()], () => SetLook((LookStep() + 1) % LookSpeeds.Length)),
                new StoryViews.Setting("Dikey bakış", () => PlayerPrefs.GetInt("antep-invert", 0) == 0 ? "Normal" : "Ters", ToggleInvert),
                new StoryViews.Setting("Tek parmakla dönüş", () => steerAssist ? "Açık" : "Kapalı", ToggleAssist),
                new StoryViews.Setting("Görüntü kalitesi", () => QualityNames[QualityStep()], () => SetQuality((QualityStep() + 1) % QualityKeys.Length))
            };
            // nobody speaks in a tour and there is no story to choose, so both tiles stay out there.
            if (MuseumVoice.Available && !MuseumEdition.TourOnly) tiles.Insert(1, new StoryViews.Setting("Seslendirme", () => MuseumVoice.Enabled ? "Açık" : "Kapalı", MuseumVoice.Toggle));
            // Development builds only: which story the next launch plays. This is how a phone build plays the approved story before Quest.Default is turned on.
            if (Debug.isDebugBuild && !MuseumEdition.TourOnly)
                tiles.Add(new StoryViews.Setting("Hikâye (sonraki açılış)", () => PlayerPrefs.GetInt(QuestSetting, Quest.Default ? 1 : 0) != 0 ? "Posta Halil" : "Eski", ToggleQuest));
            StoryViews.Settings(ui.Stage(StoryViews.SettingsHeight(tiles.Count)), tiles.ToArray());
            ui.Control("Geri", Back, 0, true);
            ui.Control("Kaynaklar", () => ShowSources(ShowSettings), 1);
        }

        private static void ToggleSound()
        {
            bool mute = AudioListener.volume > 0;
            AudioListener.volume = mute ? 0 : 1;
            PlayerPrefs.SetInt("antep-muted", mute ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void ToggleMotion()
        {
            calm = PlayerPrefs.GetInt("antep-reduce-motion", 0) == 0;
            PlayerPrefs.SetInt("antep-reduce-motion", calm ? 1 : 0);
            PlayerPrefs.Save();
            foreach (var breeze in FindObjectsByType<CourtyardBreeze>(FindObjectsSortMode.None)) breeze.SetReducedMotion(calm);
        }

        private static void ToggleQuest()
        {
            PlayerPrefs.SetInt(QuestSetting, PlayerPrefs.GetInt(QuestSetting, Quest.Default ? 1 : 0) != 0 ? 0 : 1);
            PlayerPrefs.Save();
        }

        private static void ToggleInvert()
        {
            PlayerPrefs.SetInt("antep-invert", PlayerPrefs.GetInt("antep-invert", 0) == 0 ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>Whether a sideways push on the stick also brings the view round while the look thumb rests.</summary>
        private void ToggleAssist()
        {
            steerAssist = !steerAssist;
            PlayerPrefs.SetInt(AssistSetting, steerAssist ? 1 : 0);
            PlayerPrefs.Save();
        }

        /// <summary>The look-speed step closest to the stored multiplier.</summary>
        private static int LookStep()
        {
            float stored = PlayerPrefs.GetFloat("antep-look", 1f);
            int nearest = 0;
            for (int i = 1; i < LookSpeeds.Length; i++)
                if (Mathf.Abs(LookSpeeds[i] - stored) < Mathf.Abs(LookSpeeds[nearest] - stored)) nearest = i;
            return nearest;
        }

        private static void SetLook(int step)
        {
            PlayerPrefs.SetFloat("antep-look", LookSpeeds[step]);
            PlayerPrefs.Save();
        }

        private static int QualityStep() => Mathf.Max(0, Array.IndexOf(QualityKeys, PlayerPrefs.GetString("antep-quality", "auto")));

        private static void SetQuality(int step)
        {
            PlayerPrefs.SetString("antep-quality", QualityKeys[step]);
            PlayerPrefs.Save();
        }

        private static string TierName(MuseumQuality.Tier tier) =>
            tier == MuseumQuality.Tier.Low ? "düşük" : tier == MuseumQuality.Tier.Medium ? "orta" : "yüksek";

        private void ShowSources(Action back)
        {
            if (MuseumEdition.TourOnly)
            {
                // the same credits without the lines about the notebook, the family and the puzzles.
                ui.Panel("KAYNAKLAR VE EMEĞİ GEÇENLER", "Müzeyi okumak",
                    "Müze görünümü: Panorama 25 Aralık Müzesi alan fotoğraflarından yeniden kuruldu. " +
                    "Arazi: OpenStreetMap katkıcıları, ODbL. Hareketler: Quaternius, Universal Animation Library, CC0.", null, back);
                ui.Action("Geri", back, true);
                return;
            }
            ui.Panel("KAYNAKLAR VE EMEĞİ GEÇENLER", "Müzeyi okumak",
                "Müze görünümü: Panorama 25 Aralık Müzesi alan fotoğraflarından yeniden kuruldu. " +
                "Arazi: OpenStreetMap katkıcıları, ODbL. Hareketler: Quaternius, Universal Animation Library, CC0. " +
                "Defter görseli temsilîdir ve yapay zekâ ile üretilmiştir.\n\n" +
                "Defter, aile ve tanıklar bu oyun için yazıldı; bulmacalar birer oyun düzeneğidir. " +
                "Son sözdeki tarihler ve anma kartları, kartlarda adı geçen kaynaklara dayanır.", null, back);
            ui.Action("Geri", back, true);
        }

        // ------------------------------------------------------------------ notebook and objective

        public void ShowNotebook()
        {
            if (!running || busy || wave != null || arrival || momentActive) return;
            if (tour) { ShowStops(false); return; }
            if (questOn) { QuestNotebook(); return; }
            MuseumSound.Play(Cue.Page);
            string progress = story.chapter == Chapter.Voices ? $"   ·   {BitCount(story.clues)}/3"
                : story.chapter == Chapter.Supply ? $"   ·   {BitCount(story.supply)}/3"
                : story.chapter == Chapter.Panorama ? $"   ·   Dalga {story.wave}/3" : "";
            ui.Panel("ZİYARETÇİNİN DEFTERİ", "Aile defteri", "Görev  ·  " + Objective() + progress, null, ui.Dismiss);
            var code = Journey.Code;
            StoryViews.Notebook(ui.Stage(168), story.clues, ClueNotes,
                (int)story.chapter >= (int)Chapter.Water ? $"{code[0]}     {code[1]}     ·     ·" : null,
                (int)story.chapter >= (int)Chapter.Telegram ? $"·     ·     {code[2]}     {code[3]}" : null,
                "Henüz bulunmadı", Cards);
            ui.Control("Göreve dön", ui.Close, 0, true);
        }

        private string Objective()
        {
            if (questOn && !tour && story != null && story.chapter != Chapter.Arrival)
            {
                string text = null;
                QuestObjective(ref text);
                if (text != null) return text;
            }
            return LegacyObjective();
        }

        private string LegacyObjective() => tour ? (guiding ? "Rehberli müze turu" : "Salonları gez, müze kartlarını topla") : story.chapter switch
        {
            Chapter.Arrival => arrival || opening ? "Tramvay 15 Temmuz durağına yaklaşıyor"
                : currentRoom == 0 && stable < PlatformEnd ? "Peron boyunca çıkışa yürü"
                : currentRoom == 0 && stable < 2450 ? "Müzeye doğru ilerle" : "Sağdaki merdivenlerden müzeye gir",
            Chapter.Diary => "Sinevizyon salonunda dedenin defterini bul",
            Chapter.Voices => "Arşivde üç tanığı dinle",
            Chapter.Map => "Harita salonunda yolu yeniden kur",
            Chapter.Water => "Kastel geçidinde suyu yönlendir",
            Chapter.Telegram => "Yazışma galerisinde telgrafı çöz",
            Chapter.Supply => "Dioramalarda üç hazırlığı tamamla",
            Chapter.Panorama => "Panoramada mahallelere yardım ulaştır",
            Chapter.Farewell => "Panoramada defterin son sayfasını aç",
            _ => "Defter tamamlandı  ·  sergileri dilediğin gibi gez"
        };

        private static int BitCount(int v) => (v & 1) + (v >> 1 & 1) + (v >> 2 & 1);

        /// <summary>Objective line and its progress pips (witnesses, preparations, waves).</summary>
        private void RefreshObjective()
        {
            if (story == null && !tour) return;
            ui.Objective(Objective());
            if (tour || story == null) { ui.ObjectiveProgress(0, 0); return; }
            if (questOn)
            {
                int done = 0, total = 0;
                QuestRefresh(ref done, ref total);
                ui.ObjectiveProgress(done, total);
                return;
            }
            switch (story.chapter)
            {
                case Chapter.Voices: ui.ObjectiveProgress(BitCount(story.clues), 3); break;
                case Chapter.Supply: ui.ObjectiveProgress(BitCount(story.supply), 3); break;
                case Chapter.Panorama: ui.ObjectiveProgress(story.wave - 1, 3); break;
                default: ui.ObjectiveProgress(0, 0); break;
            }
        }

        // ------------------------------------------------------------------ sites

        private ExhibitLog Cards => exhibits ??= new ExhibitLog();

        /// <summary>The visitor chose a marked point. People are met as scenes; exhibits open as a docked card.</summary>
        private void OpenSite(MuseumSite site)
        {
            if (momentActive || !site) return;
            result = ""; mistakes = 0;
            if (questOn && !tour && story != null && site.action != SiteAction.Exhibit) { QuestOpenSite(site); return; }
            switch (site.action)
            {
                case SiteAction.Keeper:
                case SiteAction.Spot:
                    // Sites of the approved story; the old story has nothing to open there.
                    break;
                case SiteAction.Diary:
                    StartMoment(DiaryScene());
                    break;
                case SiteAction.Clue:
                    StartMoment(WitnessScene(site));
                    break;
                case SiteAction.Map:
                    MuseumSound.Play(Cue.Open);
                    path.Clear(); ShowMap();
                    break;
                case SiteAction.Water:
                    MuseumSound.Play(Cue.Open);
                    Array.Clear(valves, 0, valves.Length); ShowWater();
                    break;
                case SiteAction.Telegram:
                    MuseumSound.Play(Cue.Open);
                    telegram.Clear(); ShowTelegram();
                    break;
                case SiteAction.Supply:
                    // The helper explains the task once; coming back to an unfinished board opens it directly.
                    if ((helpersMet & 1 << site.number) != 0) OpenSupply(site, site.number);
                    else StartMoment(HelperScene(site));
                    break;
                case SiteAction.Panorama:
                    if (story.chapter == Chapter.Farewell) ShowFarewell();
                    else { MuseumSound.Play(Cue.Open); ShowWaveReady(); }
                    break;
                default:
                    ShowExhibit(site);
                    break;
            }
        }

        private void ShowExhibit(MuseumSite site)
        {
            // Unattended playback opens cards too; it must not fill the device's collection.
            bool first = Cards.Mark(site.number, !demo);
            MuseumSound.Play(first ? Cue.Pickup : Cue.Open);
            string title = site.title, body = site.summary + "\n\nKaynak: Panorama 25 Aralık Müzesi  ·  sergi modeli.";
            if (questOn) QuestCard(site, ref title, ref body);
            ui.Card($"MÜZE KARTI  ·  {site.number + 1:00}", title, body,
                site.image ? site.image : ImageFor(site.room), ui.Dismiss);
            if (questOn && !tour && story != null) QuestCardOpened(site, first);
            if (!first) return;
            MuseumSound.Haptic(0);
            bool all = Cards.Count >= ExhibitLog.Total;
            if (all) MuseumSound.Play(Cue.Solve);
            ui.Hint(all ? "Bütün müze kartları toplandı." : $"Müze kartları  {Cards.Count}/{ExhibitLog.Total}", 3.5f);
        }

        /// <summary>
        /// Every solved step ends here: the board closes, progress is saved, and the player is
        /// told plainly what was earned. If the step opened a new chapter, its card follows once
        /// this reward has had a moment on screen.
        /// </summary>
        private void Complete(string title, string detail)
        {
            ui.Close();
            Save();
            MuseumSound.Play(Cue.Solve);
            MuseumSound.Haptic(1);
            RefreshObjective();
            Banner(title, detail);
            if (story != null && story.chapter != shownChapter) cardDue = Time.unscaledTime + 2.4f;
            guidanceDue = 0;
            scan = 0;
        }

        // ------------------------------------------------------------------ ending, credits, replays

        private void ShowFarewell()
        {
            if (momentActive || story == null || story.chapter != Chapter.Farewell) return;
            // In the approved story Farewell is also the second in which the third wave has just been won:
            // the chronology belongs to a found notebook only.
            if (questOn && !Quest.Done(story, StepId.Notebook)) return;
            ui.Dismiss();
            StartMoment(EndingScene());
        }

        private void ShowCredits()
        {
            string body = "Üç tanık dinlendi, yol kuruldu, yardım dört mahalleye ulaştı. " +
                $"Müze kartları {Cards.Count}/{ExhibitLog.Total}.\n" +
                "Panorama 25 Aralık Müzesi’nden esinlenen bir bitirme projesi.";
            if (questOn) QuestCredits(ref body);
            ui.Panel("25 ARALIK  ·  DEFTER TAMAMLANDI", "Hatırlamak, yeniden bakmaktır", body, ImageFor(7), null, true);
            ui.WideAction("Müzeyi serbest gez", () => Launch(() => Begin(true)), 0, true);
            ui.WideAction("Bölümleri yeniden oyna", ShowChapters, 1);
            ui.Action("Anma kartları", ShowMemorials);
            ui.Action("Kaynaklar", () => ShowSources(ShowCredits));
            ui.Action("Ana menü", ShowMenu);
        }

        private void ShowMemorials()
        {
            ui.Panel("MÜZENİN HAFIZASI", "Anma kartları", "Antep savunmasının üç tarihî ismi. Her kartın kaynağı kendi üzerinde yazar.", null, ShowCredits);
            ui.SetChoices(MemorialNames, ShowMemorial);
        }

        private void ShowMemorial(int number)
        {
            var card = Memorials[number];
            ui.Panel($"ANMA KARTI  /  {number + 1:00}", card.name, card.note + $"\n\nKaynak  ·  {card.source}", null, ShowMemorials);
            ui.Action("Kaynağı aç", () => Application.OpenURL(card.url));
            ui.Action("Kartlara dön", ShowMemorials, true);
        }

        private void ShowChapters()
        {
            if (questOn) { QuestLevels(); return; }
            ui.Panel("TAMAMLANAN DEFTER", "Bir bölümü yeniden oyna", "Asıl kayıt değişmez; bu ayrı bir gezidir.", null, ShowCredits);
            ui.SetChoices(ReplayTitles, Replay);
        }

        /// <summary>Starts a chapter again on a scratch copy of the story; the real save is put back at the menu.</summary>
        private void Replay(int choice)
        {
            if (busy) return;
            var entry = Replays[choice];
            Launch(() =>
            {
                if (!replaying) suspendedStory = story;
                replaying = true;
                story = Journey.New();
                story.chapter = entry.chapter;
                if ((int)entry.chapter >= (int)Chapter.Map) story.clues = 7;
                if ((int)entry.chapter >= (int)Chapter.Supply) story.supplies = 40;   // what the sent telegram grants
                if (entry.chapter == Chapter.Panorama) { story.supply = 7; story.supplies = 115; story.waveReserve = 115; }
                tour = false; guiding = false; wave = null;
                StartCoroutine(StartSession(entry.sample));
            });
        }
    }
}
