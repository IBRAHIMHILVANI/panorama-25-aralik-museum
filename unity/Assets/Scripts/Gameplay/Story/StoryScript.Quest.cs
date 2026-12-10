namespace AntepMuseum
{
    // Data record shapes are fixed across gameplay modules:
    // these tables by the ids of Quest.cs. Every table keeps one entry per id.
    //
    // The CONTENT is the approved story ("Posta Halil'in Defteri", design notes):
    // the notebook is found at the end, the keepers hand over keys only, the three clues are the
    // rewards of the 1920 moments, and the box is known by Halil's seal.
    //
    // Two parts, marked as regions:
    // PART A everything short: buttons, objectives, pins, banners, names, items, gates, spots,
    // boards, level cards and every single constant.
    // PART B everything spoken or read at length: the lines of every step, the film, the
    // questions, the exhibit cards, the notebook's sources, the moments, Halil's hall
    // lines, the notebook's first page, the message and its reply.
    //
    // House rules of this file. Never more than four lines before the player acts; no line longer
    // than 150 characters; a card line (ui.Chapter) no longer than about 120. A sentence a keeper
    // speaks that holds a date, a figure or a name from the museum's panels begins with "Panoya göre",
    // "Müze etiketine göre" or "Duvar yazısına göre" and says only what that source says. No keeper
    // says a clue. The machine at the desk is a "daktilo".
    public static partial class StoryScript
    {
        /// <summary>The words of one step. Indexed by <see cref="StepId"/> in <see cref="Steps"/>.</summary>
        public readonly struct StepText
        {
            public readonly string Speaker;     // who says Lines; null for a step nobody speaks
            public readonly string[] Lines;     // spoken when the step is performed, at most four before the player acts
            public readonly string Button;      // label of the last line's button
            public readonly string[] Wait;      // spoken at the same site while the step cannot be done yet ("önce …")
            public readonly string Label;       // action button over the site
            public readonly string Objective;   // HUD objective line while this step is next
            public readonly string Goal;        // waypoint label
            public readonly string Title, Detail;   // reward banner when the step is done
            public StepText(string speaker, string[] lines, string button, string[] wait, string label, string objective, string goal, string title, string detail)
            { Speaker = speaker; Lines = lines; Button = button; Wait = wait; Label = label; Objective = objective; Goal = goal; Title = title; Detail = detail; }
        }

        /// <summary>One question: answer 0 is the right one; the game shuffles. Hints are the notebook's loose and exact pointers.</summary>
        public readonly struct QuestionText
        {
            public readonly string Ask, Loose, Exact;
            public readonly string[] Answers;
            public QuestionText(string ask, string[] answers, string loose, string exact) { Ask = ask; Answers = answers; Loose = loose; Exact = exact; }
        }

        public readonly struct ItemText
        {
            public readonly string Name, Note, Icon;    // Icon: a MuseumIcons name or a BoardGlyphs name
            public ItemText(string name, string note, string icon) { Name = name; Note = note; Icon = icon; }
        }

        public readonly struct GateText
        {
            public readonly string Plaque, Needs, Opened;   // on the brass plate; on the lock chip while shut; banner when it opens
            public GateText(string plaque, string needs, string opened) { Plaque = plaque; Needs = needs; Opened = opened; }
        }

        public readonly struct KeeperText
        {
            public readonly string Name, Plate, Nothing;    // speaker name; name plate; said when they hold nothing more for the visitor
            public KeeperText(string name, string plate, string nothing) { Name = name; Plate = plate; Nothing = nothing; }
        }

        /// <summary>A Spot site: the button over it, and the card or line it shows. For a box: its mark and why it is the wrong one.</summary>
        public readonly struct SpotText
        {
            public readonly string Label, Title, Body;
            public SpotText(string label, string title, string body) { Label = label; Title = title; Body = body; }
        }

        public readonly struct MomentText
        {
            public readonly Card Enter;         // card as the hall slips to 1920
            public readonly string Clue;        // the clue it reveals, verbatim
            public readonly string Back;        // banner as the hall returns to today
            public MomentText(Card enter, string clue, string back) { Enter = enter; Clue = clue; Back = back; }
        }

        public readonly struct BoardText
        {
            public readonly string Kicker, Title, Brief, Said, Won, Gain;
            public BoardText(string kicker, string title, string brief, string said, string won, string gain)
            { Kicker = kicker; Title = title; Brief = brief; Said = said; Won = won; Gain = gain; }
        }

        private static string[] One(string line) => new[] { line };

        /// <summary>
        /// The mark of a placeholder: every string the seam shipped unwritten began with it, and
        /// <see cref="Unwritten"/> counts the strings that still do. A written line never begins with it.
        /// </summary>
        public const string Todo = "…";

        // ------------------------------------------------------------------ shared words (one spelling each)

        /// <summary>No lines: a step nobody speaks, or a wait that can never be met. Never null, so a reader need not test.</summary>
        private static readonly string[] TextNone = new string[0];

        // Steps[s].Lines holds ONLY what is said when the step is performed, before the player acts: every reader
        // (the keepers' scenes, the moments' scenes, the seam's stand-in) speaks the whole array in one go and none
        // of its entries is empty. What a person says AFTER an outcome (the doors' closing lines, Zeliha Hanım's
        // send-off, Arabacı Hasan's and Gülsüm Ana's closing words) and Kâtip Sabri's two openers have no public
        // shape yet: they wait in the region PROPOSED SHAPES below (TextAfter, TextSabriOnTime, TextSabriLate).
        // Until the build pipeline names them, the keepers close such a scene with the person's KeeperText.Nothing,
        // which is written to serve as that one-line closing.

        // The three clues, verbatim (story script). They are the rewards of moments 1 to 3 and nothing else says them.
        private const string TextClue1 = "Emanet suyun yanında.", TextClue2 = "Taş kemerin altında.", TextClue3 = "Beş basamak aşağıda.";
        // The two sentences Meryem Abla's questions rest on, each said only with its source.
        private const string TextTag = "Panoya göre boş kovanlar İmalât-ı Harbiye’de yeniden doldurulurdu.";
        private const string TextWater = "Panoya göre kadınlar ve çocuklar ateş altında kovalarla su taşıdı.";
        // One button for every alcove of moment 1 and one for every box of the finale: the button must never give the search away.
        private const string TextAlcove = "Oyuğa bak", TextBox = "Sandığa bak";
        // Halil's seal as the pictures show it (Assets/Art/Story/Marks: seal.png, and the two near misses mark-left.png, mark-right.png).
        private const string TextSeal = "bir halkanın içinde bir kemer, kemerin altında üç dalga";
        private const string TextPast = "CANLANDIRMA  ·  1920";
        private const string TextHalil = "Halil Dede";
        private const string TextNermin = "Nermin Hanım", TextNuri = "Nuri Hoca", TextZeliha = "Zeliha Hanım", TextBekir = "Bekir Usta", TextSabri = "Kâtip Sabri";
        private const string TextHanife = "Terzi Hanife", TextGulsum = "Gülsüm Ana", TextMeryem = "Meryem Abla", TextYusuf = "Yusuf Kalfa", TextHasan = "Arabacı Hasan";

        #region PART A: short text (first playable build)

        /// <summary>
        /// The short words of each step, in the order of <see cref="StepId"/>. <see cref="Steps"/> joins them with the spoken lines of part B.
        /// The button closes the lines said before the player acts. It must also read right under the seam's stand-in scene,
        /// which speaks Lines and then simply completes the step (no questions, no choice): hence "Anladım" at the two doors
        /// and "Resmi çekeceğim" under Terzi Hanife's demand. Lines said after an outcome are closed with ResultButton.
        /// </summary>
        private static readonly (string speaker, string button, string label, string objective, string goal, string title, string detail)[] TextSteps =
        {
            // Level 1, "Üç Soru, Üç Anahtar"
            /* Arrive */ (null, "Devam", "Müzeye gir", "Merdivenleri çık, müzeye gir", "Müze girişi",
                              "Müzeye vardın", "Girişteki görevli seni bekliyor."),
            /* Ticket */ (TextNermin, "Bileti al", "Görevliyle konuş", "Girişteki görevliyle konuş", "Görevli",
                              "Sinevizyon bileti", "Emanetlerine eklendi. Sinevizyon salonuna in."),
            /* Film */ (TextHalil, "Devam", "Filmi izle", "Sinevizyon’da dedenin kaydını izle", "Sinevizyon",
                              "Dedenin yolu", "Yol sayfası defterinde. Üç kandilin yandı; emanetçiler yerlerinde."),
            /* Quiz1 */ (TextNuri, "Anladım", "Hocayla konuş", "Nuri Hoca’nın üç sorusunu cevapla", "Nuri Hoca",
                              "Arşiv açıldı", "Kameran hazır. İçeride üç emanetçi birer anahtar tutuyor."),
            /* BekirAsk */ (TextBekir, "Resmi çekeceğim", "Bekir Usta’yla konuş", "Arşivde üç anahtar: önce Bekir Usta’yla konuş", "Bekir Usta",
                              "Bekir Usta’nın isteği", "Altın çerçeveli portrenin resmi: mavi ceket, ak bıyık, madalya."),
            /* BekirGive */ (TextBekir, "Anahtarı al", "Resmi göster", "Mavi ceketli portreyi çek, Bekir Usta’ya göster", "Bekir Usta’nın isteği",
                              "Çeşme anahtarı", "Bekir Usta’nın anahtarı artık sende."),
            /* HanifeAsk */ (TextHanife, "Resmi çekeceğim", "Terzi Hanife’yle konuş", "Terzi Hanife’yle konuş", "Terzi Hanife",
                              "Terzi Hanife’nin isteği", "Topun resmi: ahşap tekerlek, kalkan yok, önünde kum torbaları."),
            /* HanifeGive */ (TextHanife, "Anahtarı al", "Resmi göster", "Ahşap tekerlekli topu çek, Terzi Hanife’ye göster", "Terzi Hanife’nin isteği",
                              "Ev anahtarı", "Boş kovan kesesi de sende; etiketini oku."),
            /* SabriAsk */ (TextSabri, "Getireceğim", "Kâtip Sabri’yle konuş", "Kâtip Sabri’yle konuş", "Kâtip Sabri",
                              "Kâtip Sabri’nin isteği", "Emanet Defteri üst katta, korkuluğun başındaki Zeliha Hanım’da."),
            /* ZelihaMap */ (TextZeliha, "Anladım", "Zeliha Hanım’la konuş", "Üst katta Zeliha Hanım’dan Emanet Defteri’ni al", "Zeliha Hanım",
                              "Yol doğru", "Emanet Defteri ve birinci şerit sende. Kâtip Sabri’ye koş!"),
            /* SabriGive */ (TextSabri, "Anahtarı al", "Defteri teslim et", "Emanet Defteri’ni Kâtip Sabri’ye yetiştir", "Kâtip Sabri",
                              "Köprü anahtarı", "Kâtip Sabri’nin anahtarı artık sende."),
            /* GulsumAsk */ (TextGulsum, "Şeridi al", "Gülsüm Ana’yla konuş", "Üç anahtarla arşivden çık, Gülsüm Ana’yı bul", "Gülsüm Ana",
                              "İkinci şerit", "İşaretin iki yarısı da sende. Yazışma masasına geç."),
            /* Telegram */ (TextGulsum, "Devam", "Haberi gönder", "Yazışma masasında iki şeridi birleştir", "Yazışma masası",
                              "Haber gönderildi", "Su testisi sende. Cevap geliyor…"),

            // Level 2, "1920’ye Dönüş"
            /* Moment1 */ (null, "Anahtarı çevir", "Çeşme anahtarını çevir", "Taş odanın levhasında çeşme anahtarını çevir", "Taş oda",
                              "Çeşme anahtarı döndü", "Taş oda 1920 gecesine kayıyor."),
            /* WaterLock */ (null, "Devam", TextAlcove, "Karanlık basmadan su kilidini bul ve aç", "Su kilidi",
                              "Su kilidi açıldı", "Gece sana bir ipucu bırakıyor."),
            /* Quiz2 */ (TextMeryem, "Anladım", "Meryem Abla’yla konuş", "Dioramalarda Meryem Abla’nın sorularını cevapla", "Meryem Abla",
                              "Üç cevap da doğru", "Köprü anahtarı artık işler: Meryem Abla’nın yanında çevir."),
            /* Moment2 */ (TextMeryem, "Anahtarı çevir", "Köprü anahtarını çevir", "Meryem Abla’nın yanında köprü anahtarını çevir", "Meryem Abla",
                              "Köprü anahtarı döndü", "Diorama salonu 1920 gecesine kayıyor."),
            /* YusufAsk */ (TextYusuf, "Getireceğim", "Yusuf Kalfa’yla konuş", "1920: Yusuf Kalfa’yla konuş", "Yusuf Kalfa",
                              "Yusuf Kalfa’nın makası", "Makas Arabacı Hasan’da. Git, geri al."),
            /* HasanCart */ (TextHasan, "Tamam", "Arabacı Hasan’la konuş", "1920: makası Arabacı Hasan’dan al", "Arabacı Hasan",
                              "Araba dengelendi", "Makas ve alet torbası sende. Makası Yusuf Kalfa’ya götür."),
            /* YusufGive */ (TextYusuf, "Bezi al", "Makası ver", "1920: makası Yusuf Kalfa’ya götür", "Yusuf Kalfa",
                              "Sargı bezi", "İki usta barıştı. Gece sana bir ipucu bırakıyor."),
            /* Moment3 */ (null, "Anahtarı çevir", "Ev anahtarını çevir", "Panorama halkasında ev anahtarını çevir", "Panorama",
                              "Ev anahtarı döndü", "Panorama 1920’nin kuşatma gecesine kayıyor."),
            // the step is the three looks now (StoryScript.Looks, MuseumGaze), no longer the three aid waves.
            /* Waves */ (null, "Devam", "Şehre bak", "Panoramada dedenin gösterdiği üç yere bak", "Panorama",
                              "Dedenin gördüğünü gördün", "Kale, minare, çarşı: üçü de aklında."),
            /* Seal */ (TextHalil, "Devam", "Mührü izle", "Halil’in mührünü gör", "Taş oda",
                              "Halil’in mührü", "Mührü gördün. Sandığı ondan tanıyacaksın."),
            /* Box */ (null, "Devam", TextBox, "Halil’in mührünü taşıyan sandığı bul", "Sandık nerede?",
                              "Halil’in mührü bu", "Doğru sandık. Üç kilidi üç anahtar bekliyor."),
            /* Locks */ (null, "Devam", "Kilitleri aç", "Üç anahtarla sandığın kilitlerini aç", "Halil’in sandığı",
                              "Sandık açıldı", "Kapak aralandı: içinde bir defter var."),
            /* Notebook */ (TextHalil, "Defteri kapat", "Defteri al", "Sandıktaki defteri al", "Halil’in sandığı",
                              "Dedenin defteri", "Posta Halil’in defteri artık sende.")
        };

        /// <summary>Indexed by <see cref="ItemId"/>. The pouch's note is its tag; the clues' notes are the clues; the seal's note says what was seen.</summary>
        public static readonly ItemText[] Items =
        {
            /* Ticket */ new("Sinevizyon bileti", "Nermin Hanım verdi. Sinevizyon kapısındaki ipi açar.", "ticket"),
            /* Camera */ new("Telefonun kamerası", "Resim isteyen emanetçi için: kamera düğmesine dokun, çerçeveye al, çek.", "camera"),
            /* KeyCesme */ new("Çeşme anahtarı", "Pirinç anahtar, başında çeşme işareti. Bekir Usta’nın emaneti.", "fountain"),
            /* KeyKopru */ new("Köprü anahtarı", "Pirinç anahtar, başında köprü işareti. Kâtip Sabri’nin emaneti.", "bridge"),
            /* KeyEv */ new("Ev anahtarı", "Pirinç anahtar, başında ev işareti. Terzi Hanife’nin emaneti.", "house"),
            /* Pouch */ new("Boş kovan kesesi (kopya)", "Etiketi: “" + TextTag + "”", "pouch"),
            /* Register */ new("Emanet Defteri (kopya)", "Kâtip Sabri’nin kayıt defteri. Zeliha Hanım’dan alındı.", "notebook"),
            /* Strip1 */ new("Birinci şerit", "İşaretin ilk yarısı. Emanet Defteri’nin arasından çıktı.", "telegraph"),
            /* Strip2 */ new("İkinci şerit", "İşaretin öbür yarısı. Gülsüm Ana verdi.", "telegraph"),
            /* Jug */ new("Su testisi", "Gülsüm Ana’nın kızı Meryem’e yolladığı testi.", "water"),
            /* Scissors */ new("Makas", "Yusuf Kalfa’nın makası. Arabacı Hasan’da kalmıştı.", "scissors"),
            /* Tools */ new("Alet torbası", "Arabacı Hasan’ın verdiği alet torbası.", "tool"),
            /* Cloth */ new("Sargı bezi", "Yusuf Kalfa’nın dokuyup kestiği bez.", "cloth"),
            /* Clue1 */ new("Birinci ipucu", "“" + TextClue1 + "”", "hint"),
            /* Clue2 */ new("İkinci ipucu", "“" + TextClue2 + "”", "hint"),
            /* Clue3 */ new("Üçüncü ipucu", "“" + TextClue3 + "”", "hint"),
            /* Seal */ new("Halil’in mührü", "Gördüğün mühür: " + TextSeal + ".", "seal"),
            /* Notebook */ new("Dedenin defteri", "Posta Halil’in 1920’de tuttuğu defter. Mühürlü sandıktan çıktı.", "notebook"),
            /* RoutePage */ new("Dedenin yolu", "Filmden: çeşme, köprü, meydan, ev. Çıkmaza girilmez.", "map")
        };

        /// <summary>Indexed by <see cref="GateId"/>: the brass plate, the lock chip while shut, the banner as it opens.</summary>
        public static readonly GateText[] Gates =
        {
            /* Cinema */ new("SİNEVİZYON · BİLET", "Sinevizyon: bilet", "Biletin geçerli. Salon açık."),
            /* ArchiveEntry */ new("ARŞİV KAPISI · 3 CEVAP", "Arşiv kapısı: 3 cevap", "Üç cevap da doğru. Arşiv açık."),
            /* ArchiveExit */ new("ÜÇ ANAHTAR", "Arşiv çıkışı: 3 anahtar", "Üç anahtar da uydu. Anahtarlar sende kalıyor."),
            /* DioramaNeck */ new("DİORAMA GEÇİDİ · 1. İPUCU", "Diorama geçidi: 1. ipucu", "İlk ipucu sende. Geçit açık."),
            /* Tunnel */ new("PANORAMA TÜNELİ · 2. İPUCU", "Panorama tüneli: 2. ipucu", "İkinci ipucu sende. Tünel açık.")
        };

        /// <summary>
        /// Indexed by <see cref="KeeperId"/>: speaker name, name plate, and the line of someone who holds nothing more for the
        /// visitor. The keepers delivery also says Nothing as the closing line right after Quiz1 (Nuri Hoca), the map board
        /// (Zeliha Hanım), the cart board (Arabacı Hasan) and the reply (Gülsüm Ana) while no shape holds their own closing
        /// lines, and a person with nothing left is not offered again; so each of these four reads right in that moment and
        /// stays true on a later visit. Gülsüm Ana's carries her sentence about water, which the notebook keeps as her word.
        /// </summary>
        public static readonly KeeperText[] Keepers =
        {
            /* Nermin */ new(TextNermin, "GÖREVLİ", "Biletiniz sizde. İyi seyirler."),
            /* Nuri */ new(TextNuri, "NURİ HOCA", "Deponun yeri burası: sandık bu çatının altında. Kapı açık; gerisini içerideki emanetçiler söyler."),
            /* Zeliha */ new(TextZeliha, "ZELİHA HANIM", "Defter sende, yol sende. Kâtip bekler; oyalanma."),
            /* Bekir */ new(TextBekir, "BEKİR USTA", "Benim emanetim artık sende. Öbür anahtarları da topla."),
            /* Sabri */ new(TextSabri, "KÂTİP SABRİ", "Kayıt tamam. Benden çıkacak anahtar kalmadı."),
            /* Hanife */ new(TextHanife, "TERZİ HANİFE", "Anahtar sende, kese sende. Benden bu kadar."),
            /* Gulsum */ new(TextGulsum, "GÜLSÜM ANA", "Haber gitti; testiyi kızıma götür evladım. " + TextWater),
            /* Meryem */ new(TextMeryem, "MERYEM ABLA", "Benden göreceğini gördün. Gerisi yukarıda; ev anahtarın yanında olsun."),
            /* Yusuf */ new(TextYusuf, "YUSUF KALFA", "Makas yerinde, tezgâh işliyor. Yolun açık olsun."),
            /* Hasan */ new(TextHasan, "ARABACI HASAN", "Araba dengede. Yusuf’a selam söyle; kusura bakmasın."),
            /* Halil */ new(TextHalil, "POSTA HALİL", "")
        };

        /// <summary>
        /// Indexed by <see cref="SpotId"/>. The two dry alcoves share one button (the dispatcher shows the same
        /// words over the right alcove), and the three boxes share one button and one title: nothing but the
        /// mark tells the boxes apart, and a mark is described, not judged.
        /// </summary>
        public static readonly SpotText[] Spots =
        {
            /* StonePlaque */ new("Levhayı oku", "TAŞ ODA · ÇEŞME ANAHTARI",
                                   "Canlandırma levhası. Çeşme işaretli anahtar burada çevrilir; çeviren, taş odanın 1920 gecesine iner."),
            /* AlcoveFirst */ new(TextAlcove, "", ""), // never shown: the alcove beside real names takes nothing fictional
            /* AlcoveThird */ new(TextAlcove, "Kuru oyuk", "Taş kuru, kilit yok. Su sesi başka bir oyuktan geliyor."),
            /* AlcoveFourth */ new(TextAlcove, "Kuru oyuk", "Burada yalnız soğuk taş var. Suyun kilidi başka bir oyukta."),
            /* BoxLeft */ new(TextBox, "Teneke sandık", "Kapağında bir damga: halkanın içinde bir kemer. Kemerin altı boş."),
            /* BoxSeal */ new(TextBox, "Teneke sandık", "Kapağında bir damga: halkanın içinde bir kemer, kemerin altında üç dalga."),
            /* BoxRight */ new(TextBox, "Teneke sandık", "Kapağında bir damga: halkanın içinde yalnız üç dalga."),
            /* Schools */ new("Panoyu oku", "1920 Öncesi Gaziantep",
                                   "Panonun sarı rakamları:\n2.849 İşyeri  ·  45 Okul  ·  13 Resmî Bina  ·  310 İbadethane  ·  14.951 Hane\n\n" +
                                   "Kaynak: müze panosu “1920 Öncesi Gaziantep’in Sosyo-Ekonomik Durumu”."),
            /* Quote */ new("Duvar yazısını oku", "Duvar yazısı",
                                   "“Türküm diyen her şehir, her kasaba ve en küçük Türk köyü Gazianteplileri kahramanlık misali olarak alabilirler.”\n" +
                                   "Gazi Mustafa Kemal Atatürk\n\nKaynak: müze duvar yazısı, harita salonunun alt katı.")
        };

        /// <summary>
        /// Indexed by <see cref="StoryBoard"/>. Brief replaces the board's own instruction when it is not empty:
        /// the wave briefing keeps its own three (one per wave) and gets <see cref="ReserveLine"/> added. Said is the
        /// board's own success line; Won and Gain are its reward banner (the same words as the step's Title and Detail).
        /// </summary>
        public static readonly BoardText[] Boards =
        {
            /* Map */ new("CANLANDIRMA · HARİTA SALONU", "Dedenin yolu", "Halil’in yolunu notlara göre sırayla işaretle; yolu eve ulaştır.",
                               "Çeşme, köprü, meydan, ev: yol doğru.", "Yol doğru", "Emanet Defteri ve birinci şerit sende. Kâtip Sabri’ye koş!"),
            /* Water */ new(TextPast + " · TAŞ ODA", "Su kilidi", "Vanalara dokun; suyu kilide tam güçle ulaştır.",
                               "Su kilide ulaştı: kilit açılıyor.", "Su kilidi açıldı", "Gece sana bir ipucu bırakıyor."),
            /* Telegram */ new("CANLANDIRMA · İŞARET ŞERİDİ", "Yazışma masası", "İki şeridi yan yana koy, dört çarkı ayarla, haberi daktiloyla gönder.",
                               "Daktilo tıkırdadı: haber yola çıktı.", "Haber gönderildi", "Su testisi sende. Cevap geliyor…"),
            /* Supply */ new(TextPast + " · DİORAMA SALONU", "Hasan’ın arabası", "Her yükü kendi boyundaki bölmeye yerleştir; araba dengelensin.",
                               "Araba dengede.", "Araba dengelendi", "Makas ve alet torbası sende. Makası Yusuf Kalfa’ya götür."),
            /* Waves */ new(TextPast + " · KUŞATMA GECESİ", "Dört yön, bir şehir", "",
                               "", "Dedenin gördüğünü gördün", "Kale, minare, çarşı: üçü de aklında."),
            // the three keys turn by themselves, one after another; the board only shows it.
            /* Locks */ new("CANLANDIRMA · HALİL’İN SANDIĞI", "Üç kilit", "Üç anahtar sırayla dönüyor: çeşme, köprü, ev.",
                               "Üç kilit de açıldı.", "Sandık açıldı", "Kapak aralandı: içinde bir defter var.")
        };

        /// <summary>Level start cards (0, 1) and level-won cards (2, 3).</summary>
        public static readonly Card[] Levels =
        {
            new("BİRİNCİ BÖLÜM", "Üç Soru, Üç Anahtar", "Dedenin defteri mühürlü bir teneke sandıkta. Yerini kimse bilmiyor: önce üç soru, sonra üç anahtar."),
            new("İKİNCİ BÖLÜM", "1920’ye Dönüş", "Her anahtar kendi yerinde bir 1920 gecesi açar. Her gece sandığın yerinden bir ipucu bırakır."),
            new("BİRİNCİ BÖLÜM TAMAM", "Üç anahtar sende", "Sandığın yeri hâlâ bilinmiyor. Onu Halil’in mührü gösterecek; mührü görmek için 1920’ye dönmek gerek."),
            new("İKİNCİ BÖLÜM TAMAM", "Defter bulundu", "Sandığı mühründen tanıdın, üç anahtarla açtın. Dedenin defteri artık senin ellerinde.")
        };
        public static readonly string[] LevelNames = { "Üç Soru, Üç Anahtar", "1920’ye Dönüş" };

        // The film in the Sinevizyon and the frame of fiction.
        public const string FilmLabel = "Aile kaydı, 1976 · kurgu";
        public const string FilmSpeaker = TextHalil;
        /// <summary>Index of the film line that tells of the tin box: the seal is glimpsed for a second just before it.</summary>
        public const int FilmSealLine = 3;
        public static readonly Card Fiction = new("", "", "Halil Dede, ailesi, defteri ve emanetçiler kurgudur. Müze, panolar ve tarihler gerçektir.");
        public const string ReenactmentTitle = "CANLANDIRMA BAŞLIYOR";
        public const string ReenactmentBody = "Karşılaşacağın emanetçiler, sandık ve defter kurgudur: dedenin anlattıkları canlandırılıyor. " +
            "Müze, panolar ve tarihler gerçektir.";

        public const string ReenactmentLabel = "canlandırma";       // stays on the wave HUD

        // Menus and results.
        public const string MenuPitch = "Deden Posta Halil’in 1920’de mühürleyip sakladığı defteri bulmak için müzeyi gez, onun gördüklerini gör.";
        public const string CreditsLine = "Kurgu: Halil Dede, ailesi, defteri, sandığı, görevli Nermin Hanım ve emanetçiler\n" +
            "(Nuri Hoca, Zeliha Hanım, Bekir Usta, Kâtip Sabri, Terzi Hanife, Gülsüm Ana, Meryem Abla, Yusuf Kalfa, Arabacı Hasan).\n" +
            "Gerçek: müze, panolar, tarihler.";
        public const string ResultButton = "Devam";
        public const string MenuButton = "Ana menü";
        /// <summary>The objective line while both levels are won and the closing chronology is still owed.</summary>
        public const string EndingObjective = "Şehrin kendi takvimine bak";
        /// <summary>Button under the last date of the closing chronology (the notebook itself was closed in the finale).</summary>
        public const string ChronologyButton = "Devam";
        // Level select ("Bölüm seç"), on the title screen and in the credits: the two starts that do not ride the tram.
        public const string LevelsButton = "Bölüm seç";
        public const string LevelsKicker = "BÖLÜM SEÇ", LevelsTitle = "Hangi bölümden başlayacaksın?",
            LevelsBody = "Seçtiğin bölüm ayrı bir denemede oynanır; asıl kaydın yerinde durur.\nKazandığın yıldızlar kaydına işlenir.";
        public static readonly string[] LevelStarts = { "Birinci Bölüm  ·  filmden sonra", "İkinci Bölüm  ·  1920’ye Dönüş" };

        // The notebook: page headings in the order route, questions, seen, kept. The second page holds Nuri Hoca's
        // questions in Level 1 and Meryem Abla's in Level 2, so its heading names neither.
        public static readonly string[] NotebookHeads = { "Dedenin yolu", "Üç soru", "Gördüklerim", "Emanetler" };
        /// <summary>integration step (hud's seam request): the notebook's return control; the old notebook's own words.</summary>
        public const string NotebookBack = "Göreve dön";
        /// <summary>The three notes of Halil's route as the map board shows them (çeşme before köprü; meydan after köprü, never the çıkmaz; ev after meydan).</summary>
        public static readonly string[] RouteNotes =
        {
            "01  Yola çeşmeden çıkardım; köprü ondan sonra gelir.",
            "02  Köprüyü geçince meydan. Çıkmaza hiç sapmadım.",
            "03  Meydanda oyalanmaz, eve varırdım."
        };
        public const string MapNotesHead = "DEDENİN YOLU";          // heading over the notes on the map board
        public const string WaterGoal = "KİLİT";                    // what the water reaches on the valve board
        /// <summary>The wave briefing's line that presents the reserve as the three loads carried up.</summary>
        public const string ReserveLine = "Yardım stokun hazır: su, bez, alet. Üçünü de sen taşıdın.";

        // The two three-question doors and Hanife's choice.
        public const string FreeAnswer = "Bakıp geleceğim";
        public static readonly string[] WrongAnswer = { "Yanlış. Git, yerinde gör, öyle gel.", "Yanlış. Bak, öyle gel." };
        /// <summary>Shown as the run to Kâtip Sabri starts: the run button is held for the player; the right thumb turns.</summary>
        // there is no run button any more; the run mark above the stick shows the held run.
        public const string RunHint = "Posta koşusu: koşu senin için açık. Çubukla yön ver, öbür başparmağınla dön.";

        // Kandil, losing, stars.
        public static readonly string[] Causes = { "Bakmadan verilen cevap", "Süre doldu", "Kaybedilen dalga", "Yanlış sandık" };
        public const string KandilOut = "Bir kandil söndü";
        public const string KandilLit = "Bir kandil yeniden yandı";
        public const string CollapseTitle = "KANDİLLER SÖNDÜ";
        public const string CollapseBody = "Canlandırma dağıldı. Müze yerinde duruyor; yeniden gel.";
        public const string ContinueButton = "Son kapıdan sürdür";
        public const string RestartButton = "Bölümü baştan oyna";
        public const string RestartPause = "Bölümü yeniden başlat";
        public static readonly string[] StarNotes =                 // indexed by stars 0 to 3
        {
            "",
            "Yol tamam; ama kandiller çok söndü ya da son kapıdan sürdürdün. Bölümü baştan oynarsan üç yıldız mümkün.",
            "Bir ya da iki kandil söndü. Hiçbirini söndürmeden bitirirsen üç yıldız senin.",
            "Tek kandil bile sönmedi: üç yıldız."
        };
        /// <summary>First line of the wave retry sheet after a lost wave. {0}: kandil left.</summary>
        public const string WaveLostNote = "Bir kandil söndü  ·  {0} kandil kaldı.";
        /// <summary>Kicker of the card that shows a clue as its moment ends. {0}: 1 to 3.</summary>
        public const string ClueKicker = "İPUCU {0}/3";

        // The finale.
        /// <summary>What is wrong with the mark of a box that is not Halil's. Indexed by box 0 to 2; the seal box has none.</summary>
        public static readonly string[] BoxWrong =
        {
            "Bu damgada kemerin altı boş. Halil’in mühründe kemerin altından su akar: üç dalga.",
            "",
            "Bu damgada kemer yok. Halil’in mühründe dalgaların üstünde bir kemer durur."
        };
        /// <summary>The card a box opens before it is chosen: kicker, and its two buttons. Title and body are the box's row of Spots.</summary>
        public const string BoxKicker = "CANLANDIRMA  ·  SANDIK", BoxConfirm = "Bu sandığı aç", BoxLeave = "Geri";
        /// <summary>The grandfather's last line, verbatim: the same string the old closing ended on.</summary>
        public static string NotebookLastLine => Closing[Closing.Length - 1].line;

        // Photographs.
        public const string PhotoHint = "Konuyu çerçevenin ortasına al, deklanşöre bas.";
        /// <summary>Indexed by <see cref="SubjectId"/>: what the viewfinder names when the subject is in frame.</summary>
        public static readonly string[] Subjects =
        {
            "Altın çerçeveli portre: mavi ceketli adam", "Altın çerçeveli resim: fişeklikli savunmacı", "Ahşap tekerlekli top", "Kabartma harita",
            "Belge duvarı", "Kayıt defteri vitrini", "Üniformalar", "Başlıklar"
        };

        #endregion

        #region PART B: spoken and long text (narrative dialogue and localization)

        /// <summary>
        /// What is said at each step, in the order of <see cref="StepId"/>: the lines of the step itself, said when it is
        /// performed and before the player acts (four at most, no empty entry), and what the person says at the same site
        /// while it cannot be done yet. A step that opens a board holds what is said BEFORE the board. What is said after
        /// an outcome is in <see cref="TextAfter"/> (region PROPOSED SHAPES), never here.
        /// </summary>
        private static readonly (string[] lines, string[] wait)[] TextSpoken =
        {
            // Level 1
            /* Arrive */ (TextNone, TextNone),
            /* Ticket: Nermin Hanım, the museum's own voice. No date and no figure: she is no panel. */
            (new[]
            {
                "Hoş geldiniz. Halil Dede’nin torunu siz olmalısınız.",
                "Ailenizin müzeye emanet ettiği kayıt Sinevizyon’da hazır. Buyurun, biletiniz.",
                "Defteri bizde aramayın: müzenin kayıtlarında böyle bir defter yok. Dedenizin çocukluğunda burada müze de yoktu.",
                "Ne vardı, giriş katındaki pano söyler. Filmden sonra canlandırma başlar: gönüllülerimiz dedenizin anlattığı kişileri canlandırır."
            }, One("Hoş geldiniz. Bir dakika; biletinizi hazırlıyorum.")),
            /* Film: its lines are the table Film */ (TextNone, TextNone),
            /* Quiz1: Nuri Hoca's intro, said before the first question (his closing lines are TextAfter(Quiz1)).
               Wait is said when every open question is shut by a wrong guess. */
            (new[]
            {
                "Dur bakalım. Halil’in torunu musun? O da böyle gelirdi: koşarak, cevabı bilmeden.",
                "Arşivin kapısı bende. Deden “önce gördüklerimi görsün” demiş; öyleyse sana üç sorum var.",
                "Cevaplar bende değil, duvarlarda: ikisi üst katta, biri şu geçidin yanındaki duvarda.",
                "Bilmiyorsan uydurma. Git, bak, gel. Bakmak ayıp değil; uydurmak ayıp."
            }, One("Kapalı kalan sorunun cevabı yerinde duruyor. Git, yerinde gör; öyle gel.")),
            /* BekirAsk */
            (new[]
            {
                "Anahtarlardan biri bende: çeşme işaretli. Ama önce bir resim isterim.",
                "Altın çerçevede bir portre: mavi ceketli, ak bıyıklı, yakasında madalya olan yaşlıca bir adam.",
                "Fişeklikli savunmacının resmiyle karıştırma; o da altın çerçevede. Kameranla çek, bana göster."
            }, One("Önce hocanın kapısından geç evladım.")),
            /* BekirGive: the label gives the name only, so he says the name only. */
            (new[]
            {
                "Müze etiketine göre bu, Ali Şefik Özdemir Bey.",
                "Tanımadan geçme derim. Al, çeşme işaretli anahtar senin."
            }, One("Resim gelmeden anahtar çıkmaz. Altın çerçeve, mavi ceket, ak bıyık, yakada madalya.")),
            /* HanifeAsk: her three words; the choice follows (HanifeReplies, HanifeAnswers). */
            (One("Bana silahı getir."), One("Önce hocanın kapısından geç.")),
            /* HanifeGive */
            (new[]
            {
                "Panoya göre kadınlar fişek doldurdu, siper kazdı; boş kovanlar İmalât-ı Harbiye’de yeniden dolduruldu.",
                "Şehrin asıl silahı buydu: el birliği.",
                "Al, ev işaretli anahtar. Şu kese de sende dursun: içinde boş kovan var, canlandırma kopyası. Etiketini oku."
            }, One("Resim gelmeden olmaz. Tekerlekleri ahşap, kalkanı yok, önünde kum torbaları.")),
            /* SabriAsk */
            (new[]
            {
                "Vitrindeki defter gerçektir; ona el sürülmez. Benim aradığım bizim Emanet Defteri: kopya.",
                "Üst katta kaldı; korkuluğun başındaki Zeliha Hanım’dadır. Getir; kayda geçmeden anahtarı veremem."
            }, One("Önce hocanın kapısından geç.")),
            /* ZelihaMap: before the board (her send-off once the route is right is TextAfter(ZelihaMap); the run starts
               after it). Wait is what she says on the first trip upstairs. */
            (new[]
            {
                "Emanet Defteri bende. Kâtip “yolu bilene verilsin” der; önce yolu göster.",
                "Korkuluktan aşağı bak: dedenin yolunu zemindeki haritada kur."
            }, new[]
            {
                "Hocanın sorularının cevabı panolarda. Sarı rakamlara iyi bak.",
                "Bende de bir emanet durur; ama isteyeni daha gelmedi."
            }),
            /* SabriGive: right whether the run was on time or late. The keepers put his opener before these lines once
               it has a shape (TextSabriOnTime or TextSabriLate, by Flag.RunLate); until then these lines alone. */
            (new[]
            {
                "Ver bakalım… Kayda geçti: “Teneke sandık. Teslim: yolu bilene.”",
                "Al, köprü işaretli anahtar. Yolu bilen sensin."
            }, One("Emanet Defteri gelmeden anahtar veremem. Üst katta, korkuluğun başında, Zeliha Hanım’da.")),
            /* GulsumAsk: she hands over the second strip herself. */
            (new[]
            {
                "Halil’imin torunu musun? Gel evladım. Okumam yazmam yok; haber salacak birini bekliyorum.",
                "Kızım Meryem’den günlerdir ses yok. Beni kızımla konuştur.",
                "İşaretin bir yarısı bende durur: al, bu şerit senin. Öbür yarısı sende olmalı.",
                "Şu yazışma masasında iki şeridi birleştir; haber kızıma gitsin."
            }, One("Önce arşivin üç anahtarını topla evladım.")),
            /* Telegram: the board opens at once, with no talk, so nothing is said when the step is performed (the seam's
               stand-in would say Lines BEFORE the board). Gülsüm Ana's words after the reply are TextAfter(Telegram) and,
               until that has a shape, her Keepers[Gulsum].Nothing. Wait: the desk before she has handed over her strip. */
            (TextNone, One("Gel evladım, önce benimle konuş; şeridin öbür yarısı bende.")),

            // Level 2
            /* Moment1 */ (TextNone, TextNone),
            /* WaterLock */ (TextNone, TextNone),
            /* Quiz2: Meryem Abla's intro, said before the first question (her closing lines are TextAfter(Quiz2); until
               that has a shape she says nothing more, as she still owes moment 2). Wait as at the first door. */
            (new[]
            {
                "Anamın haberi ulaştı; demek seni o yolladı. Testi sende kalsın.",
                "Mührü soruyorsun. Gösteririm; ama Halil “önce gördüklerimi görsün” demiş.",
                "Öyleyse üç sorum var. Bilmiyorsan uydurma; bak, öyle gel."
            }, One("Kapalı kalan sorunun cevabı duruyor: panoda, kesenin etiketinde, defterindeki notta. Bak, öyle gel.")),
            /* Moment2: said at her side before the key is turned (read by the module). */
            (new[]
            {
                "Sözümde dururum. Çevir anahtarı; Halil’in gördüğünü sen de gör.",
                "O gecede Yusuf Kalfa’yla Arabacı Hasan küs. Önce Yusuf Kalfa’ya uğra."
            }, One("Önce üç soruyu bitirelim.")),
            /* YusufAsk: inside moment 2 he speaks to someone who belongs to that night. Wait is said today, before the key. */
            (new[]
            {
                "Hah, geldin. Tezgâh durdu; makasım yok.",
                "Arabacı Hasan aldı, “akşama getiririm” dedi. Hangi akşam, demedi.",
                "Koş, makası getir; sargı bezini kesip vereyim."
            }, One("Benim işim o geceyle. Önce Meryem Abla’yla konuş; anahtar onun yanında döner.")),
            /* HasanCart: before the cart board (his closing words once the cart is balanced are TextAfter(HasanCart)). */
            (new[]
            {
                "Makas bende, evet. Teker kırıldı; onunla ip kesiyordum.",
                "Önce yükümü dengele. Dengesiz araba ilk virajda devrilir."
            }, One("Araba daha hazır değil. Önce Yusuf Kalfa’ya uğra; lafı ondan dinle.")),
            /* YusufGive */
            (new[]
            {
                "Geç oldu ama geldi. Hasan’a söyle… neyse, söyleme.",
                "Al bezi: ben dokurum, Meryem sarar."
            }, One("Makas gelmeden bez kesilmez. Hasan arabasının başında.")),
            /* Moment3 */ (TextNone, TextNone),
            /* Waves */ (TextNone, TextNone),
            /* Seal: the grandfather's voice over young Halil pressing his seal on the lid. Two lines, no figure. */
            (new[]
            {
                "O gece defteri teneke sandığa koydum. Kapağına kendi mührümü bastım: bir kemer, altında üç dalga.",
                "Bu mührü iyi belle. Sandığı ondan tanıyacaksın."
            }, TextNone),
            /* Box */ (TextNone, TextNone),
            /* Locks */ (TextNone, TextNone),
            /* Notebook: its two lines are NotebookFirstPage and NotebookLastLine */ (TextNone, TextNone)
        };

        /// <summary>
        /// Indexed by <see cref="StepId"/>. A step id appended to Quest.cs before its words are written gets a placeholder
        /// row (counted by <see cref="Unwritten"/>) instead of an exception: StoryScript is read by every mode of the game,
        /// the title screen included, and a failing type initializer would take all of it down.
        /// </summary>
        public static readonly StepText[] Steps = Fill(Quest.StepCount, i => i < TextSteps.Length && i < TextSpoken.Length
            ? new StepText(TextSteps[i].speaker, TextSpoken[i].lines, TextSteps[i].button, TextSpoken[i].wait,
                TextSteps[i].label, TextSteps[i].objective, TextSteps[i].goal, TextSteps[i].title, TextSteps[i].detail)
            : new StepText(Todo, TextNone, ResultButton, TextNone, Todo + " " + (StepId)i, Todo, Todo, Todo, ""));

        /// <summary>
        /// Indexed like Quest.Questions: 0-6 Nuri Hoca, 7-13 Meryem Abla. Answer 0 is the right one. Every question
        /// names where its answer is written. Rows 0, 1, 2 and 7, 8, 9 are the base set, asked on every play while
        /// Quest.Pool is off. Rows 3 to 6 and 10 to 13 are the replay POOL: written from the team's drafts, not yet
        /// finalized during content review, and never asked until Quest.Pool is switched on.
        /// </summary>
        public static readonly QuestionText[] Questions =
        {
            // Nuri Hoca, base
            new("Giriş katındaki panoya göre bu müze bugün hangi eski yapının yerinde duruyor?",
                new[] { "Ayntâb Redif Deposu", "Eski tren garı", "Tuz Hanı", "Amerikan Hastanesi" },
                "Üst kat (giriş katı)", "Üst kat, beyaz maketin arkasındaki kırmızı başlıklı pano"),
            new("“1920 Öncesi Gaziantep” panosuna göre şehirde kaç okul vardı?",
                new[] { "45", "13", "31", "310" },
                "Üst kat", "Üst kat, ışıklı pano: sarı rakamlar"),
            new("Arşiv geçidinin yanındaki duvar yazısına göre her Türk şehri Gazianteplileri neyin misali olarak alabilir?",
                new[] { "Kahramanlık", "Sabır", "Cömertlik", "Çalışkanlık" },
                "Alt kat", "Alt kat, arşiv geçidinin yanındaki büyük duvar yazısı"),
            // Nuri Hoca, POOL (unsigned)
            new("Alt kattaki büyük duvar yazısının imzasına göre bu söz kimindir?",
                new[] { "Gazi Mustafa Kemal Atatürk", "Şahin Bey", "Özdemir Bey", "Kılıç Ali Bey" },
                "Alt kat", "Alt kat, arşiv geçidinin yanındaki duvar yazısı: imza satırı"),
            new("Zemin haritasının yanındaki panonun kırmızı başlığında ne yazar?",
                new[] { "Haritada Gösterilen Yerler", "Savunma Hatları", "Cephe Planı", "Mahalle Rehberi" },
                "Alt kat", "Alt kat, zemin haritasının yanındaki kırmızı başlıklı pano"),
            new("Giriş katındaki panoya göre Redif Deposu hangi derenin kenarına kurulmuştu?",
                new[] { "Alleben Deresi", "Fırat", "Sacır", "Nizip Çayı" },
                "Üst kat (giriş katı)", "Üst kat, beyaz maketin arkasındaki pano"),
            new("İstasyon tabelasına göre müzeye gelirken tramvaydan hangi durakta indin?",
                new[] { "15 Temmuz", "25 Aralık", "Kale", "Panorama" },
                "Tramvay durağı", "Tramvay durağı: istasyon tabelası"),
            // Meryem Abla, base
            new("Resim galerisinin sonundaki panoya göre savunmada kurulan iki taburun adı nedir?",
                new[] { "Yıldırım ve Şimşek", "Fırtına ve Kasırga", "Kartal ve Doğan", "Ay ve Yıldız" },
                "Resim galerisi", "Resim galerisinin sonu, diorama geçidinden önceki kırmızı başlıklı pano"),
            new("Panoya göre boş kovanlar nerede yeniden doldurulurdu?",
                new[] { "İmalât-ı Harbiye", "Tophane-i Âmire", "Baruthane", "Darphane" },
                "Emanetlerin arasında", "Boş kovan kesesinin etiketi (Emanetler) ya da taş geçidin panoları"),
            new("“Kadınlar” panosuna göre kadınlar ve çocuklar ateş altında savaşanlara ne taşıdı?",
                new[] { "Kovalarla su", "Top mermisi", "Kum torbası", "Telgraf teli" },
                "Defterinde: Gördüklerim", "Gördüklerim’de Gülsüm Ana’nın sözü ya da taş geçitteki “Kadınlar” panosu"),
            // Meryem Abla, POOL (unsigned; each is drawn only when its card has been opened)
            new("“Çeteler” panosuna göre direniş boyunca şehir kaç semte ayrılmıştı?",
                new[] { "27", "4", "12", "41" },
                "Taş geçit", "Taş geçidin panoları: “Çeteler”"),
            new("“Milli Mücadele’de Güney Cephesi” panosuna göre Meclis, Antep’e hangi unvanı verdi?",
                new[] { "Gazi", "Kahraman", "Şanlı", "Muzaffer" },
                "Arşiv", "Arşiv girişi: “Milli Mücadele’de Güney Cephesi” panosu"),
            new("Portreler duvarının üstündeki tabelaya göre bu geçidin adı nedir?",
                new[] { "Kahramanlar Geçidi", "Şehitler Yolu", "Gaziler Koridoru", "Hatıra Salonu" },
                "Portreler geçidi", "Portreler duvarı: tavandan asılı tabela"),
            new("Arşivdeki kabartma haritanın yanındaki panoya göre harita neyi anlatır?",
                new[] { "Gaziantep Savunması’nı", "Batı Cephesi’ni", "Halep vilayet yollarını", "Fırat sulama planını" },
                "Arşiv", "Arşiv, kabartma haritanın yanındaki pano")
        };

        /// <summary>
        /// Text of exhibit cards the approved story adds or corrects: number, title, body. A card not listed keeps
        /// its generated text. The title is also the button over the card and, for the three new cards (24, 25,
        /// 26), the title the generator gives the site. The body replaces the whole card text, so it ends with
        /// its own source line ("Kaynak: …").
        /// </summary>
        public static readonly (int number, string title, string body)[] Cards =
        {
            (2, "Zaman çizgisi",
                "Zaman çizgisi, bölgenin tarihini Neolitik Çağ’dan Türkiye Cumhuriyeti’ne kadar çağ çağ sıralar.\n" +
                "Yalnız savunma yıllarını değil, binlerce yılı gösterir.\n\n" +
                "Kaynak: Panorama 25 Aralık Müzesi  ·  zaman çizgisi panosu."),
            (3, "Harita panosu",
                "Panonun kırmızı başlığı: “Haritada Gösterilen Yerler”.\n" +
                "Zemin haritasındaki numaralı yerleri sıralar; simgelerin değil, yerlerin listesidir.\n\n" +
                "Kaynak: müze panosu “Haritada Gösterilen Yerler”."),
            (5, "Kabartma harita",
                "Kabartma harita, Ocak 1920 – Şubat 1921 arasındaki Gaziantep Savunması’nı anlatır.\n" +
                "Numaralı daireler yandaki panoda açıklanır.\n\n" +
                "Kaynak: müze panosu “Gaziantep Savunması Harita Bilgileri (Ocak 1920 – Şubat 1921)”."),
            (10, "Taş geçidin panoları",
                "Taş geçitteki ışıklı panolar savunmanın insanlarını anlatır.\n" +
                "Kadınlar ve çocuklar ateş altında kovalarla su taşıdı.\n" +
                "Kadınlar fişek doldurdu, siper kazdı.\n" +
                "Boş kovanlar İmalât-ı Harbiye’de yeniden doldurulurdu.\n" +
                "Direniş boyunca şehir 27 semte ayrılmıştı.\n\n" +
                "Kaynak: müze panoları “Kadınlar”, “Çocuklar” ve “Çeteler”."),
            (11, "Portreler",
                "Bu geçidin tavandan asılı tabelasında “Kahramanlar Geçidi” yazar.\n" +
                "Duvarı portreler kaplar; her biri adıyla anılır.\n\n" +
                "Kaynak: Panorama 25 Aralık Müzesi  ·  geçit tabelası."),
            (15, "Yıldırım ve Şimşek",
                "Panonun kırmızı başlığı: “Yıldırım ve Şimşek Taburları”.\n" +
                "Savunma için Yıldırım ve Şimşek adlı iki tabur kuruldu.\n\n" +
                "Kaynak: müze panosu “Yıldırım ve Şimşek Taburları”."),
            (16, "Üç diorama",
                "Bu salonda üç diorama yan yana durur.\n" +
                "Her biri savunma günlerinden bir sahneyi küçük ölçekte canlandırır; fotoğraf kaydı değil, temsildir.\n\n" +
                "Kaynak: Panorama 25 Aralık Müzesi  ·  diorama salonu."),
            (24, "Redif Deposu",
                "Müze, Alleben Deresi kıyısındaki eski Ayntâb Redif Deposu’nun yerinde durur.\n" +
                "Depo, Antep savunmasında bombardımanla harap olmuştu.\n\n" +
                "Kaynak: müze panosu “Redif Deposu’ndan Panorama 25 Aralık’a”."),
            (25, "Güney Cephesi",
                "Panoya göre Antep 25 Aralık 1921’de işgalden kurtuldu.\n" +
                "Fransızlar 1921 Ankara Antlaşması’yla bölgeden çekildi.\n" +
                "Meclis Şubat 1921’de Antep’e “Gazi” unvanını verdi.\n" +
                "(Antlaşmanın günü, 20 Ekim 1921, kapanış kaynakçasındandır.)\n\n" +
                "Kaynak: müze panosu “Milli Mücadele’de Güney Cephesi”."),
            (26, "Şahin Bey",
                "Antep savunmasında yer alan Şahin Bey, 28 Mart 1920’de Elmalı Köprüsü’nde yaşamını yitirdi.\n\n" +
                "Kaynak: Gaziantep Valiliği · Gaziantep Tarihi.")
        };

        /// <summary>What a source shows when it is read, copied into the notebook under "Gördüklerim". Indexed by <see cref="SourceId"/>.</summary>
        public static readonly string[] Sources =
        {
            /* Redif */ "Giriş katındaki pano, “Redif Deposu’ndan Panorama 25 Aralık’a”: müze, Alleben Deresi kıyısındaki Ayntâb Redif Deposu’nun yerinde durur.",
            /* Schools */ "“1920 Öncesi Gaziantep” panosu, sarı rakamlar: 2.849 İşyeri · 45 Okul · 13 Resmî Bina · 310 İbadethane · 14.951 Hane.",
            /* Quote */ "Duvar yazısı: “Türküm diyen her şehir, her kasaba ve en küçük Türk köyü Gazianteplileri kahramanlık misali olarak alabilirler.”",
            /* Legend */ "Zemin haritasının yanındaki pano, kırmızı başlık: “Haritada Gösterilen Yerler”.",
            /* Station */ "İstasyon tabelası: 15 Temmuz.",
            /* Calendar */ "“Milli Mücadele’de Güney Cephesi” panosu: Antep 25 Aralık 1921’de işgalden kurtuldu; Meclis Şubat 1921’de Antep’e “Gazi” unvanını verdi.",
            /* Taburlar */ "Resim galerisinin sonundaki pano, kırmızı başlık: “Yıldırım ve Şimşek Taburları”.",
            /* PouchTag */ "Boş kovan kesesinin etiketi: “" + TextTag + "”",
            /* WaterNote */ "Gülsüm Ana’nın sözü: “" + TextWater + "”",
            /* KastelPanel */ "Taş geçidin panoları: kadınlar ve çocuklar kovalarla su taşıdı; boş kovanlar İmalât-ı Harbiye’de dolduruldu; şehir 27 semte ayrılmıştı.",
            /* Portraits */ "Portreler duvarının üstündeki tabela: “Kahramanlar Geçidi”.",
            /* Relief */ "Kabartma haritanın yanındaki pano: “Gaziantep Savunması Harita Bilgileri (Ocak 1920 – Şubat 1921)”."
        };

        /// <summary>
        /// Indexed by moment 1 to 4; entry 0 is unused. Clue is verbatim. Back is the line under the clue on its
        /// card (moments 1 to 3) and the hint as the hall returns to today (moment 4, whose "clue" is the seal).
        /// </summary>
        public static readonly MomentText[] Moments =
        {
            new(new Card("", "", ""), "", ""),
            new(new Card(TextPast, "Su", "Taş odanın lambaları sönüyor. Karanlık basmadan doğru oyuğu bul, su kilidini aç."),
                TextClue1, "Taş oda bugüne döndü. Diorama geçidi artık sana açılır."),
            new(new Card(TextPast, "Araba", "Tezgâh durmuş, araba yüksüz, iki usta küs. Arayı sen bul."),
                TextClue2, "Diorama salonu bugüne döndü. Panorama tüneli artık sana açılır."),
            new(new Card(TextPast, "Kuşatma Gecesi", "Deden sana üç yer gösterecek. Çevrene bak; üçünü de gör."),
                TextClue3, "Gece henüz bitmedi: seni son bir yere götürüyor."),
            new(new Card(TextPast, "Mühür", "Taş oda, o gece. Posta Halil defterini sandığa koyuyor."),
                "Halil’in mührü: " + TextSeal + ".", "Bugüne döndün. Sandıklardan yalnız biri Halil’in mührünü taşıyor.")
        };

        /// <summary>
        /// Halil's subtitle lines: shown once per session as a hint line (ui.Hint) when the visitor first
        /// stands in the sample range, after the step given (-1: after the film). Optional: the first cut.
        /// Ranges are Route.json samples: the upper ring; the archive past its rope; the mouth of the portraits
        /// passage (it ends 3.6 m before the red room's stand: nothing is said in the red room); the paintings;
        /// the dioramas before Meryem Abla; the tunnel; the ring from the top of the stair to the rail.
        /// </summary>
        public static readonly (int from, int to, int after, string line)[] Whispers =
        {
            (3600, 3880, -1, "Hocam “bakmadan yazma” derdi. Bak, sonra yaz."),
            (4975, 5050, (int)StepId.Quiz1, "Kâtip her şeyi yazdırırdı. Yazmayı biraz da ondan gördüm; hocam duymasın."),
            (5793, 5822, -1, "Bu duvardakileri ben anlatamam. Onları şehir anlatır."),
            (6860, 6990, -1, "Ressam olsam bunları çizerdim. Olamadım, yazdım."),
            (7316, 7372, -1, "Yusuf Kalfa’yla Hasan bir gün küs, bir gün barışıktı. Arayı hep ben bulurdum."),
            // was "Bu yolu koşarak çıkardım. …", which put Halil in today's tunnel against Nermin Hanım's "burada müze de yoktu".
            (7630, 7760, -1, "O gece hep koşardım. Sen yürü; acelesi olan bendim."),
            (7900, 8128, -1, "İşte şehir. Dört yana bak; hiçbirini unutma.")
        };

        /// <summary>
        /// The three looks of moment 3 (the ending approved on 25 Nov 2026, "look, then read"): the grandfather asks the
        /// visitor to look at three places on the panorama canvas. Ask is the task line, Pin the label on the canvas,
        /// Line what he says once the place has been looked at. His lines are a boy's own memories of the places,
        /// never a statement about the events. Where the places are on the canvas: MuseumGaze.GazeStrip, same order.
        /// </summary>
        public static readonly (string Ask, string Pin, string Line)[] Looks =
        {
            ("Kaleye bak", "Kale", "Kale. Her sabah önce ona bakardım; yerindeyse yola çıkardım."),
            ("Taş minareye bak", "Minare", "O minareyi her yerden görürdüm. Yolumu şaşırınca ona bakardım."),
            ("Kemerli çarşıya bak", "Kemerli çarşı", "Kemerli çarşı. Her gün o kemerlerin altından geçerdim. Damgamdaki kemer, o kemerdir.")
        };

        /// <summary>The film: seven lines, one still each. Line <see cref="FilmSealLine"/> tells of the tin box; the last one ends on the question.</summary>
        public static readonly string[] Film =
        {
            "Adım Halil. 1920’de on iki yaşındaydım; bana “Posta Halil” derlerdi.",
            "Mahalleden mahalleye haber taşırdım. Yolum belliydi: çeşme, köprü, meydan, ev. Meydanda oyalanmaz, çıkmaza hiç sapmazdım.",
            "Hocam “gördüğünü yaz” derdi. Yazdım: suyu taşıyan anamı, yarayı saran ablamı, kâtibi, terziyi, ustaları.",
            "Bir gece defteri teneke bir sandığa koydum, kapağına kendi mührümü bastım. Alleben kıyısındaki eski deponun bir oyuğuna bıraktım.",
            "Depo bombardımanda harap oldu; sandığı bir daha bulamadım. O deponun yerinde bugün ne duruyorsa, defterim oradadır.",
            "Bulan olursa hemen açmasın. Önce benim gördüklerimi görsün; sonra okusun.",
            "Ömrüm yetmedi, bulamadım. Şimdi soru senin: sandık nerede?"
        };

        /// <summary>
        /// The message the correspondence board sends, and the reply that types itself out. The reply names the
        /// seal, seeing, Meryem and the dioramas (story script, step 1.16).
        /// </summary>
        public const string Sent = "ANAN İYİ. HALİL’İN TORUNU YANIMDA; SANDIĞI ARIYOR. GÜLSÜM",
            Reply = "İYİYİM ANA. SANDIK HALİL’İN KENDİ MÜHRÜYLE MÜHÜRLÜ; ANCAK ONUN GÖRDÜĞÜNÜ GÖREN TANIR. NASIL GÖRÜLÜR, BEN BİLİRİM. TORUN DİORAMALARA GELSİN. MERYEM";

        /// <summary>Terzi Hanife's choice: three replies (the third is the right one) and what she says to each. No kandil is at stake.</summary>
        public static readonly string[] HanifeReplies = { "Vitrinden bir tüfek alayım.", "Silahım yok.", "Vitrinden silah alınmaz. Resmini getirebilirim." };
        public static readonly string[] HanifeAnswers =
        {
            "Camın ardındaki müzenindir; kimsenin eli değmez. Bir daha düşün.",
            "Olmasın zaten. Ama gözün var; bir daha düşün.",
            "Doğru bildin. Tarif vereyim: tekerlekleri ahşap, kalkanı yok, önünde kum torbaları. Resmini çek, getir."
        };
        /// <summary>A wrong picture is refused at no cost: Bekir Usta, Terzi Hanife.</summary>
        public static readonly string[] WrongPhoto =
        {
            "Bu o değil. Aradığım adam mavi ceketli; yakasında madalya var.",
            "Bu değil. Tekerlekleri ahşap olacak; önünde kum torbaları duracak."
        };

        /// <summary>The notebook's first page, in the grandfather's hand. Its last line is <see cref="NotebookLastLine"/>.</summary>
        public const string NotebookFirstPage = "Posta Halil’in defteridir. 1920. Hocam “gördüğünü yaz” dedi. Yazıyorum.";

        #endregion

        #region PROPOSED SHAPES 

        // Each kept the name it asked to become (rule K11: prefix "Text"); the build pipeline changed "private" to "public"
        // (MERGE-LOG.md, seam requests). The keepers read them: KeepersAfterShape(id) => StoryScript.TextAfter(id), and
        // KeepersSabriOpener(late) => late ? StoryScript.TextSabriLate : StoryScript.TextSabriOnTime. Lives reads
        // TextCreditsSummary in QuestCredits.

        /// <summary>
        /// What a person says AFTER the outcome of a step, in order: Nuri Hoca and Meryem Abla once their third answer is
        /// right, Zeliha Hanım's send-off once the route is right (the run starts after it), Arabacı Hasan once the cart is
        /// balanced, Gülsüm Ana once the reply has typed itself out. Four lines at most each; no other step has any.
        /// </summary>
        public static readonly (StepId step, string[] lines)[] TextAfterLines =
        {
            (StepId.Quiz1, new[]
            {
                "Üçü de doğru. Demek sandığın nerede saklandığını da anladın: bu çatının altında.",
                "Yerini kimse bilmez. İçerideki üç emanetçi birer anahtar tutar; her biri senden bir iş ister.",
                "İçeride resim isteyen olur; cebindeki telefon işini görür."
            }),
            (StepId.ZelihaMap, new[]
            {
                "Al defteri; arasından bir de şerit çıktı.",
                // was "… Deden bu merdiveni koşarak inerdi.", which put Halil on today's stair.
                "Kâtip’in lambası sönmeden yetiştir. Deden de haberi hep koşarak götürürmüş."
            }),
            (StepId.Telegram, new[]
            {
                // was "… Kızım gösterir; dioramalara git.", but Level 2 begins in the stone room below.
                "Duydun evladım: mühür. Kızım gösterir; ama önce taş odaya in, çeşme anahtarın orada döner.",
                "Şu testiyi de ona götür.",
                TextWater
            }),
            (StepId.Quiz2, new[]
            {
                "Üçü de doğru. Halil haklıymış: bakan görür.",
                // VOICE 25 Nov 2026: was "Mührü anlatmakla olmaz; … Köprü anahtarın hazırsa yanımda çevir.", which the speech model
                // could not say right in four takes ("anahtarını hazırsan anında"), so the game showed it with no voice. Same meaning.
                "Halil’in damgasını anlatmakla olmaz; o geceyi görmen gerek. Köprü anahtarı sendeyse gel, yanımda çevir."
            }),
            (StepId.HasanCart, new[]
            {
                "Al makası. Yusuf’a de ki kusura bakmasın.",
                "Alet torbası da senin olsun."
            })
        };

        /// <summary>The lines said after the outcome of <paramref name="id"/>, or null for a step that has none.</summary>
        public static string[] TextAfter(StepId id)
        {
            foreach (var row in TextAfterLines) if (row.step == id) return row.lines;
            return null;
        }

        /// <summary>Kâtip Sabri's first words as the register arrives, put before Steps[SabriGive].Lines: in time, or after the run clock ran out (Flag.RunLate).</summary>
        public const string TextSabriOnTime = "Tam vaktinde.",
            TextSabriLate = "Lamba söndü; karanlıkta kayıt düşülmez. Yeniden yaktım.";

        /// <summary>
        /// A sentence for the credits, before <see cref="CreditsLine"/>: what was done. Optional; the lives delivery's
        /// QuestCredits already replaces the old story's "Üç tanık dinlendi, …" with CreditsLine.
        /// </summary>
        public const string TextCreditsSummary = "Üç soru cevaplandı, üç anahtar toplandı, dört gece görüldü. Sandık mühründen tanındı; defter bulundu.";

        /// <summary>
        /// integration step, 22 November 2026 (lives' seam request): the save line of the title screen and the credits,
        /// {0} the level name, {1} and {2} the best stars of Level 1 and Level 2. Digits only, no star glyph.
        /// </summary>
        public const string MenuResults = "{0}   ·   1. Bölüm {1}/3   ·   2. Bölüm {2}/3";

        /// <summary>integration step: the old credits' last line, verbatim from Notebook.ShowCredits, kept in the approved story's credits.</summary>
        public const string CreditsProject = "Panorama 25 Aralık Müzesi’nden esinlenen bir bitirme projesi.";

        /// <summary>
        /// integration step (text's request): three old board lines of MuseumPuzzles.cs that the approved story still shows, reworded
        /// only where they were untrue there. The map's notes are the grandfather's route, not witnesses' words ({0}: the note's
        /// name); the water reaches a lock (WaterGoal "KİLİT"), not a passage; the cart adds nothing to a stock any more.
        /// </summary>
        public const string MapMismatch = "Yol dedenin notlarına uymuyor. {0} notu yeniden oku.";
        /// <summary>Indexed: water lost to the side branch, water standing at the drain, water split in two, all the water through.</summary>
        public static readonly string[] WaterSays =
        {
            "Su yan koldan bostana kaçıyor; kilit kuru.",
            "Su tahliye vanasında birikiyor; kilit kuru.",
            "Su ikiye bölünüyor: kilide ulaşan akış zayıf.",
            "Bütün su kilide akıyor…"
        };
        public const string SupplyIdle = "";
        public const string SupplyHelped = "Yardımla yerleşti.";

        /// <summary>Every proposed line in one place: their only reader until a shape exists (it keeps the compiler from calling them unused).</summary>
        private static System.Collections.Generic.IEnumerable<string> TextProposed()
        {
            foreach (var row in TextAfterLines) foreach (string line in TextAfter(row.step)) yield return line;
            yield return TextSabriOnTime;
            yield return TextSabriLate;
            yield return TextCreditsSummary;
        }

        #endregion

        /// <summary>
        /// How many strings a first play can show still hold a placeholder of the seam (they begin with
        /// <see cref="Todo"/>), plus one for each of the three new exhibit cards (24, 25, 26) that
        /// <see cref="Cards"/> does not list yet. Whispers are optional and not counted; while Quest.Pool
        /// is off the eight pool questions are not counted either. the module brings this to 0
        /// and the proofs assert it.
        /// </summary>
        public static int Unwritten()
        {
            int count = 0;
            foreach (var t in Steps) count += Raw(t.Speaker, t.Button, t.Label, t.Objective, t.Goal, t.Title, t.Detail) + Raw(t.Lines) + Raw(t.Wait);
            for (int q = 0; q < Questions.Length; q++)
            {
                if (!Quest.Pool && !Quest.Questions[q].Base) continue;
                count += Raw(Questions[q].Ask, Questions[q].Loose, Questions[q].Exact) + Raw(Questions[q].Answers);
            }
            foreach (var t in Items) count += Raw(t.Name, t.Note, t.Icon);
            foreach (var t in Gates) count += Raw(t.Plaque, t.Needs, t.Opened);
            foreach (var t in Keepers) count += Raw(t.Name, t.Plate, t.Nothing);
            for (int i = 0; i < Spots.Length; i++)
                if (i != (int)SpotId.AlcoveFirst) count += Raw(Spots[i].Label, Spots[i].Title, Spots[i].Body);
            for (int i = 1; i < Moments.Length; i++)
                count += Raw(Moments[i].Enter.Kicker, Moments[i].Enter.Title, Moments[i].Enter.Line, Moments[i].Clue, Moments[i].Back);
            foreach (var t in Boards) count += Raw(t.Kicker, t.Title, t.Brief, t.Said, t.Won, t.Gain);
            for (int number = 24; number < Quest.CardCount; number++)
            {
                bool listed = false;
                foreach (var card in Cards) listed |= card.number == number;
                if (!listed) count++;
            }
            foreach (var card in Cards) count += Raw(card.title, card.body);
            foreach (var card in Levels) count += Raw(card.Kicker, card.Title, card.Line);
            count += Raw(Sources) + Raw(LevelNames) + Raw(Film) + Raw(RouteNotes) + Raw(HanifeReplies) + Raw(HanifeAnswers) + Raw(WrongPhoto) +
                Raw(WrongAnswer) + Raw(Causes) + Raw(StarNotes) + Raw(BoxWrong) + Raw(Subjects) + Raw(NotebookHeads) + Raw(LevelStarts);
            count += Raw(FilmLabel, FilmSpeaker, Fiction.Kicker, Fiction.Title, Fiction.Line, ReenactmentTitle, ReenactmentBody, ReenactmentLabel,
                MenuPitch, CreditsLine, ResultButton, MenuButton, EndingObjective, ChronologyButton, LevelsButton, LevelsKicker, LevelsTitle, LevelsBody,
                MapNotesHead, WaterGoal, Sent, Reply, ReserveLine, FreeAnswer, RunHint, KandilOut, KandilLit, CollapseTitle, CollapseBody,
                ContinueButton, RestartButton, RestartPause, WaveLostNote, ClueKicker, BoxKicker, BoxConfirm, BoxLeave, NotebookFirstPage, PhotoHint);
            return count;
        }

        private static int Raw(params string[] texts)
        {
            int count = 0;
            if (texts != null) foreach (string text in texts) if (text != null && text.StartsWith(Todo, System.StringComparison.Ordinal)) count++;
            return count;
        }

        private static T[] Fill<T>(int count, System.Func<int, T> make)
        {
            var all = new T[count];
            for (int i = 0; i < count; i++) all[i] = make(i);
            return all;
        }
    }
}
