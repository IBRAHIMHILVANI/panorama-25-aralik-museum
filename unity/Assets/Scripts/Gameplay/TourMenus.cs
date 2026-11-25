using System;
using System.Collections.Generic;
using UnityEngine;

namespace AntepMuseum
{
    /// <summary>
    /// Modal panels and menus for the 3D museum tour: title screen, pause overlay,
    /// twelve-stop station directory, exhibit card viewer, settings grid, and credits.
    /// </summary>
    public sealed partial class MuseumGame
    {
        private ExhibitLog exhibits;
        private ExhibitLog Cards => exhibits ??= new ExhibitLog();

        private Texture2D ImageFor(int room) =>
            frontispieces != null && room >= 0 && room < frontispieces.Length ? frontispieces[room] : null;

        private Texture2D TitlePicture => ImageFor(7) ? ImageFor(7) : ImageFor(1);

        /// <summary>Twelve navigable museum stops mapped to their route sample indices.</summary>
        private static readonly (int index, string title)[] Stops =
        {
            (0, "Tramvay"), (322, "İstasyon"), (2840, "Müze avlusu"), (3530, "Atriyum"),
            (4140, "Sinevizyon"), (4620, "Harita"), (4950, "Arşiv"), (5340, "Giysiler"),
            (6250, "Kastel"), (7020, "Resimler"), (7430, "Dioramalar"), (8080, "Panorama")
        };
        private static readonly string[] StopTitles = Array.ConvertAll(Stops, stop => stop.title);

        private static readonly float[] LookSpeeds = { .6f, .8f, 1f, 1.3f, 1.7f };
        private static readonly string[] LookNames = { "Çok yavaş", "Yavaş", "Orta", "Hızlı", "Çok hızlı" };
        private static readonly string[] QualityKeys = { "auto", "low", "medium", "high" };
        private static readonly string[] QualityNames = { "Otomatik", "Düşük", "Orta", "Yüksek" };

        private bool launching;

