using System;
using UnityEngine;

namespace AntepMuseum
{
    [RequireComponent(typeof(CharacterController))]
    public sealed class ArchiveTour : MonoBehaviour
    {
        [SerializeField] private Camera eyes;
        [SerializeField] private VisitorCamera cameraRig;
        [SerializeField] private VisitorWalk visitorWalk;
        [SerializeField] private Transform entry;
        [SerializeField] private Transform documentView;
        [SerializeField] private Transform documentMarker;
        [SerializeField] private ArchiveInterface userInterface;

        private const string SaveKey = "antep-archive-tour-v1";
        private const float WalkSpeed = 2.35f;
        private const float InspectRange = 4.4f;
        private const float EyeHeight = 1.65f;
        private CharacterController walker;
        private float yaw, pitch, fallingSpeed;
        private Vector3 planarVelocity;
        private bool openedCard, ready;
        private bool mouseLooking;

        [Serializable]
        private sealed class Checkpoint
        {
            public int version;
            public bool documentRead;
        }

        public void Configure(Camera viewCamera, Transform entryPoint, Transform exhibitPoint,
            Transform focusPoint, ArchiveInterface interfaceView, VisitorCamera views, VisitorWalk locomotion)
        {
            eyes = viewCamera;
            entry = entryPoint;
            documentView = exhibitPoint;
            documentMarker = focusPoint;
            userInterface = interfaceView;
            cameraRig = views;
            visitorWalk = locomotion;
        }

        private void Awake()
        {
            walker = GetComponent<CharacterController>();
            Application.targetFrameRate = 30;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        private void Start()
        {
            if (!eyes || !entry || !documentView || !documentMarker || !userInterface || !cameraRig || !visitorWalk)
            {
                Debug.LogError("Archive scene references are incomplete.", this);
                enabled = false;
                return;
            }

            openedCard = ReadCheckpoint();
            Physics.SyncTransforms();
            cameraRig.SetThirdPerson(PlayerPrefs.GetInt("antep-visitor-camera", 1) != 0);
            MoveTo(openedCard ? documentView : entry);
            userInterface.SetDocumentRead(openedCard);
            userInterface.SetCameraMode(cameraRig.ThirdPerson);
            if (openedCard)
                userInterface.ShowStatus("Son kayıt: Belge duvarı");
            ready = true;
        }

        private void Update()
        {
            if (!ready)
                return;

            if (Input.GetKeyDown(KeyCode.Escape))
                userInterface.TogglePause();

            if (userInterface.IsPanelOpen)
            {
                mouseLooking = false;
                planarVelocity = Vector3.zero;
                visitorWalk.FollowMovement(Vector3.zero, Time.deltaTime);
                userInterface.ResetInput();
                return;
            }

            if (Input.GetKeyDown(KeyCode.V))
                ToggleCamera();

            var movement = userInterface.MoveInput;
            movement.x += (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1 : 0)
                        - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1 : 0);
            movement.y += (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1 : 0)
                        - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1 : 0);

            Vector2 look = userInterface.TakeLook();
            if (Input.GetMouseButtonDown(1))
                mouseLooking = true;
            if (!Input.GetMouseButton(1))
                mouseLooking = false;
            if (mouseLooking)
                look += new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 2.8f;

            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -66f, 75f);

            float elapsed = Mathf.Min(Time.deltaTime, .05f);
            fallingSpeed = walker.isGrounded ? -1.2f : Mathf.Max(-10f, fallingSpeed - 16f * elapsed);
            var input = Vector2.ClampMagnitude(movement, 1f);
            Quaternion heading = Quaternion.Euler(0, yaw, 0);
            Vector3 wanted = heading * new Vector3(input.x, 0, input.y);
            planarVelocity = Vector3.MoveTowards(planarVelocity, wanted * WalkSpeed,
                elapsed * (input.sqrMagnitude > .01f ? 8f : 11f));
            if (!cameraRig.ThirdPerson)
                transform.rotation = heading;
            else if (wanted.sqrMagnitude > .018f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation,
                    Quaternion.LookRotation(wanted, Vector3.up), elapsed * 560f);
            walker.Move((planarVelocity + Vector3.up * fallingSpeed) * elapsed);
            visitorWalk.FollowMovement(walker.velocity, elapsed);

