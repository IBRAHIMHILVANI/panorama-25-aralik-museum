using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// The story's four puzzle boards and the panorama aid game: what a tap means, what the
    /// player is told, and when a step counts as solved. The boards themselves (Puzzles folder)
    /// only draw; the rules stay in <see cref="Journey"/> and <see cref="PanoramaGame"/>.
    /// </summary>
    public sealed partial class MuseumGame
    {
        // Board state. Unattended playback may set these and call the Show method to display them.
        private readonly List<int> path = new();
        private readonly List<int> telegram = new();
        private readonly List<int> delivery = new();
        private readonly bool[] valves = new bool[3];
        private int mistakes;
        private string result = "";

        // A board left half done comes back as it was for the rest of the session: sites are
        // opened with cleared state, so progress is remembered here per story.
        private Journey keptFor;
        private readonly List<int> keptPath = new(), keptTelegram = new();
        private readonly List<int>[] keptDelivery = { new(), new(), new() };
        private readonly int[] keptMistakes = new int[3];
        // A task that took help earns the smallest bonus; that is not shown to the player as mistakes.
        private readonly bool[] keptHelp = new bool[3];
        private readonly bool[] keptValves = new bool[3];
        private int mapHints, waterHints, telegramHints, mapMisses;

        private MapBoard mapBoard;
        private WaterBoard waterBoard;
        private TelegramBoard telegramBoard;
        private SupplyBoard supplyBoard;
        private CityBoard cityBoard;
        private int supplyTask;
        private Action boardReward;

        private string waveNews = "";

        private static readonly System.Globalization.CultureInfo Turkish = new("tr-TR");
        private static readonly string[] ValveNames = { "Giriş", "Yan kol", "Tahliye" };
        private static readonly string[] NoteNames = { "Birinci", "İkinci", "Üçüncü" };
        private static readonly string[] WaveBriefs =
        {
            "Dalga 1/3  ·  İlk tehlike kuzeyden geliyor. Darbe inmeden karar ver.",
            "Dalga 2/3  ·  Tehlike iki yönden birden geliyor. Stoku dikkatli böl.",
            "Dalga 3/3  ·  Son dalga üç yönden, kısa aralıklarla geliyor."
        };
        private static readonly string[] WaveOpeners =
        {
            "Uyarı gelen mahalleye dön; vurulmadan önce Sığınak hazırla.",
            "İki uyarı birden gelebilir: önce süresi azalan mahalleye bak.",
            "Süre kısa. Sığınağa yetişemezsen Yardım yolla."
        };
        private static readonly string[] Refusals =
        {
            "",
            "",
            "Bu mahalleye yaklaşan bir tehdit yok.",
            "Bu mahallede sığınak zaten hazır.",
            "Sığınağa yetişecek süre kalmadı: Yardım yolla.",
            "Tehdit altındaki mahallede onarım yapılamaz.",
            "Bu mahalle zaten tam güçte.",
            "Stok bu komuta yetmiyor."
        };
        private static readonly string[] Sightings = Lines("{0} mahallesine tehlike yaklaşıyor.");
        private static readonly string[] Absorbed = Lines("{0} sığınakta: darbe hafif atlatıldı.");
        private static readonly string[] Breached = Lines("{0} mahallesi vuruldu. Tehlike geçince onar.");
        // Colours for a highlighted first line inside the briefing's rich text.
        private static readonly string DangerInk = ColorUtility.ToHtmlStringRGB(MuseumKit.Danger);
        private static readonly string BrassInk = ColorUtility.ToHtmlStringRGB(MuseumKit.Brass);

        private static string[] Lines(string pattern)
        {
            var lines = new string[PanoramaGame.Names.Length];
            for (int i = 0; i < lines.Length; i++) lines[i] = string.Format(pattern, PanoramaGame.Names[i]);
            return lines;
        }

        // ------------------------------------------------------------------ shared board plumbing

        /// <summary>
        /// Height to ask the panel for. The page is as tall as the safe area allows; what is left
        /// under its heading, one line of instruction and one row of buttons goes to the board.
        /// </summary>
        private float BoardHeight => Mathf.Clamp(Mathf.Min(ui.Root.rect.height - 28f, 500f) - 262f, 170f, 226f);

        /// <summary>
        /// Runs before any board opens: settles a reward still waiting from a board that was replaced
        /// before its beat ended, and forgets half-done boards when another story is being played.
        /// </summary>
        private void Recall()
        {
            ClaimReward();
            if (ReferenceEquals(keptFor, story)) return;
            keptFor = story;
            keptPath.Clear(); keptTelegram.Clear();
            for (int i = 0; i < 3; i++) { keptDelivery[i].Clear(); keptMistakes[i] = 0; keptHelp[i] = false; keptValves[i] = false; }
            mapHints = waterHints = telegramHints = mapMisses = 0;
        }

        private static void Keep(List<int> kept, List<int> live) { kept.Clear(); kept.AddRange(live); }

        private static bool Live(BoardMotion clock) => clock;

        /// <summary>
        /// A board was solved: it celebrates for a beat, then the step is completed. Closing the
        /// panel during the beat completes it at once, so the reward can never be lost.
        /// </summary>
        private void Reward(BoardMotion clock, float beat, string title, string detail)
        {
            MuseumSound.Play(Cue.Confirm);
            MuseumSound.Haptic(2);
            boardReward = () => { Complete(title, detail); if (questOn) QuestRewarded(); };
            clock.After(beat, ClaimReward);
        }

        private void ClaimReward()
        {
            var reward = boardReward;
            boardReward = null;
            reward?.Invoke();
        }

        /// <summary>Close callback of every board panel.</summary>
        private void CloseBoard() => ClaimReward();

        private static void Deny()
        {
            MuseumSound.Play(Cue.Deny);
            MuseumSound.Haptic(1);
        }

        // ------------------------------------------------------------------ map

        private void ShowMap()
        {
            Recall();
            if (path.Count == 0) path.AddRange(keptPath);
            // The route always leaves from the starting point.
            if (path.Count == 0 || path[0] != 0) { path.Remove(0); path.Insert(0, 0); }
            Keep(keptPath, path);
            string kicker = "I  /  HARİTA SALONU", title = "Mahallelerin izi", brief = "Tanık notlarına göre durakları sırayla işaretle; yolu eve ulaştır.";
            if (questOn) QuestBoardText(StoryBoard.Map, 0, ref kicker, ref title, ref brief);
            ui.Panel(kicker, title, brief, null, CloseBoard);
            var witness = new string[3];
            for (int i = 0; i < 3; i++) witness[i] = story != null && (story.clues & 1 << i) != 0 ? ClueNotes[i] : null;
            if (questOn) QuestMapNotes(witness);
            mapBoard = new MapBoard(ui.Stage(BoardHeight), RouteNames, witness, TapStop);
            // A route already on the board is pencilled in again from the start.
            mapBoard.Show(path, 0);
            mapBoard.Say(string.IsNullOrEmpty(result) ? "Bir durağa dokun: yol sokakları izleyerek çizilir." : result, MuseumKit.Pale);
            ui.Control("Doğrula", CheckRoute, 0, true);
            ui.Control("Geri al", UndoStop, 1);
            ui.Control("İpucu", HintRoute, 2);
        }

        private void TellMap(string text, Color tone)
        {
            result = text;
            mapBoard.Say(text, tone);
        }

        private void TapStop(int stop)
        {
            if (boardReward != null) return;
            int last = path[path.Count - 1];
            if (stop == last) { TellMap(path.Count > 1 ? "Buradasın. Vazgeçmek için “Geri al”a dokun." : "Yol buradan başlıyor.", MuseumKit.Pale); return; }
            if (path.Contains(stop))
            {
                Deny(); mapBoard.ShakeStop(stop);
                TellMap("Bu duraktan zaten geçtin.", MuseumKit.Danger);
                return;
            }
            if (!MapBoard.Joined(last, stop))
            {
                Deny(); mapBoard.ShakeStop(stop);
                TellMap(last == 4 ? "Çıkmaz sokaktasın: buradan ileri yol yok. Geri al." : $"{RouteNames[last]} ile {RouteNames[stop]} arasında sokak yok.", MuseumKit.Danger);
                return;
            }
            path.Add(stop);
            Keep(keptPath, path);
            mapBoard.Show(path, path.Count - 2);
            TellMap(stop == 5 ? "Eve ulaştın. Yolu notlarla karşılaştır, sonra doğrula." : stop == 4 ? "Çıkmaz sokak: burası bir yere çıkmıyor." : $"{path.Count}. durak: {RouteNames[stop]}.",
                MuseumKit.Pale);
        }

        private void UndoStop()
        {
            if (boardReward != null) return;
            if (path.Count <= 1) { TellMap("Başlangıç noktasındasın.", MuseumKit.Pale); return; }
            path.RemoveAt(path.Count - 1);
            Keep(keptPath, path);
            mapBoard.Show(path, path.Count - 1);
            TellMap("Son durak geri alındı.", MuseumKit.Pale);
        }

        private void CheckRoute()
        {
            if (boardReward != null) return;
            if (path[path.Count - 1] != 5)
            {
                Deny(); mapBoard.ShakeSheet();
                TellMap("Yol henüz eve ulaşmadı.", MuseumKit.Danger);
                return;
            }
            if (questOn ? Journey.MapSolves(path.ToArray()) && QuestSolved(StoryBoard.Map, 0) : story.SolveMap(path.ToArray()))
            {
                keptPath.Clear();
                mapBoard.Celebrate();
                string said = "Üç not da bu yolu anlatıyor.", won = "Yol bulundu", gain = "Birinci telgraf şeridi defterine eklendi.";
                if (questOn) QuestReward(StoryBoard.Map, 0, ref said, ref won, ref gain);
                TellMap(said, MuseumKit.Success);
                Reward(mapBoard.Motion, .9f, won, gain);
                return;
            }
            int fault = Journey.MapFault(path);
            if (fault < 0) { TellMap("Yol notlara uyuyor.", MuseumKit.Success); return; }
            // The note the route contradicts is pointed out; the route itself is never given away here.
            mapMisses++;
            Deny(); mapBoard.ShakeSheet();
            mapBoard.FlagNote(fault, true);
            // The approved story's notes are the grandfather's route (StoryScript.MapMismatch); the old story keeps its witnesses.
            string mismatch = questOn ? string.Format(StoryScript.MapMismatch, NoteNames[fault]) : $"Yol tanıkların anlattığına uymuyor. {NoteNames[fault]} notu yeniden oku.";
            TellMap(mismatch + (mapMisses >= 3 ? " Takılırsan İpucu’na dokun." : ""), MuseumKit.Danger);
        }

        /// <summary>Three steps of help: which note to read, where the route stands, then one stop drawn for the player.</summary>
        private void HintRoute()
        {
            if (boardReward != null) return;
            var answer = Journey.MapSolution;
            int sound = 1;
            while (sound < path.Count && sound < answer.Length && path[sound] == answer[sound]) sound++;
            bool astray = sound < path.Count;
            if (sound >= answer.Length)
            {
                // Every stop of the way is already on the sheet; anything drawn past it is surplus.
                if (astray) { path.RemoveRange(sound, path.Count - sound); Keep(keptPath, path); mapBoard.Show(path, path.Count - 1); }
                TellMap("Yol tamam görünüyor: Doğrula’ya dokun.", MuseumKit.Pale);
                return;
            }
            int next = answer[sound];
            mapHints++;
            if (mapHints == 1)
            {
                int note = next == 3 ? 1 : next == 5 ? 2 : 0;
                mapBoard.FlagNote(note, false);
                TellMap($"İpucu 1/3  ·  Sıradaki adım için {NoteNames[note].ToLower(Turkish)} nota bak.", MuseumKit.Brass);
            }
            else if (mapHints == 2)
            {
                if (astray)
                {
                    mapBoard.Ring(path[sound], MuseumKit.Danger);
                    TellMap("İpucu 2/3  ·  Yol işaretli durakta notlardan ayrılıyor. Oraya kadar geri al.", MuseumKit.Brass);
                }
                else
                {
                    mapBoard.Ring(next, MuseumKit.Brass);
                    TellMap("İpucu 2/3  ·  Parlayan durak sıradaki adım.", MuseumKit.Brass);
                }
            }
            else
            {
                if (astray) path.RemoveRange(sound, path.Count - sound);
                path.Add(next);
                Keep(keptPath, path);
                mapBoard.Show(path, path.Count - 2);
                TellMap("İpucu 3/3  ·  Bir adım senin için çizildi.", MuseumKit.Brass);
            }
        }

        // ------------------------------------------------------------------ water

        private void ShowWater()
        {
            Recall();
            if (!valves[0] && !valves[1] && !valves[2]) Array.Copy(keptValves, valves, 3);
            string kicker = "I  /  KASTEL", title = "Suyun izi", brief = "Vanalara dokun; suyu geçide tam güçle ulaştır.";
            if (questOn) QuestBoardText(StoryBoard.Water, 0, ref kicker, ref title, ref brief);
            ui.Panel(kicker, title, brief, null, CloseBoard);
            waterBoard = new WaterBoard(ui.Stage(BoardHeight), ValveNames, TurnValve) { Filled = WaterArrived };
            waterBoard.Set(valves);
            TellWater();
            ui.Control("İpucu", HintWater, 0);
        }

        private void TurnValve(int valve)
        {
            if (boardReward != null) return;
            valves[valve] = !valves[valve];
            Array.Copy(valves, keptValves, 3);
            waterBoard.Set(valves);
            waterBoard.Turned(valve);
            TellWater();
        }

        /// <summary>Says what the picture shows, never which valve to turn.</summary>
        private void TellWater()
        {
            // In the approved story the water reaches a lock (StoryScript.WaterSays), in the old one a passage.
            var says = questOn ? StoryScript.WaterSays : null;
            result = !valves[0] ? "Giriş kapalı: kanala su girmiyor."
                : valves[1] && !valves[2] ? says?[0] ?? "Su yan koldan bostana kaçıyor; geçit kuru."
                : !valves[1] && !valves[2] ? says?[1] ?? "Su tahliye vanasında birikiyor; geçit kuru."
                : valves[1] ? says?[2] ?? "Su ikiye bölünüyor: geçide ulaşan akış zayıf."
                : says?[3] ?? "Bütün su geçide akıyor…";
            waterBoard.Say(result, waterBoard.Flow == 2 ? MuseumKit.Success : MuseumKit.Pale);
        }

        private void WaterArrived()
        {
            if (boardReward != null || story == null) return;
            if (questOn ? !(Journey.WaterOpens(valves) && QuestSolved(StoryBoard.Water, 0)) : !story.SolveWater(valves)) return;
            Array.Clear(keptValves, 0, 3);
            string won = "Geçit açıldı", gain = "İkinci telgraf şeridi defterine eklendi.";
            result = "Su işarete ulaştı: geçit açılıyor.";
            if (questOn) QuestReward(StoryBoard.Water, 0, ref result, ref won, ref gain);
            waterBoard.Say(result, MuseumKit.Success);
            Reward(waterBoard.Motion, .9f, won, gain);
        }

        private void HintWater()
        {
            if (boardReward != null) return;
            int wrong = -1;
            for (int i = 0; i < 3 && wrong < 0; i++) if (valves[i] != Journey.Valves[i]) wrong = i;
            if (wrong < 0)
            {
                result = "Vanalar yerinde: suyun geçide ulaşmasını bekle.";
                waterBoard.Say(result, MuseumKit.Success);
                return;
            }
            waterHints++;
            if (waterHints == 1)
            {
                result = "İpucu 1/3  ·  Suyu kaynaktan geçide kadar izle: nerede eksiliyor ya da duruyor?";
                waterBoard.Say(result, MuseumKit.Brass);
            }
            else if (waterHints == 2)
            {
                waterBoard.Ring(wrong);
                result = "İpucu 2/3  ·  İşaretli vana yanlış konumda.";
                waterBoard.Say(result, MuseumKit.Brass);
            }
            else
            {
                TurnValve(wrong);
                // While more remains to be done the player is told what the hint did; a finished setting speaks for itself.
                if (Journey.WaterOpens(valves)) return;
                result = $"İpucu 3/3  ·  {ValveNames[wrong]} vanası senin için çevrildi.";
                waterBoard.Say(result, MuseumKit.Brass);
            }
        }

        // ------------------------------------------------------------------ telegram

        private void ShowTelegram()
        {
            Recall();
            if (telegram.Count == 0) telegram.AddRange(keptTelegram);
            while (telegram.Count < 4) telegram.Add(0);
            string kicker = "I  /  YAZIŞMA GALERİSİ", title = "İki telgraf şeridi", brief = "İki şeridi birleştir, çarkları çevir ve telgrafı gönder.";
            if (questOn) QuestBoardText(StoryBoard.Telegram, 0, ref kicker, ref title, ref brief);
            ui.Panel(kicker, title, brief, null, CloseBoard);
            int strips = story == null || (int)story.chapter >= (int)Chapter.Telegram ? 2 : (int)story.chapter >= (int)Chapter.Water ? 1 : 0;
            // The approved story holds the strips as items instead of reading them off the chapter number.
            if (questOn && story != null) strips = (Quest.Has(story, ItemId.Strip1) ? 1 : 0) + (Quest.Has(story, ItemId.Strip2) ? 1 : 0);
            telegramBoard = new TelegramBoard(ui.Stage(BoardHeight), Journey.Code, strips, TurnWheel, SendTelegram);
            telegramBoard.Show(telegram);
            telegramBoard.Settle(telegram);
            telegramBoard.Say(string.IsNullOrEmpty(result) ? "Her çarkın üstündeki ve altındaki tuş rakamı değiştirir." : result, MuseumKit.Pale);
            ui.Control("İpucu", HintTelegram, 0);
            ui.Control("Sıfırla", ClearWheels, 1);
        }

        private void TellTelegram(string text, Color tone)
        {
            result = text;
            telegramBoard.Say(text, tone);
        }

        private void TurnWheel(int wheel, int direction)
        {
            if (boardReward != null) return;
            int value = telegram[wheel];
            telegram[wheel] = direction > 0 ? (value >= 9 ? 1 : value + 1) : (value <= 1 ? 9 : value - 1);
            Keep(keptTelegram, telegram);
            telegramBoard.Show(telegram, wheel, direction);
            TellTelegram("", MuseumKit.Pale);
        }

        private void ClearWheels()
        {
            if (boardReward != null) return;
            for (int i = 0; i < 4; i++) telegram[i] = 0;
            keptTelegram.Clear();
            telegramBoard.Show(telegram);
            TellTelegram("Çarklar boşaltıldı.", MuseumKit.Pale);
        }

        private void SendTelegram()
        {
            if (boardReward != null) return;
            if (telegram.Contains(0))
            {
                Deny(); telegramBoard.Refuse();
                TellTelegram("Dört çarkı da bir rakama getir.", MuseumKit.Danger);
                return;
            }
            if (questOn ? Journey.CodeOpens(telegram.ToArray()) && QuestSolved(StoryBoard.Telegram, 0) : story.Send(telegram.ToArray()))
            {
                keptTelegram.Clear();
                telegramBoard.Accept();
                string said = "Hat açıldı: mesaj yola çıktı.", won = "Telgraf gönderildi", gain = "Mesaj yerine ulaştı.";
                if (questOn) QuestReward(StoryBoard.Telegram, 0, ref said, ref won, ref gain);
                TellTelegram(said, MuseumKit.Success);
                Reward(telegramBoard.Motion, .9f, won, gain);
                return;
            }
            Deny(); telegramBoard.Refuse();
            TellTelegram("Hat cevap vermedi. Şeritleri yan yana koy, haneleri yeniden karşılaştır.", MuseumKit.Danger);
        }

        private void HintTelegram()
        {
            if (boardReward != null) return;
            int wrong = -1;
            for (int i = 0; i < 4 && wrong < 0; i++) if (telegram[i] != Journey.Code[i]) wrong = i;
            if (wrong < 0) { TellTelegram("Çarklar şeritlerle uyuşuyor: Gönder’e bas.", MuseumKit.Pale); return; }
            telegramHints++;
            if (telegramHints == 1)
                TellTelegram("İpucu 1/3  ·  Birinci şerit ilk iki haneyi, ikinci şerit son iki haneyi taşır.", MuseumKit.Brass);
            else if (telegramHints == 2)
            {
                telegramBoard.Ring(wrong);
                TellTelegram("İpucu 2/3  ·  İşaretli çark şeritle uyuşmuyor.", MuseumKit.Brass);
            }
            else
            {
                telegram[wrong] = Journey.Code[wrong];
                Keep(keptTelegram, telegram);
                telegramBoard.Show(telegram, wrong, 1);
                telegramBoard.Ring(wrong);
                TellTelegram("İpucu 3/3  ·  Bir çark senin için ayarlandı.", MuseumKit.Brass);
            }
        }

        // ------------------------------------------------------------------ supply

        private void ShowSupply(int task)
        {
            Recall();
            task = Mathf.Clamp(task, 0, Journey.Deliveries.Length - 1);
            supplyTask = task;
            if (delivery.Count == 0) delivery.AddRange(keptDelivery[task]);
            if (delivery.Count >= Journey.Deliveries[task].Length) delivery.Clear();
            mistakes = Mathf.Max(mistakes, keptMistakes[task]);
            string kicker = "II  /  HAZIRLIK", title = SupplyBoard.Titles[task], brief = SupplyBoard.Briefs[task];
            if (questOn) QuestBoardText(StoryBoard.Supply, task, ref kicker, ref title, ref brief);
            ui.Panel(kicker, title, brief, null, CloseBoard);
            supplyBoard = new SupplyBoard(ui.Stage(BoardHeight), task, Journey.Deliveries[task], place => ChoosePlace(task, place));
            supplyBoard.Show(delivery, mistakes, keptHelp[task], false);
            // The approved story's cart adds nothing to a stock (StoryScript.SupplyIdle).
            supplyBoard.Say(string.IsNullOrEmpty(result) ? questOn ? StoryScript.SupplyIdle : "Hatasız hazırlık stoka daha çok yardım ekler." : result, MuseumKit.Pale);
            ui.Control("Yardım", () => HelpSupply(task), 0);
        }

        private void ChoosePlace(int task, int place)
        {
            var plan = Journey.Deliveries[task];
            if (boardReward != null || delivery.Count >= plan.Length) return;
            if (plan[delivery.Count] == place) { PlaceSupply(task, place); return; }
            mistakes++;
            keptMistakes[task] = mistakes;
            Deny();
            result = SupplyBoard.Misses[task];
            supplyBoard.Show(delivery, mistakes, keptHelp[task], false);
            supplyBoard.Wrong(place);
            supplyBoard.Say(result, MuseumKit.Danger);
        }

        /// <summary>Help places the piece in hand, at the price of the careful-work bonus.</summary>
        private void HelpSupply(int task)
        {
            var plan = Journey.Deliveries[task];
            if (boardReward != null || delivery.Count >= plan.Length) return;
            keptHelp[task] = true;
            PlaceSupply(task, plan[delivery.Count]);
            if (boardReward != null || supplyBoard == null || !Live(supplyBoard.Motion) || supplyTask != task) return;
            result = questOn ? StoryScript.SupplyHelped : "Yardımla yerleşti; bu hazırlık stoka en düşük katkıyı yapar.";
            supplyBoard.Say(result, MuseumKit.Brass);
        }

        private void PlaceSupply(int task, int i)
        {
            var plan = Journey.Deliveries[task];
            delivery.Add(i);
            Keep(keptDelivery[task], delivery);
            bool shown = supplyBoard != null && Live(supplyBoard.Motion) && supplyTask == task;
            if (delivery.Count < plan.Length)
            {
                result = "Doğru yere yerleşti.";
                MuseumSound.Play(Cue.Confirm);
                if (!shown) { ShowSupply(task); return; }
                supplyBoard.Show(delivery, mistakes, keptHelp[task], true);
                supplyBoard.Say(result, MuseumKit.Success);
                return;
            }
            int before = story.supplies;
            bool helped = keptHelp[task];
            bool delivered = questOn ? Journey.DeliveryFits(task, delivery.ToArray()) && QuestSolved(StoryBoard.Supply, task)
                : story.Deliver(task, delivery.ToArray(), helped ? Mathf.Max(mistakes, 3) : mistakes);
            keptDelivery[task].Clear();
            keptMistakes[task] = 0;
            keptHelp[task] = false;
            if (!delivered) { delivery.Clear(); if (shown) supplyBoard.Show(delivery, mistakes, false, false); return; }
            string detail = $"Stoka +{story.supplies - before} yardım eklendi. " +
                (story.chapter == Chapter.Panorama ? "Panoramada dört mahalle yardım bekliyor." : "Kalan görevleri dioramalarda bul.");
            string done = "Hazırlık tamam";
            result = "Hepsi yerinde.";
            if (questOn) QuestReward(StoryBoard.Supply, task, ref result, ref done, ref detail);
            if (!shown) { Complete(done, detail); if (questOn) QuestRewarded(); return; }
            supplyBoard.Show(delivery, mistakes, helped, true);
            supplyBoard.Say(result, MuseumKit.Success);
            Reward(supplyBoard.Motion, .8f, done, detail);
        }

        // ------------------------------------------------------------------ panorama waves

        private void ShowWaveReady()
        {
            ClaimReward();
            if (story.chapter == Chapter.Farewell)
            {
                // The old story closes from here. In the approved one this state means the third wave is won
                // and its clue is still owed: hand it over again; the closing is never reached without the notebook.
                if (!questOn) ShowFarewell();
                else if (!Quest.Done(story, StepId.Waves)) QuestWavesWon();
                return;
            }
            var coming = new PanoramaGame(story);
            string kicker = "II  /  PANORAMA CANLANDIRMASI", title = "Dört yön, bir şehir", brief = WaveBriefs[coming.Wave - 1];
            if (questOn) QuestBoardText(StoryBoard.Waves, coming.Wave - 1, ref kicker, ref title, ref brief);
            ui.Panel(kicker, title, brief, null, CloseBoard);
            cityBoard = new CityBoard(ui.Stage(BoardHeight), PanoramaGame.Names, new[]
            {
                ("shield", $"Sığınak  ·  {PanoramaGame.ShelterCost}", $"Uyarı gelince hazırla: darbe hafif atlatılır. En geç {coming.Lead:0} sn kala verilmeli."),
                ("repair", $"Onar  ·  {PanoramaGame.RepairCost}", "Tehlike geçince mahalleyi toparlar. Tehdit altındayken yapılamaz."),
                ("aid", $"Yardım yolla  ·  {PanoramaGame.AidCost}", "Acil durum: yaklaşan tehdidi son anda bile durdurur.")
            }, SendBox);
            BriefCity(coming, null, -1);
            ui.Control(coming.Wave == 1 ? "Dalgayı başlat" : "Sıradaki dalga", StartWave, 0, true);
            ui.Control(story.help ? "Hikâye yardımı: açık" : "Hikâye yardımı: kapalı", ToggleHelp, 1);
        }

        /// <summary>
        /// Fills the briefing with the state the coming wave would start from. A notice (why a tap
        /// was refused, what a setting does) takes the place of the news line, so the facts below it
        /// stay on the board.
        /// </summary>
        private void BriefCity(PanoramaGame coming, string notice, int helped, bool refused = true)
        {
            string first = notice != null ? $"<color=#{(refused ? DangerInk : BrassInk)}>{notice}</color>\n"
                : story.waveRetries > 0 ? $"Komşu desteği: {RetrySupport(coming)}.\n"
                : waveNews.Length > 0 ? waveNews + "\n" : "";
            string lines = first + $"{coming.Threats} tehdit bekleniyor  ·  uyarıdan darbeye {coming.Fuse:0} sn" +
                (story.help ? "  ·  hikâye yardımı açık" : "") +
                (story.wave >= 2 && story.aid > 0 ? $"\nYardım kutusu ×{story.aid}  ·  Yıpranmış bir mahalleye dokun: +{Journey.AidBox} güç." : "");
            cityBoard.Show(coming.Health, $"Yardım stoku  {coming.Reserve}", lines, helped);
        }

        /// <summary>What the failed attempts at this wave have added to its start, as the reserve cap leaves it.</summary>
        private string RetrySupport(PanoramaGame coming)
        {
            int stock = coming.Reserve - story.waveReserve;
            return (stock > 0 ? $"stok +{stock}, " : "") + $"her mahalle +{Journey.RetryStrength * story.waveRetries} güç";
        }

        /// <summary>Spends an aid box on a neighbourhood between waves.</summary>
        private void SendBox(int target)
        {
            // The tile shows the strength the wave would start with, so that is what decides whether a box is of any use.
            string refusal = story.wave < 2 ? "Yardım kutuları ilk dalgadan sonra açılır."
                : story.aid <= 0 ? "Yardım kutusu kalmadı."
                : new PanoramaGame(story).Health[target] >= 100 ? $"{PanoramaGame.Names[target]} zaten tam güçte." : null;
            if (refusal != null || !story.AidSector(target))
            {
                Deny(); cityBoard.Refuse(target);
                BriefCity(new PanoramaGame(story), refusal ?? "Bu mahalleye şimdi kutu gönderilemiyor.", -1);
                return;
            }
            MuseumSound.Play(Cue.Confirm);
            MuseumSound.Haptic(1);
            Save();
            BriefCity(new PanoramaGame(story), null, target);
        }

        private void ToggleHelp()
        {
            story.help = !story.help;
            Save();
            ShowWaveReady();
            BriefCity(new PanoramaGame(story), story.help
                ? "Hikâye yardımı açık: uyarılar daha uzun sürer, darbeler daha hafif iner."
                : "Hikâye yardımı kapalı: dalgalar olağan hızında gelir.", -1, false);
        }

        private void StartWave()
        {
            ui.Dismiss();
            wave = new PanoramaGame(story);
            waveNews = "";
            ui.Wave(true);
            ui.Waypoint(null, null, eyes);
            ui.SetMarker(null, eyes);
            MuseumSound.Play(Cue.WaveStart);
            SetSector(0);
            ui.Hint(WaveOpeners[wave.Wave - 1], 5f);
        }

        public void SetSector(int i)
        {
            if (wave == null) return;
            sector = Mathf.Clamp(i, 0, 3);
            panoramaLook = new Vector2(90 * sector, 0);
            AimPanorama();
            ui.WaveData(wave, sector);
        }

        public void WaveOrder(int order)
        {
            if (wave == null) return;
            if (wave.Order(order, sector))
            {
                MuseumSound.Play(Cue.Confirm);
                MuseumSound.Haptic(1);
            }
            else
            {
                Deny();
                ui.Hint(Refusals[(int)wave.Refused], 2.8f);
            }
            ui.WaveData(wave, sector);
        }

        /// <summary>One frame of a running wave: time, what just happened, the sound bed, and the end.</summary>
        private void UpdateWave()
        {
            wave.Tick(Mathf.Min(Time.deltaTime, .1f));
            while (wave.Next(out var report))
            {
                if (!report.Impact)
                {
                    MuseumSound.Play(Cue.Warning, .6f);
                    ui.Hint(Sightings[report.Sector], 2.6f);
                    continue;
                }
                MuseumSound.Play(Cue.Warning, report.Sheltered ? .55f : 1f);
                // Read when the blow lands, so a change made in the settings mid-wave is honoured.
                if (PlayerPrefs.GetInt("antep-reduce-motion", 0) == 0) rig.Shake(report.Sheltered ? .5f : 1.6f, report.Sheltered ? .3f : .55f);
                if (!report.Sheltered) MuseumSound.Haptic(2);
                ui.Hint(report.Sheltered ? Absorbed[report.Sector] : Breached[report.Sector], 2.8f);
            }
            if (wave.Passed || wave.Failed) { EndWave(); return; }
            // Sent every frame: the pressure follows each sighting, order and blow, and a bed that
            // something else ended (a jump back to the safe point re-enters the hall) picks up again.
            MuseumSound.Panorama(true, wave.Pressure);
        }

        private void EndWave()
        {
            var finished = wave;
            wave = null;
            ui.Wave(false);
            ui.Hint(null);
            MuseumSound.Panorama(false, 0);
            if (finished.Failed)
            {
                int fallen = Array.IndexOf(finished.Health, 0);
                story.RetryWave();
                // In the approved story a lost wave puts a kandil out; the last one ends the level instead of this retry.
                bool over = false;
                string kandilNote = null;
                if (questOn) QuestWaveLost(ref over, ref kandilNote);
                Save();
                if (over) return;
                MuseumSound.Play(Cue.Fail);
                MuseumSound.Haptic(2);
                // One piece of advice drawn from how the wave was lost, then what the next attempt starts with.
                string advice = finished.Orders == 0 ? "Hiç komut verilmedi. Uyarı gelen mahalleye dön ve darbe inmeden Sığınak hazırla."
                    : finished.Reserve < PanoramaGame.ShelterCost ? "Stok erken tükendi. En ucuz koruma Sığınak’tır; onarımı sakin anlara, Yardım’ı son saniyeye sakla."
                    : "Uyarı gelir gelmez Sığınak hazırla; süre kalmadıysa Yardım yolla.";
                var next = new PanoramaGame(story);
                ui.Panel($"{finished.Wave}. DALGA  ·  YENİDEN DENENEBİLİR", $"{PanoramaGame.Names[Mathf.Max(0, fallen)]} mahallesi dayanamadı",
                    (string.IsNullOrEmpty(kandilNote) ? "" : kandilNote + "\n\n") + advice + "\n\nYalnızca bu dalga baştan oynanır. Komşu mahalleler destek gönderdi: yeni denemeye " +
                    $"{next.Reserve} stokla, mahalle başına +{Journey.RetryStrength * story.waveRetries} güçle başlarsın.", null, CloseBoard);
                ui.Action("Tekrar dene", StartWave, true);
                if (!story.help) ui.Action("Hikâye yardımıyla dene", () => { story.help = true; Save(); StartWave(); });
                ui.Action("Hazırlığa dön", ShowWaveReady);
                ui.Action("Ana menü", ShowMenu);
                return;
            }
            if (!story.EndWave(finished.Health, finished.Reserve)) return;
            MuseumSound.Play(Cue.WaveWon);
            MuseumSound.Haptic(2);
            Save();
            RefreshObjective();
            if (story.chapter == Chapter.Farewell)
            {
                // The third wave is won. The old story closes here; the approved one goes on to the seal and the box.
                if (questOn) QuestWavesWon(); else ShowFarewell();
                return;
            }
            waveNews = (finished.Breaches == 0 ? $"Dalga {finished.Wave} tek açık vermeden atlatıldı" : $"Dalga {finished.Wave} atlatıldı, {finished.Breaches} darbe sığınaksız kaldı") +
                $": +{story.waveReserve - finished.Reserve} ikmal ulaştı.";
            ShowWaveReady();
        }
    }
}
