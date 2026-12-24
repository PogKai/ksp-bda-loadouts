using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    // The FUEL page. Hangar bars change the tanks at once; on the runway they set levels that REFUEL brings the tanks to.
    public partial class LoadoutMfd
    {
        // One tank, or with symmetry on, all its matching copies.
        public class Tank
        {
            public List<Part> Parts; public double Kg;
            // In flight, the level set for it, as a share of full.
            public float? Goal;
            public IEnumerable<PartResource> Fuels => Parts.Where(p => p != null).SelectMany(p => p.Resources.Cast<PartResource>()).Where(IsFuel);
            public float Share => ShareOf(Fuels);
            public string Name => Parts[0].partInfo.title + (Parts.Count > 1 ? " x" + Parts.Count : "");
        }

        static HashSet<string> fuelNames;
        // What engines and thrusters burn and pumps can move, so ammo, countermeasures, charge, air and solid boosters are left out.
        public static bool IsFuel(PartResource r)
        {
            if (fuelNames == null)
            {
                // The game lets intake air be pumped, but it is no fuel.
                fuelNames = new HashSet<string>(); var air = new HashSet<string> { "IntakeAir", "IntakeAtm", "FanIntakeAir" };
                foreach (var ap in PartLoader.LoadedPartsList) if (ap.partPrefab != null) foreach (PartModule m in ap.partPrefab.Modules)
                {
                    var burns = (m as ModuleEngines)?.propellants ?? (m as ModuleRCS)?.propellants;
                    if (burns != null) foreach (var b in burns) fuelNames.Add(b.name);
                    if (m is ModuleResourceIntake) air.Add(((ModuleResourceIntake)m).resourceName);
                }
                fuelNames.ExceptWith(air);
            }
            return r.maxAmount > 0 && r.info.density > 0 && r.info.resourceTransferMode != ResourceTransferMode.NONE && fuelNames.Contains(r.resourceName);
        }

        public static float ShareOf(IEnumerable<PartResource> fuels)
        {
            double now = 0, full = 0; foreach (var r in fuels) { now += r.amount; full += r.maxAmount; }
            return full > 0 ? (float)(now / full) : 0;
        }
        // A tank that is not quite full or empty never reads 100% or 0%.
        public static string Percent(float share) => (share <= 0 ? 0 : share >= 1 ? 100 : Mathf.Clamp(Mathf.RoundToInt(share * 100), 1, 99)) + "%";

        List<Tank> tanks = new List<Tank>(), hiddenTanks = new List<Tank>(); Part tankPicked;
        // Tanks kept empty on purpose have no bar unless asked for, but stay in the picture; one emptied while the page is open keeps its bar.
        bool showEmpty; int emptyTanks; readonly HashSet<Part> usedTanks = new HashSet<Part>();
        public bool ShowEmpty { get => showEmpty; set { showEmpty = value; FindTanks(); if (PickedTank == null) tankPicked = null; ResetScroll(); FuelView(); } }
        public int EmptyTanks => emptyTanks;
        public static bool KeptEmpty(float share, float? goal) => share <= 0 && (goal ?? 0) <= 0;
        public List<Tank> Tanks => tanks;
        public Tank PickedTank => tankPicked == null ? null : tanks.FirstOrDefault(t => t.Parts.Contains(tankPicked));
        public void PickTank(Tank t) { tankPicked = t?.Parts[0]; FuelView(); }
        public bool FuelOpen => page == Page.Fuel;
        IEnumerable<Tank> Chosen { get { var t = PickedTank; return t != null ? new List<Tank> { t } : tanks; } }

        void FindTanks()
        {
            tanks = new List<Tank>(); tankTwins = false; var seen = new HashSet<Part>();
            foreach (var p in parts)
            {
                if (p == null || seen.Contains(p) || !p.Resources.Cast<PartResource>().Any(IsFuel)) continue;
                var all = new List<Part> { p };
                var same = p.symmetryCounterparts.Concat(StoreTwins(p)).Where(c => c != null && c != p && !seen.Contains(c) && parts.Contains(c) && c.Resources.Cast<PartResource>().Any(IsFuel)).Distinct().ToList();
                if (same.Count > 0) tankTwins = true;
                if (TankSym) all.AddRange(same);
                seen.UnionWith(all); tanks.Add(new Tank { Parts = all });
            }
            if (!Studio) Library.Prints(parts, root.transform, entry);
            goals.Clear();
            foreach (var t in tanks)
            {
                t.Kg = t.Fuels.Sum(r => r.maxAmount * r.info.density) * 1000; if (Studio) continue;
                foreach (var r in t.Fuels) goals[r] = Rearm.Goal(FlightGlobals.ActiveVessel, r.part, Library.Print(r.part, root.transform), r, entry);
                t.Goal = GoalShare(t.Fuels);
            }
            var used = tanks.Where(t => !KeptEmpty(t.Share, t.Goal) || t.Parts.Any(usedTanks.Contains)).ToList();
            foreach (var t in used) usedTanks.UnionWith(t.Parts);
            // A craft with nothing in any tank shows them all.
            emptyTanks = used.Count == 0 ? 0 : tanks.Count - used.Count;
            hiddenTanks = showEmpty || used.Count == 0 ? new List<Tank>() : tanks.Except(used).ToList();
            tanks = tanks.Except(hiddenTanks).OrderByDescending(t => t.Kg).ToList();
        }

        readonly Dictionary<PartResource, double> goals = new Dictionary<PartResource, double>();
        float GoalShare(IEnumerable<PartResource> fuels)
        {
            double set = 0, full = 0, one;
            foreach (var r in fuels) { set += goals.TryGetValue(r, out one) ? one : r.amount; full += r.maxAmount; }
            return full > 0 ? Mathf.Clamp01((float)(set / full)) : 0;
        }

        // Whether matching tanks change together; goes by the stations' symmetry until switched on this page.
        bool? tankSym; bool tankTwins;
        public bool TankSym => tankSym ?? sym;
        public bool TankTwins => tankTwins;
        public void ToggleTankSym() { tankSym = !TankSym; FindTanks(); ResetScroll(); FuelView(); Say(TankSym ? "MATCHING TANKS TOGETHER" : "EACH TANK ON ITS OWN"); }

        // Stores put on by the mod have no symmetry links of their own, so theirs go by the matching stations.
        IEnumerable<Part> StoreTwins(Part p)
        {
            foreach (var s in slots)
            {
                if (s.Weapon == null || s.Info == null || !s.Alive) continue;
                int at = CustomStores.Subtree(s.Weapon).ToList().IndexOf(p); if (at < 0) continue;
                return Mirrors(new[] { s }).Where(m => m.Weapon != null && m.Info?.Name == s.Info.Name).Select(m => CustomStores.Subtree(m.Weapon).ElementAtOrDefault(at)).ToList();
            }
            return new Part[0];
        }

        Vector2? fuelTurn; bool fuelOn;
        public void OpenFuel()
        {
            if (view == null || !hasCraft) return;
            Arm(false, false, false); SetCloseUp(null); Select(null); page = Page.Fuel; ResetScroll(); tankPicked = null; usedTanks.Clear();
            // Head-on, a plane's tanks hide behind each other.
            if (!fuelOn && !Upright && Mathf.Abs(yaw) < 1 && Mathf.Abs(pitch) < 1) { fuelTurn = new Vector2(yaw, pitch); Turn(-50, 18); }
            fuelOn = true; FindTanks(); FuelView();
        }
        // Whatever leads away from the page, the plain picture and its old angle come back.
        void FuelLeft()
        {
            if (!fuelOn || page == Page.Fuel) return;
            if (dragged != null) { GUIUtility.hotControl = 0; EndDrag(); }
            fuelOn = false; FuelView();
            if (fuelTurn != null && Mathf.Abs(yaw + 50) < 0.01f && Mathf.Abs(pitch - 18) < 0.01f) Turn(fuelTurn.Value.x, fuelTurn.Value.y);
            fuelTurn = null;
        }

        void FuelView()
        {
            if (view == null) return;
            if (!fuelOn) { view.SetFuel(null, Vector3.up); view.SetDim(CloseUpWeapons); DrawView(); return; }
            var picked = PickedTank; var drawn = tanks.Concat(hiddenTanks).ToList(); var has = new HashSet<Part>(drawn.SelectMany(t => t.Parts));
            view.SetDim(parts.Where(p => !has.Contains(p)));
            view.SetFuel(drawn.SelectMany(t => t.Parts.Where(p => p != null).Select(p => new CraftView.Level { Part = p, Share = ShareOf(p.Resources.Cast<PartResource>().Where(IsFuel)), Picked = t == picked })).ToList(),
                root.transform.InverseTransformDirection(Upright ? nose : dorsal));
            DrawView();
        }

        class FuelStep { public PartResource Tank; public double Before, After; }
        readonly List<List<FuelStep>> fuelUndo = new List<List<FuelStep>>(), fuelRedo = new List<List<FuelStep>>();
        List<FuelStep> fuelWas; Tank dragged;

        bool FuelLocked() { if (Blocked()) return true; if (Editable) return false; Say(lockedReason); return true; }
        string TankWord => PickedTank != null ? "TANK" : "ALL TANKS";
        // Hangar: sets the picked tank, or every tank, to a share of full. Flight: only sets the level REFUEL will bring it to.
        public void FillTo(float share)
        {
            if (FuelLocked()) return;
            var list = Chosen.ToList(); if (list.Count == 0) { Say("NO TANKS"); return; }
            if (!Studio) { SetGoals(list.SelectMany(t => t.Fuels), r => share); GoalSaid(); return; }
            ChangeFuel(list, r => r.maxAmount * Mathf.Clamp01(share), TankWord + " AT " + Percent(share));
        }
        public void StepGoal(float step)
        {
            if (FuelLocked()) return;
            if (tanks.Count == 0) { Say("NO TANKS"); return; }
            SetGoals(Chosen.SelectMany(t => t.Fuels), r => Mathf.Round(((float)(goals[r] / r.maxAmount) + step) * 100) / 100f); GoalSaid();
        }
        void GoalSaid() => Say(TankWord + " SET TO " + Percent(GoalShare(Chosen.SelectMany(t => t.Fuels))) + (FuelDue ? ", PRESS REFUEL" : ""));
        void SetGoals(IEnumerable<PartResource> fuels, Func<PartResource, float> to)
        {
            var v = FlightGlobals.ActiveVessel; var rt = root.transform; Library.Prints(parts, rt, entry);
            foreach (var r in fuels.ToList()) { float share = Mathf.Clamp01(to(r)); goals[r] = r.maxAmount * share; Rearm.SetGoal(v, r.part, Library.Print(r.part, rt), r.resourceName, share); }
            foreach (var t in tanks) t.Goal = GoalShare(t.Fuels);
        }
        // Closer than half a percent counts as there, as engines may be idling.
        public static bool Adrift(double now, double goal, double full) => Math.Abs(now - goal) > full * 0.005;
        bool FuelDue => tanks.SelectMany(t => t.Fuels).Any(r => goals.ContainsKey(r) && Adrift(r.amount, goals[r], r.maxAmount));
        // Fills what is below its set level and drains what is above it.
        public void FuelGo()
        {
            if (FuelLocked()) return;
            if (tanks.Count == 0) { Say("NO TANKS"); return; }
            if (!FuelDue) { Say("TANKS ARE AT THEIR SET LEVELS"); return; }
            ChangeFuel(tanks, r => goals.ContainsKey(r) ? goals[r] : r.amount, null); Say("REFUELED TO " + Percent(ShareOf(tanks.SelectMany(t => t.Fuels))));
        }
        void ChangeFuel(IEnumerable<Tank> list, Func<PartResource, double> to, string say)
        {
            fuelWas = list.SelectMany(t => t.Fuels).Select(r => new FuelStep { Tank = r, Before = r.amount }).ToList();
            foreach (var s in fuelWas) s.Tank.amount = Math.Min(to(s.Tank), s.Tank.maxAmount);
            FuelDone(say);
        }

        // Records the change for undo and tells the game and other players.
        void FuelDone(string say)
        {
            var step = fuelWas ?? new List<FuelStep>(); fuelWas = null; step.RemoveAll(s => s.Tank.part == null);
            foreach (var s in step) s.After = s.Tank.amount;
            step.RemoveAll(s => Math.Abs(s.After - s.Before) < 1e-9);
            if (step.Count > 0) { fuelUndo.Add(step); fuelRedo.Clear(); if (fuelUndo.Count > 50) fuelUndo.RemoveAt(0); }
            FuelSent(step); FuelView(); Say(say);
        }
        // Released anywhere, even with the page left or the window hidden, a dragged bar counts as set.
        public void EndDrag() { if (dragged == null) return; var t = dragged; dragged = null; if (!hasCraft) fuelWas = null; else if (Studio) FuelDone(TankWord + " AT " + Percent(t.Share)); else GoalSaid(); }
        void FuelSent(List<FuelStep> step)
        {
            if (step.Count == 0) return;
            if (Studio) { GameEvents.onEditorShipModified.Fire(EditorLogic.fetch.ship); EditorOps.Commit(); return; }
            Lmp.SendCraft(FlightGlobals.ActiveVessel);
        }
        void UndoFuel(bool back)
        {
            var from = back ? fuelUndo : fuelRedo;
            if (FuelLocked()) return;
            if (from.Count == 0) { Say(back ? "NOTHING TO UNDO" : "NOTHING TO REDO"); return; }
            var step = from[from.Count - 1]; from.RemoveAt(from.Count - 1);
            if (step.Any(s => s.Tank.part == null || !parts.Contains(s.Tank.part))) { fuelUndo.Clear(); fuelRedo.Clear(); Say("TANKS CHANGED, UNDO CLEARED"); return; }
            foreach (var s in step) s.Tank.amount = Math.Min(back ? s.Before : s.After, s.Tank.maxAmount);
            (back ? fuelRedo : fuelUndo).Add(step); FuelSent(step); FuelView(); Say(back ? "UNDONE" : "REDONE");
        }

        void StepTank(int d)
        {
            // One place in the cycle stands for every tank.
            int at = tanks.IndexOf(PickedTank) + 1, n = tanks.Count + 1; at = (at + d + n) % n;
            PickTank(at == 0 ? null : tanks[at - 1]);
        }

        string FuelTotal
        {
            get
            {
                double now = 0, full = 0; foreach (var r in tanks.SelectMany(t => t.Fuels)) { now += r.amount * r.info.density; full += r.maxAmount * r.info.density; }
                return full < 10 ? (now * 1000).ToString("0") + " of " + (full * 1000).ToString("0") + " kg" : now.ToString("0.0") + " of " + full.ToString("0.0") + " t";
            }
        }

        // In flight a tank waiting for REFUEL shows both levels.
        string MarkOf(Part p)
        {
            var fuels = p.Resources.Cast<PartResource>().Where(IsFuel).ToList(); string now = Percent(ShareOf(fuels));
            return !Studio && fuels.Any(r => goals.ContainsKey(r) && Adrift(r.amount, goals[r], r.maxAmount)) ? now + ">" + Percent(GoalShare(fuels)) : now;
        }
        // Levels beside the tanks on the picture; where two would overlap, the bigger tank's shows.
        void DrawFuelMarks()
        {
            var taken = new List<Rect>(); var picked = PickedTank; var e = Event.current;
            foreach (var t in tanks.OrderByDescending(t => t == picked))
                foreach (var p in t.Parts)
                {
                    Vector3 mid; if (p == null || !view.FuelCentre(p, out mid)) continue;
                    var uv = view.ToScreen(mid); string say = MarkOf(p);
                    var r = new Rect(screen.x + uv.x * screen.width - (say.Length * CharW + 6) / 2, screen.y + uv.y * screen.height - 8, say.Length * CharW + 6, 16);
                    if (!screen.Contains(r.min) || !screen.Contains(r.max) || taken.Any(x => x.Overlaps(r))) continue;
                    taken.Add(r);
                    var keep = GUI.color; GUI.color = new Color(0, 0, 0, 0.8f); GUI.DrawTexture(r, Texture2D.whiteTexture); GUI.color = keep;
                    Label(r, say, t == picked || t.Share <= 0.25f ? textMidAmber : textMid);
                }
            if (painting || e.type != EventType.MouseDown || e.button != 0 || !screen.Contains(e.mousePosition)) return;
            var hit = view.FuelAt(view.RayAt(new Vector2((e.mousePosition.x - screen.x) / screen.width, (e.mousePosition.y - screen.y) / screen.height)));
            var on = hit == null ? null : tanks.FirstOrDefault(t => t.Parts.Contains(hit));
            if (on != null) { PickTank(on == picked ? null : on); e.Use(); }
            else if (picked != null && Studio) { PickTank(null); e.Use(); }
        }

        const float TankRow = 40;
        void DrawFuel()
        {
            if (Studio) DrawFuelMarks();
            if (!Studio) { FlightBar(); DrawFuelMarks(); return; }
            var inner = new Rect(side.x + 8, side.y + 6, side.width - 16, side.height - 12); var picked = PickedTank;
            Label(new Rect(inner.x, inner.y, inner.width, 18), "FUEL  " + Percent(ShareOf(tanks.SelectMany(t => t.Fuels))), text);
            Label(new Rect(inner.x, inner.y, inner.width, 18), FuelTotal, textRightDim);
            Label(new Rect(inner.x, inner.y + 20, inner.width, 18), tanks.Count == 0 ? "This craft has no fuel tanks" : "Drag a bar, or fill " + (picked != null ? "the picked tank:" : "every tank:"), textDim);
            if (tanks.Count == 0) return;
            float top = 72;
            float half = (inner.width - 16) / 2;
            if (tankTwins)
            {
                var tick = new Rect(inner.x, inner.y + 68, half, 18); top = 94;
                TickBox(new Rect(tick.x + 2, tick.y + 3, 12, 12), TankSym, false);
                Label(new Rect(tick.x + 20, tick.y, tick.width - 20, 18), "Symmetry", TankSym ? textAmber : textDim);
                Hint(tick, "Ticked, matching tanks change together; unticked, each has its own bar");
                if (GUI.Button(tick, GUIContent.none, GUIStyle.none)) ToggleTankSym();
            }
            if (emptyTanks > 0)
            {
                var tick = new Rect(inner.x + (tankTwins ? half : 0), inner.y + 68, half, 18); top = 94;
                TickBox(new Rect(tick.x + 2, tick.y + 3, 12, 12), showEmpty, false);
                Label(new Rect(tick.x + 20, tick.y, tick.width - 20, 18), "Show " + emptyTanks + (emptyTanks == 1 ? " empty tank" : " empty tanks"), showEmpty ? textAmber : textDim);
                Hint(tick, "Tanks left empty have no bar here, and Fill leaves them empty, until this is ticked");
                if (GUI.Button(tick, GUIContent.none, GUIStyle.none)) ShowEmpty = !showEmpty;
            }
            float w = (inner.width - 12) / 4; var set = new[] { 1f, 0.75f, 0.5f, 0f }; var names = new[] { "Fill", "75%", "50%", "Empty" };
            for (int i = 0; i < 4; i++)
                if (Btn(new Rect(inner.x + i * (w + 4), inner.y + 42, w, 20), names[i], (i == 0 ? "Fill " : i == 3 ? "Empty " : "Set to " + names[i] + ": ") + (picked != null ? "the picked tank" : "every tank"))) FillTo(set[i]);
            var area = new Rect(inner.x, inner.y + top, inner.width, inner.height - top); var e = Event.current;
            scroll = GUI.BeginScrollView(area, scroll, new Rect(0, 0, area.width - 14, tanks.Count * TankRow), false, true, GUIStyle.none, GUI.skin.verticalScrollbar);
            float width = area.width - 18; int id = GUIUtility.GetControlID(FocusType.Passive);
            for (int i = 0; i < tanks.Count; i++)
            {
                var t = tanks[i]; float y = i * TankRow, share = t.Share; bool on = t == picked;
                Label(new Rect(3, y + 1, width - 50, 18), Short(t.Name, (int)((width - 56) / CharW)), on ? textAmber : text);
                Label(new Rect(3, y + 1, width - 6, 18), Percent(share), share <= 0.25f ? textAmberRight : textRightDim);
                var bar = new Rect(3, y + 21, width - 6, 12); Gauge(bar, share, share <= 0.25f || on);
                var grab = new Rect(bar.x, bar.y - 3, bar.width, bar.height + 6);
                if (painting) continue;
                if (e.type == EventType.MouseDown && e.button == 0 && grab.Contains(e.mousePosition) && !FuelLocked())
                {
                    tankPicked = t.Parts[0]; GUIUtility.hotControl = id; StartDrag(t, bar);
                }
                else if (e.type == EventType.MouseDown && e.button == 0 && new Rect(0, y, width, 20).Contains(e.mousePosition)) { PickTank(on ? null : t); e.Use(); }
                else if (dragged != null && dragged.Parts[0] == t.Parts[0] && e.type == EventType.MouseDrag) { DragTo(bar, e.mousePosition.x); e.Use(); }
            }
            GUI.EndScrollView();
            if (dragged != null && !painting && e.rawType == EventType.MouseUp) { GUIUtility.hotControl = 0; EndDrag(); }
        }
        void StartDrag(Tank t, Rect bar) { dragged = t; fuelWas = t.Fuels.Select(r => new FuelStep { Tank = r, Before = r.amount }).ToList(); DragTo(bar, Event.current.mousePosition.x); Event.current.Use(); }
        static void Gauge(Rect bar, float share, bool amber)
        {
            var keep = GUI.color; GUI.color = Dim; GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = Color.black; GUI.DrawTexture(new Rect(bar.x + 1, bar.y + 1, bar.width - 2, bar.height - 2), Texture2D.whiteTexture);
            GUI.color = amber ? Amber : Green; GUI.DrawTexture(new Rect(bar.x + 2, bar.y + 2, (bar.width - 4) * share, bar.height - 4), Texture2D.whiteTexture); GUI.color = keep;
        }

        // On the runway one bar sets the level for the picked tank or all of them, starting from the hangar's; REFUEL and REARM go by it.
        void FlightBar()
        {
            if (tanks.Count == 0) return;
            var t = PickedTank ?? new Tank { Parts = tanks.SelectMany(x => x.Parts).ToList(), Goal = GoalShare(tanks.SelectMany(x => x.Fuels)) };
            var bar = new Rect(screen.center.x - 110, screen.y + 46, 220, 14); var e = Event.current;
            float now = t.Share, set = t.Goal ?? now; Gauge(bar, now, PickedTank != null || now <= 0.25f);
            float x0 = bar.x + 2 + (bar.width - 4) * Mathf.Min(now, set), x1 = bar.x + 2 + (bar.width - 4) * Mathf.Max(now, set), mark = bar.x + 2 + (bar.width - 4) * set; var keep = GUI.color;
            // The part REFUEL will fill or drain.
            GUI.color = set > now ? new Color(1, 1, 1, 0.3f) : new Color(0, 0, 0, 0.6f); GUI.DrawTexture(new Rect(x0, bar.y + 2, x1 - x0, bar.height - 4), Texture2D.whiteTexture);
            GUI.color = Color.white; GUI.DrawTexture(new Rect(mark - 2, bar.y - 4, 4, bar.height + 8), Texture2D.whiteTexture); GUI.color = keep;
            Label(Mid(bar.yMax + 4), "SET TO " + Percent(set), FuelDue ? textMidAmber : textMidDim);
            Hint(bar, "Drag the white mark to the level you want, then press REFUEL");
            if (painting) return;
            if (e.type == EventType.MouseDown && e.button == 0 && new Rect(bar.x - 4, bar.y - 4, bar.width + 8, bar.height + 8).Contains(e.mousePosition) && !FuelLocked())
            { GUIUtility.hotControl = GUIUtility.GetControlID(FocusType.Passive); StartDrag(t, bar); }
            else if (dragged != null && e.type == EventType.MouseDrag) { DragTo(bar, e.mousePosition.x); e.Use(); }
            else if (dragged != null && e.rawType == EventType.MouseUp) { GUIUtility.hotControl = 0; EndDrag(); }
        }
        // Bars move in steps of 1%.
        void DragTo(Rect bar, float x)
        {
            float share = Mathf.Round(Mathf.Clamp01((x - bar.x - 2) / (bar.width - 4)) * 100) / 100f;
            if (!Studio) { SetGoals(dragged.Fuels, r => share); return; }
            foreach (var r in dragged.Fuels) r.amount = r.maxAmount * share;
            FuelView();
        }

        // Flight keys, right side: refuel, step the level, and step through the tanks.
        void FuelKeys()
        {
            var t = PickedTank; bool any = tanks.Count > 0; string what = t != null ? "the picked tank" : "every tank";
            Osb(5, any ? "REFUEL" : null, "Bring every tank to its set level: fills what is below it and drains what is above it", any && FuelDue, FuelGo);
            Osb(6, any ? "+10%" : null, "Set " + what + " a tenth higher", false, () => StepGoal(0.1f));
            Osb(7, any ? "-10%" : null, "Set " + what + " a tenth lower", false, () => StepGoal(-0.1f));
            Osb(8, any ? "PREV\nTANK" : null, "Pick the tank before this one", false, () => StepTank(-1));
            Osb(9, any ? "NEXT\nTANK" : null, "Pick the next tank; after the last, every tank again", false, () => StepTank(1));
        }
    }
}