            if (transform.position.y < entry.position.y - 2f ||
                (transform.position - entry.position).sqrMagnitude > 70f * 70f)
            {
                MoveTo(openedCard ? documentView : entry);
                userInterface.ShowStatus("Güvenli noktaya dönüldü");
            }
            cameraRig.Aim(yaw, pitch, elapsed);
            bool nearby = CanInspect();
            userInterface.PlaceMarker(eyes, documentMarker.position, nearby);
            if (nearby && Input.GetKeyDown(KeyCode.E))
                OpenDocument();
        }

        public void OpenDocument()
        {
            if (!ready || userInterface.IsPanelOpen || !CanInspect())
                return;

            userInterface.ShowDocument();
            if (!openedCard)
            {
                openedCard = true;
                userInterface.SetDocumentRead(true);
            }
            SaveCheckpoint();
        }

        private bool CanInspect()
        {
            var offset = documentMarker.position - (transform.position + Vector3.up * EyeHeight);
            return offset.sqrMagnitude <= InspectRange * InspectRange &&
                   Vector3.Dot(eyes.transform.forward, offset.normalized) > .31f;
        }

        public void ToggleCamera()
        {
            if (!ready || userInterface.IsPanelOpen)
                return;
            cameraRig.Toggle();
            cameraRig.Aim(yaw, pitch, 0, true);
            visitorWalk.FollowMovement(walker.velocity, .05f);
            userInterface.SetCameraMode(cameraRig.ThirdPerson);
            PlayerPrefs.SetInt("antep-visitor-camera", cameraRig.ThirdPerson ? 1 : 0);
        }

        public void ReturnToCheckpoint()
        {
            if (ready)
                MoveTo(openedCard ? documentView : entry);
        }

        private void MoveTo(Transform point)
        {
            var ground = point.position;
            if (Physics.Raycast(ground + Vector3.up * .70f, Vector3.down, out var hit, 1.4f) &&
                hit.normal.y > .55f)
                ground.y = hit.point.y + .03f;
            walker.enabled = false;
            transform.SetPositionAndRotation(ground, point.rotation);
            yaw = point.eulerAngles.y;
            pitch = 0;
            planarVelocity = Vector3.zero;
            fallingSpeed = 0;
            walker.enabled = true;
            cameraRig.Aim(yaw, pitch, 0, true);
        }

        private static bool ReadCheckpoint()
        {
            var raw = PlayerPrefs.GetString(SaveKey, "");
            if (string.IsNullOrEmpty(raw))
                return false;
            try
            {
                var checkpoint = JsonUtility.FromJson<Checkpoint>(raw);
                return checkpoint != null && checkpoint.version == 1 && checkpoint.documentRead;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        private void SaveCheckpoint()
        {
            if (!openedCard)
                return;
            try
            {
                PlayerPrefs.SetString(SaveKey, JsonUtility.ToJson(new Checkpoint
                {
                    version = 1, documentRead = true
                }));
                PlayerPrefs.Save();
                userInterface.ShowStatus("Kayıt: Belge duvarı");
            }
            catch (PlayerPrefsException)
            {
                userInterface.ShowStatus("Kayıt yapılamadı");
            }
        }

        private void OnApplicationPause(bool paused)
        {
            if (!ready || !paused)
                return;
            userInterface.ResetInput();
            mouseLooking = false;
            SaveCheckpoint();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!ready || focused)
                return;
            userInterface.ResetInput();
            mouseLooking = false;
        }
    }
}
