using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using KSP.UI.Screens;
using UnityEngine;

namespace BDALoadouts
{
    // Rearming on the ground. New weapons are coupled to their mount like a docking, which LMP already syncs.
    public static class Rearm
    {
        public static int Busy;
        static float busyUntil; // a part that failed to load must not hold rearming for good

        public static string BlockReason(Vessel v)
        {
            if (v == null) return "NO CRAFT";
            if (Busy > 0 && Time.realtimeSinceStartup > busyUntil) { Debug.LogWarning("[BDALoadouts] rearm timed out"); Busy = 0; }
            if (Busy > 0) return "REARMING...";
            if (v.packed) return "CRAFT NOT LOADED";
            var lmp = Lmp.LockProblem(v); if (lmp != null) return lmp;
            if (!v.Landed && !v.Splashed) return "LAND TO REARM";
            if (v.srfSpeed > 0.5) return "STOP TO REARM";
            if (Bases.At(v) == null) return "RETURN TO KSC OR A RUNWAY";
            if (CompetitionRunning()) return "BDA COMPETITION RUNNING";
            return null;
        }

        static Type competition;
        static bool CompetitionRunning()
        {
            try
            {
                var t = competition ?? (competition = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "BDArmory")?.GetType("BDArmory.Competition.BDACompetitionMode"));
                var inst = t?.GetField("Instance")?.GetValue(null); if (inst == null) return false;
                return (bool)t.GetField("competitionIsActive").GetValue(inst) || (bool)t.GetField("competitionStarting").GetValue(inst);
            }
            catch { return false; }
        }

        public static int Apply(Vessel v, List<KeyValuePair<Slot, WeaponInfo>> changes, Quaternion craftRot, Vector3 nose, Func<Slot, WeaponInfo, Trim> trimOf, Action<Slot, WeaponInfo, Part> placed, Action<List<Part>> built, bool refueling)
        {
            if (BlockReason(v) != null || Addon.Instance == null) return 0;
            Lmp.BeginRearm(v);
            busyUntil = Time.realtimeSinceStartup + 30f;
            foreach (var kv in changes)
            {
                if (kv.Key.Weapon != null) { Remove(kv.Key.Weapon); kv.Key.Weapon = null; kv.Key.Info = null; }
                if (kv.Value != null) Addon.Instance.StartCoroutine(SpawnStore(v, kv.Key, kv.Value, craftRot, nose, trimOf(kv.Key, kv.Value), placed, built));
            }
            Addon.Instance.StartCoroutine(Announce(v, refueling, changes.Select(kv => kv.Key.Host).Distinct().ToList()));
            return changes.Count;
        }

