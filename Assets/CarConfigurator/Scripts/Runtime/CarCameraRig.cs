using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Scripting.LifecycleManagement;

namespace CarConfig
{
    /// <summary>
    /// Showroom camera with two views:
    /// Exterior - orbit around the car (drag to orbit, wheel/pinch to zoom, idle auto-rotate).
    /// Interior - look around from inside the cabin (drag to look, wheel/pinch to change field of view).
    /// Switching views fades through black (see <see cref="Fade"/>).
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [AutoStaticsCleanup]
    public partial class CarCameraRig : MonoBehaviour
    {
        public enum View { Exterior, Interior }

        [Serializable]
        public class ExteriorSettings
        {
            public Vector3 target = new Vector3(0f, 0.55f, 0f);
            public float distance = 7.2f;
            public float minDistance = 4.2f;
            public float maxDistance = 11f;
            public float yaw = 140f;
            public float pitch = 12f;
            public float minPitch = 2f;
            public float maxPitch = 60f;
            public float fov = 30f;
            public float minTargetHeight = 0.25f;
        }

        /// <summary>One interior viewpoint (e.g. driver's seat, rear bench).</summary>
        [Serializable]
        public class Seat
        {
            public string name = "Front";
            [Tooltip("Eye position in car-root local space.")]
            public Vector3 eye = new Vector3(0.2f, 1.15f, 0.4f);
            public float yaw = 90f;
            public float pitch = 10f;
        }

        [Serializable]
        public class InteriorSettings
        {
            [Tooltip("Interior viewpoints. The first one is the default.")]
            public Seat[] seats = { new Seat() };
            public float minPitch = -25f;
            public float maxPitch = 50f;
            public float fov = 70f;
            public float minFov = 45f;
            public float maxFov = 85f;
        }

        public Transform car;
        public ExteriorSettings exterior = new ExteriorSettings();
        public InteriorSettings interior = new InteriorSettings();

        [Header("Feel")]
        public float orbitSensitivity = 0.22f;
        public float lookSensitivity = 0.12f;
        [Tooltip("Zoom per mouse-wheel notch (fraction of distance / field of view).")]
        public float zoomPerNotch = 0.12f;
        public float pinchSensitivity = 0.01f;
        public float damping = 8f;
        public float fadeOutTime = 0.22f;
        public float fadeInTime = 0.35f;

        [Header("Auto rotate (exterior)")]
        public bool autoRotate = true;
        public float autoRotateSpeed = 6f;
        public float idleDelay = 5f;

        [Tooltip("Renderers hidden while in the interior view (e.g. occluders).")]
        public Renderer[] hideInInterior = Array.Empty<Renderer>();

        /// <summary>Set by the UI so drags/scrolls over panels don't move the camera. Arg: screen position.</summary>
        public static Func<Vector2, bool> PointerBlocked;

        public event Action ViewChanged;

        public int SeatIndex => _seat;
        public Seat CurrentSeat => interior.seats != null && interior.seats.Length > 0
            ? interior.seats[Mathf.Clamp(_seat, 0, interior.seats.Length - 1)] : new Seat();

        /// <summary>0 = clear, 1 = black. The UI draws a full-screen overlay with this opacity.</summary>
        public float Fade { get; private set; }
        public View CurrentView => _view;

        Camera _cam;
        View _view = View.Exterior;
        View _pendingView;
        int _seat, _pendingSeat;
        int _fadeState; // 0 none, 1 fading out, 2 fading in

        // exterior state
        float _yaw, _pitch, _dist, _goalYaw, _goalPitch, _goalDist;
        // interior state
        float _iYaw, _iPitch, _iFov, _goalIYaw, _goalIPitch, _goalIFov;

        bool _dragging;
        float _idle, _lastPinch;

        void Awake()
        {
            _cam = GetComponent<Camera>();
            ResetExterior(true);
            ResetInterior(true);
            ApplyPose();
        }

        // ---------------------------------------------------------------- API

