using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    public enum FitTool { None, Offset, Rotate }

    // Changes to a store's fit, along or about one of its station's axes: 0 sideways, 1 away from the mount, 2 toward the nose.
    public static class FitMath
    {
        public static readonly Vector3[] Axes = { Vector3.right, Vector3.up, Vector3.forward };
        public static float Snap(float v, float step) => step > 0 ? Mathf.Round(v / step) * step : v;
        // How far a drag goes along a handle that covers perUnit pixels for each metre or radian.
        public static float Along(Vector2 drag, Vector2 perUnit) => perUnit.sqrMagnitude < 1e-6f ? 0 : Vector2.Dot(drag, perUnit) / perUnit.sqrMagnitude;
        public static Trim Slide(Trim t, int axis, float metres, float step)
        {
            var o = t.Offset; o[axis] = Snap(o[axis] + metres, step);
            return new Trim { Offset = o, Turn = t.Turn };
        }
        public static Trim Turn(Trim t, int axis, float degrees)
        {
            float h = degrees * Mathf.Deg2Rad / 2; var v = Axes[axis] * Mathf.Sin(h);
            var q = new Quaternion(v.x, v.y, v.z, Mathf.Cos(h)) * t.Turn; float n = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            return new Trim { Offset = t.Offset, Turn = new Quaternion(q.x / n, q.y / n, q.z / n, q.w / n) };
        }
    }

    // Offset and Rotate handles on the picture, for the stores on the picked stations. The hangar moves them at once; on the runway they are previewed until APPLY.
    public partial class LoadoutMfd
    {
        public FitTool FitMode { get; private set; }
        bool fitSnap = true, fitHot;
        const float HandleStart = 15f, HandleLength = 78f, RingRadius = 62f;
        static readonly Color[] AxisColor = { new Color(1f, 0.4f, 0.35f), new Color(1f, 0.9f, 0.3f), new Color(0.5f, 0.7f, 1f) };

        // The drag under way: its axis, where it began, pixels per metre or radian, and the fits it began from.
        int fitAxis = -1; Vector2 fitFrom, fitPull; float fitNow;
        List<KeyValuePair<Slot, Trim>> fitStart;
        public bool FitDragging => fitAxis >= 0;

        static bool OnMount(Slot s) => s.Alive && s.Weapon != null && s.Info != null && s.Rail < 0;
        static bool CanFit(Slot s) => OnMount(s) && (HighLogic.LoadedSceneIsEditor || Replaceable(s));
        // The runway moves a store by replacing it, which would lose parts added to it or a changed size.
        static bool Replaceable(Slot s)
        {
            if (CustomStores.Subtree(s.Weapon).Count != (s.Info.Custom != null ? s.Info.Custom.Parts.Count : 1)) return false;
            return s.Info.Custom != null || s.Info.Kind == WeaponKind.Tank || !s.Weapon.Modules.Cast<PartModule>().Any(Resized);
        }
        static bool Resized(PartModule m)
        {
            if (m.moduleName != "TweakScale") return false;
            object now = m.Fields["currentScale"]?.GetValue(m), usual = m.Fields["defaultScale"]?.GetValue(m);
            return now is float && usual is float && Mathf.Abs((float)now - (float)usual) > 0.001f;
        }
        List<Slot> FitPicks => Picked.Where(CanFit).ToList();
        public bool CanUseFit => Editable && !setup && !numbering && !PickMode && page == (Studio ? Page.Weapons : Page.Fit) && selected != null && Picked.Any(CanFit);
        bool FitOn => FitMode != FitTool.None && CanUseFit;
        // Shift is the throttle in flight, so the MFD has a STEP key instead.
        bool fitFine;
        bool Fine => Studio ? Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) : fitFine;
        float SlideStep => Fine ? 0.01f : 0.05f;
        float TurnStep => Fine ? 5f : 15f;

        public void UseFit(FitTool t)
        {
            EndFit(); FitMode = FitMode == t ? FitTool.None : t;
            if (FitMode != FitTool.None) Say(FitMode == FitTool.Offset ? "DRAG AN ARROW ON THE PICTURE  ·  SHIFT FOR FINE STEPS" : "DRAG A RING ON THE PICTURE  ·  SHIFT FOR FINE STEPS");
        }

        // Stores that follow another picked one: same store on a matching station, with symmetry on.
        IEnumerable<Slot> Followers(Slot s, ICollection<Slot> picks) => !sym ? Enumerable.Empty<Slot>() : Partners(s).Where(t => CanFit(t) && !picks.Contains(t) && t.Info.Name == s.Info.Name);

        List<KeyValuePair<Slot, Trim>> FitsNow(IEnumerable<Slot> of) => of.Select(s => new KeyValuePair<Slot, Trim>(s, FitNow(s))).ToList();

        // Runway changes waiting for APPLY, by station.
        readonly Dictionary<string, Trim> pend = new Dictionary<string, Trim>();
        Trim FitNow(Slot s) { Trim t; return !Studio && pend.TryGetValue(s.Key, out t) ? t : FitReal(s); }
        // In flight joints give a little, so a store close to its saved fit counts as on it.
        Trim FitReal(Slot s)
        {
            var m = Fit.Measure(s, craftRot, nose) ?? Trim.Zero; if (Studio || s.Info == null) return m;
            var t = TrimFor(s, s.Info.Name) ?? Trim.Zero;
            return (m.Offset - t.Offset).magnitude < 0.03f && Quaternion.Angle(m.Turn, t.Turn) < 3f ? t : m;
        }
        List<Slot> FitChanged => slots.Where(s => pend.ContainsKey(s.Key) && CanFit(s) && !pend[s.Key].Same(FitReal(s))).ToList();
        // A rescan makes new slots, so a drag under way goes on with those.
        void KeepDrag()
        {
            if (!FitDragging) return;
            Func<List<KeyValuePair<Slot, Trim>>, List<KeyValuePair<Slot, Trim>>> to = l => l.Select(k => new KeyValuePair<Slot, Trim>(slots.FirstOrDefault(s => s.Key == k.Key.Key), k.Value)).ToList();
            fitStart = to(fitStart); fitAll = to(fitAll);
            if (fitStart.Concat(fitAll).Any(k => k.Key == null || !CanFit(k.Key))) { fitAxis = -1; fitStart = null; fitAll = null; }
        }
        public bool FitDue => pend.Count > 0 && FitChanged.Count > 0;

        // Every picked store changes alike; one across the craft from the first, and each mirror twin, changes as its mirror image.
        List<KeyValuePair<Slot, Trim>> Fitted(List<KeyValuePair<Slot, Trim>> start, Func<Trim, Trim> change)
        {
            var to = new List<KeyValuePair<Slot, Trim>>(); var picks = start.Select(k => k.Key).ToList(); int side = SideOf(picks[0].WorldPos);
            foreach (var kv in start)
            {
                bool across = !Radial && side * SideOf(kv.Key.WorldPos) < 0;
                var t = across ? change(kv.Value.Mirrored).Mirrored : change(kv.Value);
                to.Add(new KeyValuePair<Slot, Trim>(kv.Key, t));
                foreach (var f in Followers(kv.Key, picks)) if (!to.Any(x => x.Key == f)) to.Add(new KeyValuePair<Slot, Trim>(f, Radial ? t : t.Mirrored));
            }
            return to;
        }

        void ShowFits(List<KeyValuePair<Slot, Trim>> fits)
        {
            if (!Studio) foreach (var kv in fits) pend[kv.Key.Key] = kv.Value;
            else foreach (var kv in fits) { var p = Fit.Pose(kv.Key, kv.Key.Weapon.partInfo, craftRot, nose, kv.Value); kv.Key.Weapon.transform.SetPositionAndRotation(p.Pos, p.Rot); }
            DrawView();
        }

        // Stores the fits, tells the editor, and keeps one undo step.
        void KeepFits(List<KeyValuePair<Slot, Trim>> fits, List<KeyValuePair<Slot, Trim>> before)
        {
            if (!Studio) { ShowFits(fits); return; }
            var step = new List<Change>();
            foreach (var kv in fits)
            {
                var was = before.FirstOrDefault(b => b.Key == kv.Key).Value ?? Trim.Zero; string part = kv.Key.Info.Name;
                if (!was.Same(kv.Value)) step.Add(new Change { Key = kv.Key.Key, Before = part, After = part, FitWas = was, FitNow = kv.Value });
            }
            if (step.Count > 0) { undo.Add(step); redo.Clear(); if (undo.Count > 50) undo.RemoveAt(0); }
            PlaceFits(fits);
        }

        void PlaceFits(List<KeyValuePair<Slot, Trim>> fits)
        {
            foreach (var kv in fits)
            {
                SetTrim(kv.Key, kv.Key.Info.Name, kv.Value);
                EditorOps.Place(kv.Key.Weapon, Fit.Pose(kv.Key, kv.Key.Weapon.partInfo, craftRot, nose, kv.Value));
            }
            moved.Clear(); EditorOps.Commit(); entry.Save(); view.Regather(); DrawView();
        }

        public void Nudge(int axis, bool up)
        {
            if (!FitOn || FitDragging) return; fitPick = axis;
            float by = (FitMode == FitTool.Offset ? fitSnap ? SlideStep : 0.01f : fitSnap ? TurnStep : 1f) * (up ? 1 : -1);
            MoveFit(axis, by);
        }

        // Metres or degrees, by the tool in use.
        public void MoveFit(int axis, float by)
        {
            var start = FitsNow(FitPicks); if (start.Count == 0) return;
            bool slide = FitMode == FitTool.Offset;
            var to = Fitted(start, t => slide ? FitMath.Slide(t, axis, by, 0) : FitMath.Turn(t, axis, by));
            KeepFits(to, FitsNow(to.Select(k => k.Key)));
        }

        Slot FitLead => FitPicks.FirstOrDefault();
        // The attach point, which a store also turns about.
        Vector3 FitCentre(Slot s) => s.WorldPos + Fit.Frame(s, nose, craftRot) * FitNow(s).Offset;
        Vector2 OnPicture(Vector3 w) => screen.position + Vector2.Scale(view.ToScreen(w), screen.size);
        // A world direction in window pixels for each metre.
        Vector2 Pixels(Vector3 d) { float k = screen.width / (view.HalfWidth * 2); return new Vector2(Vector3.Dot(d, view.Right) * k, -Vector3.Dot(d, view.Up) * k); }

        struct Grabbed { public int Axis; public Vector2 Pull; }
        Grabbed HandleAt(Vector2 m)
        {
            var g = new Grabbed { Axis = -1 }; var s = FitLead; if (s == null) return g;
            var c = OnPicture(FitCentre(s)); var q = Fit.Frame(s, nose, craftRot); float best = 8f;
            for (int a = 0; a < 3; a++)
            {
                var w = q * FitMath.Axes[a];
                if (FitMode == FitTool.Offset)
                {
                    Vector2 per = Pixels(w), full = ArrowOf(w); if (full == Vector2.zero) continue;
                    Vector2 from = full.normalized * HandleStart; float d = Away(m, c + from, c + full * 1.08f);
                    if (d < best) { best = d; g.Axis = a; g.Pull = per; }
                }
                else foreach (var p in RingPoints(q, a))
                {
                    // Where the ring runs toward the viewer a drag would barely move on screen, so it is not grabbed there.
                    if (p.Value.magnitude < RingRadius * 0.3f) continue;
                    float d = (c + p.Key - m).magnitude; if (d < best) { best = d; g.Axis = a; g.Pull = p.Value; }
                }
            }
            return g;
        }

        // An arrow as drawn, foreshortened with the view; zero when it points nearly at the viewer.
        Vector2 ArrowOf(Vector3 w) { var v = new Vector2(Vector3.Dot(w, view.Right), -Vector3.Dot(w, view.Up)); return v.magnitude < 0.25f ? Vector2.zero : v * HandleLength; }

        // Points round a ring from its centre, each with the pixels it moves for a radian of turn.
        IEnumerable<KeyValuePair<Vector2, Vector2>> RingPoints(Quaternion q, int axis)
        {
            Vector3 a = q * FitMath.Axes[axis], u = q * FitMath.Axes[(axis + 1) % 3], v = Vector3.Cross(a, u);
            Func<Vector3, Vector2> flat = w => new Vector2(Vector3.Dot(w, view.Right), -Vector3.Dot(w, view.Up)) * RingRadius;
            for (int i = 0; i < 120; i++)
            {
                float t = i * Mathf.PI / 60; var p = u * Mathf.Cos(t) + v * Mathf.Sin(t);
                yield return new KeyValuePair<Vector2, Vector2>(flat(p), flat(Vector3.Cross(a, p)));
            }
        }

        static float Away(Vector2 p, Vector2 a, Vector2 b)
        {
            var d = b - a; float t = d.sqrMagnitude > 0 ? Mathf.Clamp01(Vector2.Dot(p - a, d) / d.sqrMagnitude) : 0;
            return (a + d * t - p).magnitude;
        }

        // Before the stations, so a handle over a marker is grabbed rather than the marker clicked.
        void FitInput()
        {
            bool on = FitOn && !painting;
            if (Event.current.type == EventType.Layout)
            {
                // Empty for a moment while APPLY swaps the store.
                if (page != Page.Fit || Rearm.Busy > 0 || Picked.Any(CanFit)) fitSeen = Time.realtimeSinceStartup;
                else if (Time.realtimeSinceStartup > fitSeen + 1.5f) LeaveFit();
                if (page != Page.Fit && pend.Count > 0) { pend.Clear(); DrawView(); }
                var picks = FitOn ? FitPicks : new List<Slot>();
                if (view.SetLoose(picks.Concat(picks.SelectMany(s => Followers(s, picks))).SelectMany(s => CustomStores.Subtree(s.Weapon)))) DrawView();
            }
            if (fitHot && !FitDragging) { GUIUtility.hotControl = 0; fitHot = false; }
            if (!on) { if (!painting) EndFit(); return; }
            var e = Event.current; int id = GUIUtility.GetControlID(FocusType.Passive);
            if (e.type == EventType.MouseDown && e.button == 0 && screen.Contains(e.mousePosition))
            {
                var g = HandleAt(e.mousePosition); if (g.Axis < 0) return;
                fitStart = FitsNow(FitPicks); fitAxis = fitPick = g.Axis; fitPull = g.Pull; fitFrom = e.mousePosition; fitNow = 0;
                fitAll = FitsNow(Fitted(fitStart, t => t).Select(k => k.Key));
                pressAt = new Vector2(-999, -999); GUIUtility.hotControl = id; fitHot = true; StopTyping(); e.Use();
            }
            else if (FitDragging && e.type == EventType.MouseDrag && e.button == 0)
            {
                float by = FitMath.Along(e.mousePosition - fitFrom, fitPull);
                if (FitMode == FitTool.Rotate) by = FitMath.Snap(by * Mathf.Rad2Deg, fitSnap ? TurnStep : 0);
                fitNow = by; e.Use();
                if (fitStart.All(k => CanFit(k.Key))) ShowFits(DraggedFits());
            }
            else if (FitDragging && e.rawType == EventType.MouseUp) { GUIUtility.hotControl = 0; fitHot = false; EndFit(); e.Use(); }
        }

        List<KeyValuePair<Slot, Trim>> fitAll;
        List<KeyValuePair<Slot, Trim>> DraggedFits() => Fitted(fitStart, t => FitMode == FitTool.Offset ? FitMath.Slide(t, fitAxis, fitNow, fitSnap ? SlideStep : 0) : FitMath.Turn(t, fitAxis, fitNow));

        // Keeps what the drag did. Also called when the mouse button came up outside the window.
        public void EndFit()
        {
            if (!FitDragging) return;
            if (fitStart.All(k => CanFit(k.Key)) && fitNow != 0) KeepFits(DraggedFits(), fitAll);
            fitAxis = -1; fitStart = null; fitAll = null;
        }

        // Puts a drag back where it began.
        void CancelFit() { var all = fitAll; fitAxis = -1; fitStart = null; fitAll = null; ShowFits(all.Where(k => CanFit(k.Key)).ToList()); }

        // A direction on the craft in plain words; ships count toward the nose as up.
        string Word(Vector3 d, Slot s)
        {
            float n = Vector3.Dot(d, nose);
            if (Upright)
            {
                float o = Vector3.Dot(d, s.WorldOut), r = Vector3.Dot(d, Vector3.Cross(nose, -s.WorldOut));
                return Mathf.Abs(n) >= Mathf.Abs(o) && Mathf.Abs(n) >= Mathf.Abs(r) ? n > 0 ? "up" : "down" : Mathf.Abs(o) >= Mathf.Abs(r) ? o > 0 ? "out" : "in" : r > 0 ? "right" : "left";
            }
            float u = Vector3.Dot(d, dorsal), m = Vector3.Dot(d, mirrorNormal);
            return Mathf.Abs(n) >= Mathf.Abs(u) && Mathf.Abs(n) >= Mathf.Abs(m) ? n > 0 ? "forward" : "back" : Mathf.Abs(u) >= Mathf.Abs(m) ? u > 0 ? "up" : "down" : m > 0 ? "right" : "left";
        }

        // What a positive change does: where the store goes, or where its nose or top swings.
        string FitWord(Slot s, int axis, bool up)
        {
            var q = Fit.Frame(s, nose, craftRot); Vector3 a = q * FitMath.Axes[axis] * (up ? 1 : -1);
            if (FitMode == FitTool.Offset) { var w = Word(a, s); return char.ToUpperInvariant(w[0]) + w.Substring(1); }
            return axis == 2 ? "Roll " + Word(Vector3.Cross(a, Upright ? -s.WorldOut : dorsal), s) : "Nose " + Word(Vector3.Cross(a, q * Vector3.forward), s);
        }

        void DrawFit()
        {
            var s = FitLead; if (!FitOn || s == null || Event.current.type != EventType.Repaint) return;
            var c = OnPicture(FitCentre(s)); if (!screen.Contains(c)) return;
            var q = Fit.Frame(s, nose, craftRot); var mouse = Event.current.mousePosition;
            int over = HandleAt(mouse).Axis, lit = FitDragging ? fitAxis : over >= 0 || Studio ? over : fitPick;
            for (int a = 0; a < 3; a++)
            {
                if (FitDragging && a != fitAxis) continue;
                var col = lit == a ? Color.white : AxisColor[a]; float w = lit == a ? 3f : 2f;
                if (FitMode == FitTool.Offset)
                {
                    var full = ArrowOf(q * FitMath.Axes[a]); if (full == Vector2.zero) continue;
                    for (float t = HandleStart; t < full.magnitude; t += 1.5f) Spot(c + full.normalized * t, w, col);
                    for (int i = 0; i < 9; i++) Spot(c + full + full.normalized * (i - 2), (9 - i) * 1.2f, col);
                    if (!FitDragging) Small(c + full + full.normalized * 16, FitWord(s, a, true), col);
                }
                else foreach (var p in RingPoints(q, a)) Spot(c + p.Key, w, col);
            }
            if (!FitDragging) { if (over >= 0 && FitMode == FitTool.Rotate) Small(c + new Vector2(0, -RingRadius - 12), lit == 2 ? "Roll" : FitWord(s, lit, false) + " / " + Word(Vector3.Cross(q * FitMath.Axes[lit], q * Vector3.forward), s), Color.white); return; }
            string say = FitMode == FitTool.Rotate ? FitWord(s, fitAxis, fitNow >= 0) + "  " + Mathf.Abs(fitNow).ToString("0") + "°" : FitAmount(s, fitAxis);
            Small(c + new Vector2(0, -RingRadius - 12), say, Color.white);
        }

        // How far a store is from its default spot along an axis.
        string FitAmount(Slot s, int axis)
        {
            float v = FitNow(s).Offset[axis];
            return Mathf.Abs(v) < 0.005f ? "0.00 m" : FitWord(s, axis, v > 0) + "  " + Mathf.Abs(v).ToString("0.00") + " m";
        }

        void Spot(Vector2 p, float size, Color c)
        {
            if (!screen.Contains(p)) return;
            var o = GUI.color; GUI.color = c; GUI.DrawTexture(new Rect(p.x - size / 2, p.y - size / 2, size, size), Texture2D.whiteTexture); GUI.color = o;
        }

        void Small(Vector2 c, string t, Color col)
        {
            float w = textCentered.CalcSize(new GUIContent(t)).x + 6; var r = new Rect(Mathf.Clamp(c.x - w / 2, screen.x + 2, screen.xMax - w - 2), Mathf.Clamp(c.y - 8, screen.y + 2, screen.yMax - 18), w, 16);
            var o = GUI.color; GUI.color = new Color(0, 0, 0, 0.85f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = col; Label(r, t, textCentered); GUI.color = o;
        }

        // --- The runway's ADJUST page ---
        int fitPick = 2; bool fitZoomed; float fitSeen; Vector2 fitTurn;
        public void OpenFit()
        {
            if (!Picked.Any(CanFit)) { Say("RESIZED OR HAS ADDED PARTS: MOVE IT IN THE HANGAR"); return; }
            pend.Clear(); page = Page.Fit; fitPick = 2; if (FitMode == FitTool.None) FitMode = FitTool.Offset;
            // At an angle, so all three arrows show.
            fitTurn = new Vector2(yaw, pitch); fitZoomed = CanZoom; if (fitZoomed) Focus(selected.Host); else if (!Upright) Turn(35f, -35f);
        }
        public void LeaveFit() { EndFit(); pend.Clear(); page = Page.Weapons; if (fitZoomed) SetCloseUp(null); else Turn(fitTurn.x, fitTurn.y); fitZoomed = false; DrawView(); }

        public void DefaultFit()
        {
            if (!CanUseFit) return; var picks = FitPicks;
            ShowFits(picks.Concat(picks.SelectMany(s => Followers(s, picks))).Distinct().Select(s => new KeyValuePair<Slot, Trim>(s, BaseTrim(s, s.Info.Name) ?? Trim.Zero)).ToList());
        }

        // A mounted store can't slide on its joint, so a fresh one goes on at the new fit with what the old one held.
        public void ApplyFits(bool record = true)
        {
            if (!Editable || Blocked()) return;
            EndFit(); var v = FlightGlobals.ActiveVessel; var todo = FitChanged; var e = entry;
            if (todo.Count == 0) { Say("NOTHING TO APPLY"); return; }
            if (record)
            {
                undo.Add(todo.Select(s => new Change { Key = s.Key, Before = s.Info.Name, After = s.Info.Name, FitWas = FitReal(s), FitNow = pend[s.Key] }).ToList());
                redo.Clear(); if (undo.Count > 50) undo.RemoveAt(0);
            }
            var held = todo.ToDictionary(s => s, s => e.HeldState(s.Mount)); var had = todo.ToDictionary(s => s, s => Rearm.Note(v, e, CustomStores.Subtree(s.Weapon)));
            var tuned = todo.ToDictionary(s => s, s => CustomStores.Subtree(s.Weapon).Select(Rearm.Settings).ToList());
            var changes = todo.Select(s => new KeyValuePair<Slot, WeaponInfo>(s, s.Info)).ToList(); var by = new Dictionary<Part, Slot>();
            foreach (var s in todo) { SetTrim(s, s.Info.Name, pend[s.Key]); s.State = held[s] ?? CustomStores.StateOf(s); }
            pend.Clear();
            Rearm.Apply(v, changes, craftRot, nose, TrimFor, (s, w, p) => { by[p] = s; e.SetHeld(s.Mount, p, w.Name, held[s]); e.Save(); Addon.Instance?.MarkDirty(); },
                store => { Slot s; if (store[0] == null || !by.TryGetValue(store[0], out s)) return; for (int i = 0; i < store.Count && i < tuned[s].Count; i++) tuned[s][i](store[i]); Rearm.GiveBack(v, e, store, had[s]); e.Save(); }, false);
            e.Save(); Refresh(); Say("MOVING " + todo.Count + (todo.Count == 1 ? " STORE" : " STORES"));
        }

        string AxisName(Slot s, int axis)
        {
            string w = FitWord(s, axis, true).ToLowerInvariant();
            if (w.StartsWith("roll")) return "ROLL";
            if (w.StartsWith("nose")) return w.EndsWith("left") || w.EndsWith("right") ? "YAW" : "PITCH";
            return w == "forward" || w == "back" ? "LENGTH" : w == "up" || w == "down" ? "HEIGHT" : w == "in" || w == "out" ? "IN-OUT" : "SIDE";
        }

        bool FitKeys()
        {
            Osb(0, "BACK", "Back to the store list; changes not applied are dropped", false, LeaveFit);
            Osb(1, "OFFSET", "Slide the store on its mount", FitMode == FitTool.Offset, () => { EndFit(); FitMode = FitTool.Offset; });
            Osb(2, "ROTATE", "Turn the store on its mount", FitMode == FitTool.Rotate, () => { EndFit(); FitMode = FitTool.Rotate; });
            bool help = Osb(3, "HELP", "What this page's keys do; press to keep it open", HelpPinned, () => HelpPinned = !HelpPinned);
            var s = FitLead; bool on = s != null && CanUseFit;
            Osb(4, on ? "RESET\nFIT" : null, "Set the store back to its usual position", false, DefaultFit);
            Osb(5, on ? "APPLY" : null, "Put the store at the position shown", on && FitDue, () => ApplyFits());
            Osb(6, on ? "AXIS\n" + AxisName(s, fitPick) : null, "Which way the two lowest keys move it", false, () => fitPick = (fitPick + 2) % 3);
            bool slide = FitMode == FitTool.Offset;
            Osb(7, on ? "STEP\n" + (!fitSnap ? "FREE" : slide ? fitFine ? "1 CM" : "5 CM" : fitFine ? "5°" : "15°") : null, "Size of a step: coarse, fine, or free to drag anywhere", false,
                () => { if (!fitSnap) { fitSnap = true; fitFine = false; } else if (!fitFine) fitFine = true; else fitSnap = false; });
            // The page already has a BACK key.
            Func<bool, string> way = up => { var w = FitWord(s, fitPick, up).ToUpperInvariant().Replace(' ', '\n'); return w == "BACK" ? "AFT" : w; };
            Osb(8, on ? way(true) : null, "Move one step", false, () => Nudge(fitPick, true));
            Osb(9, on ? way(false) : null, "Move one step", false, () => Nudge(fitPick, false));
            return help;
        }

        // Where the picture shows each store that waits for APPLY.
        Dictionary<Part, Matrix4x4> FitMoves()
        {
            var to = new Dictionary<Part, Matrix4x4>(); if (Studio || pend.Count == 0) return to;
            foreach (var s in slots.Where(x => pend.ContainsKey(x.Key) && CanFit(x)))
            {
                var w = s.Weapon.transform; var p = Fit.Pose(s, s.Weapon.partInfo, craftRot, nose, pend[s.Key]);
                var m = Matrix4x4.TRS(p.Pos, p.Rot, Vector3.one) * Matrix4x4.TRS(w.position, w.rotation, Vector3.one).inverse;
                foreach (var x in CustomStores.Subtree(s.Weapon)) to[x] = m;
            }
            return to;
        }

        // The tool keys above the store list, and a pair of step buttons for each axis while one is on. Returns where the list goes on.
        float FitPanel(Rect inner, float top)
        {
            if (!Studio || !CanUseFit) return top;
            if (Btn(new Rect(inner.x, top, 58, 18), "Offset", "Slide this store on its mount: drag an arrow on the picture", FitMode == FitTool.Offset)) UseFit(FitTool.Offset);
            if (Btn(new Rect(inner.x + 62, top, 58, 18), "Rotate", "Turn this store on its mount: drag a ring on the picture", FitMode == FitTool.Rotate)) UseFit(FitTool.Rotate);
            if (FitOn && Btn(new Rect(inner.x + 124, top, 48, 18), "Snap", "Move in steps of 5 cm and 15 degrees; hold Shift for 1 cm and 5 degrees", fitSnap)) fitSnap = !fitSnap;
            if (CanResetFit && Btn(new Rect(inner.xMax - 74, top, 74, 18), "Reset fit", "Forget the position and rotation you gave this weapon on this station")) ResetFit();
            top += 22;
            var s = FitLead; if (!FitOn || s == null) return top + 2;
            for (int a = 2; a >= 0; a--)
            {
                string less = FitWord(s, a, false), more = FitWord(s, a, true);
                if (Btn(new Rect(inner.x, top, 96, 18), less, "Move one step")) Nudge(a, false);
                if (Btn(new Rect(inner.xMax - 96, top, 96, 18), more, "Move one step")) Nudge(a, true);
                if (FitMode == FitTool.Offset) Label(new Rect(inner.x + 98, top, inner.width - 196, 18), FitAmount(s, a), textMidDim);
                top += 21;
            }
            return top + 4;
        }
    }
}
