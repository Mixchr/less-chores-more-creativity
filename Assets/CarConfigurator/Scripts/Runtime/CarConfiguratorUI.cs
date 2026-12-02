using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using Unity.Scripting.LifecycleManagement;

namespace CarConfig
{
    /// <summary>Builds the configurator panel (UI Toolkit) from the catalog and keeps it in sync.</summary>
    [RequireComponent(typeof(UIDocument))]
    [NoAutoStaticsCleanup] // only immutable lookup tables
    public class CarConfiguratorUI : MonoBehaviour
    {
        public CarConfigurator configurator;
        public CarCameraRig cameraRig;
        public CarDoors doors;

        enum Tab { Exterior, Interior }

        static readonly (string title, ConfigSlot[] slots)[] ExteriorGroups =
        {
            ("Paint", new[] { ConfigSlot.Paint }),
            ("Wheels", new[] { ConfigSlot.RimStyle, ConfigSlot.RimFinish, ConfigSlot.Calipers }),
        };

        static readonly (string title, ConfigSlot[] slots)[] InteriorGroups =
        {
            ("Seats", new[] { ConfigSlot.Upholstery, ConfigSlot.SeatInserts }),
            ("Cabin", new[] { ConfigSlot.InteriorTrim }),
        };

        static string SlotLabel(ConfigSlot slot) => slot switch
        {
            ConfigSlot.Paint => "Exterior colour",
            ConfigSlot.RimStyle => "Rim design",
            ConfigSlot.RimFinish => "Rim finish",
            ConfigSlot.Calipers => "Brake calipers",
            ConfigSlot.Upholstery => "Upholstery",
            ConfigSlot.SeatInserts => "Seat inserts",
            ConfigSlot.InteriorTrim => "Dashboard & doors",
            _ => slot.ToString()
        };

        class Row
        {
            public VisualElement root;
            public Label value;
            public readonly List<(CarOption option, VisualElement element)> items = new();
        }

        UIDocument _doc;
        readonly Dictionary<ConfigSlot, Row> _rows = new();
        readonly List<(CarPreset preset, Button button)> _presetButtons = new();
        Label _summary, _price, _model, _hint;
        Button _tabExterior, _tabInterior, _viewButton, _seatButton, _doorsButton, _rotateButton;
        ScrollView _sections;
        VisualElement _fade;
        Tab _tab = Tab.Exterior;

        void OnEnable()
        {
            _doc = GetComponent<UIDocument>();
            if (!configurator) configurator = FindAnyObjectByType<CarConfigurator>();
            if (!cameraRig) cameraRig = FindAnyObjectByType<CarCameraRig>();
            if (!doors) doors = FindAnyObjectByType<CarDoors>();
            if (!configurator || !configurator.catalog) return;

            Build();
            configurator.Changed += Refresh;
            if (doors) doors.Changed += Refresh;
            if (cameraRig) cameraRig.ViewChanged += OnViewChanged;
            CarCameraRig.PointerBlocked = IsPointerOverUI;
            Refresh();
        }

        void OnDisable()
        {
            if (configurator) configurator.Changed -= Refresh;
            if (doors) doors.Changed -= Refresh;
            if (cameraRig) cameraRig.ViewChanged -= OnViewChanged;
            if (CarCameraRig.PointerBlocked == (System.Func<Vector2, bool>)IsPointerOverUI)
                CarCameraRig.PointerBlocked = null;
        }

        /// <summary>Keeps the option tab in step with the camera: interior view shows the interior options.</summary>
        void OnViewChanged()
        {
            var tab = cameraRig && cameraRig.CurrentView == CarCameraRig.View.Interior ? Tab.Interior : Tab.Exterior;
            if (tab != _tab) SelectTab(tab, false);
            else Refresh();
        }