        // Disarmed and unhooked first, as warheads such as EMP fire when destroyed. Parts under it go first, or they would fall as debris.
        static void Remove(Part w)
        {
            var all = CustomStores.Subtree(w); all.Reverse();
            foreach (var x in all)
            {
                foreach (var m in x.Modules.Cast<PartModule>())
                {
                    var f = m.GetType().GetField("Armed", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    if (f != null && f.FieldType == typeof(bool)) f.SetValue(m, false);
                }
                // Empty, not null: KSP calls it unchecked, and a failure there skips the rest of the part's clean-up.
                x.OnJustAboutToBeDestroyed = delegate { };
                x.Die();
            }
        }

        // REARM sends its final snapshot after refueling.
        static IEnumerator Announce(Vessel v, bool refueling, List<Part> hosts)
        {
            yield return null;
            while (Busy > 0) yield return null;
            RefreshMounts(v, hosts);
            if (refueling) yield break;
            yield return new WaitForSeconds(0.5f);
            Lmp.SendCraft(v);
        }

        // Rotary racks and bays keep their own list of carried weapons, and the weapon manager links each missile to its rack.
        public static void RefreshMounts(Vessel v, IEnumerable<Part> hosts)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (var h in hosts)
                if (h != null)
                    foreach (var m in h.Modules)
                        Call(m, m.GetType().GetMethod("UpdateMissileChildren", any, null, Type.EmptyTypes, null));
            if (v == null) return;
            foreach (var m in v.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.GetType().Name == "MissileFire"))
                foreach (var n in new[] { "SetRotaryRails", "SetDeployableRails" })
                    Call(m, m.GetType().GetMethod(n, any, null, Type.EmptyTypes, null));
        }

        static void Call(object o, MethodInfo mi)
        {
            if (mi == null) return;
            try { mi.Invoke(o, null); }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] " + mi.Name + " failed: " + (e.InnerException ?? e).Message); }
        }

        // The store's top part on its station, then each further part of a custom store on its saved parent.
        static IEnumerator SpawnStore(Vessel v, Slot s, WeaponInfo w, Quaternion craftRot, Vector3 nose, Trim trim, Action<Slot, WeaponInfo, Part> placed, Action<List<Part>> built)
        {
            Busy++;
            try
            {
                var cs = w.Custom; var made = new List<Part>(); bool mir = CustomStores.Mirrored(cs, s);
                var host = s.Host; var hostNode = s.HostNode;
                yield return Spawn(v, host, hostNode, s.Type == SlotType.Surface, w.Part, cs != null ? cs.Parts[0] : s.State, w.Title, () =>
                {
                    var rt = host.vessel.rootPart.transform; return Fit.Pose(s, w.Part, rt.rotation, rt.up, trim);
                }, Fit.Pose(s, w.Part, craftRot, nose, trim), made);
                if (made.Count == 0) yield break;
                placed?.Invoke(s, w, made[0]);
                for (int i = 1; cs != null && i < cs.Parts.Count; i++)
                {
                    var n = cs.Parts[i]; var parent = made[CustomStores.Parent(n)]; var root = made[0]; bool srf = CustomStores.Srf(n);
                    var ap = PartLoader.getPartInfoByName(n.GetValue("part"));
                    Func<WeaponPose> at = () => CustomStores.Place(root, n, mir);
                    int had = made.Count;
                    if (root == null || parent == null) yield break;
                    yield return Spawn(v, parent, srf ? null : parent.FindAttachNode(n.GetValue("parentNode")), srf, ap, n, w.Title, at, at(), made);
                    // An incomplete store comes off again, so the station reads empty and REARM can retry it.
                    if (made.Count == had) { if (root != null && root.State != PartStates.DEAD) Remove(root); yield break; }
                }
                built?.Invoke(made);
            }
            finally { if (Busy > 0) Busy--; }
        }

        static int lastSpawnFrame = -1;

        static IEnumerator Spawn(Vessel v, Part host, AttachNode hostNode, bool surface, AvailablePart ap, ConfigNode state, string title, Func<WeaponPose> poseNow, WeaponPose pose, List<Part> made)
        {
            Busy++;
            try
            {
                if (Lmp.Online)
                {
                    while (lastSpawnFrame == Time.frameCount) yield return null;
                    if (v == null || v != FlightGlobals.ActiveVessel || !v.loaded || host == null || host.vessel != v || Lmp.LockProblem(v) != null) yield break;
                    lastSpawnFrame = Time.frameCount;
                    pose = poseNow();
                }
                var state0 = HighLogic.CurrentGame.flightState;
                var pps = new ProtoPartSnapshot(CustomStores.WithState(Snapshot(ap.partPrefab), state), v.protoVessel, HighLogic.CurrentGame);
                if (pps.flightID == 0 || state0.ContainsFlightID(pps.flightID)) pps.flightID = ShipConstruction.GetUniqueFlightID(state0);
                pps.parentIdx = 0; pps.position = pose.Pos; pps.rotation = pose.Rot;
                pps.stageIndex = 0; pps.defaultInverseStage = 0; pps.seqOverride = -1; pps.inStageIndex = -1;
                pps.attachMode = surface ? 1 : 0; pps.attached = false;
                var p = pps.Load(v, false);
                p.transform.SetPositionAndRotation(pose.Pos, pose.Rot);
                p.missionID = host.missionID;

                // Adapted from BDArmory's ModuleMissileRearm (CC BY-SA): briefly its own vessel, with colliders off.
                var cols = p.GetComponentsInChildren<Collider>(false);
                CollisionManager.IgnoreCollidersOnVessel(v, cols);
                foreach (var c in cols) c.enabled = false;
                p.physicalSignificance = Part.PhysicalSignificance.NONE;
                p.PromoteToPhysicalPart();
                p.Unpack();
                p.InitializeModules();
                var nv = p.gameObject.AddComponent<Vessel>();
                nv.id = Guid.NewGuid();
                if (nv.Initialize())
                {
                    nv.vesselName = title; nv.IgnoreGForces(10);
                    nv.currentStage = StageManager.RecalculateVesselStaging(nv);
                    p.setParent();
                }
                while (p != null && !p.started && p.State != PartStates.DEAD) yield return new WaitForFixedUpdate();
                // The pylon may have broken off, or the craft changed hands, while the part was starting.
                if (p == null || p.State == PartStates.DEAD || host == null || host.State == PartStates.DEAD || host.vessel != v || !v.loaded || Lmp.LockProblem(v) != null)
                {
                    Debug.LogWarning("[BDALoadouts] rearm aborted for " + ap.name);
                    if (p != null && p.State != PartStates.DEAD) Remove(p);
                    yield break;
                }

                pose = poseNow();
                p.transform.SetPositionAndRotation(pose.Pos, pose.Rot);
                if (p.rb != null && host.rb != null) { p.rb.velocity = host.rb.velocity; p.rb.angularVelocity = host.rb.angularVelocity; }
                if (surface && p.srfAttachNode != null)
                { p.attachMode = AttachModes.SRF_ATTACH; p.srfAttachNode.attachedPart = host; }
                else
                {
                    p.attachMode = AttachModes.STACK;
                    var pn = pose.NodeId == "srfAttach" ? p.srfAttachNode : p.FindAttachNode(pose.NodeId);
                    if (pn != null) pn.attachedPart = host;
                    if (hostNode != null) hostNode.attachedPart = p;
                }
                Lmp.Couple(p, host);
                // Couple clears the craft's staging icons; docking puts them back the same way.
                host.vessel.ResumeStaging(); RedrawGauges(host.vessel);
                foreach (var c in cols) if (c != null) c.enabled = true;
                // Turning a collider off and on forgets its ignore pairs; parts of one craft must not collide, as at launch.
                CollisionManager.IgnoreCollidersOnVessel(host.vessel, cols.Where(c => c != null).ToArray());
                made.Add(p);
                Debug.Log("[BDALoadouts] rearmed " + ap.name + " on " + host.partInfo.name);
            }
            finally { if (Busy > 0) Busy--; }
        }

        // Fuel of a store just put on. True: REARM brought it back, so it gets its old level. False: its own level becomes the one to refill to. Null: undo.
        public static void Levels(Vessel v, CraftEntry e, List<Part> store, bool? back)
        {
            if (v == null || v.rootPart == null) return;
            var rt = v.rootPart.transform; Library.Prints(v.parts, rt, e);
            foreach (var p in store)
            {
                if (p == null) continue;
                uint id = Library.Print(p, rt);
                foreach (PartResource r in p.Resources)
                {
                    double want;
                    if (back == false) SetGoal(v, p, id, r.resourceName, null);
                    if (back == false || !e.FuelLevel(p.persistentId, id, r.resourceName, out want)) want = r.amount;
                    else if (back == true) r.amount = Goal(v, p, id, r, e);
                    e.SetFuel(p.persistentId, id, r.resourceName, want);
                }
            }
        }

        // A part's right-click settings and action groups, ready to put on its replacement.
        public static Action<Part> Settings(Part from)
        {
            string name = from.partInfo.name; var todo = new List<Action<Part>>();
            for (int i = 0; i < from.Modules.Count; i++)
            {
                int at = i; var m = from.Modules[i]; string kind = m.moduleName; if (kind == "TweakScale") continue;
                foreach (BaseField f in m.Fields)
                {
                    if (!f.isPersistant || !f.guiActiveEditor) continue;
                    string field = f.name; var value = f.GetValue(m); if (value == null || !(value is string || value.GetType().IsPrimitive)) continue;
                    todo.Add(p => { var x = at < p.Modules.Count ? p.Modules[at] : null; if (x != null && x.moduleName == kind) x.Fields[field]?.SetValue(value, x); });
                }
                foreach (BaseAction a in m.Actions)
                {
                    string act = a.name; var g = a.actionGroup;
                    todo.Add(p => { var x = at < p.Modules.Count ? p.Modules[at] : null; if (x == null || x.moduleName != kind) return; var b = x.Actions[act]; if (b != null) b.actionGroup = g; });
                }
            }
            return p => { if (p == null || p.partInfo.name != name) return; foreach (var t in todo) try { t(p); } catch (Exception e) { Debug.LogWarning("[BDALoadouts] setting not kept: " + e.Message); } };
        }

        // What a store's parts hold, and the levels REARM and REFUEL keep for them, so its replacement can take them over.
        public class Load { public string Part, Resource; public int Index; public double Amount; public double? Launch; public float? Set; }
        public static List<Load> Note(Vessel v, CraftEntry e, List<Part> store)
        {
            var rt = v.rootPart.transform; Library.Prints(v.parts, rt, e); var l = new List<Load>();
            for (int i = 0; i < store.Count; i++) foreach (PartResource r in store[i].Resources)
            {
                uint id = Library.Print(store[i], rt); double want; float share;
                l.Add(new Load { Part = store[i].partInfo.name, Resource = r.resourceName, Index = i, Amount = r.amount, Launch = e.FuelLevel(store[i].persistentId, id, r.resourceName, out want) ? want : (double?)null,
                    Set = Goals.TryGetValue(v.id + "|id" + store[i].persistentId + "|" + r.resourceName, out share) || Goals.TryGetValue(v.id + "|" + id + "|" + r.resourceName, out share) ? share : (float?)null });
            }
            return l;
        }
        public static void GiveBack(Vessel v, CraftEntry e, List<Part> store, List<Load> had)
        {
            if (v == null || v.rootPart == null) return;
            var rt = v.rootPart.transform; Library.Prints(v.parts, rt, e);
            foreach (var h in had)
            {
                var p = h.Index < store.Count ? store[h.Index] : null; if (p == null || p.partInfo.name != h.Part) continue;
                var r = p.Resources[h.Resource]; if (r == null) continue;
                uint id = Library.Print(p, rt); r.amount = Math.Min(h.Amount, r.maxAmount);
                e.SetFuel(p.persistentId, id, h.Resource, h.Launch ?? r.amount); SetGoal(v, p, id, h.Resource, h.Set);
            }
            Recount(v);
        }

        // Shares of full set on the flight fuel page, by vessel and then part id or print. Gone with the scene, so a revert starts from the hangar's levels.
        public static readonly Dictionary<string, float> Goals = new Dictionary<string, float>();
        public static void SetGoal(Vessel v, Part p, uint print, string resource, float? share)
        {
            foreach (var key in new[] { v.id + "|id" + p.persistentId + "|" + resource, v.id + "|" + print + "|" + resource })
                if (share != null) Goals[key] = share.Value; else Goals.Remove(key);
        }
        // How much a part should hold after refuelling: as set on the fuel page, else as launched, else its config's share of full.
        public static double Goal(Vessel v, Part p, uint print, PartResource r, CraftEntry e)
        {
            float share; double want;
            if (Goals.Count > 0 && (Goals.TryGetValue(v.id + "|id" + p.persistentId + "|" + r.resourceName, out share) || Goals.TryGetValue(v.id + "|" + print + "|" + r.resourceName, out share))) return r.maxAmount * share;
            if (e.FuelLevel(p.persistentId, print, r.resourceName, out want)) return Math.Min(want, r.maxAmount);
            var pre = p.partInfo.partPrefab.Resources[r.resourceName];
            return pre != null && pre.maxAmount > 0 ? r.maxAmount * Math.Min(1, pre.amount / pre.maxAmount) : r.maxAmount;
        }

        // Fills resources and reloadable rails to their set or launch levels, never lowering any. Returns how many were topped up.
        public static int Refuel(Vessel v, CraftEntry e)
        {
            var rt = v.rootPart.transform; Library.Prints(v.parts, rt, e); int n = 0;
            foreach (var p in v.parts)
            {
                uint id = Library.Print(p, rt);
                foreach (PartResource r in p.Resources)
                {
                    double want = Goal(v, p, id, r, e);
                    if (r.amount < want - 1e-6) { r.amount = want; n++; }
                }
                foreach (PartModule m in p.Modules)
                {
                    if (m.moduleName != "ModuleMissileRearm") continue;
                    var have = m.Fields["railAmmo"]; var most = m.Fields["maxAmmo"]; if (have == null || most == null) continue;
                    try
                    {
                        double a = Convert.ToDouble(have.GetValue(m)), b = Convert.ToDouble(most.GetValue(m));
                        if (a < b) { have.SetValue(Convert.ChangeType(b, have.FieldInfo.FieldType), m); n++; }
                    }
                    catch (Exception x) { Debug.LogWarning("[BDALoadouts] rail reload failed: " + x.Message); }
                }
            }
            return n;
        }

        const BindingFlags AnyMember = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        // Every BDA bar on the staging icons (ammo, countermeasures, reload, heat) holds on to its old icon; cleared, each is drawn again at its present level.
        public static void RedrawGauges(Vessel v)
        {
            foreach (var m in v.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.moduleName == "BDStagingAreaGauge" && m.part.stackIcon != null).ToList())
                try { m.GetType().GetMethod("ForceRedraw", AnyMember)?.Invoke(m, null); }
                catch (Exception x) { Debug.LogWarning("[BDALoadouts] gauge redraw failed: " + x.Message); }
        }

        // BDA's staging gauges go by its own count of flares and chaff, which it takes at launch and adds up again only when parts come or go.
        public static void Recount(Vessel v)
        {
            try
            {
                foreach (var m in v.parts.SelectMany(p => p.Modules.Cast<PartModule>()).Where(m => m.moduleName == "CMDropper"))
                {
                    var r = m.GetType().GetMethod("GetCMResource", AnyMember)?.Invoke(m, null) as PartResource;
                    if (r != null) m.GetType().GetField("cmCount", AnyMember)?.SetValue(m, (int)r.amount);
                }
                (v.GetComponent("VesselCMDropperInfo") as MonoBehaviour)?.Invoke("DelayedCleanList", 0f);
            }
            catch (Exception x) { Debug.LogWarning("[BDALoadouts] countermeasure recount failed: " + x.Message); }
            RedrawGauges(v);
        }

        // Prefab state as a clean PART node, as BDA's ModuleMissileRearm.PartSnapshot builds it.
        static ConfigNode Snapshot(Part prefab)
        {
            var node = new ConfigNode("PART");
            var snap = new ProtoPartSnapshot(prefab, null)
            {
                attachNodes = new List<AttachNodeSnapshot>(), srfAttachNode = new AttachNodeSnapshot("attach,-1"),
                symLinks = new List<ProtoPartSnapshot>(), symLinkIdxs = new List<int>()
            };
            snap.Save(node);
            foreach (var k in new[] { "parent", "position", "rotation", "istg", "dstg", "sqor", "sidx", "attm", "srfN", "attN", "connected", "attached", "flag" }) node.RemoveValues(k);
            node.RemoveNodes("ACTIONS");
            foreach (var m in node.GetNodes("MODULE")) m.RemoveNodes("ACTIONS");
            return node;
        }
    }
}