        public void SetView(View view)
        {
            if (view == _view && _fadeState == 0) return;
            _pendingView = view;
            _pendingSeat = view == View.Interior && _view != View.Interior ? 0 : _seat; // enter at the default seat
            _fadeState = 1;
        }

        /// <summary>Moves to an interior seat (fading if already inside, otherwise entering the interior view).</summary>
        public void SetSeat(int index)
        {
            int count = interior.seats != null ? interior.seats.Length : 0;
            if (count == 0) return;
            index = (index % count + count) % count;
            if (_view == View.Interior && index == _seat && _fadeState == 0) return;
            _pendingView = View.Interior;
            _pendingSeat = index;
            _fadeState = 1;
        }

        public void NextSeat() => SetSeat(_seat + 1);

        public void ToggleView() => SetView(_view == View.Exterior ? View.Interior : View.Exterior);

        public void ResetView()
        {
            if (_view == View.Exterior) ResetExterior(false);
            else ResetInterior(false);
            _idle = 0f;
        }

        /// <summary>Orbit to a given yaw/pitch (degrees) in the exterior view, e.g. to look at the wheels.</summary>
        public void FocusExterior(float yaw, float pitch, float distance)
        {
            if (_view != View.Exterior) SetView(View.Exterior);
            _goalYaw = _yaw + Mathf.DeltaAngle(_yaw, yaw);
            _goalPitch = pitch;
            _goalDist = distance;
            _idle = 0f;
        }

        void ResetExterior(bool snap)
        {
            _goalYaw = _yaw + Mathf.DeltaAngle(_yaw, exterior.yaw);
            _goalPitch = exterior.pitch;
            _goalDist = exterior.distance;
            if (snap) { _yaw = exterior.yaw; _pitch = _goalPitch; _dist = _goalDist; _goalYaw = _yaw; }
        }

        void ResetInterior(bool snap)
        {
            var seat = CurrentSeat;
            _goalIYaw = _iYaw + Mathf.DeltaAngle(_iYaw, seat.yaw);
            _goalIPitch = seat.pitch;
            _goalIFov = interior.fov;
            if (snap) { _iYaw = seat.yaw; _iPitch = _goalIPitch; _iFov = _goalIFov; _goalIYaw = _iYaw; }
        }

        static bool Blocked(Vector2 pos) => PointerBlocked != null && PointerBlocked(pos);

        // ---------------------------------------------------------------- update

        void Update()
        {
            UpdateFade();
            HandleInput();

            float k = 1f - Mathf.Exp(-damping * Time.unscaledDeltaTime);
            _yaw = Mathf.Lerp(_yaw, _goalYaw, k);
            _pitch = Mathf.Lerp(_pitch, _goalPitch, k);
            _dist = Mathf.Lerp(_dist, _goalDist, k);
            _iYaw = Mathf.Lerp(_iYaw, _goalIYaw, k);
            _iPitch = Mathf.Lerp(_iPitch, _goalIPitch, k);
            _iFov = Mathf.Lerp(_iFov, _goalIFov, k);
            ApplyPose();
        }

        void UpdateFade()
        {
            if (_fadeState == 1)
            {
                Fade = Mathf.MoveTowards(Fade, 1f, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeOutTime));
                if (Fade >= 1f)
                {
                    _view = _pendingView;
                    _seat = _pendingSeat;
                    if (_view == View.Interior) ResetInterior(true);
                    foreach (var r in hideInInterior) if (r) r.enabled = _view != View.Interior;
                    _fadeState = 2;
                    ViewChanged?.Invoke();
                }
            }
            else if (_fadeState == 2)
            {
                Fade = Mathf.MoveTowards(Fade, 0f, Time.unscaledDeltaTime / Mathf.Max(0.01f, fadeInTime));
                if (Fade <= 0f) _fadeState = 0;
            }
        }

