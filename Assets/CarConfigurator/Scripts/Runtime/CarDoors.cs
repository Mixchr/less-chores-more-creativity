using System;
using UnityEngine;

namespace CarConfig
{
    /// <summary>Opens and closes the car's doors with a smooth swing around each door group's pivot.</summary>
    public class CarDoors : MonoBehaviour
    {
        [Serializable]
        public class Door
        {
            public Transform pivot;
            [Tooltip("Local Euler rotation added when fully open.")]
            public Vector3 openEuler = new Vector3(0f, 60f, 0f);
            [NonSerialized] public Quaternion closedRotation;
            [NonSerialized] public bool initialised;
        }

        public Door[] doors = Array.Empty<Door>();
        [Tooltip("Seconds for a full open or close.")]
        public float duration = 0.9f;
        public bool open;

        public event Action Changed;

        float _t;

        public bool IsOpen => open;

        public void Toggle() => SetOpen(!open);

        public void SetOpen(bool value)
        {
            if (open == value) return;
            open = value;
            Changed?.Invoke();
        }

        void Awake() => Init();

        void Init()
        {
            foreach (var d in doors)
            {
                if (d.pivot == null || d.initialised) continue;
                d.closedRotation = d.pivot.localRotation;
                d.initialised = true;
            }
        }

        void Update()
        {
            Init();
            float goal = open ? 1f : 0f;
            if (Mathf.Approximately(_t, goal)) return;
            _t = Mathf.MoveTowards(_t, goal, Time.unscaledDeltaTime / Mathf.Max(0.01f, duration));
            float e = _t * _t * (3f - 2f * _t); // smoothstep
            foreach (var d in doors)
                if (d.pivot) d.pivot.localRotation = d.closedRotation * Quaternion.Euler(d.openEuler * e);
        }
    }
}