        private void ShowMenu()
        {
            running = false;
            arrival = false;
            body.enabled = false;
            launching = false;
            if (tram) tram.SkipArrival();
            ui.ShowHud(false);
            ui.Hint(null, 0);
            MuseumSound.EnterRoom(-1);
            ui.Fade(0, .3f);
            TitleShot();

            ui.Panel("PANORAMA 25 ARALIK MÜZESİ", "Antep’in Hafızası",
                "Müzenin üç boyutlu gezisi. Serbest gezi müze avlusunda başlar ve bütün salonlar açıktır; " +
                "rehberli gezi seni tramvaydan panoramaya kadar götürür, hızını sen seçersin.\n" +
                $"Müze kartları {Cards.Count}/{ExhibitLog.Total}", TitlePicture, null, true);
            ui.WideAction("Serbest gezi", () => Launch(() => Begin(false)), 0, true);
            ui.WideAction("Rehberli gezi", () => Launch(() => Begin(true)), 1);
            ui.Action("Ayarlar", ShowSettings);
            if (!Application.isMobilePlatform && !Application.isEditor) ui.Action("Oyundan çık", Application.Quit);
        }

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
                launching = false;
                ui.Fade(0, .3f);
            });
        }

        public void ShowPause()
        {
            if (!running || busy) return;
            string controls = Application.isMobilePlatform
                ? "Sol çubuk: yürü   ·   Çubuğu yukarı it: koş   ·   Koşu işaretinde bırak: sürekli koş   ·   Sağ alan: etrafına bak   ·   İşarete dokun: incele"
                : "W A S D: yürü   ·   Shift: koş   ·   Sağ fare tuşu: bak   ·   E: incele   ·   V: kamera   ·   Tab: duraklar";
            string status = Objective() + $"   ·   Müze kartları {Cards.Count}/{ExhibitLog.Total}";
            ui.Panel("GEZİ DURAKLATILDI", RoomTitles[currentRoom], status + "\n\n" + controls, null, ui.Dismiss);
            ui.Action("Devam et", ui.Close, true);
            if (!arrival) ui.Action("Güvenli noktaya dön", () => { ui.Close(); Restore(); });
            ui.Action("Duraklar", () => ShowStops(true));
            ui.Action(guiding ? "Serbest gez" : "Rehberli gez", () => { ui.Close(); SwitchTour(); });
            ui.Action("Ayarlar", ShowSettings);
            ui.Action("Ana menü", ShowMenu);
        }

        public void ShowDirectory()
        {
            if (!running || busy || arrival) return;
            ShowStops(false);
        }

        private void ShowStops(bool fromPause)
        {
            ui.Panel("MÜZE REHBERİ", "Bir durak seç", "Vardığın duraktan sonra yürümeyi kendin devralabilirsin.", null,
                fromPause ? (Action)ShowPause : ui.Dismiss);
            ui.Directory(StopTitles, stop => Jump(Stops[stop].index));
        }

        private void ShowSettings()
        {
            void Back() { if (running) ShowPause(); else ShowMenu(); }
            steerAssist = PlayerPrefs.GetInt(AssistSetting, 1) != 0;
            ui.Panel("AYARLAR", "Ses, hareket ve görüntü",
                $"Görüntü kalitesi bir sonraki açılışta uygulanır. Şu an: {TierName(MuseumQuality.Current)}.", null, Back);
            var tiles = new List<TourViews.Setting>
            {
                new("Ses", () => AudioListener.volume > 0 ? "Açık" : "Kapalı", ToggleSound),
                new("Hareket", () => PlayerPrefs.GetInt("antep-reduce-motion", 0) == 0 ? "Tam" : "Azaltılmış", ToggleMotion),
                new("Bakış hızı", () => LookNames[LookStep()], () => SetLook((LookStep() + 1) % LookSpeeds.Length)),
                new("Dikey bakış", () => PlayerPrefs.GetInt("antep-invert", 0) == 0 ? "Normal" : "Ters", ToggleInvert),
                new("Tek parmakla dönüş", () => steerAssist ? "Açık" : "Kapalı", ToggleAssist),
                new("Görüntü kalitesi", () => QualityNames[QualityStep()], () => SetQuality((QualityStep() + 1) % QualityKeys.Length))
            };
            TourViews.Settings(ui.Stage(TourViews.SettingsHeight(tiles.Count)), tiles.ToArray());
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

        private static void ToggleInvert()
        {
            PlayerPrefs.SetInt("antep-invert", PlayerPrefs.GetInt("antep-invert", 0) == 0 ? 1 : 0);
            PlayerPrefs.Save();
        }

        private void ToggleAssist()
        {
            steerAssist = !steerAssist;
            PlayerPrefs.SetInt(AssistSetting, steerAssist ? 1 : 0);
            PlayerPrefs.Save();
        }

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
            ui.Panel("KAYNAKLAR VE EMEĞİ GEÇENLER", "Müzeyi okumak",
                "Müze görünümü: Panorama 25 Aralık Müzesi alan fotoğraflarından yeniden kuruldu. " +
                "Arazi: OpenStreetMap katkıcıları, ODbL. Hareketler: Quaternius, Universal Animation Library, CC0.", null, back);
            ui.Action("Geri", back, true);
        }

        private string Objective() => guiding ? "Rehberli müze turu" : "Salonları gez, müze kartlarını topla";

        private void RefreshObjective()
        {
            ui.Objective(Objective());
            ui.ObjectiveProgress(0, 0);
        }

        private void ShowExhibit(MuseumSite site)
        {
            bool first = Cards.Mark(site.number, !demo);
            MuseumSound.Play(first ? Cue.Pickup : Cue.Open);
            string body = site.summary + "\n\nKaynak: Panorama 25 Aralık Müzesi  ·  sergi modeli.";
            ui.Card($"MÜZE KARTI  ·  {site.number + 1:00}", site.title, body,
                site.image ? site.image : ImageFor(site.room), ui.Dismiss);
            if (!first) return;
            MuseumSound.Haptic(0);
            bool all = Cards.Count >= ExhibitLog.Total;
            if (all) MuseumSound.Play(Cue.Solve);
            ui.Hint(all ? "Bütün müze kartları toplandı." : $"Müze kartları  {Cards.Count}/{ExhibitLog.Total}", 3.5f);
        }
    }
}
