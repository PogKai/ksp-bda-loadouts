using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    public enum SlotType { Node, Surface }

    public class Slot
    {
        public Part Host;
        public SlotType Type;
        public string NodeId;
        public ManualPoint Point; // surface slots
        public int Rail = -1; // rotary rack rail; its point is rebuilt each scan as the drum turns
        public bool Manual => Type == SlotType.Surface && Rail < 0;
        // Parts this hardpoint may carry, by part name; null takes any store.
        public HashSet<string> Only;
        public bool Takes(WeaponInfo w) => Only == null || w != null && Only.Contains(w.Name);
        public Part Weapon;
        public WeaponInfo Info;
        public int Number;
        // Stable id for setup choices; On is false for a node shown only in setup mode; Auto marks a detected mount.
        public string Mount;
        public bool On = true, Auto;

        public ConfigNode State; // settings for the store about to go on
        public string Key => Type == SlotType.Node ? Host.persistentId + ":" + NodeId
            : Rail >= 0 ? Host.persistentId + "#rail" + Rail
            : Host.persistentId + "@" + Point.Pos.x.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + Point.Pos.y.ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + "," + Point.Pos.z.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);

        // False once the mount was deleted, lost the node or broke off the flying craft, until the next scan.
        public bool Alive => Host != null && (Type == SlotType.Surface || HostNode != null) && (!HighLogic.LoadedSceneIsFlight || Host.vessel == FlightGlobals.ActiveVessel);

        public AttachNode HostNode => Type == SlotType.Node ? Host.FindAttachNode(NodeId) : null;

        public Vector3 WorldPos => Type == SlotType.Node ? Host.transform.TransformPoint(HostNode.position) : Host.transform.TransformPoint(Point.Pos);

        // Points away from the host, toward where the weapon sits.
        public Vector3 WorldOut => (Type == SlotType.Node ? Host.transform.TransformDirection(HostNode.orientation) : Host.transform.TransformDirection(Point.Normal)).normalized;
    }

    public static class Scanner
    {
        const float SameSpot = 0.06f;

        // Every free attach node on the craft (setup mode shows them all); the stations are the ones with On set.
        public static List<Slot> Scan(IList<Part> parts, CraftEntry entry, Vector3 screenRight, Transform root, bool upright = false)
        {
            var slots = new List<Slot>();
            var ids = new HashSet<uint>(parts.Where(p => p != null).Select(p => p.persistentId));
            Learn(parts, entry, root, ids);
            Rebind(entry, root, ids, parts);
            var seen = new Dictionary<uint, int>();
            foreach (var p in parts)
            {
                if (p == null || p.partInfo == null || WeaponCatalog.IsStorePart(p)) continue;
                // Copies of a part stacked on one spot share a print; a count keeps their stations apart.
                uint pr = Library.Print(p, root); int copy; seen.TryGetValue(pr, out copy); seen[pr] = copy + 1;
                var print = pr + (copy > 0 ? "~" + (copy + 1) : "") + ":";
                // A weapon already on any part marks a hardpoint, which covers pylons from mods without BDA modules; the craft's file remembers it.
                foreach (var c in p.children)
                {
                    if (!WeaponCatalog.MarksStation(c) || c.attachMode != AttachModes.STACK) continue;
                    var hn = p.attachNodes.FirstOrDefault(n => n.attachedPart == c);
                    if (hn != null) entry.Nodes.Add(print + hn.id);
                }
                foreach (var c in p.children) { var at = NodeAt(p, c, entry); if (at != null && WeaponCatalog.MarksStation(c)) entry.Nodes.Add(print + at.id); }
                var rail = new HashSet<string>(RailNodes(p));
                var under = PylonNode(p, entry, print);
                foreach (var n in p.attachNodes)
                {
                    if (n.nodeType != AttachNode.NodeType.Stack) continue;
                    // Free, or holding a weapon; a node joining structure is not a candidate.
                    if (n.attachedPart != null && (n.attachedPart == p.parent || !WeaponCatalog.IsWeapon(n.attachedPart))) continue;
                    var id = print + n.id;
                    bool auto = rail.Contains(n.id) || entry.Nodes.Contains(id) || n == under;
                    var s = new Slot { Host = p, Type = SlotType.Node, NodeId = n.id, Mount = id, Auto = auto,
                        On = (auto || entry.Added.Contains(id)) && !entry.Disabled.Contains(id) };
                    Add(slots, s);
                }
                foreach (var rs in RotaryRails(p, root))
                {
                    rs.Mount = print + "#rail" + rs.Rail;
                    rs.On = !entry.Disabled.Contains(rs.Mount);
                    slots.Add(rs);
                }
                foreach (var mp in entry.Points)
                    if (mp.Host == p.persistentId)
                    {
                        var q = mp.CraftPos * 20f;
                        Add(slots, new Slot { Host = p, Type = SlotType.Surface, Point = mp, Auto = mp.Learned,
                            Mount = "pt@" + Mathf.RoundToInt(q.x) + "," + Mathf.RoundToInt(q.y) + "," + Mathf.RoundToInt(q.z) });
                    }
            }
            bool converted = false;
            // A store between two close stations counts once, for the station it was put on.
            var claimed = new HashSet<Part>();
            foreach (var s in slots.OrderBy(x => { uint id = entry.HeldId(x.Mount); return id != 0 && x.Host.children.Any(c => c.persistentId == id) ? 0 : 1; }))
            {
                s.Weapon = FindWeapon(s, entry);
                if (s.Weapon != null && !claimed.Add(s.Weapon)) s.Weapon = null;
                s.Info = WeaponCatalog.InfoOf(s.Weapon, entry.HeldName(s.Mount));
                // A type set before part lists existed becomes the list of stores of that type.
                Accepts a;
                if (entry.Types.TryGetValue(s.Mount, out a))
                {
                    if (a != Accepts.Any && !entry.Only.ContainsKey(s.Mount)) entry.Only[s.Mount] = new HashSet<string>(WeaponCatalog.All.Where(w => WeaponCatalog.Fits(w, a)).Select(w => w.Name));
                    entry.Types.Remove(s.Mount); converted = true;
                }
                HashSet<string> only; s.Only = entry.Only.TryGetValue(s.Mount, out only) && only.Count > 0 ? only : null;
            }
            // Stations are numbered left to right as seen head-on, like a real stores page; numbers set in setup come first.
            var on = slots.Where(s => s.On).ToList(); int n2;
            var taken = new HashSet<int>();
            foreach (var s in on) if (entry.Numbers.TryGetValue(s.Mount, out n2) && taken.Add(n2)) s.Number = n2;
            // In flight every station keeps its launch number, and numbers of stations lost since stay taken.
            if (HighLogic.LoadedSceneIsFlight)
            {
                foreach (var s in on) if (s.Number == 0 && entry.Launched.TryGetValue(s.Mount, out n2) && taken.Add(n2)) s.Number = n2;
                foreach (var kv in entry.Launched) if (!on.Any(x => x.Mount == kv.Key)) taken.Add(kv.Value);
            }
            int i = 1;
            foreach (var s in upright ? DownTheHull(on.Where(x => x.Number == 0), root) : on.Where(x => x.Number == 0).OrderBy(x => Vector3.Dot(x.WorldPos, screenRight)))
            { while (taken.Contains(i)) i++; s.Number = i; taken.Add(i); }
            if (converted) entry.Save();
            return slots;
        }

        // Top to bottom, and around the hull within each level. Stations within 20 cm of height share a level.
        static IEnumerable<Slot> DownTheHull(IEnumerable<Slot> slots, Transform root)
        {
            var sorted = slots.OrderByDescending(s => root.InverseTransformPoint(s.WorldPos).y).ToList();
            var level = new Dictionary<Slot, int>(); float top = 0; int n = -1;
            foreach (var s in sorted)
            {
                float y = root.InverseTransformPoint(s.WorldPos).y;
                if (n < 0 || top - y > 0.2f) { n++; top = y; }
                level[s] = n;
            }
            // Counted from the side the picture opens on; the 5 degrees keep one right at the start from landing last.
            return sorted.OrderBy(s => level[s]).ThenBy(s => { var p = root.InverseTransformPoint(s.WorldPos); return Mathf.Repeat(Mathf.Atan2(p.x, -p.z) * Mathf.Rad2Deg + 5f, 360f); }).ToList();
        }

        // Keeps the craft-frame copy current, so the point can be found again if its part is replaced.
        public static void Anchor(ManualPoint mp, Part host, Transform root)
        {
            mp.HostPrint = Library.Print(host, root);
            Vector3 at; Quaternion rot; Library.Place(host, root, out at, out rot); at += rot * mp.Pos;
            // Settings are filed under this spot, so it only follows a real move.
            if ((at - mp.CraftPos).magnitude > 0.02f) mp.CraftPos = at;
            mp.CraftNormal = (rot * mp.Normal).normalized;
        }

        // Surface-mounted weapons become points. A point whose part was replaced is reused when it sits at the same spot on the craft.
        static void Learn(IList<Part> parts, CraftEntry entry, Transform root, HashSet<uint> ids)
        {
            // A store the mod put on a station and the player then moved stays that station's.
            var held = new HashSet<uint>(entry.Held.Keys.Select(entry.HeldId));
            foreach (var p in parts)
            {
                if (p == null || p.partInfo == null || WeaponCatalog.IsStorePart(p) || IsRotary(p)) continue;
                foreach (var c in p.children)
                {
                    if (!WeaponCatalog.MarksStation(c) || c.attachMode == AttachModes.STACK || c.srfAttachNode == null || held.Contains(c.persistentId) || NodeAt(p, c, entry) != null) continue;
                    var world = c.transform.TransformPoint(c.srfAttachNode.position);
                    var pos = p.transform.InverseTransformPoint(world);
                    var nrm = p.transform.InverseTransformDirection(-c.transform.TransformDirection(Fit.MountDir(c.partInfo, c.srfAttachNode))).normalized;
                    var craftPos = root.InverseTransformPoint(world);
                    var mp = entry.Points.FirstOrDefault(m => m.Host == p.persistentId && (m.Pos - pos).magnitude < SameSpot)
                          ?? entry.Points.FirstOrDefault(m => !ids.Contains(m.Host) && (m.CraftPos - craftPos).magnitude < SameSpot);
                    if (mp == null) { mp = new ManualPoint { Learned = true }; entry.Points.Add(mp); }
                    if (mp.Host != p.persistentId) { mp.Host = p.persistentId; mp.Pos = pos; mp.Normal = nrm; }
                    Anchor(mp, p, root);
                }
            }
        }

        // Points whose part is gone move to whatever part now sits at the same spot; points with nothing there are kept for later.
        static void Rebind(CraftEntry entry, Transform root, HashSet<uint> ids, IList<Part> parts)
        {
            Dictionary<uint, Part> byPrint = null;
            foreach (var mp in entry.Points)
            {
                // Points on parts still here keep their craft-frame copy and fingerprint current.
                if (ids.Contains(mp.Host)) { var on = parts.FirstOrDefault(p => p != null && p.persistentId == mp.Host); if (on != null) Anchor(mp, on, root); continue; }
                if (mp.CraftNormal == Vector3.zero) continue;
                // Same part at the same place on the craft: the point keeps its spot on it.
                if (byPrint == null)
                {
                    byPrint = new Dictionary<uint, Part>();
                    foreach (var p in parts) if (p != null && p.partInfo != null && !WeaponCatalog.IsStorePart(p)) byPrint[Library.Print(p, root)] = p;
                }
                Part same;
                if (mp.HostPrint != 0 && byPrint.TryGetValue(mp.HostPrint, out same)) { mp.Host = same.persistentId; Anchor(mp, same, root); continue; }
                // In flight a point whose part was destroyed is lost, never moved onto a neighbour.
                if (HighLogic.LoadedSceneIsFlight) continue;
                var wp = root.TransformPoint(mp.CraftPos); var wn = root.TransformDirection(mp.CraftNormal).normalized;
                // Finds the saved spot's part again: the surface within 30 cm along the attach line, else the closest part.
                Part h = null;
                foreach (var dir in new[] { -wn, wn })
                {
                    h = Physics.RaycastAll(wp - dir * 0.3f, dir, 0.6f, 1, QueryTriggerInteraction.Collide).OrderBy(x => x.distance)
                        .Select(x => x.collider.GetComponentInParent<Part>()).FirstOrDefault(x => x != null && ids.Contains(x.persistentId) && !WeaponCatalog.IsStorePart(x) && !CraftView.IsDecal(x));
                    if (h != null) break;
                }
                if (h == null)
                    h = Physics.OverlapSphere(wp, 0.3f, 1, QueryTriggerInteraction.Collide)
                        .Select(c => new { c, p = c.GetComponentInParent<Part>() })
                        .Where(x => x.p != null && ids.Contains(x.p.persistentId) && !WeaponCatalog.IsStorePart(x.p) && !CraftView.IsDecal(x.p))
                        .OrderBy(x => (x.c.ClosestPointOnBounds(wp) - wp).sqrMagnitude).ThenBy(x => x.c.bounds.size.sqrMagnitude)
                        .Select(x => x.p).FirstOrDefault();
                if (h == null) continue;
                mp.Host = h.persistentId; mp.Pos = h.transform.InverseTransformPoint(wp); mp.Normal = h.transform.InverseTransformDirection(wn).normalized;
                Anchor(mp, h, root);
            }
        }

        static void Add(List<Slot> slots, Slot s)
        {
            if (s.Type == SlotType.Node && slots.Any(o => o.Type == SlotType.Node && o.Host == s.Host && o.NodeId == s.NodeId)) return;
            if (s.Type == SlotType.Surface && slots.Any(o => o.Type == SlotType.Surface && o.Host == s.Host && (o.Point.Pos - s.Point.Pos).magnitude < SameSpot)) return;
            slots.Add(s);
        }

        // A store with no stack node, hung by hand right at a free node of its mount, belongs to that node's station, unless a point already marks the spot.
        static AttachNode NodeAt(Part host, Part c, CraftEntry entry)
        {
            if (c.attachMode == AttachModes.STACK || c.srfAttachNode == null || c.attachNodes.Any(x => x.nodeType == AttachNode.NodeType.Stack)) return null;
            var at = host.transform.InverseTransformPoint(c.transform.TransformPoint(c.srfAttachNode.position));
            if (entry.Points.Any(m => m.Host == host.persistentId && (m.Pos - at).magnitude < SameSpot)) return null;
            return host.attachNodes.FirstOrDefault(x => x.nodeType == AttachNode.NodeType.Stack && x.attachedPart == null && (x.position - at).magnitude < SameSpot);
        }

        static Part FindWeapon(Slot s, CraftEntry entry)
        {
            if (s.Rail >= 0) return s.Weapon;
            if (s.Type == SlotType.Node)
            {
                var a = s.HostNode?.attachedPart;
                if (a == null) return s.Host.children.FirstOrDefault(c => WeaponCatalog.IsWeapon(c) && NodeAt(s.Host, c, entry) == s.HostNode);
                return a.parent == s.Host && WeaponCatalog.IsWeapon(a) ? a : null;
            }
            uint id = entry.HeldId(s.Mount);
            var mine = id == 0 ? null : s.Host.children.FirstOrDefault(c => c.persistentId == id && c.attachMode != AttachModes.STACK && WeaponCatalog.IsWeapon(c));
            if (mine != null) return mine;
            foreach (var c in s.Host.children)
                if (WeaponCatalog.IsWeapon(c) && c.attachMode != AttachModes.STACK && c.srfAttachNode != null
                    && (s.Host.transform.InverseTransformPoint(c.transform.TransformPoint(c.srfAttachNode.position)) - s.Point.Pos).magnitude < SameSpot)
                    return c;
            return null;
        }

        static bool IsRotary(Part p) => PartConfig.Module(p.partInfo, "BDRotaryRail") != null;

        // A BDA rotary rack takes weapons surface-attached and lines each up with one of its rails, so every rail is a station.
        static List<Slot> RotaryRails(Part p, Transform root)
        {
            var list = new List<Slot>();
            if (!IsRotary(p)) return list;
            var mod = p.Modules.Cast<PartModule>().FirstOrDefault(m => m.GetType().Name == "BDRotaryRail");
            var rails = mod?.GetType().GetField("rails", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(mod) as IEnumerable;
            if (rails == null) return list;
            var cols = p.GetComponentsInChildren<Collider>(false).Where(c => c.GetComponentInParent<Part>() == p).ToList();
            Vector3 axis = p.transform.up; int i = 0;
            foreach (var r in rails)
            {
                var t = r as Transform ?? (r as Component)?.transform ?? (r as GameObject)?.transform;
                if (t == null || !t.gameObject.activeInHierarchy) { i++; continue; }
                // Rails pivot on the drum's axis; the rail itself is the piece of it furthest out.
                Vector3 far = t.position; float d = -1f, mid = Vector3.Dot(t.position - p.transform.position, axis);
                foreach (var x in t.GetComponentsInChildren<Transform>(false).Where(c => c.GetComponentInParent<Part>() == p).Select(c => c.position)
                    .Concat(t.GetComponentsInChildren<Renderer>(false).Where(rn => rn.GetComponentInParent<Part>() == p).Select(rn => rn.bounds.center)))
                {
                    var off = Vector3.ProjectOnPlane(x - p.transform.position, axis).magnitude;
                    if (off > d) { d = off; far = x; mid = Vector3.Dot(x - p.transform.position, axis); }
                }
                var onAxis = p.transform.position + axis * mid;
                var radial = Vector3.ProjectOnPlane(far - p.transform.position, axis);
                Vector3 pos = onAxis + radial, nrm = d > 1e-3f ? radial.normalized : -p.transform.forward;
                // The rail's outer face, found by a ray from outside toward the drum's axis.
                var ray = new Ray(onAxis + nrm * (d + 1f), -nrm); float best = float.MaxValue;
                foreach (var c in cols)
                {
                    RaycastHit hit;
                    if (c != null && c.Raycast(ray, out hit, d + 1f) && hit.distance < best) { best = hit.distance; pos = hit.point; }
                }
                var mp = new ManualPoint { Host = p.persistentId, Pos = p.transform.InverseTransformPoint(pos), Normal = p.transform.InverseTransformDirection(nrm) };
                Anchor(mp, p, root);
                list.Add(new Slot { Host = p, Type = SlotType.Surface, Point = mp, Rail = i, Auto = true });
                i++;
            }
            // Each carried weapon belongs to the rail nearest its attach point.
            foreach (var c in p.children)
            {
                if (!WeaponCatalog.IsWeapon(c) || c.srfAttachNode == null || list.Count == 0) continue;
                var at = c.transform.TransformPoint(c.srfAttachNode.position);
                var near = list.OrderBy(x => (x.WorldPos - at).sqrMagnitude).First();
                if ((near.WorldPos - at).magnitude < 0.3f && near.Weapon == null) near.Weapon = c;
            }
            return list;
        }

        // A pylon in BDA's parts category is a station at the node facing away from the wing, unless it already has stations or other parts.
        static AttachNode PylonNode(Part p, CraftEntry entry, string print)
        {
            if (PartConfig.Module(p.partInfo, "BDACategoryModule") == null || p.srfAttachNode == null || p.partInfo.title.IndexOf("pylon", System.StringComparison.OrdinalIgnoreCase) < 0) return null;
            var n = p.attachNodes.FirstOrDefault(x => x.nodeType == AttachNode.NodeType.Stack && Vector3.Dot(x.orientation.normalized, p.srfAttachNode.orientation.normalized) < -0.9f);
            if (n == null || p.children.Any(c => n.attachedPart != c) || entry.Points.Any(m => m.Host == p.persistentId)) return null;
            return entry.Nodes.Any(x => x.StartsWith(print) && x != print + n.id) ? null : n;
        }

        // Node ids a BDA mount offers for weapons, read from its config.
        static IEnumerable<string> RailNodes(Part p)
        {
            var ids = new List<string>(); var ap = p.partInfo;
            var adj = PartConfig.Module(ap, "BDAdjustableRail");
            if (adj != null)
                foreach (var entry in (adj.GetValue("stackNodePosition") ?? "").Split(';'))
                { var id = entry.Split(',')[0].Trim(); if (id.Length > 0) ids.Add(id); }
            var mml = PartConfig.Module(ap, "MultiMissileLauncher");
            var ml = PartConfig.Module(ap, "MissileLauncher");
            if (mml != null && ml != null && (ml.GetValue("missileType") ?? "").Trim().ToLowerInvariant() == "launcher" && string.IsNullOrEmpty(mml.GetValue("subMunitionName")))
            { var rn = mml.GetValue("RailNode"); if (!string.IsNullOrEmpty(rn)) ids.Add(rn.Trim()); }
            if (PartConfig.Module(ap, "MissileTurret") != null)
                ids.AddRange(p.attachNodes.Where(n => n.id.ToLowerInvariant().Contains("missile")).Select(n => n.id));
            if (PartConfig.Module(ap, "BDDeployableRail") != null || PartConfig.Module(ap, "BDRotaryRail") != null)
                ids.AddRange(p.attachNodes.Where(n => n.id.ToLowerInvariant().StartsWith("rail")).Select(n => n.id));
            return ids.Distinct();
        }
    }

    public struct WeaponPose { public Vector3 Pos; public Quaternion Rot; public string NodeId; }

    public static class Fit
    {
        // Starts in the craft's orientation and turns only enough to meet the mount, then takes the saved offset and rotation.
        public static WeaponPose Pose(Slot s, AvailablePart ap, Quaternion craftRot, Vector3 nose, Trim trim)
        {
            var p = Pose(s, ap, craftRot, nose);
            if (trim == null || trim.IsZero || s.Rail >= 0) return p;
            var q = Frame(s, nose, craftRot); var wn = Node(ap.partPrefab, p.NodeId);
            p.Rot = q * trim.Turn * Quaternion.Inverse(q) * p.Rot;
            p.Pos = s.WorldPos + q * trim.Offset - p.Rot * wn.position;
            return p;
        }

        // The trim a store now has on its station, read from where it actually sits; null for rotary rails, which place their own stores.
        public static Trim Measure(Slot s, Quaternion craftRot, Vector3 nose)
        {
            var w = s.Weapon; if (w == null || s.Rail >= 0) return null;
            // The unscaled node, as Pose uses; a resized store would otherwise creep at every swap.
            var p = Pose(s, w.partInfo, craftRot, nose); var wn = Node(w.partInfo.partPrefab, p.NodeId); if (wn == null) return null;
            var q = Frame(s, nose, craftRot); var qi = Quaternion.Inverse(q);
            return new Trim { Offset = qi * (w.transform.TransformPoint(wn.position) - s.WorldPos), Turn = qi * w.transform.rotation * Quaternion.Inverse(p.Rot) * q };
        }

        // The trim that puts a store's top part at a place given in the station's axes; null on rotary rails.
        public static Trim TrimAt(Slot s, AvailablePart ap, Vector3 pos, Quaternion rot, Quaternion craftRot, Vector3 nose)
        {
            if (s.Rail >= 0) return null;
            var p = Pose(s, ap, craftRot, nose); var wn = Node(ap.partPrefab, p.NodeId); if (wn == null) return null;
            var q = Frame(s, nose, craftRot); var qi = Quaternion.Inverse(q);
            Vector3 wp = s.WorldPos + q * pos; Quaternion wr = q * rot;
            return new Trim { Offset = qi * (wp + wr * wn.position - s.WorldPos), Turn = qi * wr * Quaternion.Inverse(p.Rot) * q };
        }

        // Station axes: z toward the nose, y away from the host, x to the side; falls back to the craft's top when the mount faces forward.
        public static Quaternion Frame(Slot s, Vector3 nose, Quaternion craftRot)
        {
            var o = s.WorldOut; var f = Vector3.ProjectOnPlane(nose, o);
            if (f.sqrMagnitude < 1e-4f) f = Vector3.ProjectOnPlane(craftRot * Vector3.back, o);
            return Quaternion.LookRotation(f.normalized, o);
        }

        static AttachNode Node(Part p, string id) => id == "srfAttach" ? p.srfAttachNode : p.FindAttachNode(id);

        public static WeaponPose Pose(Slot s, AvailablePart ap, Quaternion craftRot, Vector3 nose)
        {
            var pre = ap.partPrefab; AttachNode wn;
            if (s.Type == SlotType.Node) wn = pre.FindAttachNode("top") ?? pre.attachNodes.FirstOrDefault(n => n.nodeType == AttachNode.NodeType.Stack) ?? pre.srfAttachNode;
            else wn = pre.srfAttachNode ?? pre.FindAttachNode("top") ?? pre.attachNodes.FirstOrDefault();
            var outDir = s.WorldOut;
            var rot = Quaternion.FromToRotation(craftRot * MountDir(ap, wn), -outDir) * craftRot;
            // Roll about the mount so the weapon points at the nose; the node alone leaves that roll free.
            var f = rot * WeaponForward(pre);
            var fp = Vector3.ProjectOnPlane(f, outDir);
            // A pod whose forward is its mounting side rolls by its long axis, or it could hang tail first on the far side.
            if (fp.sqrMagnitude <= 1e-4f) fp = Vector3.ProjectOnPlane(rot * Vector3.up, outDir);
            var np = Vector3.ProjectOnPlane(nose, outDir);
            if (fp.sqrMagnitude > 1e-4f && np.sqrMagnitude > 1e-4f) rot = Quaternion.AngleAxis(Vector3.SignedAngle(fp, np, outDir), outDir) * rot;
            return new WeaponPose { Pos = s.WorldPos - rot * wn.position, Rot = rot, NodeId = wn == pre.srfAttachNode ? "srfAttach" : wn.id };
        }

        // The way a store's node faces its mount. Drop tank configs disagree on the sign, so a tank uses the side of its body the node is on.
        public static Vector3 MountDir(AvailablePart ap, AttachNode n)
        {
            var side = new Vector3(n.position.x, 0f, n.position.z);
            return n.nodeType == AttachNode.NodeType.Surface && side.magnitude > 0.05f && WeaponCatalog.IsDropTank(ap) ? side.normalized : n.orientation;
        }

        // Matches BDA: the missileTransform, or a rocket pod's fire transform, otherwise the part's own forward. A drop tank's nose is its long axis.
        public static Vector3 WeaponForward(Part prefab)
        {
            if (WeaponCatalog.IsDropTank(prefab.partInfo)) return Vector3.up;
            var t = prefab.FindModelTransform("missileTransform");
            var mw = PartConfig.Module(prefab.partInfo, "ModuleWeapon");
            if (t == null && mw != null) t = prefab.FindModelTransform(mw.GetValue("fireTransformName") ?? "");
            return t != null ? prefab.transform.InverseTransformDirection(t.forward) : Vector3.forward;
        }
    }
}