        void Update()
        {
            if (_fade != null && cameraRig)
            {
                float f = cameraRig.Fade;
                _fade.style.opacity = f;
                _fade.style.display = f > 0.001f ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // ------------------------------------------------------------------ build

        void Build()
        {
            var root = _doc.rootVisualElement;
            root.pickingMode = PickingMode.Ignore;
            _rows.Clear();
            _presetButtons.Clear();

            _summary = root.Q<Label>("summary");
            _price = root.Q<Label>("price");
            _model = root.Q<Label>("model");
            _hint = root.Q<Label>("hint");
            _fade = root.Q("fade");
            if (_model != null) _model.text = configurator.catalog.modelName.ToUpperInvariant();

            var presets = root.Q("presets");
            presets?.Clear();
            foreach (var preset in configurator.catalog.presets)
            {
                if (!preset) continue;
                var p = preset;
                var b = new Button(() => configurator.ApplyPreset(p)) { text = p.displayName, tooltip = p.description };
                b.AddToClassList("cc-chip");
                b.AddToClassList("cc-preset");
                presets?.Add(b);
                _presetButtons.Add((p, b));
            }

            _sections = root.Q<ScrollView>("sections");

            _tabExterior = root.Q<Button>("tab-exterior");
            _tabInterior = root.Q<Button>("tab-interior");
            if (_tabExterior != null) _tabExterior.clicked += () => SelectTab(Tab.Exterior, true);
            if (_tabInterior != null) _tabInterior.clicked += () => SelectTab(Tab.Interior, true);

            _viewButton = root.Q<Button>("view-toggle");
            _seatButton = root.Q<Button>("seat-toggle");
            _doorsButton = root.Q<Button>("doors-toggle");
            _rotateButton = root.Q<Button>("rotate-toggle");
            if (_viewButton != null) _viewButton.clicked += () =>
            {
                if (!cameraRig) return;
                bool toInterior = cameraRig.CurrentView == CarCameraRig.View.Exterior;
                cameraRig.SetView(toInterior ? CarCameraRig.View.Interior : CarCameraRig.View.Exterior);
                SelectTab(toInterior ? Tab.Interior : Tab.Exterior, false);
            };
            if (_seatButton != null) _seatButton.clicked += () => { if (cameraRig) cameraRig.NextSeat(); };
            if (_doorsButton != null) _doorsButton.clicked += () => { if (doors) doors.Toggle(); };
            if (_rotateButton != null) _rotateButton.clicked += () =>
            {
                if (cameraRig) cameraRig.autoRotate = !cameraRig.autoRotate;
                Refresh();
            };
            var reset = root.Q<Button>("reset-view");
            if (reset != null) reset.clicked += () => { if (cameraRig) cameraRig.ResetView(); };
            var random = root.Q<Button>("randomize");
            if (random != null) random.clicked += configurator.Randomize;

            BuildSections();
        }

        void SelectTab(Tab tab, bool moveCamera)
        {
            if (moveCamera && cameraRig)
            {
                if (tab == Tab.Interior) cameraRig.SetView(CarCameraRig.View.Interior);
                else if (cameraRig.CurrentView == CarCameraRig.View.Interior) cameraRig.SetView(CarCameraRig.View.Exterior);
            }
            if (_tab == tab) { Refresh(); return; }
            _tab = tab;
            BuildSections();
            Refresh();
        }

        void BuildSections()
        {
            if (_sections == null) return;
            _sections.Clear();
            _rows.Clear();
            var groups = _tab == Tab.Exterior ? ExteriorGroups : InteriorGroups;
            foreach (var (title, slots) in groups)
            {
                var group = new VisualElement();
                group.AddToClassList("cc-group");
                var heading = new Label(title.ToUpperInvariant());
                heading.AddToClassList("cc-group-title");
                group.Add(heading);
                foreach (var slot in slots) group.Add(BuildRow(slot));
                _sections.Add(group);
            }
            _sections.scrollOffset = Vector2.zero;
        }

        VisualElement BuildRow(ConfigSlot slot)
        {
            var row = new Row { root = new VisualElement() };
            row.root.AddToClassList("cc-row");

            var header = new VisualElement();
            header.AddToClassList("cc-row-header");
            var label = new Label(SlotLabel(slot));
            label.AddToClassList("cc-row-label");
            row.value = new Label();
            row.value.AddToClassList("cc-row-value");
            header.Add(label);
            header.Add(row.value);
            row.root.Add(header);

            var options = new VisualElement();
            options.AddToClassList("cc-options");
            row.root.Add(options);

            foreach (var option in configurator.catalog.GetOptions(slot))
            {
                if (!option) continue;
                var opt = option;
                VisualElement element = opt is PartOption part ? BuildCard(part) : BuildSwatch(opt);
                element.RegisterCallback<ClickEvent>(_ => configurator.Select(slot, opt));
                element.tooltip = opt.displayName;
                element.RegisterCallback<PointerEnterEvent>(_ => row.value.text = Describe(opt));
                element.RegisterCallback<PointerLeaveEvent>(_ => RefreshRowValue(slot, row));
                options.Add(element);
                row.items.Add((opt, element));
            }

            _rows[slot] = row;
            return row.root;
        }

        static VisualElement BuildSwatch(CarOption opt)
        {
            var element = new VisualElement();
            element.AddToClassList("cc-swatch");
            var fill = new VisualElement();
            fill.AddToClassList("cc-swatch-fill");
            fill.style.backgroundColor = opt.swatch;
            if (opt.swatchAccent.a > 0f)
            {
                var accent = new VisualElement();
                accent.AddToClassList("cc-swatch-accent");
                accent.style.backgroundColor = opt.swatchAccent;
                fill.Add(accent);
            }
            var shine = new VisualElement();
            shine.AddToClassList("cc-swatch-shine");
            fill.Add(shine);
            element.Add(fill);
            return element;
        }

        static VisualElement BuildCard(PartOption opt)
        {
            var card = new VisualElement();
            card.AddToClassList("cc-card");
            var img = new VisualElement();
            img.AddToClassList("cc-card-image");
            if (opt.icon) img.style.backgroundImage = new StyleBackground(opt.icon);
            card.Add(img);
            var name = new Label(opt.displayName);
            name.AddToClassList("cc-card-label");
            card.Add(name);
            return card;
        }

        string Describe(CarOption o)
        {
            if (!o) return "";
            return o.price > 0 ? $"{o.displayName}  +{configurator.catalog.FormatPrice(o.price)}" : o.displayName;
        }

        // ------------------------------------------------------------------ refresh

        void Refresh()
        {
            if (!configurator) return;
            var cfg = configurator.current;

            foreach (var kv in _rows)
            {
                var selected = cfg.Get(kv.Key);
                foreach (var (option, element) in kv.Value.items)
                    element.EnableInClassList("cc-selected", option == selected);
                RefreshRowValue(kv.Key, kv.Value);
            }

            foreach (var (preset, button) in _presetButtons)
                button.EnableInClassList("cc-selected", preset.configuration.SameAs(cfg));

            if (_summary != null)
            {
                string N(CarOption o) => o ? o.displayName : "-";
                _summary.text = $"{N(cfg.paint)}  ·  {N(cfg.rimStyle)} {N(cfg.rimFinish)} rims  ·  {N(cfg.upholstery)} interior";
            }
            if (_price != null) _price.text = configurator.catalog.FormatPrice(configurator.catalog.PriceOf(cfg));

            _tabExterior?.EnableInClassList("cc-tab-active", _tab == Tab.Exterior);
            _tabInterior?.EnableInClassList("cc-tab-active", _tab == Tab.Interior);

            bool interior = cameraRig && cameraRig.CurrentView == CarCameraRig.View.Interior;
            if (_viewButton != null)
            {
                _viewButton.text = interior ? "Exterior view" : "Interior view";
                _viewButton.EnableInClassList("cc-selected", interior);
            }
            if (_seatButton != null)
            {
                int count = cameraRig ? cameraRig.interior.seats.Length : 0;
                _seatButton.style.display = interior && count > 1 ? DisplayStyle.Flex : DisplayStyle.None;
                if (count > 1)
                {
                    var next = cameraRig.interior.seats[(cameraRig.SeatIndex + 1) % count];
                    _seatButton.text = $"{next.name} seat";
                }
            }
            if (_hint != null)
                _hint.text = interior ? "Drag to look around  ·  Scroll to zoom" : "Drag to rotate  ·  Scroll to zoom";
            if (_doorsButton != null)
            {
                bool open = doors && doors.IsOpen;
                _doorsButton.text = open ? "Close doors" : "Open doors";
                _doorsButton.EnableInClassList("cc-selected", open);
                _doorsButton.SetEnabled(!interior);
            }
            if (_rotateButton != null)
            {
                bool on = cameraRig && cameraRig.autoRotate;
                _rotateButton.text = on ? "Auto-rotate: On" : "Auto-rotate: Off";
                _rotateButton.EnableInClassList("cc-selected", on);
                _rotateButton.SetEnabled(!interior);
            }
        }

        void RefreshRowValue(ConfigSlot slot, Row row) => row.value.text = Describe(configurator.current.Get(slot));

        // ------------------------------------------------------------------ input blocking

        bool IsPointerOverUI(Vector2 screenPosition)
        {
            var panel = _doc ? _doc.rootVisualElement?.panel : null;
            if (panel == null) return false;
            var panelPos = RuntimePanelUtils.ScreenToPanel(panel,
                new Vector2(screenPosition.x, Screen.height - screenPosition.y));
            var picked = panel.Pick(panelPos);
            return picked != null && picked != _fade;
        }
    }
}
