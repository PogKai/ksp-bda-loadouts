using KSP.UI.Screens;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BDALoadouts
{
    [KSPAddon(KSPAddon.Startup.FlightAndEditor, false)]
    public class Addon : MonoBehaviour
    {
        public static Addon Instance;
        const string LockId = "BDALoadouts";

        ApplicationLauncherButton button;
        readonly LoadoutMfd mfd = new LoadoutMfd();
        public LoadoutMfd Mfd => mfd;
        bool dirty, locked, pauseLocked; ControlTypes keys;
        const string KeysId = LockId + ".Keys";
        const string PauseId = LockId + ".Escape";
        public ApplicationLauncherButton Toolbar => button;
        public bool Hovering { get; private set; }
        float nextFlightRefresh;

        void Start()
        {
            Instance = this; Rearm.Busy = 0; Rearm.Goals.Clear();
            GameEvents.onHideUI.Add(HideUI); GameEvents.onShowUI.Add(ShowUI);
            GameEvents.onPartActionUICreate.Add(AddMenu);
            GameEvents.onGUIApplicationLauncherReady.Add(AddButton);
            GameEvents.onEditorShipModified.Add(OnShipModified);
            GameEvents.onEditorPartEvent.Add(OnPartEvent);
            GameEvents.onEditorLoad.Add(OnEditorLoad);
            GameEvents.onVesselChange.Add(OnVesselChange);
            GameEvents.onFlightReady.Add(OnFlightReady);
            GameEvents.onVesselPartCountChanged.Add(OnPartCount);
            if (ApplicationLauncher.Ready) AddButton();
        }

        void OnDestroy()
        {
            GameEvents.onPartActionUICreate.Remove(AddMenu);
            GameEvents.onHideUI.Remove(HideUI); GameEvents.onShowUI.Remove(ShowUI);
            SetPauseLock(false); SetKeysLock(ControlTypes.None);
            GameEvents.onGUIApplicationLauncherReady.Remove(AddButton);
            GameEvents.onEditorShipModified.Remove(OnShipModified);
            GameEvents.onEditorPartEvent.Remove(OnPartEvent);
            GameEvents.onEditorLoad.Remove(OnEditorLoad);
            GameEvents.onVesselChange.Remove(OnVesselChange);
            GameEvents.onFlightReady.Remove(OnFlightReady);
            GameEvents.onVesselPartCountChanged.Remove(OnPartCount);
            if (button != null && ApplicationLauncher.Instance != null) ApplicationLauncher.Instance.RemoveModApplication(button);
            SetLock(false);
            if (shield != null) Destroy(shield.transform.parent.gameObject);
            mfd.Dispose();
            if (Instance == this) Instance = null;
        }

        void AddButton()
        {
            if (button != null) return;
            button = ApplicationLauncher.Instance.AddModApplication(mfd.Show, Close, () => Hovering = true, () => Hovering = false, null, null,
                ApplicationLauncher.AppScenes.SPH | ApplicationLauncher.AppScenes.VAB | ApplicationLauncher.AppScenes.FLIGHT, Icon());
        }

        public void AddMenu(Part part)
        {
            if (part == null || !part.Modules.Contains("MissileFire")) return;
            var manager = part.Modules["MissileFire"];
            if (manager == null || manager.Events.Contains(LockId)) return;
            manager.Events.Add(new BaseEvent(manager.Events, LockId, OpenMenu, new KSPEvent
            {
                guiName = "Loadouts", guiActive = true, guiActiveEditor = true, active = true, isPersistent = false
            }) { isPersistent = false });
        }

        static void OpenMenu()
        {
            if (Instance == null) return;
            Instance.button?.SetTrue(false);
            Instance.mfd.Show();
        }

        public void Close()
        {
            mfd.Hide(); SetLock(false); SetPauseLock(false); SetKeysLock(ControlTypes.None);
            if (button != null) button.SetFalse(false);
        }

        // F2 hides the window with the rest of the game's interface.
        void HideUI() => mfd.Hidden = true;
        void ShowUI() => mfd.Hidden = false;

        public void MarkDirty() => dirty = true;
        void OnShipModified(ShipConstruct s) => dirty = true;
        void OnPartEvent(ConstructionEventType t, Part p) { if (t == ConstructionEventType.PartOffset || t == ConstructionEventType.PartRotated) { mfd.NoteMoved(p); dirty = true; } }
        void OnEditorLoad(ShipConstruct s, CraftBrowserDialog.LoadType t) => dirty = true;
        void OnVesselChange(Vessel v) { dirty = true; if (HighLogic.LoadedSceneIsFlight) StartCoroutine(NoteLaunch()); }
        void OnFlightReady() { Bases.Forget(); StartCoroutine(NoteLaunch()); }
        // Once the craft has settled on the runway or pad, what it carries is kept for REARM.
        System.Collections.IEnumerator NoteLaunch()
        {
            yield return new WaitForSeconds(1f);
            mfd.NoteLaunch();
        }
        void OnPartCount(Vessel v) { if (v == FlightGlobals.ActiveVessel) dirty = true; }

        void Update()
        {
            Shield();
            bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            // Typed letters must not stage or throttle the craft, and KSP reads Ctrl+Z as Z, full throttle.
            SetKeysLock(mfd.Visible && mfd.Typing ? ControlTypes.KEYBOARDINPUT : ctrl && HighLogic.LoadedSceneIsFlight && (mfd.CanUndo || keys == ControlTypes.THROTTLE_CUT_MAX) ? ControlTypes.THROTTLE_CUT_MAX : ControlTypes.None);
            if (!Input.GetMouseButton(0)) { mfd.EndDrag(); mfd.EndFit(); }
            if (!mfd.Open) { SetLock(false); return; }
            if (HighLogic.LoadedSceneIsFlight && Time.time > nextFlightRefresh) { nextFlightRefresh = Time.time + 2f; dirty = true; }
            if (dirty) { dirty = false; mfd.Refresh(); }

            bool over = mfd.MouseOver;
            // The key lock also holds the camera and part picking, so a click on the game ends typing.
            if (!over && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1) || Input.GetMouseButtonDown(2) || Input.mouseScrollDelta.y != 0)) mfd.StopTyping();
            mfd.TurnByMouse();
            if (mfd.Hidden) { SetLock(false); return; }
            SetLock(over || mfd.PickMode || mfd.Turning || mfd.FitDragging);
            // Over the MFD (or anywhere in flight) Ctrl+Z and Ctrl+Y step through loadout changes; the editor's own undo is locked there.
            if (ctrl && (over || HighLogic.LoadedSceneIsFlight) && !mfd.Typing)
            {
                if (Input.GetKeyDown(KeyCode.Z)) mfd.Undo(!Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift));
                else if (Input.GetKeyDown(KeyCode.Y)) mfd.Undo(false);
            }
            if (mfd.PickMode && !over && Input.GetMouseButtonDown(0) && HighLogic.LoadedSceneIsEditor && !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()))
            {
                var cam = EditorLogic.fetch != null ? EditorLogic.fetch.editorCamera : Camera.main;
                if (cam != null) mfd.PickRay(cam.ScreenPointToRay(Input.mousePosition));
            }
            if (mfd.PickMode && !over && Input.GetMouseButtonDown(1)) mfd.PickMode = false;
        }

        void SetPauseLock(bool on)
        {
            if (pauseLocked == on) return;
            pauseLocked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.PAUSE, PauseId);
            else InputLockManager.RemoveControlLock(PauseId);
        }

        void SetKeysLock(ControlTypes on)
        {
            if (keys == on) return;
            keys = on;
            if (on != ControlTypes.None) InputLockManager.SetControlLock(on, KeysId);
            else InputLockManager.RemoveControlLock(KeysId);
        }

        void OnGUI()
        {
            mfd.Draw();
            // Arm before KSP polls Escape and hold through the consumed keypress.
            SetPauseLock(mfd.Visible && (mfd.CanEscape || (pauseLocked && Input.GetKey(KeyCode.Escape))));
            if (!Hovering) return;
            var p = Event.current.mousePosition;
            GUI.Box(new Rect(Mathf.Clamp(p.x + 14, 0, Screen.width - 126),
                Mathf.Clamp(p.y + 18, 0, Screen.height - 26), 126, 26), "BDA Loadouts");
        }

        // An invisible panel under the window: IMGUI windows don't stop clicks from reaching KSP's own buttons and parts list behind them.
        RectTransform shield;
        void Shield()
        {
            if (shield == null)
            {
                if (!mfd.Visible) return;
                var go = new GameObject("BDALoadouts shield"); go.transform.SetParent(transform, false);
                var cv = go.AddComponent<Canvas>(); cv.renderMode = RenderMode.ScreenSpaceOverlay; cv.sortingOrder = 30000;
                go.AddComponent<GraphicRaycaster>();
                var panel = new GameObject("panel"); panel.transform.SetParent(go.transform, false);
                panel.AddComponent<Image>().color = Color.clear;
                shield = panel.GetComponent<RectTransform>(); shield.anchorMin = shield.anchorMax = shield.pivot = Vector2.zero;
            }
            if (shield.gameObject.activeSelf != mfd.Visible) shield.gameObject.SetActive(mfd.Visible);
            if (!mfd.Visible) return;
            var w = mfd.Window; shield.anchoredPosition = new Vector2(w.x, Screen.height - w.yMax); shield.sizeDelta = w.size;
        }

        // Stops clicks on the window or in point mode from also picking up parts, taking one from the parts list or moving the camera.
        void SetLock(bool on)
        {
            if (on == locked) return; locked = on;
            if (on) InputLockManager.SetControlLock(ControlTypes.EDITOR_ICON_PICK | ControlTypes.EDITOR_PAD_PICK_PLACE | ControlTypes.EDITOR_PAD_PICK_COPY | ControlTypes.EDITOR_UNDO_REDO | ControlTypes.CAMERACONTROLS, LockId);
            else InputLockManager.RemoveControlLock(LockId);
        }

        // A circular reload arrow, drawn at start so the mod ships no texture files.
        static Texture2D Icon()
        {
            const int n = 38; var t = new Texture2D(n, n, TextureFormat.ARGB32, false);
            var c = new Vector2(n / 2f, n / 2f);
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    var d = new Vector2(x + 0.5f, y + 0.5f) - c; float r = d.magnitude;
                    float ang = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg; if (ang < 0) ang += 360;
                    float a = ang > 20 && ang < 320 ? Mathf.Clamp01(1.8f - Mathf.Abs(r - 12f)) : 0f;
                    t.SetPixel(x, y, new Color(0.55f, 1f, 0.6f, a));
                }
            // Arrow head at the gap, pointing along the ring.
            for (int y = 0; y < n; y++) for (int x = 0; x < n; x++)
                {
                    var p = new Vector2(x + 0.5f, y + 0.5f);
                    Vector2 a = new Vector2(c.x + 7f, c.y + 1f), b = new Vector2(c.x + 17f, c.y + 1f), tip = new Vector2(c.x + 12f, c.y + 8f);
                    if (InTri(p, a, b, tip)) t.SetPixel(x, y, new Color(0.55f, 1f, 0.6f, 1f));
                }
            t.Apply(); return t;
        }

        static bool InTri(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float s1 = Cross(b - a, p - a), s2 = Cross(c - b, p - b), s3 = Cross(a - c, p - c);
            return (s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0);
        }

        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;
    }
}
