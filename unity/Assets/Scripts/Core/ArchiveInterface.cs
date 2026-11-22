using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace AntepMuseum
{
    public sealed class ArchiveInterface : MonoBehaviour
    {
        [SerializeField] private ArchiveTour tour;
        [SerializeField] private Sprite archivePhoto;
        private static readonly Color Ink = new(.075f, .093f, .088f, .97f);
        private static readonly Color Charcoal = new(.085f, .107f, .100f, .85f);
        private static readonly Color Parchment = new(.97f, .904f, .774f);
        private static readonly Color Gold = new(.91f, .762f, .490f);
        private static readonly Color Dim = new(.81f, .811f, .727f);
        private static readonly Color DarkText = new(.119f, .145f, .126f);

        private Canvas canvas;
        private RectTransform safe;
        private Rect safeArea;
        private Font font;
        private ArchiveTouch control, look;
        private GameObject overlay, hud;
        private RectTransform marker, inspect, panelRect;
        private Vector2 panelSize;
        private Text objective, status, cameraMode;
        private float hideStatusAt;
        private bool isCard;
        public bool IsPanelOpen => overlay && overlay.activeSelf;
        public Vector2 MoveInput => control ? control.Movement : Vector2.zero;
        public Vector2 TakeLook() => look ? look.TakeLook() : Vector2.zero;

        public void Configure(ArchiveTour controller, Sprite image)
        {
            tour = controller;
            archivePhoto = image;
        }

        private void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var canvasObject = new GameObject("Archive UI", typeof(RectTransform), typeof(Canvas),
                typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasObject.transform.SetParent(transform, false);
            canvas = canvasObject.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasObject.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(960, 440);
            scaler.matchWidthOrHeight = .65f;
            if (!FindAnyObjectByType<EventSystem>())
            {
                var events = new GameObject("Touch event system", typeof(EventSystem), typeof(StandaloneInputModule));
                events.transform.SetParent(transform, false);
            }

            safe = Place("Safe area", (RectTransform)canvasObject.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var ui = Place("Museum tour HUD", safe, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            hud = ui.gameObject;
            var lookZone = Place("Drag to look", ui, new Vector2(.35f, 0), Vector2.one, Vector2.zero, Vector2.zero);
            var surface = lookZone.gameObject.AddComponent<Image>();
            surface.color = new Color(0, 0, 0, 0);
            look = lookZone.gameObject.AddComponent<ArchiveTouch>();
            look.SetMode(canvas, true, null);

            var objectivePanel = At("Current objective", ui, new Vector2(0, 1), new Vector2(0, 1), new Vector2(18, -18), new Vector2(320, 70));
            Draw(objectivePanel, Charcoal);
            Write("Room title", objectivePanel, "25 ARALIK  /  ARŞİV SALONU", 15, Gold, TextAnchor.MiddleLeft,
                new Vector2(13, 39), new Vector2(-10, -6), true);
            objective = Write("Objective", objectivePanel, "", 18, Parchment, TextAnchor.MiddleLeft,
                new Vector2(13, 4), new Vector2(-10, -32));
            ButtonAt("Duraklat", ui, new Vector2(1, 1), new Vector2(1, 1), new Vector2(-18, -18),
                new Vector2(101, 47), Charcoal, Parchment, TogglePause);
            var cameraButton = ButtonAt("3. Şahıs", ui, Vector2.one, Vector2.one, new Vector2(-129, -18),
                new Vector2(108, 47), Charcoal, Parchment, tour.ToggleCamera);
            cameraMode = cameraButton.GetComponentInChildren<Text>();

            var movement = At("Walk joystick", ui, Vector2.zero, Vector2.zero,
                new Vector2(22, 23), new Vector2(112, 112));
            Draw(movement, new Color(.105f, .146f, .131f, .73f));
            var knob = At("Current joystick position", movement, new Vector2(.5f, .5f),
                new Vector2(.5f, .5f), Vector2.zero, new Vector2(42, 42));
            Draw(knob, new Color(.87f, .79f, .59f, .76f), false);
            Write("Movement label", movement, "YÜRÜ", 12, Parchment, TextAnchor.LowerCenter,
                new Vector2(0, 6), new Vector2(0, 0), true);
            control = movement.gameObject.AddComponent<ArchiveTouch>();
            control.SetMode(canvas, false, knob);

            inspect = ButtonAt("Belgeyi İncele", ui, new Vector2(1, 0), new Vector2(1, 0), new Vector2(-18, 23),
                new Vector2(163, 53), Gold, DarkText, tour.OpenDocument);
            inspect.gameObject.SetActive(false);

            marker = At("Document marker", ui, Vector2.zero, new Vector2(.5f, .5f), Vector2.zero, new Vector2(150, 32));
            Draw(marker, Ink, false);
            Write("Document marker text", marker, "◆  BELGE DUVARI", 15, Gold, TextAnchor.MiddleCenter,
                Vector2.zero, Vector2.zero, true);
            marker.gameObject.SetActive(false);

            var centerBottom = At("Status message", ui, new Vector2(.5f, 0), new Vector2(.5f, 0),
                new Vector2(0, 19), new Vector2(326, 38));
            Draw(centerBottom, Charcoal, false);
            status = Write("Status text", centerBottom, "", 17, Parchment, TextAnchor.MiddleCenter, new Vector2(8, 0), new Vector2(-8, 0));
            centerBottom.gameObject.SetActive(false);
            UpdateSafeArea();
        }

        private void Update()
        {
            UpdateSafeArea();
            if (status.transform.parent.gameObject.activeSelf && Time.unscaledTime >= hideStatusAt)
                status.transform.parent.gameObject.SetActive(false);
        }

        private void UpdateSafeArea()
        {
            var area = Screen.safeArea;
            if (area == safeArea || Screen.width < 1 || Screen.height < 1)
                return;
            safeArea = area;
            var screen = new Vector2(Screen.width, Screen.height);
            safe.anchorMin = new Vector2(area.xMin / screen.x, area.yMin / screen.y);
            safe.anchorMax = new Vector2(area.xMax / screen.x, area.yMax / screen.y);
            ResizePanel();
        }

        public void ResetInput()
        {
            if (control)
                control.ResetInput();
            if (look)
                look.ResetInput();
        }

        public void SetDocumentRead(bool read) => objective.text =
            read ? "Belge kaydedildi · Salonu gez" : "Belge duvarına git";

        public void SetCameraMode(bool thirdPerson) => cameraMode.text = thirdPerson ? "3. Şahıs" : "1. Şahıs";

        public void ShowStatus(string message)
        {
            status.text = message;
            status.transform.parent.gameObject.SetActive(true);
            hideStatusAt = Time.unscaledTime + 3f;
        }

        public void PlaceMarker(Camera eyes, Vector3 point, bool near)
        {
            var pixel = eyes.WorldToScreenPoint(point);
            var visible = pixel.z > 0 && safeArea.width > 0 && safeArea.height > 0;
            var x = visible ? (pixel.x - safeArea.x) / safeArea.width : 0f;
            var y = visible ? (pixel.y - safeArea.y) / safeArea.height : 0f;
            visible &= x > .10f && x < .90f && y > .27f && y < .77f;
            marker.gameObject.SetActive(visible);
            if (visible)
            {
                marker.anchorMin = marker.anchorMax = new Vector2(x, y);
                marker.anchoredPosition = new Vector2(0, 11);
            }
            inspect.gameObject.SetActive(near);
        }

        public void TogglePause()
        {
            if (IsPanelOpen)
            {
                ClosePanel();
                return;
            }
            var panel = OpenPanel("Duraklatıldı", new Vector2(480, 258), false);
            Write("Pause heading", panel, "Arşiv gezisi duraklatıldı", 25, Parchment, TextAnchor.MiddleCenter,
                new Vector2(18, 170), new Vector2(-18, -20), true);
            Write("Instructions", panel, "Sol el: yürü. Sağ taraf: sürükleyip etrafa bak.\nMac: WASD · Sağ tık ve sürükle · E: incele · V: kamera", 17, Dim,
                TextAnchor.MiddleCenter, new Vector2(20, 104), new Vector2(-20, -88));
            ButtonAt("Kayıt noktasına dön", panel, new Vector2(.5f, 0), new Vector2(1, 0), new Vector2(-4, 26),
                new Vector2(196, 50), Charcoal, Parchment,
                () => { tour.ReturnToCheckpoint(); ClosePanel(); });
            ButtonAt("Devam Et", panel, new Vector2(.5f, 0), new Vector2(0, 0), new Vector2(4, 26),
                new Vector2(174, 50), Gold, DarkText, ClosePanel);
        }

        public void ShowDocument()
        {
            var panel = OpenPanel("Belge kartı", new Vector2(672, 340), true);
            Write("Section", panel, "ARŞİV  /  MÜZE NOTU", 14, Gold, TextAnchor.MiddleLeft,
                new Vector2(27, 293), new Vector2(-25, -17), true);
            Write("Exhibit", panel, "Belge Duvarı", 32, Parchment, TextAnchor.MiddleLeft,
                new Vector2(27, 241), new Vector2(-25, -48), true);
            var picture = Place("Exhibit image", panel, Vector2.zero, Vector2.one,
                new Vector2(27, 115), new Vector2(-27, -102));
            var image = Draw(picture, archivePhoto ? Color.white : Charcoal, false);
            image.sprite = archivePhoto;
            image.preserveAspect = true;
            Write("Card body", panel,
                "Panorama 25 Aralık Müzesi’nin arşiv salonunda belgeler yan yana sergilenir. Bu duvarı inceleyerek geziye başladın.",
                18, Parchment, TextAnchor.MiddleLeft, new Vector2(27, 53), new Vector2(-27, -228));
            Write("Source line", panel, "Kaynak: müze arşiv salonunun fotoğraf temelli modeli", 13, Dim, TextAnchor.MiddleLeft,
                new Vector2(27, 18), new Vector2(-168, -293));
            ButtonAt("Kapat", panel, Vector2.right, Vector2.right, new Vector2(-27, 14),
                new Vector2(108, 47), Gold, DarkText, ClosePanel);
        }

        private RectTransform OpenPanel(string name, Vector2 size, bool card)
        {
            ResetInput();
            hud.SetActive(false);
            isCard = card;
            var dimmer = Place(name, safe, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            overlay = dimmer.gameObject;
            Draw(dimmer, new Color(.023f, .028f, .023f, .68f));
            var panel = At("Panel", dimmer, new Vector2(.5f, .5f), new Vector2(.5f, .5f),
                Vector2.zero, size);
            panelRect = panel;
            panelSize = size;
            ResizePanel();
            Draw(panel, Ink);
            return panel;
        }

        private void ResizePanel()
        {
            if (!panelRect)
                return;
            float scaling = Mathf.Min(1, (safe.rect.width - 24) / panelSize.x, (safe.rect.height - 18) / panelSize.y);
            panelRect.localScale = Vector3.one * Mathf.Max(.1f, scaling);
        }

        private void ClosePanel()
        {
            if (!IsPanelOpen)
                return;
            overlay.SetActive(false);
            Destroy(overlay);
            overlay = null;
            panelRect = null;
            hud.SetActive(true);
            if (!isCard)
                status.transform.parent.gameObject.SetActive(false);
            ResetInput();
        }

        private RectTransform ButtonAt(string text, RectTransform parent, Vector2 anchor, Vector2 pivot,
            Vector2 offset, Vector2 size, Color fill, Color foreground, UnityEngine.Events.UnityAction action)
        {
            var rect = At(text, parent, anchor, pivot, offset, size);
            var image = Draw(rect, fill);
            var button = rect.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var navigation = button.navigation;
            navigation.mode = Navigation.Mode.None;
            button.navigation = navigation;
            button.onClick.AddListener(action);
            Write("Label", rect, text, 17, foreground, TextAnchor.MiddleCenter, new Vector2(5, 2), new Vector2(-5, -2), true);
            return rect;
        }

        private Text Write(string name, RectTransform parent, string content, int size, Color color,
            TextAnchor alignment, Vector2 min, Vector2 max, bool bold = false)
        {
            var rect = Place(name, parent, Vector2.zero, Vector2.one, min, max);
            var label = rect.gameObject.AddComponent<Text>();
            label.font = font;
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.color = color;
            label.alignment = alignment;
            label.text = content;
            label.raycastTarget = false;
            return label;
        }

        private static Image Draw(RectTransform rect, Color color, bool raycast = true)
        {
            var image = rect.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycast;
            return image;
        }

        private static RectTransform Place(string name, RectTransform parent, Vector2 min, Vector2 max,
            Vector2 offsetMin, Vector2 offsetMax)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            rect.anchorMin = min;
            rect.anchorMax = max;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
            return rect;
        }

        private static RectTransform At(string name, RectTransform parent, Vector2 anchor, Vector2 pivot,
            Vector2 position, Vector2 size)
        {
            var rect = Place(name, parent, anchor, anchor, Vector2.zero, Vector2.zero);
            rect.pivot = pivot;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }
    }
}
