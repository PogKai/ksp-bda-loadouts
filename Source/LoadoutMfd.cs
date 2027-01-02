using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    public partial class LoadoutMfd
    {
        enum Page { Stations, Weapons, Presets, SaveName, Stock, Stores, Confirm, Fuel, Fit }

        const int W = 676, H = 620;
        // List rows, and the width of one character of the screen font.
        const float RowStep = 20f, CharW = 7.2f;
        // In flight a compact MFD; in the editor a resizable window with a side panel.
        static readonly Rect Glass = new Rect(54, 56, 568, 508);
        static readonly Rect MfdScreen = new Rect(118, 62, 440, 486);
        static Rect SideKey(int i, bool left) { float cy = Glass.y + Glass.height * (i + 0.5f) / 5; return new Rect(left ? Glass.x - 42 : Glass.xMax + 10, cy - 16, 32, 32); }
        static Rect EdgeKey(int i, bool top) { float cx = Glass.x + Glass.width * (i + 0.5f) / 5; return new Rect(cx - 16, top ? Glass.y - 42 : Glass.yMax + 10, 32, 32); }
        static readonly Rect BitKey = new Rect(15, 14, 24, 24), PowerSwitch = new Rect(W - 40, 24, 20, 34), BrtRocker = new Rect(17, H - 74, 20, 46), SizeRocker = new Rect(W - 39, H - 74, 20, 46);
        Rect screen = MfdScreen, side, listBox;
        static bool Studio => HighLogic.LoadedSceneIsEditor;
        Rect mfdWindow = new Rect(120, 120, W, H), studioWindow;
        bool resizing; Vector2? resizeTo; float toolX;
        static readonly Color Green = new Color(0.3f, 1f, 0.4f), Dim = new Color(0.36f, 0.74f, 0.42f), Amber = new Color(1f, 0.75f, 0.2f);
        // Marker colours chosen to stand apart from the green wireframe.
        static readonly Color Empty = new Color(0.35f, 0.75f, 1f), Loaded = new Color(0.7f, 1f, 0.7f), Off = new Color(0.72f, 0.72f, 0.72f);
        // Mirror stations that symmetry will also load.
        static readonly Color TwinColor = new Color(1f, 0.88f, 0.55f, 0.95f);

        public bool Open, Hidden;
        public bool Visible => Open && !Hidden;
        // False in an empty hangar, where there is nothing to arm.
        bool hasCraft;
        public bool HasCraft => hasCraft && root != null && entry != null && view != null;
        public bool PickMode;
        public Rect Window { get => Studio ? studioWindow : mfdWindow; set { if (Studio) studioWindow = value; else mfdWindow = value; } }

        CraftView view;
        List<Slot> slots = new List<Slot>(), all = new List<Slot>();
        // Setup mode shows every free node; clicks switch them on or off as hardpoints.
        bool setup; Slot mountSel;
        List<Slot> Shown
        {
            get
            {
                var l = setup ? all : slots; if (CloseUp == null) return l;
                if (closeSrc != l || closeFrame != Time.frameCount) { closeSrc = l; closeFrame = Time.frameCount; closeList = l.Where(x => x.Host == CloseUp).ToList(); }
                return closeList;
            }
        }
        List<Slot> closeSrc, closeList; int closeFrame = -1;
        // Close-up of one mount: only it and its weapons are drawn, with its stations at their true spots.
        public Part CloseUp { get; private set; }
        float keepZoom = 1f; Vector2 keepPan;
        // View angle to return to after Add point turned a part to show its underside.
        Vector2? keepTurn;
        IEnumerable<Part> CloseUpWeapons => CloseUp != null ? CloseUp.children.Where(WeaponCatalog.IsWeapon) : Enumerable.Empty<Part>();
        IList<Part> ViewParts => CloseUp != null ? new[] { CloseUp }.Concat(CloseUp.children.Where(WeaponCatalog.IsWeapon)).ToList() : parts;
        // The close-up waits until the stations are picked: ZOOM in the weapon list opens it for the part they are on. A rack is shown head-on, any other part from below.
        public bool CanZoom => CloseUp == null && Picked.Count > 0 && Picked.All(x => x.Host == selected.Host);
        public void ZoomPicked() { if (!CanZoom) return; if (InRack(selected) && !Upright) SetCloseUp(selected.Host); else Focus(selected.Host); }
        // The part last seen close up, so one button flips between it and the whole craft at the same angle and zoom.
        Part lastPart; Vector2 lastTurn, lastPan; float lastZoom = 1f;
        public bool CanFlip => CloseUp != null || lastPart != null && parts != null && parts.Contains(lastPart);
        public void Flip()
        {
            if (CloseUp != null) { SetCloseUp(null); return; }
            if (!CanFlip) return;
            if (FuelOpen) { Select(null); FuelLeft(); }
            var was = new Vector2(yaw, pitch); SetCloseUp(lastPart); keepTurn = was;
            view.Zoom = lastZoom; view.Pan = lastPan; Turn(lastTurn.x, lastTurn.y);
        }
        public void SetCloseUp(Part p)
        {
            if (p == CloseUp || view == null) return;
            if (CloseUp != null) { lastPart = CloseUp; lastTurn = new Vector2(yaw, pitch); lastZoom = view.Zoom; lastPan = view.Pan; }
            if (p != null && CloseUp == null) { keepZoom = view.Zoom; keepPan = view.Pan; }
            CloseUp = p; OpenRack = null; closeFrame = -1;
            view.Zoom = p != null ? 1f : keepZoom; view.Pan = p != null ? Vector2.zero : keepPan;
            if (root != null) { view.Collect(ViewParts, root.transform); view.SetDim(CloseUpWeapons); }
            if (p == null && keepTurn != null) { yaw = keepTurn.Value.x; pitch = keepTurn.Value.y; keepTurn = null; }
            shown.Clear(); DrawView();
        }
        // Weapons on node rails and rotary rack rails group under their mount.
        static bool Racked(Slot s) => s.Type == SlotType.Node || s.Rail >= 0;
        CraftEntry entry; string entryName;
        Slot selected;
        // Extra stations picked with Ctrl-click or in MULTI mode; one weapon choice fills them all.
        readonly List<Slot> group = new List<Slot>();
        bool multi;
        Page page;
        Preset pending; CustomStore pendingStore; CraftEntry pendingOwner;
        bool deleting, focusName, releaseFocus;
        float clearUntil;
        int clearCount;
        public bool Confirming => page == Page.Confirm;
        public bool CanEscape => menu != null || Typing || HelpPinned || PickMode || CloseUp != null || page != Page.Stations || setup || numbering;

        public void Escape()
        {
            if (menu != null) menu = null;
            else if (FitDragging) CancelFit();
            else if (Typing) StopTyping();
            else if (HelpPinned) HelpPinned = false;
            else if (PickMode) { PickMode = false; Say(""); }
            else if (Confirming) Confirm(false);
            else if (numbering) EndNumbering();
            else if (setup && CloseUp != null) SetCloseUp(null);
            else if (setup) Setup = false;
            else if (page == Page.Fit) LeaveFit();
            else if (FitOn) FitMode = FitTool.None;
            else if (!Studio && page == Page.Weapons) Back();
            else if (CloseUp != null || page != Page.Stations) { SetCloseUp(null); Select(null); }
        }
        string filter = "", saveName = "", message = "";
        // Category filter for the weapon list; kept between stations. Null shows all.
        public Role? RoleFilter;
        public string Find { get => filter; set => filter = value ?? ""; }
        // Once weapons are ticked as flight stock in the editor, only those, ones in saved loadouts and ones on the craft are offered in flight.
        public HashSet<string> Stock()
        {
            var set = new HashSet<string>(entry.Allowed);
            foreach (var pr in entry.Presets) foreach (var r in pr.Slots) if (r.Weapon.Length > 0) set.Add(r.Weapon);
            foreach (var s in slots) if (s.Weapon != null) set.Add(s.Info.Name);
            return set;
        }
        bool HasStock => entry != null && entry.Allowed.Count > 0;
        public bool StockLimited => !Studio && HasStock;
        string stockFind = "";
        public void OpenStock() { if (Studio) { Select(null); page = Page.Stock; ResetScroll(); } }
        public List<WeaponInfo> Fitting(IList<Slot> picked)
        {
            var stock = StockLimited ? Stock() : null;
            return WeaponCatalog.All.Where(x => picked.All(pk => pk.Takes(x)) && (stock == null || stock.Contains(x.Name)) && WeaponCatalog.Unlocked(x)).ToList();
        }
        public List<WeaponInfo> Offered(IList<Slot> picked) => Fitting(picked).Where(x => (RoleFilter == null || x.In(RoleFilter.Value)) && x.Matches(filter)).ToList();
        public void SetStock(string partName, bool on) { if (on) entry.Allowed.Add(partName); else entry.Allowed.Remove(partName); entry.Save(); }
        Vector2 scroll;
        void ResetScroll() { scroll = Vector2.zero; pageNo = 0; }
        // Flight lists turn pages instead of scrolling; the two lowest right keys step through them.
        int pageNo, pages = 1;
        public int ListPages => pages;
        public int ListPage => pageNo;
        public void TurnPage(int d) { if (pages > 1) pageNo = (pageNo + d + pages) % pages; }
        // The rows of a flight list that fit one page: the first one shown and how many.
        int PageOf(int n, float height, out int count)
        {
            int per = Mathf.Max(1, (int)(height / RowStep));
            pages = Mathf.Max(1, (n + per - 1) / per); pageNo = Mathf.Clamp(pageNo, 0, pages - 1);
            int first = pageNo * per; count = Mathf.Min(per, n - first); return first;
        }
        void WheelPages(Rect area)
        {
            var e = Event.current;
            if (e.type == EventType.ScrollWheel && area.Contains(e.mousePosition)) { pageNo = Mathf.Clamp(pageNo + (e.delta.y > 0 ? 1 : -1), 0, pages - 1); e.Use(); }
        }
        bool findOpen, focusFind, delMode;
        List<KeyValuePair<Role?, string>> topCats = new List<KeyValuePair<Role?, string>>();
        bool styled;
        bool sym { get => entry == null || !entry.SymOff; set { if (entry == null || entry.SymOff == !value) return; entry.SymOff = !value; entry.Save(); } }
        float yaw, pitch, nextDraw;
        Vector2 pressAt = new Vector2(-999, -999); // view turn from head-on, degrees
        readonly Dictionary<string, Vector2> shown = new Dictionary<string, Vector2>();
        // A rack is drawn as one marker; clicking it drops its nodes in a row below it. Several racks can be open at once.
        readonly HashSet<Part> openRacks = new HashSet<Part>();
        public Part OpenRack { get => openRacks.FirstOrDefault(); set { openRacks.Clear(); if (value != null) openRacks.Add(value); } }
        public bool IsOpen(Part rack) => openRacks.Contains(rack);
        readonly HashSet<Part> folded = new HashSet<Part>();
        readonly Dictionary<Part, Vector2> rackAt = new Dictionary<Part, Vector2>();
        public bool Folded(Slot s) => Racked(s) && folded.Contains(s.Host);
        public bool RackHead(Part host, out Vector2 at) => rackAt.TryGetValue(host, out at);
        float messageUntil;
        public string Message => Time.realtimeSinceStartup < messageUntil ? message : "";

        // Craft frame for the current scene.
        IList<Part> parts; Part root; Quaternion craftRot; Vector3 nose, dorsal, mirrorNormal; string craftName, lockedReason;
        bool Editable => lockedReason == null;

        GUIStyle bezel, keyStyle, keyOn, text, textRight, textDim, field, tipStyle, dropStyle, dropOn;
        Texture2D ring, dot, black, panel;

        // Read by the test harness.
        public List<Slot> Slots => slots;
        public CraftEntry Entry => entry;
        public string LockedReason => lockedReason;
        public bool Symmetry { get => sym; set => sym = value; }
        public CraftView View => view;
        public Rect ScreenRect => screen;
        public Rect ListBox => listBox;
        public readonly Dictionary<Slot, Vector2> LineEnds = new Dictionary<Slot, Vector2>();
        // Station under the mouse in the station list, and on the craft; each lights up the other.
        Slot listHover, craftHover;
        public Slot ShowLink;
        Slot Linked => ShowLink ?? listHover;
        bool Lit(Slot s, Slot by) => by != null && (s == by || Racked(s) && Racked(by) && s.Host == by.Host && (Folded(s) || Folded(by)));
        // Right-drag turns at the editor camera's orbit speed, read from the same mouse axes and setting.
        public bool Turning { get; private set; }
        // A text field has the keyboard, so Ctrl+Z belongs to it.
        public bool Typing { get; private set; }
        public bool CanUndo => Visible && !Typing && (Editable || Rearm.Busy > 0);
        public void StopTyping() { if (!Typing) return; releaseFocus = true; Typing = false; }
        public static float TurnPerAxis => GameSettings.VAB_CAMERA_ORBIT_SENS * Mathf.Rad2Deg;
        public void TurnByMouse()
        {
            if (!Turning) return;
            if (!Input.GetMouseButton(1) || !Open) { Turning = false; return; }
            float dx = Input.GetAxis("Mouse X"), dy = Input.GetAxis("Mouse Y");
            if (dx != 0 || dy != 0) TurnBy(dx, dy);
        }
        public void TurnBy(float dx, float dy) { yaw += dx * TurnPerAxis; pitch = Mathf.Clamp(pitch - dy * TurnPerAxis, -89f, 89f); DrawView(); }
        public float Yaw => yaw; public float Pitch => pitch;
        public void Turn(float yawDeg, float pitchDeg) { yaw = yawDeg; pitch = Mathf.Clamp(pitchDeg, -89f, 89f); shown.Clear(); DrawView(); }
        public Dictionary<Slot, Vector2> Markers() => MarkerPositions();
        public void Select(Slot s) { selected = s == null ? null : all.FirstOrDefault(x => x.Key == s.Key) ?? s; group.Clear(); page = s == null ? Page.Stations : Page.Weapons; pageNo = 0; findOpen = false; }
        // Stations in number order, for stepping from one store list to the next.
        List<Slot> Steppable => slots.Where(x => x.Alive && x.On && x.Number > 0).OrderBy(x => x.Number).ToList();
        void StepStation(int d)
        {
            var all = Steppable; if (all.Count == 0) return;
            int i = all.FindIndex(x => x.Key == selected?.Key);
            Select(all[((i < 0 ? (d > 0 ? -1 : 0) : i) + d + all.Count) % all.Count]);
        }
        public void AddToPick(Slot s) { if (selected == null) Select(s); else if (s != selected && !group.Contains(s)) group.Add(s); }
        public List<Slot> All => all;
        public bool Setup { get => setup; set { setup = value && HighLogic.LoadedSceneIsEditor; numbering = false; if (!setup) SetCloseUp(null); PickMode = false; mountSel = null; selected = null; group.Clear(); page = Page.Stations; shown.Clear(); } }
        public IList<Slot> Picked => selected == null ? new List<Slot>() : new[] { selected }.Concat(group).ToList();

        public void Show()
        {
            if (!settingsRead) ReadSettings();
            if (Studio && studioWindow.width < 10) studioWindow = new Rect(40, 40, Mathf.Min(1180, Screen.width - 80), Mathf.Min(760, Screen.height - 80));
            Open = true; Layout(); Refresh();
        }

        void Layout()
        {
            if (!Studio) { screen = MfdScreen; side = Rect.zero; return; }
            float w = studioWindow.width, h = studioWindow.height, sw = Mathf.Clamp(w * 0.32f, 320, 420);
            screen = new Rect(10, 62, w - sw - 30, h - 62 - 34);
            side = new Rect(screen.xMax + 10, 62, sw, screen.height);
        }

        // Resolution follows the window, up to a cap, and changes at most twice a second while it is resized.
        const float MfdPixelCap = 1024f * 1024f, StudioPixelCap = 2.4e6f;
        float TexScale
        {
            get
            {
                float k = Studio ? 1.5f : Mathf.Min(2f, 1.25f * Mag), px = screen.width * screen.height * k * k, cap = Studio ? StudioPixelCap : MfdPixelCap;
                return px > cap ? k * Mathf.Sqrt(cap / px) : k;
            }
        }
        int TexW => Mathf.Max(64, (int)(screen.width * TexScale));
        int TexH => Mathf.Max(64, (int)(screen.height * TexScale));

        // Flight MFD size, 0.7 to 2 times, set with the SIZE switch and kept between flights.
        float mfdScale = 1f, bright = 1f; float? scaleTo; bool settingsRead;
        public float MfdScale { get => mfdScale; set => mfdScale = Mathf.Clamp(value, 0.7f, 2f); }
        // The size drawn: never larger than the display, where the SIZE switch itself would be out of reach.
        float Mag => Mathf.Min(mfdScale, Mathf.Max(0.7f, Mathf.Min((float)Screen.height / H, (float)Screen.width / W)));
        static string SettingsFile => System.IO.Path.Combine(KSPUtil.ApplicationRootPath, "GameData/BDALoadouts/PluginData/settings.cfg");
        void ReadSettings()
        {
            settingsRead = true;
            var n = System.IO.File.Exists(SettingsFile) ? ConfigNode.Load(SettingsFile) : null; float f;
            if (n == null) return;
            if (Num(n.GetValue("mfdScale"), out f)) MfdScale = f;
            if (Num(n.GetValue("mfdBright"), out f)) bright = Mathf.Clamp(f, 0.35f, 1f);
            if (Num(n.GetValue("mfdX"), out f)) mfdWindow.x = f;
            if (Num(n.GetValue("mfdY"), out f)) mfdWindow.y = f;
            var v = (n.GetValue("editorWindow") ?? "").Split(','); var e = new float[4];
            if (v.Length == 4 && v.Select((x, i) => Num(x, out e[i])).ToArray().All(ok => ok)) studioWindow = new Rect(e[0], e[1], e[2], e[3]);
        }
        // Settings numbers are written and read the same way whatever the PC's language.
        static bool Num(string s, out float f) => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f);
        static string Num(float f, string format) => f.ToString(format, System.Globalization.CultureInfo.InvariantCulture);
        void SaveSettings()
        {
            var n = new ConfigNode(); n.AddValue("mfdScale", Num(mfdScale, "0.00")); n.AddValue("mfdBright", Num(bright, "0.00")); n.AddValue("mfdX", Num(mfdWindow.x, "0")); n.AddValue("mfdY", Num(mfdWindow.y, "0"));
            if (studioWindow.width > 10) n.AddValue("editorWindow", string.Join(",", new[] { studioWindow.x, studioWindow.y, studioWindow.width, studioWindow.height }.Select(x => Num(x, "0")).ToArray()));
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(SettingsFile)); n.Save(SettingsFile);
        }
        float nextFit;
        void FitTexture()
        {
            if (view == null || parts == null || view.Texture.width == TexW && view.Texture.height == TexH || Time.unscaledTime < nextFit) return;
            nextFit = Time.unscaledTime + 0.5f;
            view.Resize(TexW, TexH); DrawView(); shown.Clear();
        }
        public void Hide() { EndFit(); if (Open) SaveSettings(); pendingStore = null; menu = null; storeRoot = null; PickingStore = PickingFocus = false; clearUntil = 0; pending = null; Typing = HelpPinned = false; if (CloseUp != null) SetCloseUp(null); Open = false; PickMode = false; setup = numbering = false; mountSel = null; selected = null; group.Clear(); page = Page.Stations; }

        public void Refresh()
        {
            hasCraft = ReadCraft();
            if (!hasCraft)
            {
                slots.Clear(); all.Clear(); clearUntil = 0; pending = null; pendingStore = null; menu = null; CloseUp = lastPart = null; keepTurn = null;
                PickMode = setup = numbering = false; mountSel = null; Select(null); return;
            }
            var ids = Library.Prints(parts, root.transform, entry);
            // In flight the launch record follows its vessel through battle damage and renaming.
            string vid = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null ? FlightGlobals.ActiveVessel.id.ToString() : null;
            if (entry == null || (entryName != craftName || !ids.Any(entry.Fingerprint.Contains)) && !entry.Knows(vid))
            {
                entry = Library.For(craftName, parts, root.transform, vid); entryName = craftName;
                pending = null; pendingStore = null; clearUntil = 0; undo.Clear(); redo.Clear();
                if (Confirming || page == Page.SaveName) Select(null);
                if (page == Page.Presets) ReadOthers();
            }
            else { entry.Fingerprint = ids; entryName = craftName; entry.UseVessel(vid); }
            if (entry.Radial == null) entry.Radial = ShipLike(parts, FromVab);
            if (entry.Upright == null) entry.Upright = entry.Radial;
            CustomStores.Radial = Radial; rings.Clear();
            Layout();
            if (view == null) view = new CraftView(TexW, TexH);
            if (CloseUp != null && (CloseUp.State == PartStates.DEAD || !parts.Contains(CloseUp))) SetCloseUp(null);
            view.Collect(ViewParts, root.transform); if (!fuelOn) { view.SetDim(CloseUpWeapons); DrawView(); }
            string selKey = selected?.Key; var groupKeys = group.Select(g => g.Key).ToList(); string mountKey = mountSel?.Mount;
            all = Scanner.Scan(parts, entry, Vector3.Cross(dorsal, -nose), root.transform, Upright);
            slots = all.Where(s => s.On).ToList();
            if (fuelOn) { FindTanks(); FuelView(); }
            mountSel = mountKey == null ? null : all.FirstOrDefault(s => s.Mount == mountKey);
            selected = selKey == null ? null : slots.FirstOrDefault(s => s.Key == selKey);
            group.Clear(); if (selected != null) group.AddRange(slots.Where(s => groupKeys.Contains(s.Key)));
            KeepDrag();
            if (selected == null && page == Page.Fit) LeaveFit();
            if (selected == null && page == Page.Weapons) page = Page.Stations;
            LearnTrims();
        }

        // --- Planes mirror left to right and are drawn head-on; ships repeat around their length and stand upright. Kept per craft. ---
        public bool Radial => entry?.Radial ?? false;
        public bool Upright => entry?.Upright ?? false;
        static bool FromVab
        {
            get
            {
                if (!HighLogic.LoadedSceneIsEditor) return FlightGlobals.ActiveVessel?.launchedFrom == "LaunchPad";
                var f = EditorLogic.fetch.ship.shipFacility; return (f == EditorFacility.None ? EditorDriver.editorFacility : f) == EditorFacility.VAB;
            }
        }
        // A VAB craft is a ship unless it stands on wheels; landing legs don't count.
        public static bool ShipLike(IEnumerable<Part> ps, bool vab) => vab && !ps.Any(p => p.Modules.OfType<ModuleWheelBase>().Any(m => m.wheelType != WheelType.LEG));
        public void SetRadial(bool on) { if (entry == null) return; entry.SymOff = false; entry.Radial = on; entry.Save(); Refresh(); }
        public void SetUpright(bool on) { if (entry == null) return; entry.Upright = on; entry.Save(); Refresh(); Look(0, 0); }
        string SymName => !sym ? "off" : Radial ? "radial" : "mirror";
        // Off, mirror, radial and round again.
        public void NextSymmetry() { if (!sym) SetRadial(false); else if (!Radial) SetRadial(true); else { SetRadial(Upright); sym = false; if (fuelOn) Refresh(); } shown.Clear(); Say("SYMMETRY " + SymName.ToUpperInvariant()); }

        static readonly int[] RingSizes = { 2, 3, 4, 6, 8 };
        // Copies a new point gets around a single part: set here, else as the editor's own symmetry button stands.
        public int Ring { get { if (entry.Ring > 0) return entry.Ring; int n = EditorLogic.fetch != null ? EditorLogic.fetch.symmetryMode + 1 : 1; return n > 1 ? n : 4; } set { entry.Ring = value; entry.Save(); } }
        void NextRing() { int i = Array.IndexOf(RingSizes, Ring); Ring = RingSizes[(i + 1) % RingSizes.Length]; }

        bool ReadCraft()
        {
            lockedReason = null;
            if (HighLogic.LoadedSceneIsEditor)
            {
                var el = EditorLogic.fetch; root = EditorLogic.RootPart;
                if (el == null || root == null) return false;
                parts = el.ship.parts; craftName = el.ship.shipName;
                if (!EditorOps.Ready) lockedReason = "EDITOR HOOKS MISSING";
                craftRot = root.transform.rotation; nose = root.transform.up; dorsal = -root.transform.forward; mirrorNormal = root.transform.right;
                return true;
            }
            var v = FlightGlobals.ActiveVessel;
            if (v == null || v.rootPart == null) return false;
            parts = v.parts; root = v.rootPart; craftName = v.vesselName;
            var rt = root.transform;
            craftRot = rt.rotation; nose = rt.up; dorsal = -rt.forward; mirrorNormal = rt.right;
            lockedReason = Rearm.BlockReason(v);
            return true;
        }

        public void Dispose() { if (Open) SaveSettings(); view?.Dispose(); view = null; }

        public bool MouseOver
        {
            get { var m = Input.mousePosition; return Open && !Hidden && Window.Contains(new Vector2(m.x, Screen.height - m.y)); }
        }

        public void Draw()
        {
            if (!Visible) return;
            if (!styled) Style();
            Layout();
            if (!Studio)
            {
                if (scaleTo != null) { MfdScale = scaleTo.Value; scaleTo = null; }
                mfdWindow.width = W * Mag; mfdWindow.height = H * Mag;
                mfdWindow.x = Mathf.Clamp(mfdWindow.x, 0, Mathf.Max(0, Screen.width - mfdWindow.width)); mfdWindow.y = Mathf.Clamp(mfdWindow.y, 0, Mathf.Max(0, Screen.height - mfdWindow.height));
            }
            if (Event.current.type == EventType.Repaint) FitTexture();
            // A redraw each second picks up shape changes from other mods, such as procedural wings settling after load.
            if (Event.current.type == EventType.Repaint && Time.unscaledTime >= nextDraw) { nextDraw = Time.unscaledTime + 1f; DrawView(); }
            Scaled(at =>
            {
                var to = GUI.Window(0x4BDA10, at, DrawWindow, "", Studio ? bezel : housing);
                if (to.position != at.position) { var r = Window; r.position = to.position * (r.width / at.width); Window = r; }
            });
            if (Studio)
            {
                var r = studioWindow;
                if (resizeTo != null) { r.width = resizeTo.Value.x; r.height = resizeTo.Value.y; resizeTo = null; }
                r.width = Mathf.Clamp(r.width, 820, Mathf.Max(820, Screen.width - 20)); r.height = Mathf.Clamp(r.height, 560, Mathf.Max(560, Screen.height - 20));
                r.x = Mathf.Clamp(r.x, 0, Mathf.Max(0, Screen.width - r.width)); r.y = Mathf.Clamp(r.y, 0, Mathf.Max(0, Screen.height - r.height));
                studioWindow = r;
            }
        }

        bool painting;
        // Set by the test harness in place of the mouse.
        public Vector2? MouseShow;
        // Draws the whole window into the current render target at its screen spot, for test captures.
        public void PaintWindow()
        {
            if (!styled) Style();
            painting = true;
            Scaled(at => { GUI.BeginGroup(at); GUI.Box(new Rect(0, 0, at.width, at.height), "", Studio ? bezel : housing); DrawWindow(0); GUI.EndGroup(); });
            painting = false;
        }

        // Text on the scaled flight MFD is drawn with a font of its size on screen, unscaled, so it stays sharp and readable at any MFD size.
        readonly Dictionary<GUIStyle, GUIStyle> sized = new Dictionary<GUIStyle, GUIStyle>(); float sizedFor = 1f;
        GUIStyle Sized(GUIStyle st, float k)
        {
            if (sizedFor != k) { sized.Clear(); sizedFor = k; }
            GUIStyle c;
            if (!sized.TryGetValue(st, out c))
            {
                int fs = st.fontSize > 0 ? st.fontSize : st.font != null ? st.font.fontSize : GUI.skin.font != null ? GUI.skin.font.fontSize : 13;
                var pd = st.padding;
                // Never below 9 px, so the smallest MFD still reads.
                c = new GUIStyle(st) { fontSize = Mathf.Max(Mathf.RoundToInt(fs * k), Mathf.Min(fs, 9)), contentOffset = st.contentOffset * k,
                    padding = new RectOffset(Mathf.RoundToInt(pd.left * k), Mathf.RoundToInt(pd.right * k), Mathf.RoundToInt(pd.top * k), Mathf.RoundToInt(pd.bottom * k)) };
                sized[st] = c;
            }
            return c;
        }

        T Crisp<T>(Rect r, GUIStyle st, Func<Rect, GUIStyle, T> draw)
        {
            float k = Studio ? 1f : Mag;
            if (Mathf.Abs(k - 1f) < 0.01f || st == null || st == GUIStyle.none) return draw(r, st);
            var m = GUI.matrix;
            GUI.matrix = Matrix4x4.identity; Vector2 at = GUIUtility.GUIToScreenPoint(r.position); GUI.matrix = m;
            Vector3 w = m.MultiplyPoint3x4(at);
            GUI.matrix = Matrix4x4.TRS(w, Quaternion.identity, Vector3.one) * Matrix4x4.Scale(new Vector3(1 / k, 1 / k, 1)) * Matrix4x4.TRS(-w, Quaternion.identity, Vector3.one) * m;
            try { return draw(new Rect(r.x, r.y, r.width * k, r.height * k), Sized(st, k)); }
            finally { GUI.matrix = m; }
        }

        void Label(Rect r, string t, GUIStyle st) { Crisp(r, st, (q, z) => { GUI.Label(q, t, z); return 0; }); }
        void Label(Rect r, GUIContent c, GUIStyle st) { Crisp(r, st, (q, z) => { GUI.Label(q, c, z); return 0; }); }
        bool Button(Rect r, string t, GUIStyle st) => Crisp(r, st, (q, z) => GUI.Button(q, t, z));
        string TextField(Rect r, string t, GUIStyle st) => Crisp(r, st, (q, z) => GUI.TextField(q, t, z));
        string TextField(Rect r, string t, int max, GUIStyle st) => Crisp(r, st, (q, z) => GUI.TextField(q, t, max, z));

        // The flight MFD is laid out at 1x and scaled whole. A scale also applies to the clip area it is set in, so shrinking goes outside and enlarging inside.
        void Scaled(Action<Rect> draw)
        {
            var keep = GUI.matrix; float k = Studio ? 1f : Mathf.Min(1f, Mag); var w = Window;
            GUI.matrix = keep * Matrix4x4.Scale(new Vector3(k, k, 1));
            try { draw(new Rect(w.x / k, w.y / k, w.width / k, w.height / k)); }
            finally { GUI.matrix = keep; }
        }

        void DrawWindow(int id)
        {
            var keep = GUI.matrix;
            if (!Studio && Mag > 1f) GUIUtility.ScaleAroundPivot(Vector2.one * Mag, Vector2.zero);
            try { DrawContent(); }
            finally { GUI.matrix = keep; }
        }

        // The list's clip area; larger on an enlarged MFD, whose lists are paged, since sharp text shrinks it again.
        void BeginRows(Rect rowsBox) { float k = Studio ? 1f : Mathf.Max(1f, Mag); GUI.BeginGroup(new Rect(rowsBox.x, rowsBox.y, rowsBox.width * k, rowsBox.height * k)); }

        void DrawContent()
        {
            listBox = Rect.zero; toolX = 10; LineEnds.Clear(); front.Clear(); pages = 1;
            if (Event.current.type == EventType.Repaint) hint = "";
            if (painting && MouseShow != null) Event.current.mousePosition = MouseShow.Value;
            MenuInput();
            if (!painting && !Studio && HelpPinned && Event.current.type == EventType.MouseDown && screen.Contains(Event.current.mousePosition)) { HelpPinned = false; pressAt = new Vector2(-999, -999); Event.current.Use(); }
            // Controls under an open menu must not light up or show their tooltips.
            var realMouse = Event.current.mousePosition;
            if (menu != null && Event.current.type == EventType.Repaint && menuBox.Contains(realMouse)) Event.current.mousePosition = new Vector2(-9999, -9999);
            if (!painting && Event.current.type == EventType.KeyDown && Event.current.keyCode == KeyCode.Escape && CanEscape)
            {
                Escape(); Event.current.Use();
            }
            if (!painting && releaseFocus)
            {
                GUI.FocusControl(null); GUIUtility.keyboardControl = 0; releaseFocus = false;
            }
            if (Studio) Label(new Rect(12, 5, Window.width - 24, 20), "BDA LOADOUTS  -  " + (craftName ?? "").ToUpperInvariant(), textBold);
            else Casing();
            GUI.DrawTexture(screen, black);
            if (!HasCraft)
            {
                Label(new Rect(screen.x, screen.center.y - 10, screen.width, 20), Studio ? "PLACE OR LOAD A CRAFT TO ARM IT" : "NO CRAFT", textCentered);
                if (Studio && Tool("Close", "Close the loadout window", false, Window.width - 10)) Addon.Instance?.Close();
                if (!Studio) Frame(false);
                if (!painting) DragBy();
                return;
            }
            // On the flight MFD the store list and the loadouts take the whole screen.
            bool fullList = !Studio && page == Page.Weapons && selected != null, fullPage = fullList || !Studio && page == Page.Presets;
            if (fullPage) { var o = GUI.color; GUI.color = Color.black; GUI.DrawTexture(screen, Texture2D.whiteTexture); GUI.color = o; }
            else if (view != null) GUI.DrawTexture(screen, view.Texture, ScaleMode.StretchToFill, false);

            float titleW = Studio ? screen.width - 180 : screen.width - 12;
            if (fullPage) { }
            else if (CloseUp != null)
            {
                var mine = Shown.Where(x => x.Alive).ToList();
                float tw = Studio ? PageTag(screen.x + 6, screen.y + 4, "CLOSE-UP", setup ? Amber : Green) + 8 : 0;
                string count = mine.Count(x => x.Weapon != null) + (Studio ? "/" + mine.Count : " OF " + mine.Count + " LOADED");
                if (!Studio && page == Page.Fit) Label(Mid(Title(screen.y + 4, "ADJUST", selected?.Info != null ? "STA " + selected.Number + "  " + selected.Info.Title : "")), FitMode == FitTool.Offset && FitLead != null ? FitAmount(FitLead, fitPick).ToUpperInvariant() : "", textMidDim);
                else if (!Studio) Label(Mid(Title(screen.y + 4, "CLOSE-UP", CloseUp.partInfo.title)), count, textMidDim);
                else Label(new Rect(screen.x + 6 + tw, screen.y + 4, titleW - tw, 18), Short(CloseUp.partInfo.title.ToUpperInvariant(), (int)((titleW - tw) / CharW) - count.Length - 2) + "  " + count, setup ? textAmber : text);
                if (Studio && Btn(new Rect(screen.x + 6, screen.y + 24, 96, 20), "Whole craft", "Go back to the whole craft, at the angle you left it")) Flip();
            }
            else
            {
                if (Studio && !FuelOpen && Btn(new Rect(screen.x + 6, screen.y + (setup ? 26 : 5), 96, 20), "Focus part", "Click this, then a pylon or any other part, to see it close up", PickMode && PickingFocus)) ArmFocus();
                if (Studio && !FuelOpen && CanFlip && Btn(new Rect(screen.x + 108, screen.y + (setup ? 26 : 5), 84, 20), "Last part", "Return to " + lastPart.partInfo.title)) Flip();
                // The craft and page are already named in the title and toolbar.
                if (Studio) { if (setup) PageTag(screen.x + 6, screen.y + 4, "SETUP", Amber); }
                else
                {
                    float y = Title(screen.y + 4, page == Page.SaveName ? "SAVE LOADOUT" : Confirming ? "CONFIRM" : FuelOpen ? "FUEL" : "STATIONS", !FuelOpen ? craftName : tanks.Count == 0 ? "NO FUEL TANKS" : (PickedTank != null ? PickedTank.Name + "  " + Percent(PickedTank.Share) : "ALL TANKS  " + FuelTotal));
                    if (page == Page.Stations)
                    {
                        var lost = Lost;
                        if (lost.Count > 0) { Label(Mid(y), Short("LOST IN FLIGHT: STA " + string.Join(", ", lost.Select(n => n.ToString()).ToArray()), (int)(titleW / CharW)), textMidAmber); y += 18; }
                        DrawCounters(y);
                    }
                }
            }
            if (Studio && multi) Label(new Rect(screen.xMax - 160, screen.y + 4, 154, 18), "MULTI SELECT", textRight);

            if (!painting && Event.current.type == EventType.Layout) FuelLeft();
            KeepClear();
            FitInput();
            if (page == Page.Stations || page == Page.Weapons && !fullList) DrawStations();
            if (Studio) GUI.DrawTexture(side, panel);
            if (numbering) DrawNumbering();
            else if (setup && mountSel != null && mountSel.On) DrawMountPanel();
            else if (setup) DrawSetupHelp();
            if (page == Page.Weapons && selected != null) DrawWeapons();
            if (page == Page.Presets) DrawPresets();
            if (page == Page.Stock) DrawStock();
            if (page == Page.Stores) DrawStores();
            if (FuelOpen) DrawFuel();
            if (page == Page.SaveName) DrawSaveName();
            if (Confirming) DrawConfirmation();
            if (Studio && !setup && page == Page.Stations) DrawStationList();
            if (!painting && Event.current.type == EventType.Repaint)
            {
                string focus = GUI.GetNameOfFocusedControl();
                Typing = (page == Page.SaveName && focus == "bdalName") || (page == Page.Weapons && focus == "bdalFind") || (page == Page.Stock && focus == "bdalStockFind") || focus == "bdalOnlyFind";
            }
            DrawFront(); DrawFit();

            if (Studio) Toolbar();
            DrawStatus();
            if (!Studio) Frame(true);

            // Right-drag turns the view (see TurnByMouse), middle-drag moves it, the wheel zooms toward the mouse; HEAD resets all three.
            var e = Event.current;
            if (view != null && !fullPage && screen.Contains(e.mousePosition))
            {
                if (e.type == EventType.MouseDown && e.button == 1) { Turning = true; e.Use(); }
                else if (e.type == EventType.MouseDrag && e.button == 1) e.Use();
                else if (e.type == EventType.MouseDrag && e.button == 2)
                {
                    float mpp = view.HalfWidth * 2 / screen.width;
                    view.Pan += new Vector2(-e.delta.x, e.delta.y) * mpp;
                    DrawView(); e.Use();
                }
                else if (e.type == EventType.ScrollWheel)
                {
                    float f = e.delta.y < 0 ? 1.2f : 1 / 1.2f, z = Mathf.Clamp(view.Zoom * f, 1f, 12f); f = z / view.Zoom;
                    var at = new Vector2(((e.mousePosition.x - screen.x) / screen.width * 2 - 1) * view.HalfWidth,
                                         (1 - (e.mousePosition.y - screen.y) / screen.height * 2) * view.HalfHeight);
                    view.Pan += at * (1 - 1 / f); view.Zoom = z;
                    if (z <= 1f) view.Pan = Vector2.zero;
                    DrawView(); e.Use();
                }
            }
            if (Studio) Grip();
            DrawPrompt();
            if (Event.current.type == EventType.Repaint) Event.current.mousePosition = realMouse;
            DrawMenu(realMouse); DrawTip(realMouse);
            if (!painting) DragBy();
        }

        // The hangar window drags by its title; the flight MFD by any part of its housing.
        void DragBy()
        {
            if (Studio) { GUI.DragWindow(new Rect(0, 0, Window.width, 26)); return; }
            GUI.DragWindow(new Rect(0, 0, W, Glass.y - 4)); GUI.DragWindow(new Rect(0, Glass.yMax + 4, W, H - Glass.yMax - 4));
            GUI.DragWindow(new Rect(0, 0, Glass.x - 4, H)); GUI.DragWindow(new Rect(Glass.xMax + 4, 0, W - Glass.xMax - 4, H));
        }

        // The page name in reverse video, as on a real MFD; returns its width.
        float PageTag(float x, float y, string name, Color c)
        {
            float w = textTag.CalcSize(new GUIContent(name)).x + 10;
            var keep = GUI.color; GUI.color = c; GUI.DrawTexture(new Rect(x, y, w, 18), Texture2D.whiteTexture); GUI.color = keep;
            Label(new Rect(x, y, w, 18), name, textTag);
            return w;
        }

        // A flight page's name with what it is about on the next line, both centred. Returns where the next line goes.
        float Title(float y, string page, string about)
        {
            float w = textTag.CalcSize(new GUIContent(page)).x + 10;
            PageTag(screen.center.x - w / 2, y, page, Green);
            Label(Mid(y + 20), Short((about ?? "").ToUpperInvariant(), (int)((screen.width - 12) / CharW)), textMid);
            return y + 38;
        }
        Rect Mid(float y) => new Rect(screen.x + 6, y, screen.width - 12, 18);

        // Bottom-right corner drags the window size.
        void Grip()
        {
            var g = new Rect(Window.width - 20, Window.height - 20, 18, 18); var e = Event.current;
            Label(g, "//", textDim);
            int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.MouseDown && e.button == 0 && g.Contains(e.mousePosition)) { resizing = true; GUIUtility.hotControl = id; e.Use(); }
            else if (resizing && e.type == EventType.MouseDrag) { resizeTo = new Vector2(e.mousePosition.x + 8, e.mousePosition.y + 8); e.Use(); }
            else if (resizing && (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp)) { resizing = false; GUIUtility.hotControl = 0; e.Use(); }
        }

        // HELP push-button: hover shows the help for this page, a press keeps it open, and a click anywhere on the screen closes it.
        public bool HelpPinned;
        public bool HelpShowing { get; private set; }
        // A heading, or a key or mark with its meaning; short ones go two to a line.
        public class HelpRow { public string Head, Key, Text, Key2, Text2; }
        public const float HelpText = 120, HelpHalf = 222, HelpText2 = 60, HelpRowH = 18, HelpHeadH = 28;

        void HelpOverlay(bool over)
        {
            HelpShowing = HelpPinned || over;
            if (!HelpShowing) return;
            var keep = GUI.color; GUI.color = Color.black; GUI.DrawTexture(new Rect(screen.x + 4, screen.y, screen.width - 8, screen.height), Texture2D.whiteTexture); GUI.color = keep;
            bool list = page == Page.Weapons && selected != null, loads = page == Page.Presets, saving = page == Page.SaveName || Confirming;
            float x = screen.x + 8, y = screen.y + 4;
            string title = "HELP: " + (page == Page.Fit ? "ADJUSTING A STORE" : list ? "CHOOSING A STORE" : loads ? "LOADOUTS" : saving ? "SAVING A LOADOUT" : FuelOpen ? "FUEL" : "STATIONS");
            PageTag(screen.center.x - (textTag.CalcSize(new GUIContent(title)).x + 10) / 2, y, title, Amber);
            y += 20;
            var rows = HelpRows(page == Page.Fit ? "fit" : list ? "list" : loads ? "loadouts" : saving ? "saving" : FuelOpen ? "fuel" : "stations", Radial, Upright, Lost.Count > 0);
            float inset = Mathf.Max(0, (screen.width - 16 - HelpWidth(rows)) / 2);
            foreach (var r in rows)
            {
                if (r.Head != null)
                {
                    Label(new Rect(x, y + 8, screen.width - 16, 18), r.Head, textMidAmber);
                    GUI.color = new Color(Amber.r, Amber.g, Amber.b, 0.4f); GUI.DrawTexture(new Rect(x, y + 25, screen.width - 16, 1), Texture2D.whiteTexture); GUI.color = keep;
                    y += HelpHeadH; continue;
                }
                HelpCell(x + inset, y, r.Key, r.Text, HelpText, screen.width - 16 - inset);
                if (r.Key2 != null) HelpCell(x + inset + HelpHalf, y, r.Key2, r.Text2, HelpText2, screen.width - 16 - inset - HelpHalf);
                y += HelpRowH;
            }
            Label(new Rect(x, screen.yMax - 20, screen.width - 16, 18), HelpPinned ? "Click anywhere to close" : "Press HELP to keep this open", textMidDim);
        }

        // The widest line, so the block sits in the middle of the screen.
        public static float HelpWidth(List<HelpRow> rows) => rows.Where(r => r.Head == null).Max(r => Mathf.Max(HelpEnd(r.Key, r.Text, HelpText), r.Key2 == null ? 0 : HelpHalf + HelpEnd(r.Key2, r.Text2, HelpText2)));
        static float HelpEnd(string key, string say, float gap) => (key.StartsWith("*") ? 24 : gap) + say.Length * CharW;

        void HelpCell(float x, float y, string key, string say, float gap, float width)
        {
            if (!key.StartsWith("*")) Label(new Rect(x, y, gap, HelpRowH), key, helpKey);
            else
            {
                gap = 24; var c = new Rect(x + 2, y + 3, 13, 13);
                Mark(c, key == "*loaded" || key == "*picked" ? dot : ring, key == "*loaded" ? Loaded : key == "*picked" ? Amber : key == "*twin" ? TwinColor : Empty);
                if (key == "*part") Mark(new Rect(c.center.x - 3, c.center.y - 3, 6, 6), dot, Loaded);
            }
            Label(new Rect(x + gap, y, width - gap, HelpRowH), say, text);
        }

        static HelpRow Head(string t) => new HelpRow { Head = t };
        static HelpRow Tip(string k, string t, string k2 = null, string t2 = null) => new HelpRow { Key = k, Text = t, Key2 = k2, Text2 = t2 };

        public static List<HelpRow> HelpRows(string page, bool radial, bool upright, bool lost)
        {
            if (page == "list") return new List<HelpRow>
            {
                Head("PICK A STORE"),
                Tip("Click store", "Put it on the station"),
                Tip("Green row", "What the station carries now"),
                Tip("SEARCH", "Find a store by name"),
                Tip("Bottom keys", "Show one type of store"),
                Tip("Arrow keys", "Turn the page; the mouse wheel does too"),
                Head("OTHER KEYS"),
                Tip(radial ? "RING" : "MIRROR", radial ? "When boxed, loads the whole ring" : "When boxed, loads the other side too"),
                Tip("ADJUST", "Slide or turn the store on its mount"),
                Tip("UNLOAD", "Take the store off"),
                Tip("PREV/NEXT STA", "Go to another station's list"),
                Tip("BACK", "Leave without changing anything"),
                Head("TYPES OF STORE"),
                Tip("A-A", "Air-to-air", "GUNS", "Guns and gun pods"),
                Tip("A-G", "Air-to-ground", "PODS", "Targeting and ECM"),
                Tip("BOMB", "Bombs", "TANK", "Drop tanks"),
                Tip("TORP", "Torpedoes", "OTHER", "Everything else"),
            };
            if (page == "fit") return new List<HelpRow>
            {
                Head("MOVE THE STORE"),
                Tip("OFFSET", "Slide it: drag an arrow"),
                Tip("ROTATE", "Turn it: drag a ring"),
                Tip("Lowest keys", "Move it one step, right side"),
                Tip("AXIS", "Which way those two keys go"),
                Tip("STEP", "Coarse, fine or free"),
                Head("FINISH"),
                Tip("APPLY", "Put the store where the picture shows"),
                Tip("RESET FIT", "Its usual position; then press APPLY"),
                Tip("BACK", "Leave; what is not applied is dropped"),
                Head("GOOD TO KNOW"),
                Tip("SYM", "Boxed: the matching store moves too"),
                Tip("Right-drag", "Turn the view to reach a hidden arrow"),
            };
            if (page == "loadouts") return new List<HelpRow>
            {
                Head("USE A LOADOUT"),
                Tip("Click one", "Put it on the craft"),
                Tip("ON CRAFT", "The loadout the craft has now"),
                Head("WHICH ONES TO LIST"),
                Tip("ALL", "Every saved loadout"),
                Tip("THIS CRAFT", "Only the ones saved for this craft"),
                Tip("OTHER CRAFT", "Ones from other craft. Each store goes to"),
                Tip("", "the most similar station on this craft"),
                Head("SAVE AND DELETE"),
                Tip("SAVE LOADOUT", "Save what the craft carries now"),
                Tip("DELETE", "Press it, then click the one to delete"),
            };
            if (page == "fuel") return new List<HelpRow>
            {
                Head("READ THE TANKS"),
                Tip("Bright part", "Fuel in the tank, up to the fill line"),
                Tip("Amber fuel", "A quarter or less is left"),
                Head("CHANGE THE FUEL"),
                Tip("Drag the bar", "Set the level you want"),
                Tip("+10% / -10%", "Set it a tenth higher or lower"),
                Tip("REFUEL", "Fill or drain the tanks to that level"),
                Tip("Click tank", "Set only that one; again for all"),
                Tip("TANK SYM", "Boxed: matching tanks are set together"),
                Tip("PREV/NEXT", "Step through the tanks"),
                Tip("SHOW EMPTY", "Also list tanks that are kept empty"),
                Head("GOOD TO KNOW"),
                Tip("REARM", "Refills to the set level, never drains"),
                Tip("Loadouts", "Never change your tanks"),
            };
            if (page == "saving") return new List<HelpRow>
            {
                Head("NAME YOUR LOADOUT"),
                Tip("Type a name", "Then press OK or Enter to save"),
                Tip("Same name", "Asks before replacing the old one"),
                Tip("CANCEL", "Go back without saving"),
            };
            var rows = new List<HelpRow>
            {
                Head("LOAD THE CRAFT"),
                Tip("Click station", "Choose a store for it"),
                Tip("Click rack", "Zoom in to its points"),
                Tip("MULTI PICK", "Load several stations at once"),
                Tip("SYM", "Load the matching stations too"),
                Head("OTHER KEYS"),
                Tip("REARM", "Reload, refuel, refill ammo and flares"),
                Tip("LOADOUTS", "Put a saved loadout on the craft"),
                Tip("SAVE LOADOUT", "Save what the craft carries now"),
                Tip("CLEAR ALL", "Empty every station (press twice)"),
                Tip("RESET VIEW", upright ? "Back to the side view" : "Back to the head-on view"),
                Tip("LAST PYLON", "Back to the last close-up"),
                Head("MARKS ON THE CRAFT"),
                Tip("*empty", "Empty", "*loaded", "Loaded"),
                Tip("*part", "Rack, partly loaded", "*picked", "Picked"),
                Tip("*twin", "Matching station, loaded too"),
                Head("MOUSE AND KEYBOARD"),
                Tip("Right-drag", "Turn", "Ctrl+Z", "Undo"),
                Tip("Middle-drag", "Move", "Ctrl+Y", "Redo"),
                Tip("Wheel", "Zoom", "Esc", "Back"),
            };
            if (lost) rows.Insert(rows.FindIndex(r => r.Key == "*twin") + 1, Tip("LOST IN FLIGHT", "Broken off; back on the next launch"));
            return rows;
        }

        // --- Editor toolbar: pages on the left, tools in the middle, view and close on the right. ---
        bool Btn(Rect r, string label, string tip, bool on = false) { Hint(r, tip); return Button(r, label, on ? keyOn : keyStyle); }

        // Tooltip for whatever was drawn last under the mouse.
        string hint = "";
        void Hint(Rect r, string tip) { if (Event.current.type == EventType.Repaint && r.Contains(Event.current.mousePosition)) hint = tip; }

        bool Tool(string label, string tip, bool on = false, float right = 0)
        {
            float kw = 18 + label.Length * CharW; var r = new Rect(right > 0 ? right - kw : toolX, 30, kw, 24);
            if (right <= 0) toolX += kw + 6;
            bool hit = Btn(r, label, tip, on);
            if (on) Underline(r);
            return hit;
        }

        void Underline(Rect r) { var o = GUI.color; GUI.color = Amber; GUI.DrawTexture(new Rect(r.x, r.yMax - 2, r.width, 2), Texture2D.whiteTexture); GUI.color = o; }

        // A thin line between groups of buttons.
        void Gap() { var o = GUI.color; GUI.color = Dim; GUI.DrawTexture(new Rect(toolX + 3, 33, 1, 18), Texture2D.whiteTexture); GUI.color = o; toolX += 13; }

        class Choice { public string Label, Tip; public System.Action Do; }
        string menu, menuShut; List<Choice> choices; Rect menuBox; const float RowH = 22;
        public string MenuOpen => menu; public Rect MenuBox => menuBox;
        public string MenuItems => menu == null ? "" : string.Join("|", choices.Where(c => c.Label != null).Select(c => c.Label).ToArray());
        public void OpenMenu(string name) { choices = Choices(name); menu = name; }
        public bool Choose(string label)
        {
            var c = menu == null ? null : choices.FirstOrDefault(x => x.Label == label); if (c == null) return false;
            menu = null; c.Do(); return true;
        }

        void Drop(string name, string tip, bool on = false, float right = 0)
        {
            float kw = 32 + name.Length * CharW; var r = new Rect(right > 0 ? right - kw : toolX, 30, kw, 24);
            if (right <= 0) toolX += kw + 6;
            bool open = menu == name;
            Hint(r, tip);
            if (Button(r, name, open || on ? dropOn : dropStyle) && menuShut != name) { OpenMenu(name); open = true; }
            var o = GUI.color; GUI.color = open || on ? Amber : new Color(0.85f, 0.88f, 0.85f);
            for (int i = 0; i < 4; i++) GUI.DrawTexture(new Rect(r.xMax - 16 + i, r.y + 10 + i, 8 - 2 * i, 1), Texture2D.whiteTexture);
            GUI.color = o;
            if (on) Underline(r);
            if (!open) return;
            float w = Mathf.Max(kw, choices.Max(c => c.Label == null ? 0 : c.Label.Length) * CharW + 24), h = 8 + choices.Sum(c => c.Label == null ? 7 : RowH);
            menuBox = new Rect(Mathf.Min(r.x, Window.width - w - 8), r.yMax + 2, w, h);
        }

        List<Choice> Choices(string name)
        {
            var list = new List<Choice>();
            System.Action<string, string, System.Action> add = (l, t, d) => list.Add(new Choice { Label = l, Tip = t, Do = d });
            System.Action line = () => list.Add(new Choice());
            if (name == "Loadouts")
            {
                const int most = 12;
                foreach (var x in entry == null ? new List<Preset>() : InOrder(entry.Presets, OnCraft().Contains).Take(most).ToList())
                {
                    var pr = x; int filled = pr.Slots.Count(v => v.Weapon.Length > 0);
                    add(Short(pr.Name, 30), "Put this loadout on the craft: " + filled + (filled == 1 ? " station" : " stations") + " loaded", () => { if (Editable) { LoadPreset(pr); page = Page.Stations; } });
                }
                if (list.Count > 0) line();
                add("Save current...", "Save the weapons now on the craft as a named loadout", BeginSave);
                add("All saved loadouts...", "Every loadout saved on any craft: load one, use one from another craft, or delete", () => OpenLoadouts(Scope.All));
            }
            else if (name == "Hardpoints")
            {
                add("Edit hardpoints", "Choose which nodes on the craft are hardpoints, the parts each one takes, and their numbers", () => { Setup = true; Say("CLICK NODES TO MAKE THEM HARDPOINTS"); });
                add("Add a point...", "Put a new hardpoint anywhere on a part's surface", () => { Setup = true; ArmPoint(); });
                add("Number stations...", "Click the stations in the order you want them numbered; flight uses the same numbers", BeginNumbering);
                line();
                add("Symmetry: " + SymName, "Click to step through off, mirror (left and right) and radial (around the ship)", NextSymmetry);
            }
            else if (name == "Stores")
            {
                add("New store...", "Click a part you built on a station: it and the parts under it become a store for any craft", ArmStore);
                add("Manage stores...", "List or delete the stores you made", () => { Select(null); page = Page.Stores; ResetScroll(); });
                add("Flight stock...", "Choose the weapons this craft can reload on the runway", OpenStock);
            }
            else if (name == "View")
            {
                if (Upright)
                {
                    add("Front", "Upright side view, with zoom and position reset", () => Look(0, 0));
                    add("Right side", "Turn to the ship's right side", () => Look(-90, 0));
                    add("Left side", "Turn to the ship's left side", () => Look(90, 0));
                    add("Back", "Turn to the far side", () => Look(180, 0));
                    add("Top", "Look down at the nose: every ring spreads out", () => Look(0, 89));
                    add("Bottom", "Look up at the engines", () => Look(0, -89));
                }
                else
                {
                    add("Head-on", "Look at the nose, with zoom and position reset", () => Look(0, 0));
                    add("Right side", "Look at the craft's right side", () => Look(90, 0));
                    add("Left side", "Look at the craft's left side", () => Look(-90, 0));
                    add("Rear", "Look at the tail", () => Look(180, 0));
                    add("Above", "Look down on the craft", () => Look(0, 89));
                    add("Below", "Look up at the underside, where most hardpoints are", () => Look(0, -89));
                }
                line();
                add(Upright ? "Show as a plane" : "Show as a ship", Upright ? "Open head-on and number stations left to right" : "Stand the craft upright and number stations from the top down", () => SetUpright(!Upright));
                line();
                if (CloseUp != null) add("Whole craft", "Leave the close-up", Flip);
                else
                {
                    add("Focus part...", "Click a pylon or any other part to see it close up", ArmFocus);
                    if (CanFlip) add("Last part", "Return to " + lastPart.partInfo.title, Flip);
                }
            }
            return list;
        }

        void Look(float yawDeg, float pitchDeg) { if (view == null) return; view.Zoom = 1f; view.Pan = Vector2.zero; Turn(yawDeg, pitchDeg); }
        public void ToggleMulti()
        {
            multi = !multi;
            if (!multi && !Studio && page == Page.Stations) { selected = null; group.Clear(); }
            Say(multi && Studio ? "CLICK STATIONS, THEN PICK A WEAPON" : "");
        }
        public bool ListOpen => page == Page.Weapons && selected != null;
        public void OpenList() { if (selected == null) return; page = Page.Weapons; ResetScroll(); filter = ""; findOpen = false; }
        // Loads the picked stations; on the flight MFD the list then gives way to the pylon or craft it came from.
        public void LoadPicked(WeaponInfo w) { StopTyping(); Assign(Picked, w); if (!Studio) Back(true); }
        // Leaves the flight list; MULTI keeps its picks unless a store was just chosen.
        void Back(bool done = false) { page = Page.Stations; ResetScroll(); filter = ""; findOpen = false; if (done || !multi) { selected = null; group.Clear(); } }
        void Arm(bool on, bool store, bool focus) { mountSel = null; PickMode = on; PickingStore = on && store; PickingFocus = on && focus; Say(""); }
        public void ArmPoint() => Arm(!PickMode || PickingStore || PickingFocus, false, false);
        // The craft is drawn on the station page only, so picking a part starts there.
        public void ArmFocus() { if (CloseUp != null) SetCloseUp(null); if (!setup) Select(null); Arm(!(PickMode && PickingFocus), false, true); }
        public void ArmStore() { Select(null); Arm(!(PickMode && PickingStore), true, false); }

        void Toolbar()
        {
            if (setup)
            {
                if (Tool("Finish setup", "Leave hardpoint setup and go back to loading stations", true)) Setup = false;
                Gap();
                if (Tool("Add point", "Click a part to see it close up, then click the exact spot for a hardpoint", PickMode && !PickingStore && !PickingFocus)) ArmPoint();
                if (Tool("Symmetry: " + SymName, "Also change the matching spots: mirror is left and right, radial is around the ship", sym)) NextSymmetry();
                if (sym && Radial && Tool("Ring: " + Ring + "x", "Copies a new point gets around a single part. Parts placed with symmetry use their own number")) NextRing();
                Gap();
                if (Tool("Reset hardpoints", "Go back to the hardpoints found automatically; points you added stay")) ResetSetup();
            }
            else
            {
                bool sure = Time.realtimeSinceStartup < clearUntil;
                if (Tool("Stations", "Show every station beside the craft", page == Page.Stations || page == Page.Weapons)) { page = Page.Stations; selected = null; group.Clear(); }
                Drop("Loadouts", "Load, save or delete named loadouts for this craft", page == Page.Presets || page == Page.SaveName && storeRoot == null);
                Drop("Stores", "Make your own store from parts, or limit what can be reloaded on the runway", page == Page.Stock || page == Page.Stores || PickMode && PickingStore || storeRoot != null);
                Drop("Hardpoints", "Choose, number or add the places that hold stores");
                if (Tool("Fuel", "See how full every tank is, and fill them", FuelOpen)) OpenFuel();
                Gap();
                if (Tool("Multi-select", "Pick several stations, then one weapon for all of them", multi)) ToggleMulti();
                if (Tool(sure ? "Sure?" : "Clear all", sure ? "Click again to take every weapon off" : "Take every weapon off the craft", sure)) PressClear();
            }
            if (Tool("Close", "Close the loadout window", false, Window.width - 10)) Addon.Instance?.Close();
            Drop("View", "Turn the picture to a set angle, or focus on one part", false, Window.width - 10 - 53 - 6);
        }

        // Runs before every other control, so a click on an open menu goes to the menu and one elsewhere only closes it.
        void MenuInput()
        {
            var e = Event.current;
            if (painting) return;
            if (e.type == EventType.MouseDown) menuShut = null;
            if (menu == null) return;
            bool inside = menuBox.Contains(e.mousePosition);
            if (e.type == EventType.MouseDown)
            {
                if (!inside) { menuShut = menu; menu = null; }
                if (inside || !new Rect(0, 28, Window.width, 28).Contains(e.mousePosition)) { pressAt = new Vector2(-999, -999); e.Use(); }
            }
            else if (inside && e.type == EventType.MouseUp) { var c = ChoiceAt(e.mousePosition); e.Use(); if (c != null) { menu = null; c.Do(); } }
            else if (inside && e.type == EventType.ScrollWheel) e.Use();
        }

        Choice ChoiceAt(Vector2 m)
        {
            float y = menuBox.y + 4;
            foreach (var c in choices) { float h = c.Label == null ? 7 : RowH; if (c.Label != null && m.y >= y && m.y < y + h && m.x >= menuBox.x && m.x < menuBox.xMax) return c; y += h; }
            return null;
        }

        void DrawMenu(Vector2 mouse)
        {
            if (menu == null || Event.current.type != EventType.Repaint) return;
            var o = GUI.color; GUI.color = Dim; GUI.DrawTexture(new Rect(menuBox.x - 1, menuBox.y - 1, menuBox.width + 2, menuBox.height + 2), Texture2D.whiteTexture);
            GUI.color = new Color(0.1f, 0.11f, 0.12f); GUI.DrawTexture(menuBox, Texture2D.whiteTexture); GUI.color = o;
            var over = ChoiceAt(mouse); float y = menuBox.y + 4;
            foreach (var c in choices)
            {
                if (c.Label == null) { GUI.color = Dim; GUI.DrawTexture(new Rect(menuBox.x + 8, y + 3, menuBox.width - 16, 1), Texture2D.whiteTexture); GUI.color = o; y += 7; continue; }
                if (c == over) { GUI.color = new Color(0.26f, 0.28f, 0.3f); GUI.DrawTexture(new Rect(menuBox.x, y, menuBox.width, RowH), Texture2D.whiteTexture); GUI.color = o; }
                Label(new Rect(menuBox.x + 10, y, menuBox.width - 14, RowH), c.Label, c == over ? textAmber : text); y += RowH;
            }
            if (over != null) hint = over.Tip;
        }

        // Tooltip beside the mouse after a short rest on a control.
        string tipText = ""; float tipSince;
        void DrawTip(Vector2 mouse)
        {
            if (Event.current.type != EventType.Repaint) return;
            string t = hint;
            if (t != tipText || Input.GetMouseButton(0)) { tipText = t; tipSince = Time.realtimeSinceStartup; }
            if (t.Length == 0 || !painting && Time.realtimeSinceStartup - tipSince < 0.4f) return;
            float k = Studio ? 1f : Mag; var st = Sized(tipStyle, k);
            var c = new GUIContent(t); float w = Mathf.Min(300, st.CalcSize(c).x / k + 2), h = st.CalcHeight(c, w * k) / k, ww = Studio ? Window.width : W, wh = Studio ? Window.height : H;
            var r = new Rect(Mathf.Clamp(mouse.x + 12, 4, ww - w - 4), mouse.y + 22, w, h);
            if (r.yMax > wh - 4) r.y = mouse.y - h - 8;
            // A menu's tooltip sits beside the menu, clear of its other entries.
            if (menu != null && menuBox.Contains(mouse)) { r.x = menuBox.xMax + 4 + w < ww ? menuBox.xMax + 4 : menuBox.x - w - 4; r.y = mouse.y - 8; }
            var o = GUI.color; GUI.color = Amber; GUI.DrawTexture(new Rect(r.x - 1, r.y - 1, w + 2, h + 2), Texture2D.whiteTexture);
            GUI.color = new Color(0.04f, 0.05f, 0.05f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o;
            Label(r, t, tipStyle);
        }

        // What the next click on the craft will do, at the foot of the picture.
        void DrawPrompt()
        {
            if (!Studio || !PickMode) return;
            string t = (PickingStore ? "CLICK THE TOP PART OF A STORE YOU BUILT ON A STATION" : PickingFocus ? "CLICK THE PART TO SEE UP CLOSE" : CloseUp != null ? SpotHint : "CLICK THE PART TO PUT A POINT ON") + "   (ESC CANCELS)";
            float w = Mathf.Min(screen.width - 12, t.Length * CharW + 20); var r = new Rect(screen.center.x - w / 2, screen.yMax - 30, w, 22);
            GUI.DrawTexture(r, panel); Label(new Rect(r.x + 10, r.y, r.width - 12, r.height), t, textAmber);
        }

        // Every station by number, with what it holds; a click opens its weapon list.
        void DrawStationList()
        {
            var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12);
            Label(new Rect(inner.x, inner.y, inner.width, 18), "STATIONS", text);
            Label(new Rect(inner.x, inner.y + 20, inner.width, 18), "Click one here or on the craft", textDim);
            var list = slots.Where(s => s.Alive).OrderBy(s => s.Number).ToList();
            var area = new Rect(inner.x, inner.y + 44, inner.width, inner.height - 44);
            var mouse = Event.current.mousePosition;
            if (Event.current.type == EventType.Repaint)
            {
                int hi = area.Contains(mouse) ? (int)((mouse.y - area.y + scroll.y) / RowStep) : -1;
                listHover = hi >= 0 && hi < list.Count ? list[hi] : null;
            }
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, list.Count * RowStep), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            int chars = Mathf.Max(12, (int)((area.width - 70) / CharW));
            for (int i = 0; i < list.Count; i++)
            {
                var s = list[i];
                bool lit = s == Linked || Lit(s, craftHover);
                if (Row(i, area.width - 14, "STA " + s.Number + "  " + (s.Weapon != null ? Short(s.Info.Title, chars) : "-"), s.Only == null ? "" : OnlyName(s), false, lit)) { Select(s); ResetScroll(); }
            }
            GUI.EndScrollView();
            // Line from the hovered row to its station on the craft.
            var link = Linked; int at = link == null ? -1 : list.IndexOf(link);
            Vector2 to;
            if (at >= 0 && shown.TryGetValue(link.Key, out to) && screen.Contains(to))
            {
                float y = area.y + at * RowStep - scroll.y + RowStep / 2;
                if (y > area.y && y < area.yMax)
                {
                    var from = new Vector2(side.x, y); var elbow = new Vector2(side.x - 10, y); var d = to - elbow;
                    if (d.magnitude > 12f) { var end = to - d.normalized * 6f; Line(from, elbow); Line(elbow, end); LineEnds[link] = end; }
                }
            }
        }

        // Weapons that can be reloaded on the runway. Ones on the craft or in a saved loadout are always included.
        void DrawStock()
        {
            var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12);
            Label(new Rect(inner.x, inner.y, inner.width, 18), "FLIGHT STOCK", textAmber);
            Label(new Rect(inner.x, inner.y + 20, inner.width, 44), "NOTHING TICKED: THE RUNWAY OFFERS EVERY WEAPON. TICK SOME TO OFFER ONLY THOSE, PLUS ONES ON THE CRAFT OR IN A SAVED LOADOUT.", textWrap);
            float top = inner.y + 66;
            Label(new Rect(inner.x, top, 52, 18), "Search", textDim);
            var fr = new Rect(inner.x + 52, top, inner.width - 52, 18);
            GUI.SetNextControlName("bdalStockFind");
            stockFind = TextField(fr, stockFind, field);
            if (stockFind.Length == 0 && GUI.GetNameOfFocusedControl() != "bdalStockFind") Label(new Rect(fr.x + 4, fr.y, fr.width - 4, 18), "type a weapon name", textDim);
            top += 24;
            var onCraft = new HashSet<string>(slots.Where(x => x.Weapon != null).Select(x => x.Info.Name));
            var inLoadout = new HashSet<string>(entry.Presets.SelectMany(pr => pr.Slots).Where(r => r.Weapon.Length > 0).Select(r => r.Weapon));
            Label(new Rect(inner.x, top, inner.width, 18), HasStock ? Stock().Count + " IN STOCK" : "NO LIMIT", textDim);
            top += 20;
            var list = WeaponCatalog.All.Where(x => x.Matches(stockFind)).ToList();
            var area = new Rect(inner.x, top, inner.width, inner.yMax - top);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, list.Count * RowStep), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            int chars = Mathf.Max(12, (int)((area.width - 14 - 18 - 80) / CharW));
            for (int i = 0; i < list.Count; i++)
            {
                var x = list[i]; bool ticked = entry.Allowed.Contains(x.Name), implied = !ticked && (onCraft.Contains(x.Name) || inLoadout.Contains(x.Name));
                // Amber: ticked by hand. Dim fill: included anyway.
                TickBox(new Rect(2, i * RowStep + 4, 12, 12), ticked, implied);
                string why = implied ? (onCraft.Contains(x.Name) ? "on craft" : "in loadout") : (x.Mass * 1000).ToString("0") + " kg";
                if (Row(i, area.width - 14, Short(x.Title, chars), why, false, false, 18) && !implied) SetStock(x.Name, !ticked);
            }
            GUI.EndScrollView();
        }

        void DrawSetupHelp()
        {
            var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12);
            Label(new Rect(inner.x, inner.y, inner.width, 18), "HARDPOINT SETUP", textAmber);
            Label(new Rect(inner.x, inner.y + 24, inner.width, 260),
                "GREY DOTS ARE FREE ATTACH NODES. CLICK ONE TO MAKE IT A HARDPOINT; CLICK A HARDPOINT TO CHOOSE THE PARTS IT TAKES AND ITS NUMBER; CLICK IT AGAIN TO SWITCH IT OFF.\n\nHARDPOINTS > NUMBER STATIONS: CLICK THE STATIONS IN THE ORDER YOU WANT THEM NUMBERED.\n\nADD POINT: PRESS IT, THEN CLICK A PART, HERE OR IN THE HANGAR, TO SEE IT CLOSE UP. TURN IT WITH RIGHT-DRAG, THEN CLICK THE EXACT SPOT. THE AMBER LINE SHOWS WHICH WAY A STORE WILL HANG.\n\nFOCUS PART, ABOVE THE PICTURE: CLICK A PART TO SEE IT AND ITS NODES CLOSE UP. WHOLE CRAFT AND LAST PART FLIP BACK AND FORTH.", textWrap);
        }

        // The flight MFD's frame: push-buttons all round with legends that change with the page, the glass over the picture, and the corner switches.
        void Frame(bool craft)
        {
            bool help = false, list = craft && page == Page.Weapons && selected != null, loads = craft && page == Page.Presets;
            bool saving = craft && page == Page.SaveName, asking = craft && Confirming, stations = craft && page == Page.Stations, fuels = craft && FuelOpen, fits = craft && page == Page.Fit;
            // Left: the pages, or what the store list can do.
            if (fits) help = FitKeys();
            else if (list)
            {
                var picked = Picked; var mirrors = Mirrors(picked);
                Osb(0, "BACK", "Back to the stations without changing anything", false, () => Back());
                Osb(1, mirrors.Count == 0 ? null : (Radial ? "RING\n" : "MIRROR\n") + (mirrors.Count == 1 ? "STA " + mirrors[0].Number : mirrors.Count + " STA"),
                    Radial ? "Boxed: the store also goes on the matching stations around the ship" : "Boxed: the store also goes on the matching station on the other side", sym, ToggleTwins);
                Osb(2, "SEARCH", "Search the list by name; press again to clear it", findOpen || filter.Length > 0, ToggleFind);
                help = Osb(3, "HELP", "What this page's keys do; press to keep it open", HelpPinned, () => HelpPinned = !HelpPinned);
                bool loaded = picked.Any(x => x.Weapon != null) || sym && mirrors.Any(x => x.Weapon != null);
                Osb(4, loaded ? "UNLOAD" : null, "Take the store off, leaving the station empty", false, () => LoadPicked(null));
            }
            else if (craft)
            {
                Osb(0, "STATIONS", "Back to the stations on the whole craft", page == Page.Stations, () => { page = Page.Stations; selected = null; group.Clear(); SetCloseUp(null); });
                if (fuels) { Osb(1, tankTwins ? "TANK\nSYM" : null, "Boxed: matching tanks change together; press to set each on its own", TankSym, ToggleTankSym); Osb(2, null, null, false, null); }
                else Osb(1, "LOADOUTS", "Every saved loadout, this craft's and other craft's: load or delete one", page == Page.Presets, () => OpenLoadouts(Scope.All));
                if (!fuels) Osb(2, "SAVE\nLOADOUT", "Save the stores now on the craft as a named loadout", saving || asking, BeginSave);
                help = Osb(3, "HELP", "What this page's keys and marks mean; press to keep it open", HelpPinned, () => HelpPinned = !HelpPinned);
                if (fuels) Osb(4, emptyTanks > 0 ? "SHOW\nEMPTY" : null, "Also list the " + Plural(emptyTanks, "tank").ToLowerInvariant() + " left empty; until then REFUEL leaves them empty", showEmpty, () => ShowEmpty = !showEmpty);
                else Osb(4, stations ? "CLEAR\nALL" : null, "Take every weapon off the craft; press twice", Time.realtimeSinceStartup < clearUntil, PressClear);
            }
            else for (int i = 0; i < 5; i++) Osb(i, null, null, false, null);
            // Right: what the page can do; the lowest two turn the pages of a long list.
            if (fits) { }
            else if (stations)
            {
                Osb(5, "MULTI\nPICK", "Pick several stations, then one store for all of them", multi, ToggleMulti);
                Osb(6, "REARM", "Put back the stores fired or dropped since launch, refuel the tanks to their launch levels or the ones set on the fuel page, and refill gun ammo and countermeasures", false, Turnaround);
                Osb(7, "RESET\nVIEW", Upright ? "Turn the view back to side-on and reset the zoom" : "Turn the view back to head-on and reset the zoom", false, () => Look(0, 0));
            }
            else if (loads)
            {
                Osb(5, Lines().Any(l => l.Preset != null) ? "DELETE" : null, "Press, then click the loadout to delete; asks first", delMode, () => delMode = !delMode);
                Osb(6, null, null, false, null); Osb(7, null, null, false, null);
            }
            else if (saving)
            {
                Osb(5, "OK", "Save the loadout with this name", false, SaveOk);
                Osb(6, "CANCEL", "Back without saving", false, CancelSave);
                Osb(7, null, null, false, null);
            }
            else if (asking)
            {
                Osb(5, deleting ? "DELETE" : "REPLACE", deleting ? "Delete the loadout" : "Replace the saved loadout with the craft as it is now", false, () => Confirm(true));
                Osb(6, "CANCEL", "Keep it as it is", false, () => Confirm(false));
                Osb(7, null, null, false, null);
            }
            else if (list)
            {
                if (Picked.Any(OnMount)) Osb(5, "ADJUST", "Slide or turn the store on its mount", false, OpenFit);
                else Osb(5, Picked.Count == 1 && selected.Manual && selected.Weapon == null ? "REMOVE\nPOINT" : null, "Take this hardpoint off the craft", false, () => RemovePoint(selected));
                bool one = Picked.Count == 1 && Steppable.Count > 1;
                Osb(6, one ? "PREV\nSTA" : null, "The store list of the station before this one", false, () => StepStation(-1));
                Osb(7, one ? "NEXT\nSTA" : null, "The store list of the next station", false, () => StepStation(1));
            }
            else if (fuels) FuelKeys();
            else for (int i = 5; i < 8; i++) Osb(i, null, null, false, null);
            // The lowest two turn the pages of a long list; the craft view has none and uses them for its own keys.
            bool paged = pages > 1;
            if (stations && !paged)
            {
                Osb(8, selected != null ? "CHOOSE\nSTORE " + Picked.Count : multi ? null : "FUEL", selected != null ? "Pick one store for every station you picked" : "See how full every tank is, and fill them", false, selected != null ? (System.Action)OpenList : OpenFuel);
                Osb(9, CloseUp != null ? "BACK" : CanFlip ? "LAST\nPYLON" : null, CloseUp != null ? "Back to the whole craft, at the angle you left it" : CanFlip ? "Return to " + lastPart.partInfo.title : null, false, Flip);
            }
            else if (!fuels && !fits)
            {
                Osb(8, paged ? PageUp : null, "Previous page", false, () => TurnPage(-1));
                Osb(9, paged ? PageDown : null, "Next page; after the last it starts again", false, () => TurnPage(1));
            }
            if (fadeJob[8] == PageUp)
            {
                var pc = GUI.color; GUI.color = new Color(1, 1, 1, fadeA[8]);
                Label(new Rect(Glass.xMax - 64, (SideKey(3, false).center.y + SideKey(4, false).center.y) / 2 - 9, 58, 18), (pageNo + 1) + "/" + pages, legendRight);
                GUI.color = pc;
            }
            // Bottom: the store list's categories or the loadout lists; the top row is left for later use.
            if (list)
            {
                int n = topCats.Count;
                for (int i = 0; i < 5; i++)
                {
                    if (i >= n) { Osb(15 + i, null, null, false, null); continue; }
                    if (i < 4 || n == 5)
                    {
                        var c = topCats[i];
                        Osb(15 + i, c.Value, c.Key == null ? "Show every store that fits" : "Show only " + RoleWords(c.Key.Value), RoleFilter == c.Key, () => { RoleFilter = c.Key; pageNo = 0; });
                        continue;
                    }
                    // Past five categories the last key steps through the rest.
                    var rest = topCats.Skip(4).ToList(); int at = rest.FindIndex(x => x.Key == RoleFilter);
                    Osb(19, rest[Mathf.Max(0, at)].Value + " >", "Step through the other categories", at >= 0, () => { RoleFilter = rest[(at + 1) % rest.Count].Key; pageNo = 0; });
                }
            }
            else if (loads)
            {
                Osb(15, "ALL", "Every saved loadout, grouped by craft", scope == Scope.All, () => OpenLoadouts(Scope.All));
                Osb(16, "THIS CRAFT", "Loadouts saved for this craft", scope == Scope.This, () => OpenLoadouts(Scope.This));
                Osb(17, "OTHER CRAFT", "Loadouts saved on other craft; each store goes to the most alike station here", scope == Scope.Other, () => OpenLoadouts(Scope.Other));
                for (int i = 18; i < 20; i++) Osb(i, null, null, false, null);
            }
            else for (int i = 15; i < 20; i++)
            {
                if (i == 17 && (stations || fits)) Osb(i, "SYM " + SymName.ToUpperInvariant(), "Also load the matching stations: off, mirror (left and right) or radial (around the ship)", sym, NextSymmetry);
                else Osb(i, null, null, false, null);
            }
            for (int i = 10; i < 15; i++) Osb(i, null, null, false, null);
            if (craft) HelpOverlay(help);
            // BRT dims the picture; the glass darkens toward its edges and catches a faint reflection.
            var o = GUI.color;
            if (bright < 0.99f) { GUI.color = new Color(0, 0, 0, 1 - bright); GUI.DrawTexture(Glass, glassShape); GUI.color = o; }
            GUI.DrawTexture(Glass, glassFx);
            // Corner switches: built-in test, power, brightness and size.
            Hint(BitKey, "Built-in test");
            if (GUI.Button(BitKey, GUIContent.none, bitStyle)) Bit();
            Engrave(BitKey.center.x, BitKey.yMax + 1, "BIT");
            Hint(PowerSwitch, "Switch the MFD off");
            GUI.Box(PowerSwitch, GUIContent.none, slot);
            GUI.Box(new Rect(PowerSwitch.x + 2, PowerSwitch.y + 2, PowerSwitch.width - 4, PowerSwitch.height / 2 - 2), GUIContent.none, lever);
            if (GUI.Button(PowerSwitch, GUIContent.none, GUIStyle.none)) Addon.Instance?.Close();
            Engrave(PowerSwitch.center.x, PowerSwitch.y - 14, "ON"); Engrave(PowerSwitch.center.x, PowerSwitch.yMax + 1, "OFF");
            Rocker(BrtRocker, "BRT", "Screen brightness", d => { bright = Mathf.Clamp(bright + d * 0.13f, 0.35f, 1f); SaveSettings(); });
            Rocker(SizeRocker, "SIZE", "Make the MFD bigger or smaller", d => { MfdScale = Mag + d * 0.1f; SaveSettings(); });
        }

        void Engrave(float cx, float y, string name) => Label(new Rect(cx - 26, y, 52, 14), name, engrave);

        public const string PageUp = "\u25B2", PageDown = "\u25BC";
        // Key ids: 0-4 left, 5-9 right, 10-14 top, 15-19 bottom.
        static Rect KeyRect(int id) => id < 5 ? SideKey(id, true) : id < 10 ? SideKey(id - 5, false) : EdgeKey(id % 5, id < 15);

        // A push-button and its legend on the glass, boxed while its page or mode is on. Returns whether the mouse is over it.
        bool Osb(int id, string label, string tip, bool lit, System.Action act)
        {
            var b = KeyRect(id); bool side = id < 10, left = id < 5;
            string shown; float a = Fade(id, label, out shown);
            bool icon = shown == PageUp || shown == PageDown;
            var st = side && !left ? legendRight : legend;
            var size = icon ? new Vector2(14, 12) : st.CalcSize(new GUIContent(shown ?? ""));
            var tr = side ? new Rect(left ? Glass.x + 6 : Glass.xMax - 6 - size.x, b.center.y - size.y / 2, size.x, size.y)
                : new Rect(Mathf.Clamp(b.center.x - size.x / 2, Glass.x + 6, Glass.xMax - 6 - size.x), id < 15 ? Glass.y + 3 : Glass.yMax - 3 - size.y, size.x, size.y);
            var hit = side ? new Rect(left ? Glass.x + 2 : Glass.xMax - 64, b.center.y - 20, 62, 40) : new Rect(tr.x - 4, tr.y - 2, tr.width + 8, tr.height + 4);
            var style = id >= 10 && id < 15 ? osbBlank : osbWorn[id % 3];
            bool over = false;
            if (label != null)
            {
                Hint(b, tip); Hint(hit, tip);
                over = b.Contains(Event.current.mousePosition) || hit.Contains(Event.current.mousePosition);
                if (GUI.Button(b, GUIContent.none, style) || GUI.Button(hit, GUIContent.none, GUIStyle.none)) act();
            }
            else GUI.Box(b, GUIContent.none, style);
            if (shown != null && a > 0)
            {
                var o = GUI.color; GUI.color = new Color(1, 1, 1, a);
                if (icon) { GUI.color = new Color(Green.r, Green.g, Green.b, a); GUI.DrawTexture(tr, shown == PageUp ? arrowUp : arrowDown); }
                else Label(tr, shown, st);
                if (lit && label != null) Outline(new Rect(tr.x - 3, tr.y - 2, tr.width + 6, tr.height + 4), new Color(Green.r, Green.g, Green.b, a));
                GUI.color = o;
            }
            return over;
        }

        // A legend fades out, and the new one in, when its key's job changes; a count changing in the same job does not fade.
        readonly string[] fadeJob = new string[20], fadeText = new string[20], fadeWant = new string[20]; readonly float[] fadeA = new float[20]; readonly int[] fadeAt = new int[20];
        float Fade(int id, string label, out string shown)
        {
            string job = label == null ? null : label.Split(' ', '\n')[0];
            fadeWant[id] = label;
            if (fadeAt[id] != Time.frameCount)
            {
                fadeAt[id] = Time.frameCount; float step = Time.unscaledDeltaTime * 7f;
                if (fadeJob[id] != job) { fadeA[id] -= step; if (fadeA[id] <= 0) { fadeA[id] = 0; fadeJob[id] = job; } }
                else if (job != null) fadeA[id] = Mathf.Min(1, fadeA[id] + step);
            }
            if (fadeJob[id] == job && label != null) fadeText[id] = label;
            shown = fadeJob[id] == null ? null : fadeText[id];
            return fadeA[id];
        }
        // What a key is set to show now, for the test harness.
        public string Legend(int id) => fadeWant[id];

        void ToggleFind() { bool open = !(findOpen || filter.Length > 0); findOpen = focusFind = open; filter = ""; pageNo = 0; if (!open) releaseFocus = true; }

        void Outline(Rect r, Color c)
        {
            var o = GUI.color; GUI.color = c;
            GUI.DrawTexture(new Rect(r.x, r.y, r.width, 1), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.x, r.yMax - 1, r.width, 1), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(r.x, r.y, 1, r.height), Texture2D.whiteTexture); GUI.DrawTexture(new Rect(r.xMax - 1, r.y, 1, r.height), Texture2D.whiteTexture);
            GUI.color = o;
        }

        // A two-way rocker switch with its name engraved below: the top half steps up, the bottom half down.
        void Rocker(Rect r, string name, string tip, System.Action<int> step)
        {
            Hint(r, tip);
            GUI.Box(r, GUIContent.none, rocker);
            var up = new Rect(r.x, r.y + 1, r.width, r.height / 2 - 1); var down = new Rect(r.x, r.y + r.height / 2, r.width, r.height / 2 - 1);
            var o = GUI.color; GUI.color = new Color(0.3f, 0.3f, 0.3f); GUI.DrawTexture(new Rect(r.x + 3, r.center.y, r.width - 6, 1), Texture2D.whiteTexture); GUI.color = o;
            Label(up, "+", rockerMark); Label(down, "-", rockerMark);
            if (GUI.Button(up, GUIContent.none, GUIStyle.none)) step(1);
            if (GUI.Button(down, GUIContent.none, GUIStyle.none)) step(-1);
            Engrave(r.center.x, r.yMax + 1, name);
        }

        // The housing picture and its engraved name.
        void Casing()
        {
            GUI.DrawTexture(new Rect(0, 0, W, H), body);
            Label(new Rect(0, 1, W, 14), "BDA LOADOUTS", engrave);
        }

        void DrawStations()
        {
            var target = MarkerPositions();
            var at = new Dictionary<Slot, Vector2>();
            float k = 1 - Mathf.Exp(-14f * Time.unscaledDeltaTime);
            foreach (var kv in target)
            {
                Vector2 was;
                var now = shown.TryGetValue(kv.Key.Key, out was) ? (Event.current.type == EventType.Repaint ? Vector2.Lerp(was, kv.Value, k) : was) : kv.Value;
                shown[kv.Key.Key] = now; at[kv.Key] = now;
            }
            foreach (var off in at.Where(kv => !screen.Contains(kv.Value)).Select(kv => kv.Key).ToList()) at.Remove(off);
            // The station nearest the mouse is the one a click picks; it grows so it is clear which that is.
            var mouse = Event.current.mousePosition; Slot hover = null; float best = float.MaxValue;
            foreach (var kv in at)
            {
                float d = (kv.Value - mouse).magnitude, reach = InRack(kv.Key) && !Folded(kv.Key) ? 9f : 10f;
                if (d <= reach && d < best) { best = d; hover = kv.Key; }
            }
            craftHover = hover;
            var drawnRacks = new HashSet<Part>();
            // An open rack keeps a dim marker on its rail, with a bracket down to its row of nodes.
            foreach (var host in at.Keys.Where(x => CloseUp == null && InRack(x) && !Folded(x)).Select(x => x.Host).Distinct())
            {
                Vector2 head; if (!rackAt.TryGetValue(host, out head)) continue;
                var row = at.Where(kv => Racked(kv.Key) && kv.Key.Host == host).Select(kv => kv.Value).ToList();
                float left = row.Min(p => p.x), right = row.Max(p => p.x), y = row.Average(p => p.y) - 9f;
                var keep = GUI.color;
                Mark(new Rect(head.x - 4.5f, head.y - 4.5f, 9, 9), ring, Off); GUI.color = Off;
                GUI.DrawTexture(new Rect(head.x - 0.5f, head.y + 4.5f, 1, Mathf.Max(0, y - head.y - 4.5f)), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(left, y, right - left + 1, 1), Texture2D.whiteTexture);
                GUI.color = keep;
            }
            // The station in focus (picked, hovered or linked from the list) is drawn last, over the lines and panels.
            front.Clear(); frontHover = hover;
            foreach (var s in Shown.Where(x => at.ContainsKey(x)))
            {
                var c = at[s];
                if (Folded(s) && !drawnRacks.Add(s.Host)) continue;
                if (s == hover || s == selected || setup && s == mountSel || Lit(s, Linked)) { front.Add(new KeyValuePair<Slot, Vector2>(s, c)); continue; }
                DrawMarker(s, c, hover);
            }
            // Where the point would go: a ring on the surface and a line along the way a store would hang.
            if (Aiming && Event.current.type == EventType.Repaint && (AimShow != null || screen.Contains(mouse)))
            {
                Vector3 wp, wn; var uv = AimShow ?? new Vector2((mouse.x - screen.x) / screen.width, (mouse.y - screen.y) / screen.height);
                if (SurfaceAt(uv, out wp, out wn))
                {
                    var c = screen.position + Vector2.Scale(uv, screen.size); var tip = view.ToScreen(wp + wn * view.HalfWidth * 0.12f);
                    Line(c, screen.position + Vector2.Scale(tip, screen.size)); Mark(new Rect(c.x - 5, c.y - 5, 10, 10), ring, Amber);
                }
            }
            // Picks on release, and only if the mouse stayed put, so dragging the view never picks a station.
            var ev = Event.current;
            if (ev.button == 0 && ev.type == EventType.MouseDown && screen.Contains(ev.mousePosition)) pressAt = ev.mousePosition;
            if (Studio && PickMode && ev.button == 0 && ev.type == EventType.MouseUp && screen.Contains(ev.mousePosition) && (ev.mousePosition - pressAt).magnitude < 4f)
            {
                var uv = new Vector2((ev.mousePosition.x - screen.x) / screen.width, (ev.mousePosition.y - screen.y) / screen.height);
                if (Aiming) AimAt(uv);
                else PickRay(view.RayAt(uv));
                ev.Use(); return;
            }
            if (ev.button == 0 && ev.type == EventType.MouseUp && screen.Contains(ev.mousePosition) && (ev.mousePosition - pressAt).magnitude < 4f)
            {
                Click(hover, multi || ev.control || ev.command);
                ev.Use();
            }
            if (Shown.Count == 0 && !PickMode) Label(new Rect(screen.x, screen.center.y - 10, screen.width, 20), "NO HARDPOINTS FOUND", textCentered);
        }

        // A click on a closed rack shows a close-up of that mount; on empty screen goes back; on a station picks it (setup: a node turns on, a picked hardpoint turns off).
        public void Click(Slot s, bool add = false)
        {
            if (s == null) { openRacks.Clear(); SetCloseUp(null); return; }
            if (numbering)
            {
                // A folded rack takes its points left to right.
                if (Folded(s)) foreach (var m in Shown.Where(x => x.Alive && x.On && Racked(x) && x.Host == s.Host).OrderBy(x => Vector3.Dot(x.WorldPos, view.Right)).Select(x => x.Mount).ToList())
                    NumberNext(slots.FirstOrDefault(x => x.Mount == m));
                else if (!s.On) Say("NOT A HARDPOINT: SWITCH IT ON FIRST");
                else NumberNext(s);
                return;
            }
            if (Folded(s) && !Studio) { if (Upright) Focus(s.Host); else SetCloseUp(s.Host); return; }
            if (Folded(s)) { if (!add) openRacks.Clear(); openRacks.Add(s.Host); return; }
            // The first click on a hardpoint only picks it, so one is never switched off by accident.
            if (setup && s.On && s != mountSel) { mountSel = s; Say("CLICK IT AGAIN TO SWITCH IT OFF"); return; }
            if (setup) { SetMount(s, !s.On); return; }
            if (add && selected != null && (s == selected || group.Contains(s)))
            {
                if (s == selected) { selected = group.FirstOrDefault(); if (selected != null) group.RemoveAt(0); } else group.Remove(s);
                if (selected == null) page = Page.Stations;
            }
            else if (add) AddToPick(s);
            else Select(s);
            if (selected != null) page = Studio || !add ? Page.Weapons : Page.Stations;
            ResetScroll(); filter = "";
        }

        readonly List<KeyValuePair<Slot, Vector2>> front = new List<KeyValuePair<Slot, Vector2>>(); Slot frontHover;
        void DrawFront() { foreach (var kv in front) DrawMarker(kv.Key, kv.Value, frontHover); front.Clear(); }

        // On an upright ship, a station behind the hull is drawn faint.
        bool Far(Slot s) => Upright && CloseUp == null && root != null && Vector3.Dot(Vector3.ProjectOnPlane(s.WorldPos - root.transform.position, nose), view.Look) < -0.2f;

        void DrawMarker(Slot s, Vector2 c, Slot hover)
        {
            float a = s != hover && Far(s) ? 0.4f : 1f;
            Func<Color, Color> fade = k => new Color(k.r, k.g, k.b, k.a * a);
            if (Folded(s))
            {
                var members = Shown.Where(x => x.Alive && Racked(x) && x.Host == s.Host).ToList();
                int loaded = members.Count(x => x.Weapon != null);
                bool linked = Lit(s, Linked); float rs = s == hover || linked ? 16 : 13; bool any = members.Any(x => x.On);
                Mark(new Rect(c.x - rs / 2, c.y - rs / 2, rs, rs), loaded == members.Count ? dot : ring, linked ? Amber : fade(!any ? Off : loaded == members.Count ? Loaded : Empty));
                if (loaded > 0 && loaded < members.Count) { var keep = GUI.color; GUI.color = fade(Loaded); GUI.DrawTexture(new Rect(c.x - 3f, c.y - 3f, 6, 6), dot); GUI.color = keep; }
                if (s == hover || linked) Tag(c, "RACK " + loaded + "/" + members.Count + "  " + Short(s.Host.partInfo.title, 14));
                if (numbering && any) { var ns = members.Where(x => x.On).Select(x => x.Number).ToList(); NumberTag(c, ns.Min() + (ns.Count > 1 ? "-" + ns.Max() : ""), members.All(x => numbered.Contains(x.Mount))); }
                return;
            }
            bool isSel = s == selected || setup && s == mountSel || s == Linked, big = isSel || s == hover;
            float size = big ? 16 : !s.On ? 6 : InRack(s) && CloseUp == null && !twins.Contains(s) ? 8 : 13;
            var r = new Rect(c.x - size / 2, c.y - size / 2, size, size);
            Mark(r, s.Weapon != null || !s.On ? dot : ring, isSel || group.Contains(s) ? Amber : twins.Contains(s) ? TwinColor : fade(!s.On ? Off : s.Weapon != null ? Loaded : Empty));
            if (numbering && s.On && !big) NumberTag(c, s.Number.ToString(), numbered.Contains(s.Mount));
            if (big)
            {
                string name = setup ? (s.On ? "STA " + s.Number + " " + OnlyName(s) : "OFF") + (isSel ? "" : "  " + Short(s.Host.partInfo.title, 14))
                    : s.Number + " " + (s.Weapon != null ? Short(s.Info.Title, 18) : "EMPTY");
                Tag(c, name, isSel ? "ON " + Short(s.Host.partInfo.title.ToUpperInvariant(), (int)(screen.width / CharW) - 6) : null);
            }
        }

        // While numbering, every station shows its number beside its marker; amber once clicked.
        void NumberTag(Vector2 c, string n, bool done)
        {
            var r = new Rect(c.x + 7, c.y - 18, n.Length * CharW + 6, 16);
            var o = GUI.color; GUI.color = new Color(0, 0, 0, 0.75f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o;
            Label(new Rect(r.x + 3, r.y, r.width, r.height), n, done ? textAmber : text);
        }

        class Unit { public Part Rack; public Vector2 Anchor; public float Depth; public bool Loaded; public List<KeyValuePair<Slot, Vector2>> Members = new List<KeyValuePair<Slot, Vector2>>(); }

        // A rail with several nodes is drawn as a rack, each node a short step along its direction. Any that still overlap stack downwards.
        Dictionary<Slot, Vector2> MarkerPositions()
        {
            const float Step = 11f, Gap = 15f, Drop = 22f, RowStep = 16f;
            Func<Vector3, Vector2> scr = w => { var uv = view.ToScreen(w); return new Vector2(screen.x + uv.x * screen.width, screen.y + uv.y * screen.height); };
            var units = new List<Unit>();
            folded.Clear(); rackAt.Clear(); twins = Twins();
            foreach (var g in Shown.Where(x => x.Alive).GroupBy(x => Racked(x) ? (object)x.Host : x))
            {
                var list = g.ToList(); var u = new Unit();
                var anchorWorld = list.Aggregate(Vector3.zero, (a, x) => a + x.WorldPos) / list.Count;
                u.Anchor = scr(anchorWorld); u.Depth = Vector3.Dot(anchorWorld, view.Look); u.Loaded = list.Any(x => x.Weapon != null);
                if (list.Count > 1) u.Rack = list[0].Host;
                bool shut = CloseUp == null && u.Rack != null && !openRacks.Contains(u.Rack) && !list.Any(x => x == selected || group.Contains(x) || x == mountSel || twins.Contains(x));
                if (shut) folded.Add(u.Rack);
                // An open rack's nodes sit in a row below it, in the left-to-right order they face.
                var order = list.OrderBy(x => (scr(anchorWorld + x.WorldOut) - u.Anchor).x).ThenBy(x => Vector3.Dot(x.WorldPos, view.Right)).ToList();
                for (int i = 0; i < order.Count; i++)
                    u.Members.Add(new KeyValuePair<Slot, Vector2>(order[i], CloseUp != null ? scr(order[i].WorldPos) - u.Anchor
                        : u.Rack == null || shut ? Vector2.zero : new Vector2((i - (order.Count - 1) / 2f) * RowStep, Drop)));
                units.Add(u);
            }
            var clusters = new List<List<Unit>>();
            var at = new Dictionary<Slot, Vector2>();
            // Nodes that are not hardpoints (setup only), and a ship's stations behind the hull, stay at their true spots.
            foreach (var u in units.Where(x => x.Members.All(m => !m.Key.On || Far(m.Key))).ToList())
            {
                foreach (var m in u.Members) at[m.Key] = u.Anchor + m.Value;
                if (u.Rack != null) rackAt[u.Rack] = u.Anchor;
                units.Remove(u);
            }
            foreach (var u in units.OrderByDescending(x => x.Depth))
            {
                var home = clusters.FirstOrDefault(cl => (cl[0].Anchor - u.Anchor).magnitude < Gap * 1.4f);
                if (home == null) clusters.Add(home = new List<Unit>());
                home.Add(u);
            }
            foreach (var raw in clusters)
            {
                // Within 10 cm fore-aft counts as level: loaded ones keep the true spot, the rest follow left to right.
                float front = raw[0].Depth;
                var cl = raw.OrderBy(u => front - u.Depth < 0.1f ? 0 : 1).ThenBy(u => u.Loaded ? 0 : 1)
                    .ThenBy(u => front - u.Depth < 0.1f ? u.Anchor.x : -u.Depth).ToList();
                // Stacks wrap into side-by-side columns of three, so a side view (every station hiding its twin) stays on screen.
                float y = 0, x = 0;
                for (int i = 0; i < cl.Count; i++)
                {
                    var u = cl[i];
                    float h = u.Rack != null && !folded.Contains(u.Rack) && CloseUp == null ? Drop + Gap : Gap;
                    if (i > 0 && i % 3 == 0) { x += Step * 2 + Gap; y = 0; }
                    var stacked = cl[0].Anchor + new Vector2(x, y);
                    float t = Mathf.InverseLerp(0.4f * Gap, Gap * 1.4f + y, (u.Anchor - cl[0].Anchor).magnitude);
                    var basePos = i == 0 ? u.Anchor : Vector2.Lerp(stacked, u.Anchor, t * t * (3 - 2 * t));
                    foreach (var m in u.Members) at[m.Key] = basePos + m.Value;
                    if (u.Rack != null) rackAt[u.Rack] = basePos;
                    y += h;
                }
            }
            // Last pass: markers closer than 10 px (facing nodes of neighbouring racks when zoomed out) are pushed apart.
            var marks = at.Keys.GroupBy(k => Folded(k) ? (object)k.Host : k).Select(g => g.ToList()).ToList();
            var pos = marks.Select(g => at[g[0]]).ToArray();
            for (int pass = 0; pass < 4; pass++)
                for (int i = 0; i < pos.Length; i++)
                    for (int j = i + 1; j < pos.Length; j++)
                    {
                        var d = pos[j] - pos[i]; float m = d.magnitude;
                        if (m >= 10f) continue;
                        var dir = m > 0.01f ? d / m : Vector2.right; var push = dir * (10f - m) / 2;
                        pos[i] -= push; pos[j] += push;
                    }
            for (int i = 0; i < marks.Count; i++)
            {
                var shift = pos[i] - at[marks[i][0]];
                foreach (var k in marks[i]) at[k] += shift;
                if (Folded(marks[i][0])) rackAt[marks[i][0].Host] = pos[i];
            }
            return at;
        }

        public bool InRack(Slot s) => Racked(s) && Shown.Count(x => x.Alive && Racked(x) && x.Host == s.Host) > 1;

        void DrawView()
        {
            if (view == null) return;
            Vector3 look = Upright ? dorsal : nose, up = Upright ? nose : dorsal;
            var turn = Quaternion.AngleAxis(yaw, up) * Quaternion.AngleAxis(pitch, Vector3.Cross(up, -look).normalized);
            view.Above = Studio ? 0 : (FuelOpen ? 84 : 60) / screen.height; view.Under = Studio ? 0 : 58 / screen.height;
            view.LooseMoves = FitMoves();
            view.Draw(turn * look, turn * up);
        }


        // The view never slides: the flight list covers the whole screen and the hangar list sits beside it.
        void KeepClear()
        {
            if (view == null || view.Shift == Vector2.zero || Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint) return;
            view.Shift = Vector2.zero; DrawView();
        }

        static string Numbers(IEnumerable<Slot> list) => string.Join(", ", list.Select(s => s.Number.ToString()).ToArray());

        public List<Slot> Mirrors(IList<Slot> picked) =>
            picked.SelectMany(Partners).Where(m => !picked.Contains(m)).Distinct().ToList();

        public string Headline(IList<Slot> picked, List<Slot> mirrors)
        {
            int total = picked.Count + (sym ? mirrors.Count : 0);
            return total + (total == 1 ? " station" : " stations") + " will change · " + Numbers(picked)
                + (sym && mirrors.Count > 0 ? (Radial ? " + ring " : " + mirror ") + Numbers(mirrors) : "");
        }

        public void ClearFilters() { filter = ""; RoleFilter = null; ResetScroll(); }

        public string EmptyReason(IList<Slot> picked)
        {
            if (Fitting(picked).Count == 0)
            {
                var fit = WeaponCatalog.All.Where(x => picked.All(pk => pk.Takes(x))).ToList();
                return fit.Count == 0 ? "No item fits all picked stations" : fit.Any(WeaponCatalog.Unlocked) ? "No compatible items in flight stock" : "Nothing that fits is researched yet";
            }
            return RoleFilter != null ? "No match in this category" : "No name matches your search";
        }

        void DrawWeapons()
        {
            if (!selected.Alive) { selected = null; page = Page.Stations; return; }
            var box = Studio ? side : new Rect(screen.x, screen.y, screen.width, screen.height - 30);
            listBox = box;
            var inner = new Rect(box.x + 6, box.y + 4, box.width - 12, box.height - 8);
            group.RemoveAll(g => !g.Alive);
            var picked = Picked;
            var mirrors = Mirrors(picked);
            float top;
            if (Studio)
            {
                // Leader lines from the list's header to each picked station.
                var from = new Vector2(box.x, inner.y + 9);
                foreach (var pk in picked)
                {
                    Vector2 to; if (!shown.TryGetValue(pk.Key, out to) || !screen.Contains(to)) continue;
                    var elbow = new Vector2(from.x - 10, from.y);
                    var d = to - elbow; if (d.magnitude < 12f) continue;
                    // Ends on the station's ring (16 px when picked), so it visibly meets the node.
                    var end = to - d.normalized * 6f; Line(from, elbow); Line(elbow, end); LineEnds[pk] = end;
                }
                float right = inner.xMax;
                if (CanZoom) { right -= 54; if (Btn(new Rect(right + 4, inner.y, 50, 18), "Focus", "See the part this station is on close up")) ZoomPicked(); }
                if (mirrors.Count > 0)
                {
                    right -= 72; var toggle = new Rect(right + 4, inner.y, 66, 18);
                    GUI.Box(new Rect(toggle.x, inner.y + 1, 16, 16), sym ? "X" : "", sym ? keyOn : keyStyle);
                    Label(new Rect(toggle.x + 20, inner.y, 48, 18), Radial ? "Ring" : "Mirror", sym ? textAmber : textDim);
                    Hint(toggle, (Radial ? "Also load the matching stations around the ship: STA " : "Also load the matching station on the other side: STA ") + Numbers(mirrors));
                    if (GUI.Button(toggle, GUIContent.none, GUIStyle.none)) ToggleTwins();
                }
                string sta = "STA " + Numbers(picked) + (sym && mirrors.Count > 0 ? " + " + Numbers(mirrors) : "");
                float tag = PageTag(inner.x, inner.y, Short(sta, Mathf.Max(8, (int)((right - inner.x - 14) / 8))), Green);
                Hint(new Rect(inner.x, inner.y, tag, 18), Headline(picked, mirrors));
                top = inner.y + 22;
                string lim = picked.Count > 1 || selected.Only == null ? "" : "  ·  takes " + selected.Only.Count + (selected.Only.Count == 1 ? " part" : " parts");
                string on = picked.Count > 1 ? picked.Count + " stations picked" : selected.Host.partInfo.title;
                Label(new Rect(inner.x, top, inner.width, 18), Short(on, (int)(inner.width / CharW) - lim.Length) + lim, textDim);
                top = FitPanel(inner, top + 22);
            }
            else
            {
                // Which stations and on which part; below, dim, what limits the list.
                string on = picked.All(x => x.Host == selected.Host) ? "ON " + selected.Host.partInfo.title.ToUpperInvariant() : picked.Count + " STATIONS";
                top = Title(inner.y, "STA " + Short(Numbers(picked) + (sym && mirrors.Count > 0 ? " + " + Numbers(mirrors) : ""), 20), on);
                string limit = string.Join("  ·  ", new[] { picked.Count == 1 && selected.Only != null ? "PYLON TAKES " + selected.Only.Count + (selected.Only.Count == 1 ? " PART" : " PARTS") : null, StockLimited ? "RUNWAY STOCK ONLY" : null }.Where(x => x != null).ToArray());
                var held = picked[0].Weapon != null ? picked[0].Info : null;
                string now = picked.All(x => x.Weapon == null) ? "EMPTY NOW" : held != null && picked.All(x => x.Weapon != null && x.Info?.Name == held.Name) ? "CARRIES " + held.Title.ToUpperInvariant() : "MIXED STORES NOW";
                int room = (int)(inner.width / CharW) - (limit.Length > 0 ? limit.Length + 5 : 0);
                Label(new Rect(inner.x, top, inner.width, 18), Short(now, room) + (limit.Length > 0 ? "  ·  " + limit : ""), textMidDim); top += 20;
            }
            int total = picked.Count + (sym ? mirrors.Count : 0);
            if (Studio || findOpen || filter.Length > 0)
            {
                float lw = Studio ? 0 : 58;
                if (!Studio) Label(new Rect(inner.x, top, lw, 18), "SEARCH", textDim);
                var fr = new Rect(inner.x + lw, top, inner.width - lw - (filter.Length > 0 ? 22 : 0), 18);
                GUI.SetNextControlName("bdalFind");
                string query = TextField(fr, filter, field);
                if (query != filter) { filter = query; ResetScroll(); }
                if (Studio && filter.Length == 0 && GUI.GetNameOfFocusedControl() != "bdalFind") Label(new Rect(fr.x + 4, fr.y, fr.width - 4, 18), "Search stores", textDim);
                if (filter.Length > 0 && Btn(new Rect(inner.xMax - 18, top, 18, 18), "X", "Clear the search")) filter = "";
                if (focusFind && !painting && Event.current.type == EventType.Repaint) { GUI.FocusControl("bdalFind"); focusFind = GUI.GetNameOfFocusedControl() != "bdalFind"; }
                top += Studio ? 26 : 22;
            }

            // Category buttons, each with how many fitting weapons it holds; empty categories are left out. The flight MFD puts them on its bottom keys.
            var fitting = Fitting(picked);
            var cats = new List<KeyValuePair<Role?, string>> { new KeyValuePair<Role?, string>(null, "ALL") };
            foreach (var c in new[] { Role.Air, Role.Ground, Role.Bomb, Role.Gun, Role.Torpedo, Role.Tank, Role.Pod, Role.Custom, Role.Other })
                if (fitting.Any(x => x.In(c))) cats.Add(new KeyValuePair<Role?, string>(c, RoleName(c)));
            if (RoleFilter != null && !cats.Any(c => c.Key == RoleFilter)) RoleFilter = null;
            if (!Studio) topCats = cats.Select(c => new KeyValuePair<Role?, string>(c.Key, c.Value + " " + fitting.Count(x => c.Key == null || x.In(c.Key.Value)))).ToList();
            else
            {
                // Spread over one row; their counts and full names are in the tooltips.
                float cx = inner.x, pad = Mathf.Clamp((inner.width - cats.Sum(c => c.Value.Length) * CharW) / cats.Count, 6f, 16f);
                for (int ci = 0; ci < cats.Count; ci++)
                {
                    var c = cats[ci]; int n = fitting.Count(x => c.Key == null || x.In(c.Key.Value));
                    string label = c.Value; float bw = pad + label.Length * CharW;
                    // They flow onto a second row when they run out of width.
                    if (cx + bw > inner.xMax + 1) { cx = inner.x; top += 20; }
                    var cr = new Rect(cx, top, bw, 18); cx += bw;
                    if (c.Key == RoleFilter) { var o = GUI.color; GUI.color = new Color(0.2f, 0.6f, 0.25f, 0.6f); GUI.DrawTexture(cr, panel); GUI.color = o; }
                    Label(new Rect(cr.x + pad / 2 - 1, cr.y, bw, 18), label, c.Key == RoleFilter ? textAmber : textDim);
                    Hint(cr, c.Key == null ? "Show every store that fits (" + n + ")" : "Show only " + RoleWords(c.Key.Value) + " (" + n + ")");
                    if (GUI.Button(cr, GUIContent.none, GUIStyle.none)) { RoleFilter = c.Key; ResetScroll(); }
                }
                top += 22;
                var lc = GUI.color; GUI.color = new Color(Dim.r, Dim.g, Dim.b, 0.5f); GUI.DrawTexture(new Rect(inner.x, top, inner.width, 1), Texture2D.whiteTexture); GUI.color = lc;
            }

            var list = Offered(picked);
            bool mixed = list.Select(x => x.Kind).Distinct().Count() > 1;
            float rightW = list.Count == 0 ? 0 : list.Max(x => ((mixed ? x.KindTag + " " : "") + (x.Mass * 1000).ToString("0") + " kg").Length) * CharW + 8;
            int chars = Mathf.Max(12, (int)((inner.width - (Studio ? 14 : 0) - rightW - 6) / CharW));
            bool removable = picked.Count == 1 && selected.Manual && selected.Weapon == null;
            if (list.Count == 0)
            {
                Label(new Rect(inner.x, top, inner.width, 18), "NO MATCH", textAmber);
                Label(new Rect(inner.x, top + 18, inner.width, 18), EmptyReason(picked), text);
                if (Button(new Rect(inner.x, top + 38, 110, 20), "Clear filters", keyStyle)) ClearFilters();
                top += 62;
            }
            if (!Studio)
            {
                // One page of the list; EMPTY, the categories and the page turns are on the keys.
                var rowsBox = new Rect(inner.x, top + 4, inner.width, inner.yMax - top - 4);
                int count, first = PageOf(list.Count, rowsBox.height, out count);
                WheelPages(rowsBox);
                WeaponInfo chosen = null;
                BeginRows(rowsBox);
                for (int k = 0; k < count; k++)
                {
                    var x = list[first + k]; bool on = picked.All(pk => pk.Weapon != null && pk.Info.Name == x.Name);
                    if (Row(k, rowsBox.width, Short(x.Title, chars), (mixed ? x.KindTag + " " : "") + (x.Mass * 1000).ToString("0") + " kg", on)) chosen = x;
                }
                GUI.EndGroup();
                if (chosen != null) LoadPicked(chosen);
                return;
            }
            int rows = list.Count + 1 + (removable ? 1 : 0);
            var area = new Rect(inner.x, top + 4, inner.width, inner.yMax - top - 4);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, rows * RowStep), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            int i = 0;
            if (Row(i++, area.width - 14, total > 1 ? "-- EMPTY " + total + " STATIONS --" : "-- EMPTY --", "", picked.All(x => x.Weapon == null))) LoadPicked(null);
            if (removable && Row(i++, area.width - 14, "-- REMOVE POINT --", "", false)) RemovePoint(selected);
            foreach (var x in list)
            {
                bool on = picked.All(pk => pk.Weapon != null && pk.Info.Name == x.Name);
                if (Row(i++, area.width - 14, Short(x.Title, chars), (mixed ? x.KindTag + " " : "") + (x.Mass * 1000).ToString("0") + " kg", on)) LoadPicked(x);
            }
            GUI.EndScrollView();
        }

        // Drawn in small steps rather than with a rotated matrix, which lands off target inside windows.
        void Line(Vector2 a, Vector2 b)
        {
            var col = GUI.color; GUI.color = Amber; float len = (b - a).magnitude;
            for (float t = 0; t <= len; t += 1.5f) { var p = Vector2.Lerp(a, b, len > 0 ? t / len : 0); GUI.DrawTexture(new Rect(p.x - 0.75f, p.y - 0.75f, 1.5f, 1.5f), Texture2D.whiteTexture); }
            GUI.color = col;
        }

        // The label under the station in focus, on an opaque black plate so it reads over the wireframe.
        // A label under a marker; a picked one adds the part that holds it.
        void Tag(Vector2 c, string name, string sub = null)
        {
            var size = textCentered.CalcSize(new GUIContent(name));
            if (sub != null) size.x = Mathf.Max(size.x, textCentered.CalcSize(new GUIContent(sub)).x);
            var r = new Rect(c.x - size.x / 2 - 4, c.y + 10, size.x + 8, sub != null ? 31 : 16);
            r.x = Mathf.Clamp(r.x, screen.x + 2, Mathf.Max(screen.x + 2, screen.xMax - r.width - 2)); r.y = Mathf.Min(r.y, screen.yMax - r.height - 22);
            var keep = GUI.color; GUI.color = Color.black; GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = keep;
            Label(new Rect(r.x, r.y + 1, r.width, 15), name, textCentered);
            if (sub != null) { GUI.color = new Color(1, 1, 1, 0.8f); Label(new Rect(r.x, r.y + 16, r.width, 15), sub, textCentered); GUI.color = keep; }
        }

        // A marker over a dark halo, so it reads against the wireframe.
        void Mark(Rect r, Texture tex, Color c)
        {
            var keep = GUI.color;
            GUI.color = new Color(0, 0, 0, 0.8f); GUI.DrawTexture(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), dot);
            GUI.color = c; GUI.DrawTexture(r, tex);
            GUI.color = keep;
        }

        static string RoleWords(Role r) => r == Role.Air ? "Air-to-air" : r == Role.Ground ? "Air-to-ground" : r == Role.Bomb ? "Bombs" : r == Role.Gun ? "Guns" : r == Role.Torpedo ? "Torpedoes" : r == Role.Tank ? "Tanks"
            : r == Role.Pod ? "ECM, targeting and countermeasure pods" : r == Role.Custom ? "Custom" : "Other";
        static string RoleName(Role r) => r == Role.Air ? "A-A" : r == Role.Ground ? "A-G" : r == Role.Bomb ? "BOMB" : r == Role.Gun ? "GUNS" : r == Role.Torpedo ? "TORP" : r == Role.Tank ? "TANK"
            : r == Role.Pod ? "PODS" : r == Role.Custom ? "CUST" : "OTHER";

        bool Row(int i, float width, string left, string right, bool on, bool lit = false, float indent = 0)
        {
            var r = new Rect(indent, i * RowStep, width - indent, RowStep);
            if (on || lit) { var o = GUI.color; GUI.color = lit ? new Color(1f, 0.75f, 0.2f, 0.25f) : new Color(0.2f, 0.6f, 0.25f, 0.5f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = o; }
            on |= lit;
            var rr = string.IsNullOrEmpty(right) ? 0 : right.Length * CharW + 8;
            Label(new Rect(r.x + 3, r.y + 1, width - indent - rr - 3, 18), left, on ? textAmber : text);
            Label(new Rect(width - rr, r.y + 1, rr - 3, 18), right, textRightDim);
            return GUI.Button(r, GUIContent.none, GUIStyle.none) && (Editable || page == Page.Presets);
        }

        void DrawPresets()
        {
            if (!Studio) { DrawLoadoutPage(); return; }
            Label(new Rect(side.x + 8, side.y + 6, side.width - 16, 18), "SAVED LOADOUTS", text);
            float bw = (side.width - 24) / 3;
            var tabs = new[] { Scope.All, Scope.This, Scope.Other };
            for (int t = 0; t < 3; t++)
                if (Btn(new Rect(side.x + 8 + t * (bw + 4), side.y + 28, bw, 20), new[] { "All", "This craft", "Other craft" }[t],
                    new[] { "Every saved loadout, grouped by craft", "Loadouts saved for this craft", "Loadouts saved on other craft; each store goes to the most alike station here" }[t], scope == tabs[t])) { OpenLoadouts(tabs[t]); return; }
            var lines = Lines();
            var area = new Rect(side.x + 8, side.y + 56, side.width - 16, side.height - 66);
            if (lines.Count == 0) { Label(new Rect(area.x, area.y, area.width, 36), NoLoadouts, textDim); return; }
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, lines.Count * 22), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            int chars = Mathf.Max(10, (int)((area.width - 150) / 7));
            for (int i = 0; i < lines.Count; i++)
            {
                var ln = lines[i];
                if (ln.Preset == null) { Label(new Rect(0, i * 22, area.width - 14, 20), Short(ln.Craft, chars + 12), textDim); continue; }
                bool own = ln.Owner == entry;
                Label(new Rect(10, i * 22, area.width - 136, 20), Short(ln.Preset.Name, chars - (ln.On ? 10 : 0)) + "  (" + Filled(ln.Preset) + ")" + (ln.On ? "  ON CRAFT" : ""), ln.On ? textAmber : text);
                if (Btn(new Rect(area.width - 122, i * 22, 44, 20), own ? "LOAD" : "USE", own ? "Put this loadout on the craft" : "Put it on this craft: each store goes to the station in the most alike place") && Editable) { Use(ln); break; }
                if (Btn(new Rect(area.width - 50, i * 22, 34, 20), "DEL", "Delete this loadout; asks first")) { AskDelete(ln.Preset, ln.Owner); break; }
            }
            GUI.EndScrollView();
        }

        // The flight MFD's loadouts page: every saved loadout grouped by craft; a click puts one on the craft, or with DELETE on asks to delete it.
        void DrawLoadoutPage()
        {
            var inner = new Rect(screen.x + 6, screen.y + 4, screen.width - 12, screen.height - 34);
            float top = Title(inner.y, "LOADOUTS", scope == Scope.All ? "EVERY CRAFT" : scope == Scope.Other ? "OTHER CRAFT" : craftName);
            var lines = Lines();
            string say = lines.Count == 0 ? NoLoadouts.ToUpperInvariant() : delMode ? "CLICK THE LOADOUT TO DELETE" : "CLICK ONE TO PUT IT ON THE CRAFT";
            Label(new Rect(inner.x, top, inner.width, 18), say, delMode ? textMidAmber : textMidDim);
            top += 24;
            if (lines.Count == 0) return;
            var rowsBox = new Rect(inner.x, top, inner.width, inner.yMax - top);
            int count, first = PageOf(lines.Count, rowsBox.height, out count);
            WheelPages(rowsBox);
            int chars = (int)((rowsBox.width - 100) / CharW) - (lines.Any(l => l.On) ? 10 : 0); LoadoutLine hit = null;
            float indent = scope == Scope.This ? 0 : 14;
            BeginRows(rowsBox);
            for (int k = 0; k < count; k++)
            {
                var ln = lines[first + k];
                if (ln.Preset == null) { Label(new Rect(3, k * RowStep + 1, rowsBox.width, 18), Short(ln.Craft.ToUpperInvariant(), chars + 10), textDim); continue; }
                int filled = Filled(ln.Preset);
                if (Row(k, rowsBox.width, Short(ln.Preset.Name, chars), delMode ? "DELETE" : (ln.On ? "ON CRAFT  " : "") + filled + (filled == 1 ? " STORE" : " STORES"), ln.On, false, indent)) hit = ln;
            }
            GUI.EndGroup();
            if (hit == null) return;
            if (delMode) { delMode = false; AskDelete(hit.Preset, hit.Owner); }
            else Use(hit);
        }

        // Every saved loadout: this craft's, then each other craft's under its name.
        public enum Scope { All, This, Other }
        Scope scope;
        public class LoadoutLine { public string Craft; public Preset Preset; public CraftEntry Owner; public bool On; }
        // What each station carries; in flight a store fired or dropped since launch still counts.
        Dictionary<string, string> Carried()
        {
            var d = new Dictionary<string, string>();
            foreach (var s in slots) d[s.Key] = s.Weapon != null ? s.Info.Name : (Studio ? null : entry.HeldName(s.Mount)) ?? "";
            return d;
        }
        // A station whose key changed since the save, as after a reload, is found by where it is; near gives its present key.
        public static bool IsOn(Preset pr, Dictionary<string, string> carried, Func<SlotRecord, HashSet<string>, string> near = null)
        {
            int filled = Filled(pr); if (filled == 0 || carried.Values.Count(x => x.Length > 0) != filled) return false;
            var used = new HashSet<string>(pr.Slots.Select(r => r.Key).Where(carried.ContainsKey));
            foreach (var r in pr.Slots.Where(x => x.Weapon.Length > 0))
            {
                string w, key = carried.ContainsKey(r.Key) ? r.Key : near?.Invoke(r, used);
                if (key == null || !carried.TryGetValue(key, out w) || w != r.Weapon) return false;
                used.Add(key);
            }
            return true;
        }
        string Near(SlotRecord r, HashSet<string> used) => Closest(r, new HashSet<Slot>(slots.Where(s => used.Contains(s.Key))))?.Key;
        // This craft's loadouts that match what it carries, worked out once a frame.
        HashSet<Preset> onCraft; int onCraftAt = -1;
        HashSet<Preset> OnCraft()
        {
            if (onCraft != null && onCraftAt == Time.frameCount) return onCraft;
            var carried = Carried(); onCraftAt = Time.frameCount;
            return onCraft = new HashSet<Preset>(entry.Presets.Where(p => IsOn(p, carried, Near)));
        }
        // The loadout on the craft first, then the newest.
        public static List<Preset> InOrder(IEnumerable<Preset> saved, Func<Preset, bool> isOn) => saved.Reverse().OrderByDescending(isOn).ToList();
        public List<LoadoutLine> Lines()
        {
            var lines = new List<LoadoutLine>();
            if (entry == null) return lines;
            if (scope != Scope.Other && (entry.Presets.Count > 0 || scope == Scope.All && others.Count > 0))
            {
                if (scope == Scope.All) lines.Add(new LoadoutLine { Craft = (craftName ?? "") + (entry.Presets.Count > 0 ? " (this craft)" : " (this craft): none saved") });
                var on = OnCraft();
                lines.AddRange(InOrder(entry.Presets, on.Contains).Select(pr => new LoadoutLine { Craft = craftName, Preset = pr, Owner = entry, On = on.Contains(pr) }));
            }
            if (scope != Scope.This)
                foreach (var g in others.GroupBy(o => o.Key))
                {
                    lines.Add(new LoadoutLine { Craft = g.Key });
                    lines.AddRange(g.Select(o => new LoadoutLine { Craft = g.Key, Preset = o.Value, Owner = owners[o.Value] }));
                }
            return lines;
        }
        string NoLoadouts => scope == Scope.This ? "None saved for this craft. Arm it, then press Save." : scope == Scope.Other ? "No other craft has a saved loadout yet." : "None saved yet. Arm the craft, then press Save.";
        static int Filled(Preset pr) => pr.Slots.Count(r => r.Weapon.Length > 0);
        // This craft's loadout goes on as saved; another craft's goes to the most alike stations.
        void Use(LoadoutLine ln)
        {
            if (!Editable) return;
            if (ln.Owner == entry) LoadPreset(ln.Preset); else LoadFrom(ln.Preset, ln.Craft);
            page = Page.Stations;
        }

        // Loadouts of every other craft in the library, read when the list opens.
        List<KeyValuePair<string, Preset>> others = new List<KeyValuePair<string, Preset>>();
        readonly Dictionary<Preset, CraftEntry> owners = new Dictionary<Preset, CraftEntry>();
        public List<KeyValuePair<string, Preset>> Others => others;
        public void OpenPresets(bool other) => OpenLoadouts(other ? Scope.Other : Scope.This);
        public void OpenLoadouts(Scope s) { Select(null); page = Page.Presets; ResetScroll(); scope = s; delMode = false; ReadOthers(); }
        void ReadOthers()
        {
            others.Clear(); owners.Clear();
            if (scope == Scope.This || !System.IO.Directory.Exists(Library.Folder)) return;
            string own = entry == null ? "" : System.IO.Path.GetFullPath(entry.File);
            foreach (var f in System.IO.Directory.GetFiles(Library.Folder, "*.cfg"))
            {
                if (System.IO.Path.GetFullPath(f) == own) continue;
                CraftEntry e; try { e = CraftEntry.Load(f); } catch (Exception) { continue; }
                if (e == null) continue;
                foreach (var pr in e.Presets.Where(x => x.Slots.Any(r => r.Weapon.Length > 0))) { others.Add(new KeyValuePair<string, Preset>(e.CraftName, pr)); owners[pr] = e; }
            }
            others = others.OrderBy(o => o.Key).ThenBy(o => o.Value.Name).ToList();
        }

        // Station places scaled to the craft's own spread of stations: across and up from its middle by its radius, along from its front by its length.
        static List<Vector3> Spread(IList<Vector3> ps)
        {
            if (ps.Count == 0) return new List<Vector3>();
            float x0 = (ps.Min(p => p.x) + ps.Max(p => p.x)) / 2, z0 = (ps.Min(p => p.z) + ps.Max(p => p.z)) / 2, y0 = ps.Min(p => p.y);
            float r = Mathf.Max(0.5f, ps.Max(p => new Vector2(p.x - x0, p.z - z0).magnitude)), len = Mathf.Max(r, ps.Max(p => p.y) - y0);
            return ps.Select(p => new Vector3((p.x - x0) / r, (p.y - y0) / len, (p.z - z0) / r)).ToList();
        }

        // A loadout from another craft: closest store and station pairs first, mostly by distance from the centre, never across it.
        public void LoadFrom(Preset pr, string craft)
        {
            if (!Editable || Blocked()) return;
            var here = slots.Where(s => s.Alive).ToList(); if (here.Count == 0) return;
            var a = Spread(pr.Slots.Select(r => r.CraftPos).ToList());
            var b = Spread(here.Select(s => root.transform.InverseTransformPoint(s.WorldPos)).ToList());
            var stock = StockLimited ? Stock() : null; int skipped = 0, stores = 0, shut = 0;
            var pairs = new List<KeyValuePair<float, int[]>>();
            for (int i = 0; i < pr.Slots.Count; i++)
            {
                if (pr.Slots[i].Weapon.Length == 0) continue;
                stores++; var w = WeaponCatalog.Find(pr.Slots[i].Weapon);
                if (w == null || stock != null && !stock.Contains(w.Name)) { skipped++; continue; }
                // One not researched takes no station, but may stay where it already is.
                bool may = WeaponCatalog.Unlocked(w); if (!may && !here.Any(s => s.Info?.Name == w.Name)) { shut++; continue; }
                for (int j = 0; j < here.Count; j++)
                {
                    if (!here[j].Takes(w) || !may && here[j].Info?.Name != w.Name) continue;
                    float out0 = new Vector2(a[i].x, a[i].z).magnitude, out1 = new Vector2(b[j].x, b[j].z).magnitude;
                    float d = (a[i] - b[j]).sqrMagnitude + 4f * (out0 - out1) * (out0 - out1);
                    if (Mathf.Abs(a[i].x) > 0.1f && Mathf.Abs(b[j].x) > 0.1f && a[i].x * b[j].x < 0) d += 10f;
                    pairs.Add(new KeyValuePair<float, int[]>(d, new[] { i, j }));
                }
            }
            var given = new Dictionary<Slot, SlotRecord>(); var placed = new HashSet<int>();
            foreach (var p in pairs.OrderBy(p => p.Key))
            {
                int i = p.Value[0]; var s = here[p.Value[1]];
                if (placed.Contains(i) || given.ContainsKey(s)) continue;
                placed.Add(i); given[s] = new SlotRecord { Weapon = pr.Slots[i].Weapon, State = pr.Slots[i].State };
            }
            var changes = new List<KeyValuePair<Slot, WeaponInfo>>(); int missing = 0;
            foreach (var s in here) { SlotRecord r; Want(s, given.TryGetValue(s, out r) ? r : new SlotRecord(), changes, ref missing); }
            Apply(changes);
            int left = stores - placed.Count - skipped - shut;
            string notes = Notes(left, "DIDN'T FIT") + Notes(skipped, stock != null ? "NOT IN STOCK" : "NOT FOUND") + Notes(shut, "NOT RESEARCHED");
            int room = 46 - notes.Length, theirs = Mathf.Clamp(room / 2, 5, 12);
            Say("LOADED " + Cut(pr.Name, Mathf.Clamp(room - theirs, 5, 16)) + " FROM " + Cut(craft, theirs) + notes);
        }

        public string DefaultName()
        {
            int i = 1;
            while (entry.Presets.Any(p => p.Name == "Loadout " + i)) i++;
            return "Loadout " + i;
        }

        public void BeginSave() { storeRoot = null; pendingStore = null; page = Page.SaveName; messageUntil = 0; saveName = DefaultName(); focusName = true; }

        public void RequestSave(string name)
        {
            name = saveName = Library.Clean(name); if (name.Length == 0 || StillFitting()) return;
            pendingStore = null; pending = entry.Presets.FirstOrDefault(p => p.Name == name); pendingOwner = null;
            if (pending == null) { SavePreset(name); ShowSaved(); return; }
            deleting = false; page = Page.Confirm;
        }

        // Stations read empty until their new stores are on, so nothing is saved before then.
        bool StillFitting() { if (Studio || Rearm.Busy == 0) return false; Say("WAIT FOR REARMING, THEN SAVE"); return true; }
        void ShowSaved() => OpenLoadouts(scope == Scope.Other ? Scope.This : scope);

        public void AskDelete(Preset pr, CraftEntry owner = null) { pendingStore = null; pending = pr; pendingOwner = owner ?? entry; deleting = true; page = Page.Confirm; }

        public void Confirm(bool accept)
        {
            if (!Confirming || pending == null && pendingStore == null) return;
            if (pendingStore != null)
            {
                var cs = pendingStore; pendingStore = null;
                if (!deleting) { if (accept) SaveStore(cs.Name); else page = Page.SaveName; return; }
                if (accept) { CustomStores.Delete(cs); Refresh(); Say("STORE DELETED"); }
                page = Page.Stores; return;
            }
            if (accept && !deleting && StillFitting()) return;
            var owner = pendingOwner ?? entry; bool saved = accept && !deleting;
            if (accept && owner.Presets.Contains(pending))
            {
                if (deleting) { owner.Presets.Remove(pending); owner.Save(); Say("LOADOUT DELETED"); if (owner != entry) ReadOthers(); }
                else SavePreset(pending.Name);
            }
            pending = null; pendingOwner = null;
            if (saved) ShowSaved(); else page = deleting ? Page.Presets : Page.SaveName;
        }

        public void AskDeleteStore(CustomStore cs) { pending = null; pendingOwner = null; pendingStore = cs; deleting = true; page = Page.Confirm; }

        // Asks before replacing a store that already has this name.
        public void RequestStore(string name)
        {
            name = saveName = Library.Clean(name); pending = null; pendingOwner = null;
            pendingStore = CustomStores.All.FirstOrDefault(x => x.Name == name);
            if (pendingStore == null) { SaveStore(name); return; }
            deleting = false; page = Page.Confirm;
        }

        void DrawStores()
        {
            Label(new Rect(side.x + 8, side.y + 6, side.width, 18), "YOUR STORES", text);
            var list = CustomStores.All.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) Label(new Rect(side.x + 8, side.y + 30, side.width - 16, 60), "NONE YET. BUILD ONE ON A STATION IN THE HANGAR, THEN CHOOSE STORES > NEW STORE AND CLICK ITS TOP PART.", textWrap);
            var area = new Rect(side.x + 8, side.y + 30, side.width - 16, side.height - 40);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, list.Count * 22), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            for (int i = 0; i < list.Count; i++)
            {
                Label(new Rect(0, i * 22, area.width - 64, 20), Short(list[i].Name, (int)((area.width - 64) / 7) - 13) + "  (" + list[i].Parts.Count + (list[i].Parts.Count == 1 ? " PART)" : " PARTS)"), text);
                if (Btn(new Rect(area.width - 50, i * 22, 34, 20), "DEL", "Delete this store; asks first")) { AskDeleteStore(list[i]); break; }
            }
            GUI.EndScrollView();
        }

        void DrawConfirmation()
        {
            var box = Studio ? side : new Rect(screen.x + 20, screen.center.y - 42, screen.width - 40, 84);
            if (!Studio) GUI.DrawTexture(box, panel);
            string action = deleting ? "Delete" : "Replace";
            Label(new Rect(box.x + 8, box.y + 8, box.width - 16, 52), action + " " + (pending != null ? pending.Name + (pendingOwner != null && pendingOwner != entry ? " from " + pendingOwner.CraftName : "") : pendingStore.Name) + "?" + (pendingStore != null && deleting ? " Copies on your craft stay as plain parts." : ""), question);
            if (!Studio) Label(new Rect(box.x + 8, box.y + 62, box.width - 16, 18), deleting ? "DELETE CONFIRMS  ·  CANCEL KEEPS IT" : "REPLACE OVERWRITES IT  ·  CANCEL GOES BACK", textMidDim);
            if (Studio && Button(new Rect(box.x + 8, box.y + 70, 90, 24), action, keyStyle)) Confirm(true);
            if (Studio && Button(new Rect(box.xMax - 98, box.y + 70, 90, 24), "Cancel", keyStyle)) Confirm(false);
        }

        void DrawSaveName()
        {
            var box = Studio ? new Rect(side.x, side.y, side.width, 100) : new Rect(screen.x + 20, screen.center.y - 42, screen.width - 40, 84);
            if (!Studio) GUI.DrawTexture(box, panel);
            Label(new Rect(box.x + 8, box.y + 8, box.width - 16, 18), storeRoot != null ? "SAVE STORE AS" : "SAVE LOADOUT AS", Studio ? text : textMid);
            var ev = Event.current; bool enter = !painting && ev.type == EventType.KeyDown && (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter) && GUI.GetNameOfFocusedControl() == "bdalName";
            if (enter) ev.Use();
            GUI.SetNextControlName("bdalName");
            saveName = TextField(new Rect(box.x + 8, box.y + 34, box.width - 16, 22), saveName, 40, field);
            if (focusName && !painting && Event.current.type == EventType.Repaint)
            {
                GUI.FocusControl("bdalName");
                focusName = GUI.GetNameOfFocusedControl() != "bdalName";
            }
            if (!Studio) Label(new Rect(box.x + 8, box.y + 62, box.width - 16, 18), "OK OR ENTER SAVES  ·  CANCEL LEAVES", textMidDim);
            if (enter || Studio && Button(new Rect(box.x + 8, box.y + 66, 70, 24), "OK", keyStyle)) SaveOk();
            if (Studio && Button(new Rect(box.xMax - 78, box.y + 66, 70, 24), "CANCEL", keyStyle)) CancelSave();
        }

        void SaveOk() { if (saveName.Trim().Length == 0) return; if (storeRoot != null) RequestStore(saveName); else RequestSave(saveName); }
        void CancelSave() { storeRoot = null; page = Page.Stations; }

        void DrawStatus()
        {
            float kg = slots.Where(s => s.Weapon != null && s.Weapon.gameObject != null).SelectMany(s => CustomStores.Subtree(s.Weapon)).Sum(p => p.mass + p.GetResourceMass()) * 1000;
            int armed = slots.Count(s => s.Weapon != null);
            string line = lockedReason != null && Time.realtimeSinceStartup < messageUntil ? message : lockedReason ?? (Time.realtimeSinceStartup < clearUntil ? "PRESS AGAIN TO CLEAR " + clearCount + (clearCount == 1 ? " STATION" : " STATIONS") :
                Time.realtimeSinceStartup < messageUntil ? message : "");
            var bar = Studio ? new Rect(12, Window.height - 26, Window.width - 40, 18) : new Rect(screen.x + 6, screen.yMax - 20, screen.width - 12, 18);
            string hint = line.Length > 0 ? line : Studio ? "Right-drag turn  ·  Middle-drag pan  ·  Wheel zoom  ·  Ctrl+Z undo · Ctrl+Y redo"
                : page == Page.Fit ? (FitDue ? "PRESS APPLY TO MOVE IT" : CanUseFit ? "DRAG A HANDLE OR USE THE KEYS, RIGHT" : "") : FuelOpen ? (tanks.Count > 1 ? "CLICK A TANK TO SET ONLY THAT ONE" : "") : page != Page.Stations ? "" : selected != null ? "THEN CHOOSE STORE, RIGHT" : multi ? "CLICK THE STATIONS TO LOAD" : CloseUp != null ? "CLICK A POINT TO LOAD IT" : "CLICK A STATION TO LOAD IT";
            string left = Studio
                ? (setup ? slots.Count + " hardpoints of " + all.Count + " nodes" : armed + " of " + slots.Count + " stations loaded  ·  " + kg.ToString("0") + " kg of stores")
                : "LOADED " + armed + "/" + slots.Count + "   STORES " + kg.ToString("0") + " KG" + FuelText;
            if (!Studio) { var o = GUI.color; GUI.color = new Color(Dim.r, Dim.g, Dim.b, 0.5f); GUI.DrawTexture(new Rect(bar.x, bar.y - 3, bar.width, 1), Texture2D.whiteTexture); GUI.color = o; }
            Label(bar, left, Studio ? text : textMid);
            if (!Studio) bar.y -= 21;
            if (hint.Length > 0 && !Studio)
            {
                // A dark backing keeps the hint readable over a tall craft.
                float hw = Mathf.Min(bar.width, textMid.CalcSize(new GUIContent(hint)).x + 8); var o = GUI.color; GUI.color = new Color(0, 0, 0, 0.85f);
                GUI.DrawTexture(new Rect(bar.center.x - hw / 2, bar.y, hw, 18), Texture2D.whiteTexture); GUI.color = o;
            }
            if (Studio && line.Length == 0 && text.CalcSize(new GUIContent(left)).x + textRightDim.CalcSize(new GUIContent(hint)).x + 12 > bar.width) hint = "Right-drag turn  ·  Wheel zoom";
            if (hint.Length > 0) Label(bar, hint, !Studio ? lockedReason != null ? textMidAmber : line.Length == 0 ? textMidDim : textMid : lockedReason != null ? textAmberRight : line.Length == 0 ? textRightDim : textRight);
        }

        // Fuel on board as a share of full, by mass.
        string FuelText
        {
            get
            {
                if (FuelOpen) return tanks.Count > 0 ? "   FUEL " + Percent(ShareOf(tanks.SelectMany(t => t.Fuels))) : "";
                double now = 0, full = 0;
                foreach (var p in parts ?? new List<Part>()) foreach (PartResource r in p.Resources) { if (!IsFuel(r)) continue; float d = r.info.density; now += r.amount * d; full += r.maxAmount * d; }
                return full > 0 ? "   FUEL " + Percent((float)(now / full)) : "";
            }
        }

        static readonly string[][] CounterNames = { new[] { "CMFlare", "FLARE" }, new[] { "CMChaff", "CHAFF" }, new[] { "CMSmoke", "SMOKE" }, new[] { "CMDecoy", "DECOY" }, new[] { "CMBubbleCurtain", "BUBBLE" } };
        public struct Counter { public string Name; public int Now, Full; public bool Low => Now * 4 <= Full; }
        // BDArmory's countermeasures on the craft; a kind it has no dispenser for is left out.
        public static List<Counter> Counters(IEnumerable<Part> parts)
        {
            var sums = new Dictionary<string, double[]>();
            foreach (var p in parts) foreach (PartResource r in p.Resources)
            {
                if (!r.resourceName.StartsWith("CM")) continue;
                double[] s; if (!sums.TryGetValue(r.resourceName, out s)) sums[r.resourceName] = s = new double[2];
                s[0] += r.amount; s[1] += r.maxAmount;
            }
            return CounterNames.Where(n => sums.ContainsKey(n[0]) && sums[n[0]][1] > 0).Select(n => new Counter { Name = n[1], Now = (int)Math.Floor(sums[n[0]][0] + 1e-3), Full = (int)Math.Round(sums[n[0]][1]) }).ToList();
        }

        // Amber once a quarter or less is left.
        void DrawCounters(float y)
        {
            var all = Counters((parts ?? new List<Part>()).Where(p => p != null));
            // Three to a line, each line centred.
            for (int i = 0; i < all.Count; i += 3, y += 18)
            {
                var line = all.Skip(i).Take(3).Select(c => new KeyValuePair<string, bool>(c.Name + " " + c.Now + "/" + c.Full, c.Low)).ToList();
                float x = screen.center.x - (line.Sum(t => t.Key.Length) + 2 * (line.Count - 1)) * CharW / 2;
                foreach (var t in line) { float w = t.Key.Length * CharW; Label(new Rect(x, y, w + CharW, 18), t.Key, t.Value ? textAmber : text); x += w + 2 * CharW; }
            }
        }

        static string Notes(int n, string what) => n > 0 ? "  (" + n + " " + what + ")" : "";
        // Names in messages are cut to the flight screen, so the counts after them stay in view.
        static string Cut(string name, int n) => (Studio ? name : Short(name, n)).ToUpperInvariant();
        void Say(string s) { message = s; messageUntil = s.Length == 0 ? 0 : Time.realtimeSinceStartup + 4; }

        // --- changes ---

        // A weapon still being attached on the runway holds further changes; say so rather than claim a load.
        bool Blocked()
        {
            var wait = HighLogic.LoadedSceneIsFlight ? Rearm.BlockReason(FlightGlobals.ActiveVessel) : null;
            if (wait != null) Say(wait);
            return wait != null;
        }

        public void Assign(Slot s, WeaponInfo w) => Assign(new[] { s }, w);

        // Loads every given station, plus mirror twins when symmetry is on.
        public void Assign(IList<Slot> stations, WeaponInfo w)
        {
            if (!Editable || stations.Count == 0) return;
            if (Blocked()) return;
            var targets = new List<Slot>(stations);
            if (sym) targets.AddRange(Mirrors(stations).Where(m => w == null || m.Takes(w)));
            // What the matching stations held before the first store tried on these picks.
            string picks = PickKey(stations); var first = twinPicks == picks ? twinChanges : new List<Change>();
            var twinsNow = targets.Skip(stations.Count).Select(t => first.FirstOrDefault(c => c.Key == t.Key && c.After == Held(t)) ?? new Change { Key = t.Key, Before = Held(t), Was = CustomStores.StateOf(t) }).ToList();
            foreach (var t in targets) t.State = null;
            Apply(targets.Select(t => new KeyValuePair<Slot, WeaponInfo>(t, w)));
            foreach (var c in twinsNow) c.After = w != null ? w.Name : "";
            twinPicks = picks; twinChanges = twinsNow;
            Say(w == null ? (targets.Count > 1 ? targets.Count + " STATIONS CLEARED" : "STATION CLEARED") : "LOADED " + Short(w.Title, 28).ToUpperInvariant() + (targets.Count > 1 ? " x" + targets.Count : ""));
        }

        string twinPicks = ""; List<Change> twinChanges = new List<Change>();
        static string PickKey(IEnumerable<Slot> s) => string.Join("\n", s.Select(x => x.Key).OrderBy(k => k).ToArray());
        // Turning the match off gives the matching stations back what they held before these picks were loaded; on again reloads them.
        public void ToggleTwins()
        {
            var changes = new List<KeyValuePair<Slot, WeaponInfo>>(); var was = twinChanges; string picks = twinPicks;
            if (Editable && was.Count > 0 && picks == PickKey(Picked))
            {
                if (Blocked()) return;
                foreach (var c in was)
                {
                    var s = slots.FirstOrDefault(x => x.Key == c.Key); string have = sym ? c.After : c.Before, want = sym ? c.Before : c.After;
                    var w = want.Length > 0 ? WeaponCatalog.Find(want) : null;
                    if (s == null || have == want || Held(s) != have || w == null && want.Length > 0) continue;
                    s.State = sym ? c.Was : null; changes.Add(new KeyValuePair<Slot, WeaponInfo>(s, w));
                }
            }
            sym = !sym;
            if (changes.Count == 0) return;
            Apply(changes); twinPicks = picks; twinChanges = was;
            Say((sym ? "ALSO LOADED STA " : "PUT BACK STA ") + Numbers(changes.Select(c => c.Key).ToList()));
        }

        // Each change keeps what its stations held before and after, so Ctrl+Z and Ctrl+Y step through them.
        class Change { public string Key, Before, After; public ConfigNode Was, Now; public Trim FitWas, FitNow; }
        readonly List<List<Change>> undo = new List<List<Change>>(), redo = new List<List<Change>>();
        static string Held(Slot s) => s.Weapon != null ? s.Info.Name : "";

        public void Undo(bool back = true)
        {
            if (FuelOpen) { UndoFuel(back); return; }
            if (page == Page.Fit && (FitDragging || FitDue)) { EndFit(); pend.Clear(); DrawView(); Say("CHANGES DROPPED"); return; }
            var from = back ? undo : redo;
            if (Blocked()) return;
            if (!Editable || from.Count == 0) { Say(back ? "NOTHING TO UNDO" : "NOTHING TO REDO"); return; }
            EndFit();
            var step = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            var changes = new List<KeyValuePair<Slot, WeaponInfo>>(); var fits = new List<KeyValuePair<Slot, Trim>>();
            foreach (var c in step)
            {
                // A station changed some other way since this step can't be stepped back safely.
                var s = slots.FirstOrDefault(x => x.Key == c.Key);
                if (s == null || Held(s) != (back ? c.After : c.Before)) { undo.Clear(); redo.Clear(); Say("LOADOUT CHANGED ELSEWHERE, UNDO CLEARED"); return; }
                if (c.FitNow != null) { fits.Add(new KeyValuePair<Slot, Trim>(s, back ? c.FitWas : c.FitNow)); continue; }
                string want = back ? c.Before : c.After; s.State = back ? c.Was : c.Now;
                changes.Add(new KeyValuePair<Slot, WeaponInfo>(s, want.Length > 0 ? WeaponCatalog.Find(want) : null));
            }
            if (fits.Count > 0 && Studio) PlaceFits(fits);
            else if (fits.Count > 0) { pend.Clear(); foreach (var kv in fits) pend[kv.Key.Key] = kv.Value; ApplyFits(false); }
            else Apply(changes, false);
            (back ? redo : undo).Add(step);
            Say(back ? "UNDONE" : "REDONE");
        }

        void Apply(IEnumerable<KeyValuePair<Slot, WeaponInfo>> changes, bool record = true, bool back = false)
        {
            clearUntil = 0; twinPicks = ""; twinChanges = new List<Change>();
            changes = changes.ToList();
            if (record)
            {
                var step = changes.Select(kv => new Change { Key = kv.Key.Key, Before = Held(kv.Key), After = kv.Value != null ? kv.Value.Name : "", Was = CustomStores.StateOf(kv.Key), Now = kv.Key.State }).Where(c => c.Before != c.After).ToList();
                if (step.Count > 0) { undo.Add(step); redo.Clear(); if (undo.Count > 50) undo.RemoveAt(0); }
            }
            int n = 0;
            if (HighLogic.LoadedSceneIsEditor)
            {
                foreach (var kv in changes.ToList())
                {
                    if (kv.Key.Weapon != null) { EditorOps.Remove(kv.Key.Weapon); kv.Key.Weapon = null; kv.Key.Info = null; }
                    if (kv.Value != null) { kv.Key.Weapon = EditorOps.Attach(kv.Key, kv.Value, craftRot, nose, TrimFor(kv.Key, kv.Value)); kv.Key.Info = kv.Value; }
                    entry.SetHeld(kv.Key.Mount, kv.Key.Weapon, kv.Value?.Name);
                    n++;
                }
                if (n > 0) EditorOps.Commit();
            }
            else
            {
                var e = entry;
                foreach (var kv in changes) e.SetHeld(kv.Key.Mount, null, null);
                n = Rearm.Apply(FlightGlobals.ActiveVessel, changes.ToList(), craftRot, nose, TrimFor, (s, w, p) => { e.SetHeld(s.Mount, p, w.Name, s.State); e.Save(); Addon.Instance?.MarkDirty(); },
                    store => { if (store[0] != null) Rearm.Levels(store[0].vessel, e, store, back ? true : record ? false : (bool?)null); e.Save(); }, back);
            }
            entry.Save();
            Refresh();
        }

        public void PressClear()
        {
            if (!Editable) return;
            int count = slots.Count(s => s.Weapon != null);
            if (count == 0) { clearUntil = 0; Say("ALL STATIONS EMPTY"); return; }
            if (Time.realtimeSinceStartup < clearUntil && clearCount == count) { ClearAll(); return; }
            clearCount = count; clearUntil = Time.realtimeSinceStartup + 3f;
        }

        public void ClearAll()
        {
            if (!Editable || Blocked()) return;
            if (FuelOpen) Select(null);
            Apply(slots.Where(s => s.Weapon != null).Select(s => new KeyValuePair<Slot, WeaponInfo>(s, null)).ToList());
            Say("ALL STATIONS CLEARED");
        }

        // --- Store fits: what the editor's offset and rotate tools did to a store, per station and store, in the station's axes (Fit.Frame). ---
        public Trim TrimFor(Slot s, WeaponInfo w) => w == null ? null : TrimFor(s, w.Name);
        public Trim TrimFor(Slot s, string part) { Trim t; return s.Rail >= 0 ? null : entry.Trims.TryGetValue(CraftEntry.TrimKey(s.Mount, part), out t) ? t : BaseTrim(s, part); }
        // A custom store sits on any station as it sat where it was built; other stores start at the default fit.
        Trim BaseTrim(Slot s, string part)
        {
            var cs = CustomStores.Find(part); if (cs == null) return null;
            var f = new Trim { Offset = cs.FitPos, Turn = cs.FitRot };
            if (CustomStores.Mirrored(cs, s)) f = f.Mirrored;
            return Fit.TrimAt(s, cs.Info.Part, f.Offset, f.Turn, craftRot, nose);
        }
        int SideOf(Vector3 w) { float d = Vector3.Dot(w - root.transform.position, mirrorNormal); return Mathf.Abs(d) < 0.05f ? 0 : d > 0 ? 1 : -1; }
        void SetTrim(Slot s, string part, Trim t) { var k = CraftEntry.TrimKey(s.Mount, part); if (t == null || t.Same(BaseTrim(s, part))) entry.Trims.Remove(k); else entry.Trims[k] = t; }
        bool OwnTrim(Slot s) => s.Weapon != null && s.Rail < 0 && entry.Trims.ContainsKey(CraftEntry.TrimKey(s.Mount, s.Info.Name));

        // Stores the player just offset or rotated; their twins get the mirrored fit.
        readonly HashSet<Part> moved = new HashSet<Part>();
        public void NoteMoved(Part p) { if (WeaponCatalog.IsWeapon(p)) moved.Add(p); }

        // Every store's current fit is kept, so swaps, loadouts and runway rearms put the next one of its kind in the same place.
        void LearnTrims()
        {
            if (!Studio || entry == null) { moved.Clear(); return; }
            bool changed = false; var twins = new List<KeyValuePair<Slot, Trim>>();
            foreach (var s in slots)
            {
                var m = Fit.Measure(s, craftRot, nose); if (m == null) continue;
                string part = s.Info.Name;
                if (!m.Same(TrimFor(s, part))) { SetTrim(s, part, m); changed = true; }
                if (!sym || !moved.Contains(s.Weapon)) continue;
                // Station axes turn with the station, so a ring shares one fit; a mirror twin takes the mirrored one.
                foreach (var tw in Partners(s))
                    if (tw.Rail < 0 && tw.Weapon != null && tw.Info.Name == part && !moved.Contains(tw.Weapon)) twins.Add(new KeyValuePair<Slot, Trim>(tw, Radial ? m : m.Mirrored));
            }
            moved.Clear();
            foreach (var kv in twins)
            {
                var tw = kv.Key; string part = tw.Info.Name;
                if (kv.Value.Same(TrimFor(tw, part))) continue;
                SetTrim(tw, part, kv.Value); changed = true;
                EditorOps.Place(tw.Weapon, Fit.Pose(tw, tw.Weapon.partInfo, craftRot, nose, kv.Value));
                moved.Remove(tw.Weapon);
            }
            if (twins.Count > 0) { EditorOps.Commit(); DrawView(); }
            if (changed) entry.Save();
        }

        public bool CanResetFit => Studio && Editable && Picked.Any(OwnTrim);

        // Back to the default fit; with mirror on, the twin too. The editor's own reset returns a store only to where it was attached.
        public void ResetFit()
        {
            if (!CanResetFit) return;
            var targets = Picked.Where(p => p.Weapon != null && p.Rail < 0).ToList();
            if (sym) targets.AddRange(Mirrors(targets).Where(m => m.Weapon != null && m.Rail < 0));
            foreach (var s in targets)
            {
                SetTrim(s, s.Info.Name, null);
                EditorOps.Place(s.Weapon, Fit.Pose(s, s.Weapon.partInfo, craftRot, nose, TrimFor(s, s.Info.Name)));
            }
            moved.Clear(); EditorOps.Commit(); entry.Save(); DrawView();
            Say(targets.Count > 1 ? targets.Count + " FITS RESET" : "FIT RESET");
        }

        public void SavePreset(string name)
        {
            var pr = entry.Presets.FirstOrDefault(p => p.Name == name);
            if (pr == null) { pr = new Preset { Name = name }; entry.Presets.Add(pr); }
            pr.Slots.Clear();
            foreach (var s in slots.Where(x => x.Alive))
                pr.Slots.Add(new SlotRecord
                {
                    Key = s.Key, Weapon = s.Weapon != null ? s.Info.Name : "", Host = s.Host.partInfo.name,
                    Node = s.Type == SlotType.Node ? s.NodeId : "", CraftPos = root.transform.InverseTransformPoint(s.WorldPos),
                    Trim = s.Weapon != null ? TrimFor(s, s.Info.Name) ?? Trim.Zero : null,
                    State = CustomStores.StateOf(s)
                });
            entry.Save(); Say("SAVED " + name.ToUpperInvariant());
        }

        // At launch: what each station carries and every tank's level, so REARM can put the craft back as it left.
        readonly HashSet<string> noted = new HashSet<string>();
        public void NoteLaunch()
        {
            var v = FlightGlobals.ActiveVessel;
            if (v == null || v.situation != Vessel.Situations.PRELAUNCH || !noted.Add(v.id.ToString())) return;
            // An old launch record must not hold numbers for this launch.
            Refresh(); if (!hasCraft || entry == null) return;
            // Back on a craft that has not moved since launch, as after a trip to the Space Center: its own launch record stays.
            if (entry.LaunchedVessel == v.id.ToString()) return;
            if (entry.Launched.Count > 0) { entry.Launched.Clear(); Refresh(); if (!hasCraft || entry == null) return; }
            foreach (var s in slots) entry.SetHeld(s.Mount, s.Weapon, s.Weapon != null ? s.Info.Name : null, s.Info?.Kind == WeaponKind.Tank ? CustomStores.StateOf(s, true) : null);
            entry.Launched.Clear(); foreach (var s in slots) entry.Launched[s.Mount] = s.Number;
            entry.Fuel.Clear(); var rt = root.transform; Library.Prints(parts, rt, entry);
            foreach (var p in parts) { uint id = Library.Print(p, rt); foreach (PartResource r in p.Resources) entry.SetFuel(p.persistentId, id, r.resourceName, r.amount); }
            entry.LaunchedVessel = v.id.ToString();
            entry.Save();
        }

        // Stations the craft launched with whose pylon has since been destroyed or broken off; they come back on a new launch.
        public List<int> Lost => Studio || entry == null || !hasCraft ? new List<int>()
            : entry.Launched.Where(kv => !slots.Any(s => s.Mount == kv.Key && s.Alive)).Select(kv => kv.Value).Distinct().OrderBy(n => n).ToList();
        public void Bit() { int lost = Lost.Count; Say((lost > 0 ? "BIT DEGRADED  " : "BIT OK  ") + slots.Count(x => x.Alive) + " STATIONS  " + slots.Count(x => x.Weapon != null) + " LOADED" + (lost > 0 ? "  " + lost + " LOST" : "")); }
        static string Plural(int n, string one) => n + " " + one + (n == 1 ? "" : "S");

        // On the ground: stores fired or dropped since launch come back, then tanks, ammo and countermeasures are topped up.
        public void Turnaround()
        {
            if (Studio || !Editable || Blocked()) return;
            var v = FlightGlobals.ActiveVessel;
            var reload = new List<KeyValuePair<Slot, WeaponInfo>>();
            foreach (var s in slots.Where(x => x.Alive && x.Weapon == null))
            {
                // The station's own store from launch or a later load, so no stock check.
                var name = entry.HeldName(s.Mount); var w = name == null ? null : WeaponCatalog.Find(name); if (w == null) continue;
                s.State = entry.HeldState(s.Mount); reload.Add(new KeyValuePair<Slot, WeaponInfo>(s, w));
            }
            if (reload.Count > 0) Apply(reload, true, true);
            Say(reload.Count > 0 ? "RELOADING " + reload.Count + (reload.Count == 1 ? " STORE" : " STORES") : "REFUELING");
            Addon.Instance?.StartCoroutine(RefuelAfter(v, reload.Count));
        }

        System.Collections.IEnumerator RefuelAfter(Vessel v, int stores)
        {
            yield return null;
            while (Rearm.Busy > 0) yield return null;
            yield return new WaitForSeconds(0.6f);
            if (v == null || v != FlightGlobals.ActiveVessel || entry == null) yield break;
            int topped = Rearm.Refuel(v, entry); Rearm.Recount(v); Lmp.SendCraft(v); Refresh();
            int lost = Lost.Count;
            Say("REARMED: " + stores + (stores == 1 ? " STORE" : " STORES") + ", " + topped + " TOPPED UP" + (lost > 0 ? ", " + Plural(lost, "STATION") + " LOST" : ""));
        }

        public void LoadPreset(Preset pr)
        {
            if (!Editable || Blocked()) return;
            var changes = new List<KeyValuePair<Slot, WeaponInfo>>(); var used = new HashSet<Slot>(); int missing = 0, nowhere = 0; barred = locked = 0;
            // Exact keys first, so moved-part matching never steals a station that still matches exactly.
            var pending = new List<SlotRecord>();
            foreach (var r in pr.Slots)
            {
                var s = slots.FirstOrDefault(x => x.Key == r.Key && !used.Contains(x));
                if (s == null) { pending.Add(r); continue; }
                used.Add(s); Want(s, r, changes, ref missing);
            }
            foreach (var r in pending)
            {
                var s = Closest(r, used);
                if (s == null) { if (r.Weapon.Length > 0) nowhere++; continue; }
                used.Add(s); Want(s, r, changes, ref missing);
            }
            Apply(changes);
            // Stores for stations lost in flight are left off and said so.
            bool lostAny = Lost.Count > 0; if (!lostAny) { missing += nowhere; nowhere = 0; }
            string notes = Notes(missing, "NOT FOUND") + Notes(nowhere, "ON LOST STATIONS") + Notes(barred, "NOT ALLOWED") + Notes(locked, "NOT RESEARCHED");
            Say("LOADED " + Cut(pr.Name, Mathf.Clamp(52 - notes.Length, 5, 40)) + notes);
        }

        int barred, locked;
        void Want(Slot s, SlotRecord r, List<KeyValuePair<Slot, WeaponInfo>> changes, ref int missing)
        {
            var w = r.Weapon.Length > 0 ? WeaponCatalog.Find(r.Weapon) : null;
            if (r.Weapon.Length > 0 && w == null) { missing++; return; }
            if (w != null && (s.Info == null || s.Info.Name != w.Name) && !WeaponCatalog.Unlocked(w)) { locked++; return; }
            // A store the hardpoint no longer takes is left off.
            string want = r.Weapon;
            if (w != null && !s.Takes(w)) { barred++; w = null; want = ""; }
            // A station the loadout leaves empty is not refilled by REARM.
            if (w == null) entry.SetHeld(s.Mount, null, null);
            string have = s.Weapon != null ? s.Info.Name : "";
            // A saved adjustment that differs from the store's current one also moves it.
            bool moved = w != null && r.Trim != null && s.Rail < 0 && !r.Trim.Same(TrimFor(s, w));
            if (w != null && r.Trim != null) SetTrim(s, w.Name, r.Trim);
            if (w != null) s.State = have == want ? CustomStores.KeepFuel(s.Weapon, r.State) : r.State;
            if (have != want || moved || w != null && !CustomStores.SameResources(s.Weapon, r.State)) changes.Add(new KeyValuePair<Slot, WeaponInfo>(s, w));
        }

        // A station whose part was replaced or whose ID changed: same kind of mount at about the same place on the craft.
        Slot Closest(SlotRecord r, HashSet<Slot> used)
        {
            Slot best = null; float bestScore = float.MaxValue;
            foreach (var s in slots)
            {
                if (!s.Alive || used.Contains(s) || (s.Type == SlotType.Node) != (r.Node.Length > 0)) continue;
                float d = (root.transform.InverseTransformPoint(s.WorldPos) - r.CraftPos).magnitude;
                bool same = s.Host.partInfo.name == r.Host && (r.Node.Length == 0 || s.NodeId == r.Node);
                float limit = same ? 0.6f : 0.25f;
                if (d > limit) continue;
                float score = d - (same ? 1f : 0f);
                if (score < bestScore) { best = s; bestScore = score; }
            }
            return best;
        }

        Slot MirrorOf(Slot s)
        {
            var p = Reflect(s.WorldPos);
            // One on the centreline is its own mirror, and a pair must agree with each other.
            float bestD = Mathf.Min(0.12f, (s.WorldPos - p).magnitude); Slot best = null;
            foreach (var o in setup ? all : slots)
            {
                if (o == s) continue;
                float d = (o.WorldPos - p).magnitude;
                if (d < bestD) { best = o; bestD = d; }
            }
            if (best == null) return null;
            var back = Reflect(best.WorldPos); float own = (s.WorldPos - back).magnitude;
            return (setup ? all : slots).Any(o => o != s && o != best && (o.WorldPos - back).magnitude < own - 1e-4f) ? null : best;
        }

        // The stations a change is repeated on: the one across the craft, or the rest of the ring.
        readonly Dictionary<Slot, List<Slot>> rings = new Dictionary<Slot, List<Slot>>(); bool ringsSetup;
        public List<Slot> Partners(Slot s)
        {
            if (!Radial) { var m = MirrorOf(s); return m != null ? new List<Slot> { m } : new List<Slot>(); }
            if (ringsSetup != setup) { rings.Clear(); ringsSetup = setup; }
            List<Slot> r; if (!rings.TryGetValue(s, out r)) rings[s] = r = LinkedRing(s) ?? MeasuredRing(s);
            return r;
        }

        // KSP's own record of parts placed together, which also covers rings around side boosters.
        List<Slot> LinkedRing(Slot s)
        {
            var hosts = s.Host.symmetryCounterparts; if (hosts == null || hosts.Count == 0) return null;
            var found = new List<Slot>();
            foreach (var h in hosts.Where(x => x != null && x != s.Host))
            {
                var o = (setup ? all : slots).Where(x => x.Host == h && x.Type == s.Type && x.Rail == s.Rail && (s.Point == null ? x.NodeId == s.NodeId : x.Point != null && (x.Point.Pos - s.Point.Pos).magnitude < 0.1f))
                    .OrderBy(x => s.Point == null ? 0f : (x.Point.Pos - s.Point.Pos).sqrMagnitude).FirstOrDefault();
                if (o != null) found.Add(o);
            }
            return found.Count > 0 ? found : null;
        }

        // Stations placed one by one: the largest even ring through this one, around any part it hangs from.
        List<Slot> MeasuredRing(Slot s)
        {
            var best = new List<Slot>(); var axes = new List<Vector3>(); var list = (setup ? all : slots).Where(x => x != s && x.Type == s.Type).ToList();
            for (var p = s.Host; p != null; p = p.parent)
            {
                var o = p.transform.position;
                if (axes.Any(a => Vector3.ProjectOnPlane(a - o, nose).magnitude < 0.05f)) continue;
                axes.Add(o);
                if (Vector3.ProjectOnPlane(s.WorldPos - o, nose).magnitude < 0.15f) continue;
                foreach (int n in RingSizes.Reverse())
                {
                    if (n - 1 <= best.Count) break;
                    var ring = new List<Slot>();
                    for (int k = 1; k < n; k++)
                    {
                        var q = Quaternion.AngleAxis(360f * k / n, nose); Vector3 at = o + q * (s.WorldPos - o), face = q * s.WorldOut;
                        var m = list.Where(x => !ring.Contains(x) && (x.WorldPos - at).magnitude < 0.12f && Vector3.Dot(x.WorldOut, face) > 0.9f).OrderBy(x => (x.WorldPos - at).sqrMagnitude).FirstOrDefault();
                        if (m == null) break;
                        ring.Add(m);
                    }
                    if (ring.Count == n - 1) best = ring;
                }
            }
            return best;
        }

        // The station itself and, with symmetry on, its partners that pass the test.
        List<Slot> WithPartners(Slot s, Func<Slot, bool> ok)
        {
            var t = new List<Slot> { s }; if (sym) t.AddRange(Partners(s).Where(ok)); return t;
        }

        HashSet<Slot> twins = new HashSet<Slot>();
        public HashSet<Slot> Twins()
        {
            var picked = Picked; var t = new HashSet<Slot>();
            if (sym && !setup) foreach (var m in Mirrors(picked)) t.Add(m);
            return t;
        }

        Vector3 Reflect(Vector3 p) => p - 2 * Vector3.Dot(p - root.transform.position, mirrorNormal) * mirrorNormal;
        Vector3 ReflectDir(Vector3 d) => d - 2 * Vector3.Dot(d, mirrorNormal) * mirrorNormal;

        void RemovePoint(Slot s)
        {
            var targets = WithPartners(s, m => m.Manual && m.Weapon == null);
            foreach (var t in targets) entry.Points.Remove(t.Point);
            foreach (var t in targets) { entry.Types.Remove(t.Mount); entry.Only.Remove(t.Mount); entry.Numbers.Remove(t.Mount); entry.ForgetMount(t.Mount); }
            entry.Save(); selected = null; page = Page.Stations; Refresh(); Say(targets.Count > 1 ? "POINTS REMOVED x" + targets.Count : "POINT REMOVED");
        }

        static string OnlyName(Slot s) => s.Only == null ? "ANY" : s.Only.Count + (s.Only.Count == 1 ? " PART" : " PARTS");

        // The picked hardpoint: its number, and the parts it may carry. With none ticked it takes any store.
        string onlyFind = ""; bool onlyTicked;
        void DrawMountPanel()
        {
            var s = mountSel; var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12);
            Label(new Rect(inner.x, inner.y, inner.width, 18), "STA " + s.Number + "  " + Short(s.Host.partInfo.title.ToUpperInvariant(), (int)(inner.width / CharW) - 18) + (s.Type == SlotType.Node ? "  " + s.NodeId.ToUpperInvariant() : "  SURFACE"), textAmber);
            float y = inner.y + 24;
            Label(new Rect(inner.x, y, 64, 20), "NUMBER", textDim);
            if (Btn(new Rect(inner.x + 66, y, 24, 20), "-", "Lower station number")) SetNumber(s, Mathf.Max(1, s.Number - 1));
            if (Btn(new Rect(inner.x + 94, y, 24, 20), "+", "Higher station number")) SetNumber(s, s.Number + 1);
            if (s.Manual && s.Weapon == null && Btn(new Rect(inner.xMax - 104, y, 104, 20), "Remove point", "Delete this point you added")) { RemovePoint(s); mountSel = null; return; }
            y += 30;
            int n = s.Only == null ? 0 : s.Only.Count;
            Label(new Rect(inner.x, y, inner.width - 100, 18), n == 0 ? "TAKES ANY STORE" : "TAKES ONLY THE " + n + " TICKED", n == 0 ? text : textAmber);
            if (n > 0 && Btn(new Rect(inner.xMax - 92, y, 92, 20), "Allow any", "Untick every part, so this hardpoint takes any store")) SetOnly(s, null);
            y += 22;
            var partners = WithPartners(s, m => true).Where(m => m != s).ToList();
            Label(new Rect(inner.x, y, inner.width, 36), "TICK THE PARTS THIS HARDPOINT MAY CARRY; WITH NONE TICKED IT TAKES ANY." + (partners.Count > 0 ? " STA " + Numbers(partners) + (partners.Count == 1 ? " FOLLOWS." : " FOLLOW.") : ""), textWrap);
            y += 40;
            // Two views: this hardpoint's own list, or the whole catalogue to tick more from.
            float half = (inner.width - 4) / 2;
            if (Btn(new Rect(inner.x, y, half, 22), "This hardpoint (" + (n == 0 ? "any" : n.ToString()) + ")", "Show only the parts this hardpoint takes", onlyTicked)) { onlyTicked = true; ResetScroll(); }
            if (Btn(new Rect(inner.x + half + 4, y, half, 22), "All parts (" + WeaponCatalog.All.Count + ")", "Show every store, to tick more", !onlyTicked)) { onlyTicked = false; ResetScroll(); }
            y += 28;
            Label(new Rect(inner.x, y, 52, 18), "Search", textDim);
            var fr = new Rect(inner.x + 52, y, inner.width - 52, 18);
            GUI.SetNextControlName("bdalOnlyFind");
            onlyFind = TextField(fr, onlyFind, field);
            if (onlyFind.Length == 0 && GUI.GetNameOfFocusedControl() != "bdalOnlyFind") Label(new Rect(fr.x + 4, fr.y, fr.width - 4, 18), "type a part name", textDim);
            y += 24;
            if (onlyTicked && n == 0) { Label(new Rect(inner.x, y + 4, inner.width, 40), "NO PARTS TICKED, SO IT TAKES ANY STORE. TICK PARTS UNDER ALL PARTS TO LIMIT IT.", textWrap); return; }
            var list = WeaponCatalog.All.Where(x => x.Matches(onlyFind) && (!onlyTicked || s.Only.Contains(x.Name))).ToList();
            var area = new Rect(inner.x, y, inner.width, inner.yMax - y);
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, list.Count * RowStep), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            int chars = Mathf.Max(12, (int)((area.width - 14 - 18 - 72) / CharW));
            for (int i = 0; i < list.Count; i++)
            {
                var x = list[i]; bool ticked = n > 0 && s.Only.Contains(x.Name);
                TickBox(new Rect(2, i * RowStep + 4, 12, 12), ticked, n == 0);
                if (Row(i, area.width - 14, Short(x.Title, chars), (x.Mass * 1000).ToString("0") + " kg", false, false, 18)) ToggleOnly(s, x.Name);
            }
            GUI.EndScrollView();
        }

        // A tick box: amber when ticked, a dim fill when included anyway.
        void TickBox(Rect tb, bool ticked, bool implied)
        {
            var o = GUI.color;
            GUI.color = ticked ? Amber : Dim; GUI.DrawTexture(tb, Texture2D.whiteTexture);
            GUI.color = Color.black; GUI.DrawTexture(new Rect(tb.x + 1, tb.y + 1, tb.width - 2, tb.height - 2), Texture2D.whiteTexture);
            if (ticked || implied) { GUI.color = ticked ? Amber : Dim; GUI.DrawTexture(new Rect(tb.x + 3, tb.y + 3, tb.width - 6, tb.height - 6), Texture2D.whiteTexture); }
            GUI.color = o;
        }

        // Switches a node on or off as a hardpoint (and its mirror when symmetry is on). A loaded station must be emptied first.
        public bool SetMount(Slot s, bool on)
        {
            if (!setup || s == null) return false;
            var targets = WithPartners(s, m => m.On == s.On);
            if (!on && targets.Any(t => t.Weapon != null)) { Say("EMPTY THE STATION FIRST"); return false; }
            if (!on && s.Manual) { RemovePoint(s); return true; }
            foreach (var t in targets.Where(t => !t.Manual))
            {
                if (on) { entry.Disabled.Remove(t.Mount); if (!t.Auto) entry.Added.Add(t.Mount); }
                else { entry.Added.Remove(t.Mount); if (t.Auto) entry.Disabled.Add(t.Mount); entry.Numbers.Remove(t.Mount); }
            }
            mountSel = on ? s : null;
            entry.Save(); Refresh(); Say((on ? "HARDPOINT ON" : "HARDPOINT OFF") + (targets.Count > 1 ? " x" + targets.Count : ""));
            return true;
        }

        // Sets the parts a hardpoint may carry (null or none: any store), and its partners' when symmetry is on.
        public void SetOnly(Slot s, IEnumerable<string> names)
        {
            var set = names == null ? new HashSet<string>() : new HashSet<string>(names);
            foreach (var t in WithPartners(s, m => true)) { if (set.Count == 0) entry.Only.Remove(t.Mount); else entry.Only[t.Mount] = new HashSet<string>(set); }
            entry.Save(); Refresh();
        }

        public void ToggleOnly(Slot s, string name)
        {
            var set = s.Only == null ? new HashSet<string>() : new HashSet<string>(s.Only);
            if (!set.Remove(name)) set.Add(name);
            SetOnly(s, set);
        }

        // Gives the station this number; the station holding it takes this one's old number.
        public void SetNumber(Slot s, int n)
        {
            Freeze();
            var other = slots.FirstOrDefault(x => x != s && x.On && x.Number == n);
            if (other != null) entry.Numbers[other.Mount] = s.Number;
            entry.Numbers[s.Mount] = n;
            entry.Save(); Refresh();
        }

        // Every station keeps the number it shows, so renumbering one moves no other.
        void Freeze() { foreach (var x in slots.Where(x => x.On)) entry.Numbers[x.Mount] = x.Number; }

        // Numbering by clicking: each station clicked takes the next number, and stations not clicked follow on.
        bool numbering; int nextNumber = 1; readonly HashSet<string> numbered = new HashSet<string>();
        public bool Numbering => numbering;
        public int NextNumber => nextNumber;
        public void BeginNumbering() { Setup = true; numbering = true; nextNumber = 1; numbered.Clear(); Say("CLICK THE STATIONS IN ORDER: NEXT IS STA 1"); }
        public void EndNumbering() { numbering = false; numbered.Clear(); Say(""); }
        public void RestartNumbering() { nextNumber = 1; numbered.Clear(); Say("NEXT IS STA 1"); }
        public void AutoNumbers() { entry.Numbers.Clear(); entry.Save(); Refresh(); RestartNumbering(); Say("NUMBERED LEFT TO RIGHT AGAIN"); }
        public void NumberNext(Slot s)
        {
            if (s == null || !s.On || numbered.Contains(s.Mount)) return;
            int n = nextNumber++; numbered.Add(s.Mount);
            if (s.Number != n) SetNumber(s, n);
            Say("STA " + n + " SET: NEXT IS STA " + nextNumber);
        }

        void DrawNumbering()
        {
            var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12);
            Label(new Rect(inner.x, inner.y, inner.width, 18), "NUMBER STATIONS", textAmber);
            Label(new Rect(inner.x, inner.y + 22, inner.width, 72), "CLICK THE STATIONS IN THE ORDER YOU WANT. A FOLDED RACK TAKES ITS POINTS LEFT TO RIGHT. STATIONS YOU DON'T CLICK FOLLOW ON. FLIGHT USES THE SAME NUMBERS.", textWrap);
            float y = inner.y + 98;
            Label(new Rect(inner.x, y, inner.width, 18), "NEXT: STA " + nextNumber, text);
            y += 24;
            if (Btn(new Rect(inner.x, y, 70, 22), "Done", "Stop numbering (Esc)")) { EndNumbering(); return; }
            if (Btn(new Rect(inner.x + 76, y, 96, 22), "Start again", "Next click is STA 1 again")) RestartNumbering();
            if (Btn(new Rect(inner.x + 178, y, 110, 22), "Auto numbers", "Number every station left to right again")) AutoNumbers();
            y += 32;
            foreach (var s in slots.Where(x => x.On).OrderBy(x => x.Number))
            {
                if (y > inner.yMax - 16) break;
                Label(new Rect(inner.x, y, inner.width, 16), Short("STA " + s.Number + "  " + s.Host.partInfo.title.ToUpperInvariant() + (s.Weapon != null ? "  · " + s.Info.Title.ToUpperInvariant() : ""), (int)(inner.width / CharW)), numbered.Contains(s.Mount) ? textAmber : textDim);
                y += 16;
            }
        }

        // Back to what detection finds: hand-made on/off, types and numbers are dropped; manual points stay.
        public void ResetSetup()
        {
            entry.Added.Clear(); entry.Disabled.Clear(); entry.Types.Clear(); entry.Only.Clear(); entry.Numbers.Clear();
            mountSel = null; entry.Save(); Refresh(); Say("SETUP RESET");
        }

        // Picks the first craft part a ray meets. KSP makes many part colliders triggers in the editor, so triggers count.
        public void PickRay(Ray ray)
        {
            foreach (var h in Physics.RaycastAll(ray, 3000f, 1, QueryTriggerInteraction.Collide).OrderBy(x => x.distance))
            {
                var p = h.collider.GetComponentInParent<Part>(); if (p == null || parts == null || !parts.Contains(p) || CraftView.IsDecal(p)) continue; // decals are not drawn, so a click goes to the skin below
                PickAt(p, h.point, h.normal); return;
            }
            PickAt(null, Vector3.zero, Vector3.zero);
        }

        // A click on the craft while a part, point or store is being picked.
        public void PickAt(Part p, Vector3 worldPos, Vector3 worldNormal) 
        {
            if (p == null || parts == null || !parts.Contains(p)) { Say("CLICK A PART OF THE CRAFT"); return; }
            if (PickingStore) { PickStore(p); return; }
            if (PickingFocus)
            {
                while (WeaponCatalog.IsStorePart(p) && p.parent != null) p = p.parent;
                PickMode = PickingFocus = false; Focus(p); Say(""); return;
            }
            if (WeaponCatalog.IsStorePart(p)) { Say("A STORE CAN'T HOLD A HARDPOINT"); return; }
            if (p != CloseUp) { Focus(p); Say(""); return; }
            PickMode = false; AddPoint(p, worldPos, worldNormal);
        }

        // --- Add point: the first click brings one part up close, seen from below; the second puts the point on its drawn surface. ---
        const string SpotHint = "CLICK THE EXACT SPOT ON THE PART";
        public bool PickingFocus;
        public bool Aiming => PickMode && !PickingStore && !PickingFocus && CloseUp != null;
        // Set by the test harness in place of the mouse.
        public Vector2? AimShow;

        void Focus(Part p)
        {
            var was = keepTurn ?? new Vector2(yaw, pitch);
            SetCloseUp(p); mountSel = null; keepTurn = was;
            if (!Upright) { Turn(35f, -35f); return; }
            // From outside the hull, a little to one side.
            var outward = Vector3.ProjectOnPlane(p.transform.position - root.transform.position, nose);
            Turn((outward.magnitude > 0.2f ? Vector3.SignedAngle(dorsal, outward, nose) : 0f) + 35f, 15f);
        }

        bool SurfaceAt(Vector2 uv, out Vector3 pos, out Vector3 normal)
        {
            var ray = view.RayAt(uv);
            if (view.Surface(ray, out pos, out normal)) return true;
            // Meshes KSP keeps unreadable have only their colliders to go by.
            foreach (var h in Physics.RaycastAll(ray, 3000f, 1, QueryTriggerInteraction.Collide).OrderBy(x => x.distance))
                if (h.collider.GetComponentInParent<Part>() == CloseUp) { pos = h.point; normal = h.normal; return true; }
            return false;
        }

        public void AimAt(Vector2 uv)
        {
            Vector3 p, n;
            if (SurfaceAt(uv, out p, out n)) PickAt(CloseUp, p, n); else Say("THAT MISSED THE PART. " + SpotHint);
        }

        // --- Custom stores: a part the player built on a station, with everything under it, saved for any craft (CustomStores). ---
        public bool PickingStore;
        Part storeRoot;

        string StoreProblem(Part p)
        {
            if (p == null || parts == null || !parts.Contains(p)) return "CLICK A PART OF THE CRAFT";
            if (p.parent == null) return "PICK A PART HANGING FROM THE CRAFT, NOT ITS ROOT";
            if (p.children.Count == 0 && WeaponCatalog.Find(p.partInfo.name) != null) return "THAT WEAPON IS ALREADY LISTED";
            if (CustomStores.Subtree(p).Count > 40) return "TOO MANY PARTS FOR ONE STORE";
            return null;
        }

        public void PickStore(Part p)
        {
            PickMode = PickingStore = false;
            var why = StoreProblem(p); if (why != null) { Say(why); return; }
            storeRoot = p; selected = null; group.Clear();
            page = Page.SaveName; saveName = p.partInfo.title; focusName = true;
            Say(CustomStores.Subtree(p).Count + " PARTS PICKED");
        }

        // Saves the picked parts as a store, then lets the station hold them like any other store.
        public void SaveStore(string name)
        {
            var p = storeRoot; storeRoot = null; page = Page.Stations;
            name = Library.Clean(name);
            var why = name.Length == 0 ? "NAME THE STORE" : StoreProblem(p); if (why != null) { Say(why); return; }
            // Its station: the node it hangs from, else the nearest free station on its parent within a metre, else a new point where it touches.
            var host = p.parent; Slot st;
            var down = host.attachNodes.FirstOrDefault(n => n.attachedPart == p);
            if (p.attachMode == AttachModes.STACK && down != null)
            {
                string mount = Library.Print(host, root.transform) + ":" + down.id;
                entry.Added.Add(mount); entry.Disabled.Remove(mount);
                st = new Slot { Host = host, Type = SlotType.Node, NodeId = down.id, Mount = mount };
            }
            else
            {
                var at = p.srfAttachNode != null ? p.transform.TransformPoint(p.srfAttachNode.position) : p.transform.position;
                st = slots.Where(s => s.Host == host && s.Rail < 0 && (s.Weapon == null || s.Weapon == p) && (s.WorldPos - at).magnitude < 1f).OrderBy(s => (s.WorldPos - at).sqrMagnitude).FirstOrDefault();
                if (st == null)
                {
                    Add(host, at, p.srfAttachNode != null ? -p.transform.TransformDirection(Fit.MountDir(p.partInfo, p.srfAttachNode)) : -p.transform.up);
                    st = new Slot { Host = host, Type = SlotType.Surface, Point = entry.Points[entry.Points.Count - 1] };
                }
            }
            var cs = CustomStores.Save(name, p, st, craftRot, nose, SideOf(st.WorldPos));
            string key = st.Key;
            entry.Save(); Refresh();
            var slot = slots.FirstOrDefault(s => s.Key == key);
            if (slot == null) { Say("STORE SAVED, NO STATION FOUND FOR IT"); return; }
            if (slot.Weapon == p) { entry.SetHeld(slot.Mount, p, cs.Info.Name); entry.Save(); Refresh(); }
            else
            {
                // Built off the station's spot: the station takes a fresh copy, placed exactly where the built one was.
                EditorOps.Remove(p); slot.Weapon = null; slot.Info = null;
                Apply(new[] { new KeyValuePair<Slot, WeaponInfo>(slot, cs.Info) }, false);
            }
            Say("STORE SAVED: " + name.ToUpperInvariant());
        }

        // With symmetry on, the matching spots get a point too.
        public void AddPoint(Part host, Vector3 worldPos, Vector3 worldNormal)
        {
            if (host == null || WeaponCatalog.IsStorePart(host)) return;
            Add(host, worldPos, worldNormal);
            int added = 1;
            if (sym && Radial) added += AddRing(host, worldPos, worldNormal);
            else if (sym)
            {
                var mp = Reflect(worldPos); var mn = ReflectDir(worldNormal);
                if ((mp - worldPos).magnitude > 0.1f)
                {
                    // The same part across the craft takes the exact mirrored spot.
                    var far = Reflect(host.transform.position);
                    var twin = parts.FirstOrDefault(p => p != host && p.partInfo == host.partInfo && (p.transform.position - far).magnitude < 0.15f);
                    if (twin != null) { Add(twin, mp, mn); added++; }
                    else if (AddNear(mp, mn)) added++;
                }
            }
            entry.Save(); Refresh(); Say(added > 1 ? "POINTS ADDED x" + added : "POINT ADDED");
        }

        // Parts placed together take the same spot on each copy; a single part gets the chosen number of points around itself.
        int AddRing(Part host, Vector3 wp, Vector3 wn)
        {
            int added = 0; var t = host.transform; Vector3 pos = t.InverseTransformPoint(wp), normal = t.InverseTransformDirection(wn);
            if (host.symmetryCounterparts.Count > 0 && host.symMethod == SymmetryMethod.Radial)
            {
                foreach (var c in host.symmetryCounterparts.Where(x => x != null && x != host)) { Add(c, c.transform.TransformPoint(pos), c.transform.TransformDirection(normal)); added++; }
                return added;
            }
            if (Vector3.ProjectOnPlane(wp - t.position, nose).magnitude < 0.1f) return 0;
            for (int k = 1; k < Ring; k++)
            {
                var q = Quaternion.AngleAxis(360f * k / Ring, nose);
                if (AddNear(t.position + q * (wp - t.position), q * wn)) added++;
            }
            return added;
        }

        // Puts a point on whatever surface is at the spot, stores left out; false when nothing is there.
        bool AddNear(Vector3 mp, Vector3 mn)
        {
            foreach (var hit in Physics.RaycastAll(mp + mn * 0.3f, -mn, 0.6f, 1, QueryTriggerInteraction.Collide).OrderBy(x => (x.point - mp).magnitude))
            {
                var h = hit.collider.GetComponentInParent<Part>(); if (h == null || !parts.Contains(h) || WeaponCatalog.IsStorePart(h) || CraftView.IsDecal(h)) continue;
                bool exact = (hit.point - mp).magnitude < 0.1f;
                Add(h, exact ? mp : hit.point, exact ? mn : hit.normal); return true;
            }
            return false;
        }

        void Add(Part host, Vector3 wp, Vector3 wn)
        {
            var mp = new ManualPoint { Host = host.persistentId, Pos = host.transform.InverseTransformPoint(wp), Normal = host.transform.InverseTransformDirection(wn).normalized };
            Scanner.Anchor(mp, host, root.transform); entry.Points.Add(mp);
        }

        static string Short(string s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s : s.Substring(0, n - 1) + "~";

        // --- look ---

        GUIStyle helpKey, textCentered, textMid, textMidDim, textMidAmber, textAmber, textAmberRight, textRightDim, textWrap, question, textBold, textTag, housing, osbBlank, rocker, legend, legendRight, engrave;
        Texture2D body, glassFx, glassShape, arrowUp, arrowDown; GUIStyle[] osbWorn; GUIStyle slot, lever, bitStyle, rockerMark;

        void Style()
        {
            styled = true;
            Font mono = null; try { mono = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 12); } catch { }
            black = Solid(Color.black); panel = Solid(new Color(0, 0.06f, 0.02f, 0.92f));
            ring = Circle(false); dot = Circle(true);
            bezel = new GUIStyle { normal = { background = Bezel() }, border = new RectOffset(12, 12, 12, 12) };
            keyStyle = new GUIStyle(GUI.skin.button) { font = mono, fontSize = 12, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, border = new RectOffset(3, 3, 3, 3) };
            keyStyle.normal.background = Cap(new Color(0.2f, 0.21f, 0.22f)); keyStyle.hover.background = Cap(new Color(0.27f, 0.29f, 0.3f)); keyStyle.active.background = Cap(new Color(0.12f, 0.12f, 0.12f), true);
            keyStyle.normal.textColor = keyStyle.hover.textColor = keyStyle.active.textColor = new Color(0.93f, 0.97f, 0.93f);
            keyOn = new GUIStyle(keyStyle);
            keyOn.normal.background = Cap(new Color(0.27f, 0.22f, 0.08f)); keyOn.hover.background = Cap(new Color(0.34f, 0.28f, 0.1f));
            keyOn.normal.textColor = keyOn.hover.textColor = keyOn.active.textColor = Amber;
            text = Text(mono, Green, TextAnchor.MiddleLeft);
            textBold = new GUIStyle(text) { fontStyle = FontStyle.Bold, fontSize = 14 };
            textTag = new GUIStyle(text) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = Color.black } };
            // Flight MFD: one picture for the housing, light grey keys, white engraving, legends drawn on the glass.
            housing = new GUIStyle();
            body = BodyTex(); glassFx = GlassFx(false); glassShape = GlassFx(true); arrowUp = Arrow(true); arrowDown = Arrow(false);
            osbWorn = new[] { KeyStyle(1, true), KeyStyle(2, true), KeyStyle(3, true) };
            osbBlank = KeyStyle(0, false);
            rocker = KeyStyle(4, false, 20, 46);
            rockerMark = new GUIStyle(text) { fontSize = 15, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.2f, 0.2f, 0.2f) } };
            slot = new GUIStyle { normal = { background = KeyTex(0.05f, true, 0, 20, 34) } };
            lever = KeyStyle(0, false, 16, 15);
            bitStyle = new GUIStyle { normal = { background = RoundKey(0.7f) }, hover = { background = RoundKey(0.8f) }, active = { background = RoundKey(0.55f) } };
            engrave = new GUIStyle(text) { fontSize = 11, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter, normal = { textColor = new Color(0.9f, 0.91f, 0.92f, 0.92f) } };
            legend = new GUIStyle(text) { fontSize = 12, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow };
            legendRight = new GUIStyle(legend) { alignment = TextAnchor.MiddleRight };
            textRight = Text(mono, Green, TextAnchor.MiddleRight);
            textDim = Text(mono, Dim, TextAnchor.MiddleLeft);
            textRightDim = Text(mono, Dim, TextAnchor.MiddleRight);
            textCentered = Text(mono, Green, TextAnchor.UpperCenter);
            helpKey = new GUIStyle(text) { fontStyle = FontStyle.Bold };
            textMid = Text(mono, Green, TextAnchor.MiddleCenter); textMidDim = Text(mono, Dim, TextAnchor.MiddleCenter); textMidAmber = Text(mono, Amber, TextAnchor.MiddleCenter);
            textWrap = Text(mono, Dim, TextAnchor.UpperLeft); textWrap.wordWrap = true;
            textAmber = Text(mono, Amber, TextAnchor.MiddleLeft);
            question = new GUIStyle(textAmber) { wordWrap = true };
            textAmberRight = Text(mono, Amber, TextAnchor.MiddleRight);
            tipStyle = new GUIStyle(text) { wordWrap = true, padding = new RectOffset(7, 7, 4, 4), normal = { textColor = new Color(0.85f, 0.88f, 0.85f) } };
            dropStyle = new GUIStyle(keyStyle) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(9, 18, 0, 0) };
            dropOn = new GUIStyle(keyOn) { alignment = TextAnchor.MiddleLeft, padding = new RectOffset(9, 18, 0, 0) };
            field = new GUIStyle(GUI.skin.textField) { font = mono, fontSize = 13 };
            field.normal.background = field.focused.background = field.hover.background = Solid(new Color(0, 0.15f, 0.04f));
            field.normal.textColor = field.focused.textColor = field.hover.textColor = Green;
        }

        static GUIStyle Text(Font f, Color c, TextAnchor a) => new GUIStyle { font = f, fontSize = 13, alignment = a, clipping = TextClipping.Clip, normal = { textColor = c } };

        static Texture2D Solid(Color c) { var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave }; t.SetPixel(0, 0, c); t.Apply(); return t; }

        static Texture2D Circle(bool filled)
        {
            const int n = 32; var t = new Texture2D(n, n, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    float d = new Vector2(x - n / 2f + 0.5f, y - n / 2f + 0.5f).magnitude, r = n / 2f - 1;
                    float a = filled ? Mathf.Clamp01(r - d + 0.5f) : Mathf.Clamp01(1.6f - Mathf.Abs(d - (r - 2)));
                    t.SetPixel(x, y, new Color(1, 1, 1, a));
                }
            t.Apply(); return t;
        }

        // A raised key cap: light top and left edge, dark bottom and right edge; pressed swaps them.
        static Texture2D Cap(Color body, bool pressed = false)
        {
            const int n = 8; var t = new Texture2D(n, n) { hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Point };
            Color hi = Color.Lerp(body, Color.white, 0.25f), lo = Color.Lerp(body, Color.black, 0.6f);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    int e = Mathf.Min(Mathf.Min(x, y), Mathf.Min(n - 1 - x, n - 1 - y));
                    t.SetPixel(x, y, e == 0 ? new Color(0.04f, 0.04f, 0.04f) : e == 1 ? ((x == 1 || y == n - 2) != pressed ? hi : lo) : body);
                }
            t.Apply(); return t;
        }

        static GUIStyle KeyStyle(int seed, bool live, int w = 32, int h = 32)
        {
            var st = new GUIStyle(); st.normal.background = KeyTex(0.78f, false, seed, w, h);
            if (live) { st.hover.background = KeyTex(0.86f, false, seed, w, h); st.active.background = KeyTex(0.64f, true, seed, w, h); }
            return st;
        }

        // A light grey key cap with rounded corners and a dark edge. Seed 0 is an unused, clean cap; the others carry a little finger grime and a nick.
        static Texture2D KeyTex(float tone, bool pressed, int seed, int w, int h)
        {
            var t = new Texture2D(w, h, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h]; var box = new Rect(0, 0, w, h); float rad = Mathf.Min(5f, Mathf.Min(w, h) / 3f);
            for (int gy = 0; gy < h; gy++) for (int x = 0; x < w; x++)
                {
                    float d = RoundDist(box, rad, x + 0.5f, gy + 0.5f); if (d <= 0) continue;
                    float v;
                    if (d < 1.4f) v = 0.05f;
                    else if (d < 3.2f) v = (x + gy < (w + h) / 2f) != pressed ? tone + 0.1f : tone * 0.6f;
                    else
                    {
                        v = tone + 0.04f * (0.5f - gy / (float)h);
                        if (seed > 0)
                        {
                            float dx = (x - w / 2f) / (w * 0.36f), dy = (gy - h * 0.62f) / (h * 0.3f);
                            v -= 0.05f * Mathf.Clamp01(1 - dx * dx - dy * dy) * Mathf.Clamp01(Noise(x * 0.3f + seed * 17, gy * 0.3f) * 1.6f - 0.3f);
                            if (Hash(x + seed * 31, gy) > 0.985f) v -= 0.1f;
                        }
                    }
                    px[(h - 1 - gy) * w + x] = new Color(v, v, v * 1.02f, Mathf.Clamp01(d));
                }
            if (seed > 0 && w > 20) { int nx = 6 + (int)(Hash(seed, 5) * (w - 14)); px[w + nx] = px[w + nx + 1] = new Color(0.3f, 0.3f, 0.3f, 1); }
            t.SetPixels(px); t.Apply(); return t;
        }

        // A filled triangle for the page keys.
        static Texture2D Arrow(bool up)
        {
            const int w = 14, h = 12; var t = new Texture2D(w, h, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[w * h];
            for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
                {
                    float fy = (y + 0.5f) / h, half = (up ? 1 - fy : fy) * w / 2f;
                    px[y * w + x] = new Color(1, 1, 1, Mathf.Clamp01(half - Mathf.Abs(x + 0.5f - w / 2f) + 0.5f));
                }
            t.SetPixels(px); t.Apply(); return t;
        }

        // A small round push-button lit from the top left.
        static Texture2D RoundKey(float tone)
        {
            const int n = 24; var t = new Texture2D(n, n, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave };
            var px = new Color[n * n];
            for (int gy = 0; gy < n; gy++) for (int x = 0; x < n; x++)
                {
                    float dx = x + 0.5f - n / 2f, dy = gy + 0.5f - n / 2f, d = n / 2f - 0.5f - Mathf.Sqrt(dx * dx + dy * dy); if (d <= 0) continue;
                    float v = d < 1.4f ? 0.05f : tone - 0.008f * (dx + dy);
                    px[(n - 1 - gy) * n + x] = new Color(v, v, v, Mathf.Clamp01(d));
                }
            t.SetPixels(px); t.Apply(); return t;
        }

        static float Hash(int x, int y) { unchecked { int h = x * 374761393 + y * 668265263; h = (h ^ (h >> 13)) * 1274126177; return ((h ^ (h >> 16)) & 0xffff) / 65535f; } }
        static float Noise(float x, float y)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y); float fx = x - ix, fy = y - iy; fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            return Mathf.Lerp(Mathf.Lerp(Hash(ix, iy), Hash(ix + 1, iy), fx), Mathf.Lerp(Hash(ix, iy + 1), Hash(ix + 1, iy + 1), fx), fy);
        }

        static float Outside(Rect r, float x, float y) { float dx = Mathf.Max(r.x - x, 0, x - r.xMax), dy = Mathf.Max(r.y - y, 0, y - r.yMax); return Mathf.Sqrt(dx * dx + dy * dy); }

        // How far a point lies inside a rounded rectangle; negative outside.
        static float RoundDist(Rect r, float rad, float x, float y)
        {
            float dx = Mathf.Max(r.x + rad - x, x - (r.xMax - rad)), dy = Mathf.Max(r.y + rad - y, y - (r.yMax - rad));
            if (dx > 0 && dy > 0) return rad - Mathf.Sqrt(dx * dx + dy * dy);
            return Mathf.Min(Mathf.Min(x - r.x, r.xMax - x), Mathf.Min(y - r.y, r.yMax - y));
        }

        // The housing as one picture: satin black with rounded corners and a raised edge, fine grain, a little wear, and the recess the glass sits in.
        static Texture2D BodyTex()
        {
            var t = new Texture2D(W, H, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[W * H]; var outer = new Rect(0, 0, W, H); var ring = new Rect(Glass.x - 6, Glass.y - 6, Glass.width + 12, Glass.height + 12);
            var keys = new List<KeyValuePair<Rect, float>> { new KeyValuePair<Rect, float>(BrtRocker, 0.8f), new KeyValuePair<Rect, float>(SizeRocker, 0.6f), new KeyValuePair<Rect, float>(PowerSwitch, 0.5f) };
            for (int i = 0; i < 5; i++)
            {
                keys.Add(new KeyValuePair<Rect, float>(SideKey(i, true), 1f)); keys.Add(new KeyValuePair<Rect, float>(SideKey(i, false), 1f));
                keys.Add(new KeyValuePair<Rect, float>(EdgeKey(i, true), 0.3f)); keys.Add(new KeyValuePair<Rect, float>(EdgeKey(i, false), 0.6f));
            }
            var rnd = new System.Random(7);
            for (int gy = 0; gy < H; gy++) for (int x = 0; x < W; x++)
                {
                    float fx = x + 0.5f, fy = gy + 0.5f, d = RoundDist(outer, 20, fx, fy); if (d <= 0) continue;
                    float v, r = RoundDist(ring, 16, fx, fy);
                    if (r > 0)
                    {
                        // Recess: a lip catching light on the lower right, a dark wall, then the glass.
                        float g = RoundDist(Glass, 12, fx, fy);
                        v = g > 0 ? 0f : r < 1.3f ? (fx / W + fy / H > 1 ? 0.24f : 0.01f) : 0.03f;
                    }
                    else
                    {
                        bool lit = fx / W + fy / H < 1;
                        v = d < 1.3f ? 0.015f : d < 3.5f ? (lit ? 0.2f : 0.035f) : 0.09f - 0.03f * fy / H;
                        v += ((float)rnd.NextDouble() - 0.5f) * 0.014f;
                        // Paint rubbed thin along the edge and round the keys in use.
                        float n = 0.65f * Noise(fx / 7f, fy / 7f) + 0.35f * Noise(fx / 2.5f + 40, fy / 2.5f);
                        float worn = Mathf.Clamp01((n + (6 - d) / 12f - 0.9f) * 4f);
                        foreach (var k in keys) { float kd = Outside(k.Key, fx, fy); if (kd < 5) worn = Mathf.Max(worn, Mathf.Clamp01((n * k.Value + (5 - kd) / 8f - 0.85f) * 4f) * 0.7f); }
                        v = Mathf.Lerp(v, 0.3f, worn * 0.45f);
                    }
                    px[(H - 1 - gy) * W + x] = new Color(v, v, v * 1.03f, Mathf.Clamp01(d));
                }
            // A few light scratches in the paint.
            var sr = new System.Random(11);
            for (int k = 0; k < 8; k++)
            {
                float x0 = sr.Next(12, W - 12), y0 = sr.Next(12, H - 12), ang = (float)(sr.NextDouble() * Math.PI), len = 15 + sr.Next(40);
                for (float u = 0; u < len; u += 0.5f)
                {
                    float x = x0 + Mathf.Cos(ang) * u, y = y0 + Mathf.Sin(ang) * u;
                    if (RoundDist(outer, 20, x, y) < 5 || RoundDist(ring, 16, x, y) > -2) continue;
                    int i = (H - 1 - (int)y) * W + (int)x; var c = px[i]; float m = 0.25f * Mathf.Sin(u / len * Mathf.PI);
                    px[i] = new Color(Mathf.Lerp(c.r, 0.32f, m), Mathf.Lerp(c.g, 0.32f, m), Mathf.Lerp(c.b, 0.33f, m), c.a);
                }
            }
            t.SetPixels(px); t.Apply(); return t;
        }

        // Darker edges, a faint reflection and the glass's rounded corners; with shapeOnly, just the shape in white.
        static Texture2D GlassFx(bool shapeOnly)
        {
            int w = (int)Glass.width, h = (int)Glass.height; var t = new Texture2D(w, h, TextureFormat.ARGB32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[w * h]; var box = new Rect(0, 0, w, h);
            for (int gy = 0; gy < h; gy++) for (int x = 0; x < w; x++)
                {
                    float m = Mathf.Clamp01(RoundDist(box, 12, x + 0.5f, gy + 0.5f)); if (m <= 0) continue;
                    int i = (h - 1 - gy) * w + x;
                    if (shapeOnly) { px[i] = new Color(1, 1, 1, m); continue; }
                    float u = x / (w - 1f), v = gy / (h - 1f), du = Mathf.Abs(u - 0.5f) * 2, dv = Mathf.Abs(v - 0.5f) * 2;
                    float dark = 0.28f * Mathf.SmoothStep(0, 1, (Mathf.Sqrt(du * du + dv * dv) / 1.4142f - 0.55f) / 0.45f);
                    float shine = 0.07f * Mathf.Clamp01(1 - (u + v) / 1.15f);
                    float a = shine + dark * (1 - shine);
                    px[i] = a > 0 ? new Color(shine / a, shine / a, shine / a, a * m) : Color.clear;
                }
            t.SetPixels(px); t.Apply(); return t;
        }

        static Texture2D Bezel()
        {
            const int n = 32; var t = new Texture2D(n, n) { hideFlags = HideFlags.HideAndDontSave };
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    int e = Mathf.Min(Mathf.Min(x, y), Mathf.Min(n - 1 - x, n - 1 - y));
                    t.SetPixel(x, y, e == 0 ? new Color(0.05f, 0.05f, 0.05f) : e < 3 ? new Color(0.32f, 0.33f, 0.34f) : new Color(0.13f, 0.135f, 0.14f));
                }
            t.Apply(); return t;
        }
    }
}