        void HandleInput()
        {
            bool interacted = false;
            Vector2 drag = Vector2.zero;
            float zoom = 0f; // > 0 = closer

            var touch = Touchscreen.current;
            int touchCount = 0;
            if (touch != null)
                foreach (var t in touch.touches)
                    if (t.press.isPressed) touchCount++;

            if (touchCount >= 2)
            {
                var a = touch.touches[0].position.ReadValue();
                var b = touch.touches[1].position.ReadValue();
                float d = Vector2.Distance(a, b);
                if (_lastPinch > 0f && !Blocked((a + b) * 0.5f))
                    zoom += (d - _lastPinch) * pinchSensitivity;
                _lastPinch = d;
                _dragging = false;
                interacted = true;
            }
            else
            {
                _lastPinch = 0f;
                var pointer = Pointer.current;
                if (pointer != null)
                {
                    if (pointer.press.wasPressedThisFrame)
                        _dragging = !Blocked(pointer.position.ReadValue());
                    if (!pointer.press.isPressed) _dragging = false;
                    if (_dragging)
                    {
                        drag = pointer.delta.ReadValue();
                        interacted |= drag.sqrMagnitude > 0f;
                    }
                }

                var mouse = Mouse.current;
                if (mouse != null)
                {
                    float scroll = mouse.scroll.ReadValue().y;
                    if (Mathf.Abs(scroll) > 0.01f && !Blocked(mouse.position.ReadValue()))
                    {
                        // Normalise: some platforms report 120 per notch, others 1.
                        float notches = Mathf.Abs(scroll) >= 10f ? scroll / 120f : scroll;
                        zoom += notches * zoomPerNotch;
                        interacted = true;
                    }
                }
            }

            if (_fadeState == 1) return; // ignore input while switching

            if (_view == View.Exterior)
            {
                _goalYaw += drag.x * orbitSensitivity;
                _goalPitch -= drag.y * orbitSensitivity;
                _goalDist *= 1f - Mathf.Clamp(zoom, -0.9f, 0.9f);
                _goalPitch = Mathf.Clamp(_goalPitch, exterior.minPitch, exterior.maxPitch);
                _goalDist = Mathf.Clamp(_goalDist, exterior.minDistance, exterior.maxDistance);

                if (interacted) _idle = 0f;
                else _idle += Time.unscaledDeltaTime;
                if (autoRotate && _idle > idleDelay)
                    _goalYaw += autoRotateSpeed * Time.unscaledDeltaTime;
            }
            else
            {
                _goalIYaw -= drag.x * lookSensitivity * (_iFov / 60f);
                _goalIPitch += drag.y * lookSensitivity * (_iFov / 60f);
                _goalIPitch = Mathf.Clamp(_goalIPitch, interior.minPitch, interior.maxPitch);
                _goalIFov = Mathf.Clamp(_goalIFov * (1f - zoom), interior.minFov, interior.maxFov);
            }
        }

        void ApplyPose()
        {
            if (_cam == null) _cam = GetComponent<Camera>();
            var basis = car ? car : null;
            if (_view == View.Exterior)
            {
                var target = basis ? basis.TransformPoint(exterior.target) : exterior.target;
                var rot = Quaternion.Euler(_pitch, _yaw, 0f);
                var pos = target - rot * Vector3.forward * _dist;
                transform.SetPositionAndRotation(pos, rot);
                _cam.fieldOfView = exterior.fov;
            }
            else
            {
                var seatEye = CurrentSeat.eye;
                var eye = basis ? basis.TransformPoint(seatEye) : seatEye;
                var rot = (basis ? basis.rotation : Quaternion.identity) * Quaternion.Euler(_iPitch, _iYaw, 0f);
                transform.SetPositionAndRotation(eye, rot);
                _cam.fieldOfView = _iFov;
            }
        }

        /// <summary>Places the camera at the default exterior pose (used in Edit Mode).</summary>
        public void SnapToDefaultPose()
        {
            _cam = GetComponent<Camera>();
            _view = View.Exterior;
            _yaw = _goalYaw = exterior.yaw;
            _pitch = _goalPitch = exterior.pitch;
            _dist = _goalDist = exterior.distance;
            ApplyPose();
        }

        void OnValidate()
        {
            if (Application.isPlaying) return;
            SnapToDefaultPose();
        }
    }
}
