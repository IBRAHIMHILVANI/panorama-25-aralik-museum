namespace AntepMuseum
{
    /// <summary>
    /// Every word the story speaks, in one place: chapter cards, encounters, coach marks,
    /// waypoint labels, the closing chronology and the guided-tour captions.
    /// The family, its diary and the witnesses are fiction written for the game; the dates
    /// of the closing chronology are historical and stay as they are stated here.
    /// </summary>
    public static partial class StoryScript
    {
        /// <summary>A cinematic title card: small kicker, large title, one supporting line.</summary>
        public readonly struct Card
        {
            public readonly string Kicker, Title, Line;
            public Card(string kicker, string title, string line) { Kicker = kicker; Title = title; Line = line; }
        }

        /// <summary>One side of an encounter: who speaks, what they say, and the gesture that goes with it.</summary>
        public readonly struct Voice
        {
            public readonly string Speaker;
            public readonly string[] Lines;
            public readonly VisitorGesture Gesture;
            public Voice(string speaker, VisitorGesture gesture, params string[] lines) { Speaker = speaker; Gesture = gesture; Lines = lines; }
        }

        /// <summary>Indexed by <see cref="Chapter"/>.</summary>
        public static readonly Card[] Chapters =
        {
            new("BİRİNCİ BÖLÜM", "Üç Soru, Üç Anahtar", "Deden 1920’de bu şehirde bir defter tuttu. İzini sür; onun gördüklerini sen de gör."),
            new("PANORAMA 25 ARALIK MÜZESİ", "Sinevizyon", "Dedenden kalan defter salonda, perdenin önünde duruyor."),
            new("ARŞİV", "Üç Tanık", "Defterdeki üç işaretin sahibini bul ve dinle."),
            new("HARİTA SALONU", "Mahallelerin İzi", "Üç tarifi zemindeki haritada tek bir yola çevir."),
            new("KASTEL", "Suyun Yolu", "Taş geçitte suyu doğru kola yönlendir."),
            new("YAZIŞMA GALERİSİ", "İki Şerit, Tek Mesaj", "Şeritleri birleştir ve telgrafı gönder."),
            new("İKİNCİ BÖLÜM", "Dayanışma", "Dioramalarda üç hazırlık seni bekliyor."),
            new("PANORAMA", "Dört Yön, Bir Şehir", "Halkaya çık. Yardımı mahalleler arasında sen paylaştıracaksın."),
            new("SON SÖZ", "25 Aralık 1921", "Canlandırma bitti. Şimdi şehrin kendi takvimine bak."),
            new("DEFTER TAMAMLANDI", "Hatırlamak, Yeniden Bakmaktır", "")
        };

        /// <summary>Short chapter names for menus and the save summary. Indexed by <see cref="Chapter"/>.</summary>
        public static readonly string[] ChapterNames =
        { "Varış", "Kayıp sayfa", "Tanıklar", "Harita", "Kastel", "Telgraf", "Dayanışma", "Panorama", "Son söz", "Tamamlandı" };

        /// <summary>Location card shown when the story cuts from the station to the museum steps.</summary>
        public static readonly Card Museum =
            new("GAZİANTEP", "Panorama 25 Aralık Müzesi", "Merdivenleri çık. Ailenin müzeye emanet ettiği kayıt Sinevizyon’da.");

        public const string DiaryVoice = "Perdedeki ses";
        public const string DiaryPage = "Dedenin defteri";
        public static readonly string[] Diary =
        {
            "1920. Antep kuşatma altında. Mahalleler arasında haber, elden ele taşınıyor.",
            "“Yolu üç kişiye emanet ettim. İşaretleri onlardan dinle, sırayı haritada kur.”",
            "Son sayfa yırtılmış. Geriye üç işaret kalmış: bir çeşme, bir köprü, bir ev."
        };

        /// <summary>The three witnesses of the diary, in the order of their notes.</summary>
        public static readonly Voice[] Witnesses =
        {
            new("Çeşme başından bir tanık", VisitorGesture.Show,
                "Demek defter sonunda sana ulaştı. Deden o sayfaları su taşırken, ayaküstü yazardı.",
                "O günlerde yola çeşmeden çıkılırdı. Kaplar orada dolar, haber orada alınırdı.",
                "Şunu yaz: önce çeşme işaretini bul. Köprü ancak ondan sonra gelir."),
            new("Yazı masasından bir tanık", VisitorGesture.Interact,
                "Bu masada yazılan her kâğıt, bir mahalleden ötekine elden ele giderdi.",
                "Köprüyü geçen soluğu meydanda alırdı. Çıkmaz sokak kestirme görünür, ama yol orada biter.",
                "Defterine geçir: köprüden sonra meydana ulaş. Çıkmaz, bu yolun parçası değil."),
            new("Terzihaneden bir tanık", VisitorGesture.Show,
                "Bu kumaşları gece, lamba ışığında diktik. Giyen sağ salim dönsün diye.",
                "Meydanda oyalanılmazdı. İşini bitiren, doğruca kendi kapısına yürürdü.",
                "Son işaretin şu: meydandan sonra eve dön. Defterin son işareti evdir.")
        };

        /// <summary>The note each witness leaves in the notebook.</summary>
        public static readonly string[] Notes =
        { "Çeşme köprüden önce gelir.", "Köprünün ardından meydan gelir; çıkmaza girme.", "Meydandan sonra eve dön." };

        /// <summary>The three helpers of the diorama hall, in task order.</summary>
        public static readonly Voice[] Helpers =
        {
            new("Atölye gönüllüsü", VisitorGesture.Show,
                "Hoş geldin. Tezgâh hazır, ama kasalar birbirine karışmış.",
                "Her kasayı kendi işaretinin rafına koyarsan sevkiyat bu gece yola çıkar."),
            new("Arabacı", VisitorGesture.Show,
                "Araba yola çıkacak. Yük dengesiz olursa ilk virajda devrilir.",
                "Her yükü kendi boyundaki bölmeye ver. Acele etme, sırayla."),
            new("Sahra hastanesi gönüllüsü", VisitorGesture.Interact,
                "Burada her şey, isteyene vaktinde ulaşmalı.",
                "Suyu, sargıyı ve battaniyeyi doğru isteğe götür. Gerisini biz hallederiz.")
        };

        /// <summary>The closing chronology: a date and its sentence. The last entry is the diary's final page.</summary>
        public static readonly (string date, string line)[] Closing =
        {
            ("Şubat 1921", "Meclis şehre “Gazi” unvanını verdi. Aylar süren savunma aynı ay sona erdi."),
            ("20 Ekim 1921", "Ankara Antlaşması imzalandı."),
            ("25 Aralık 1921", "İşgal sona erdi. Şehir bu günü her yıl anıyor."),
            ("Defterin son sayfası", "“Yolu sen tamamladın. Gördüklerini anlat ki unutulmasın.”")
        };

        // the stick stands at the bottom left and the run is on the stick (push it up past its rim).
        // slid on onto the run mark and let go, the run goes on by itself (hands-free sprint lock).
        public static readonly string[] CoachTouch =
        { "Sol alttaki çubuğu sürükle: yürü", "Sağ alanı sürükle: etrafına bak", "Çubuğu yukarı it: koş. Koşu işaretine kaydırıp bırak: sürekli koş" };
        public static readonly string[] CoachKeys =
        { "W A S D: yürü", "Sağ fare tuşunu basılı tut: etrafına bak", "Shift: koş" };
        public const string CoachDone = "Hedef işaretini izle; istasyon çıkışı ileride.";
        /// <summary>What a free tour is for, said once the visitor has the controls.</summary>
        // the stops of the museum are behind the top-right button in a tour (it shows a map there).
        public const string TourHint = "Bütün salonlar açık. Duraklar sağ üstteki harita düğmesinde.";

        public const string GoalPlatform = "İstasyon çıkışı";
        public const string GoalMuseum = "Müze girişi";
        public const string GoalDiary = "Defter";
        public const string GoalWitness = "Tanık";
        public const string GoalMap = "Zemin haritası";
        public const string GoalWater = "Kastel";
        public const string GoalTelegram = "Telgraf masası";
        public const string GoalPanorama = "Panorama";
        public static readonly string[] GoalSupply = { "Atölye", "Ulaşım arabası", "Sahra hastanesi" };

        /// <summary>One caption per stop of the station directory, spoken by the guided tour as it arrives.</summary>
        public static readonly string[] TourStops =
        {
            "Tur, 15 Temmuz durağına yanaşan tramvayda başlar.",
            "Durak ve çevresi bugünkü hâliyle modellendi.",
            "Sergi rotası bu avludan içeri girer.",
            "Dairesel galeri, zemindeki büyük haritaya bakar.",
            "Görsel anlatı salonu, sergiyi panoramaya bağlar.",
            "Zemin haritası kentin mahallelerini ve yollarını gösterir.",
            "Belge duvarları ve masalar yakından okunmak için düzenlendi.",
            "Giysiler, gündelik yaşamın ayrı bir tanığıdır.",
            "Taş geçit, suyla kurulan eski bağı hatırlatır.",
            "Tablolar, tarihî anlatıların görsel yorumlarıdır.",
            "Üç sahne atölyeyi, taşımayı ve bakımı canlandırır.",
            "Dairesel tuval, şehri dört yönden tek bakışta toplar."
        };
    }
}
