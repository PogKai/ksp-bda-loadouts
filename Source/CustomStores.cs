using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    // A player-built store: a part and everything attached under it, saved with each part's settings.
    public class CustomStore
    {
        public string Name, File;
        // PART nodes, root first; each names its parent by index and how it attaches.
        public List<ConfigNode> Parts = new List<ConfigNode>();
        // Root's place in the axes of the station it was built on (Fit.Frame).
        public Vector3 FitPos; public Quaternion FitRot = Quaternion.identity;
        // Which side of the craft it was built on (-1, 0 centre, 1); the other side gets the mirror image.
        public int Side;
        public string RootName => Parts[0].GetValue("part");
        public string Signature;
        public WeaponInfo Info;

        public const string Prefix = "custom:";
    }

    public static class CustomStores
    {
        static List<CustomStore> list;
        static HashSet<string> rootNames;
        static readonly Dictionary<Part, CustomStore> seen = new Dictionary<Part, CustomStore>();
        static int seenFrame = -1;

        public static string Folder => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/BDALoadouts/PluginData/Stores");

        public static List<CustomStore> All { get { if (list == null) Load(); return list; } }

        public static CustomStore Find(string weaponName) => weaponName != null && weaponName.StartsWith(CustomStore.Prefix) ? All.FirstOrDefault(s => s.Info.Name == weaponName) : null;

        // The store whose parts this part and its children are; the one a station last held wins a tie.
        public static CustomStore Match(Part p, string prefer = null)
        {
            if (p == null || p.partInfo == null || All.Count == 0 || !rootNames.Contains(p.partInfo.name)) return null;
            if (seenFrame != Time.frameCount) { seen.Clear(); seenFrame = Time.frameCount; }
            CustomStore hit;
            if (prefer == null && seen.TryGetValue(p, out hit)) return hit;
            var sig = Signature(p);
            var cands = list.Where(s => s.Signature == sig).ToList();
            hit = cands.FirstOrDefault(s => s.Info.Name == prefer) ?? cands.FirstOrDefault();
            if (prefer == null) seen[p] = hit;
            return hit;
        }

        // Part of a custom store, its top part included.
        public static bool InStore(Part p)
        {
            for (int depth = 0; p != null && depth < 64; p = p.parent, depth++) if (Match(p) != null) return true;
            return false;
        }

        public static List<Part> Subtree(Part root)
        {
            var l = new List<Part> { root };
            for (int i = 0; i < l.Count; i++) l.AddRange(l[i].children);
            return l;
        }

        static string Signature(Part root) => string.Join(",", Subtree(root).Select(x => x.partInfo.name).OrderBy(x => x, StringComparer.Ordinal).ToArray());

        static void Load()
        {
            list = new List<CustomStore>();
            if (Directory.Exists(Folder))
                foreach (var f in Directory.GetFiles(Folder, "*.cfg"))
                {
                    try { var s = Read(f); if (s != null) list.Add(s); }
                    catch (Exception e) { Debug.LogWarning("[BDALoadouts] skipped store " + f + ": " + e.Message); }
                }
            Index();
        }

        static void Index() => rootNames = new HashSet<string>(list.Select(s => s.RootName));

        static CustomStore Read(string file)
        {
            var n = ConfigNode.Load(file)?.GetNode("BDALOADOUTS_STORE"); if (n == null) return null;
            var s = new CustomStore { Name = n.GetValue("name"), File = file };
            s.Parts.AddRange(n.GetNodes("PART"));
            if (string.IsNullOrEmpty(s.Name) || s.Parts.Count == 0 || s.Parts.Any(p => PartLoader.getPartInfoByName(p.GetValue("part") ?? "") == null)) return null;
            var t = Trim.Read(n.GetValue("fit")); if (t != null) { s.FitPos = t.Offset; s.FitRot = t.Turn; }
            int.TryParse(n.GetValue("side"), out s.Side);
            Finish(s);
            return s;
        }

        static void Finish(CustomStore s)
        {
            s.Signature = string.Join(",", s.Parts.Select(p => p.GetValue("part")).OrderBy(x => x, StringComparer.Ordinal).ToArray());
            float mass; float.TryParse(s.Parts[0].GetValue("storeMass"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out mass);
            s.Info = new WeaponInfo
            {
                Part = PartLoader.getPartInfoByName(s.RootName), Name = CustomStore.Prefix + s.Name, Title = s.Name, Kind = WeaponKind.Custom, Role = Role.Custom,
                Mass = mass, Search = (s.Name + " " + string.Join(" ", s.Parts.Select(p => PartLoader.getPartInfoByName(p.GetValue("part")).title).ToArray())).ToLowerInvariant().Replace("-", ""),
                Custom = s
            };
        }

        // Saves the part and everything under it, placed as it now sits on the given station.
        public static CustomStore Save(string name, Part root, Slot station, Quaternion craftRot, Vector3 nose, int side)
        {
            var parts = Subtree(root);
            var s = All.FirstOrDefault(x => x.Name == name) ?? new CustomStore { Name = name, File = Library.Free(Folder, name) };
            s.Parts.Clear();
            Quaternion ri = Quaternion.Inverse(root.transform.rotation);
            foreach (var p in parts)
            {
                var n = new ConfigNode("PART");
                n.AddValue("part", p.partInfo.name);
                n.AddValue("parent", p == root ? -1 : parts.IndexOf(p.parent));
                n.AddValue("srf", p.attachMode == AttachModes.SRF_ATTACH);
                var up = p == root ? null : p.attachNodes.FirstOrDefault(x => x.attachedPart == p.parent);
                var down = p == root ? null : p.parent.attachNodes.FirstOrDefault(x => x.attachedPart == p);
                n.AddValue("node", up != null ? up.id : "srfAttach");
                n.AddValue("parentNode", down != null ? down.id : "");
                n.AddValue("pos", ConfigNode.WriteVector(ri * (p.transform.position - root.transform.position)));
                n.AddValue("rot", ConfigNode.WriteQuaternion(ri * p.transform.rotation));
                SaveState(p, n);
                s.Parts.Add(n);
            }
            s.Parts[0].AddValue("storeMass", parts.Sum(p => p.mass + p.GetResourceMass()).ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            var q = Fit.Frame(station, nose, craftRot); var qi = Quaternion.Inverse(q);
            s.FitPos = qi * (root.transform.position - station.WorldPos); s.FitRot = qi * root.transform.rotation; s.Side = side;

            var top = new ConfigNode("BDALOADOUTS_STORE");
            top.AddValue("name", name);
            top.AddValue("fit", new Trim { Offset = s.FitPos, Turn = s.FitRot }.Write());
            top.AddValue("side", side);
            foreach (var n in s.Parts) top.AddNode(n);
            Directory.CreateDirectory(Folder);
            var wrap = new ConfigNode(); wrap.AddNode(top); wrap.Save(s.File);

            Finish(s);
            if (!list.Contains(s)) list.Add(s);
            Index(); seen.Clear();
            WeaponCatalog.Put(s.Info);
            return s;
        }

        public static void Delete(CustomStore s)
        {
            if (s == null) return;
            try { if (System.IO.File.Exists(s.File)) System.IO.File.Delete(s.File); } catch (Exception e) { Debug.LogWarning("[BDALoadouts] " + e.Message); }
            list.Remove(s); Index(); seen.Clear();
            WeaponCatalog.Drop(s.Info.Name);
        }

        static void SaveState(Part p, ConfigNode n)
        {
            if (!string.IsNullOrEmpty(p.customPartData)) n.AddValue("cData", p.customPartData);
            p.Events.OnSave(n.AddNode("EVENTS"));
            p.Actions.OnSave(n.AddNode("ACTIONS"));
            p.OnSave(n.AddNode("PARTDATA"));
            foreach (var m in p.Modules) m.Save(n.AddNode("MODULE"));
            foreach (var r in p.Resources) r.Save(n.AddNode("RESOURCE"));
        }

        // A store's fuel, scale and colour. On the runway only its resources, as running modules hold flight values.
        public static ConfigNode StateOf(Slot s, bool atLaunch = false)
        {
            if (s.Weapon == null || s.Info == null || s.Info.Custom != null || s.Info.Kind <= WeaponKind.Bomb && s.Weapon.Resources.Count == 0) return null;
            var n = new ConfigNode("STATE");
            if (HighLogic.LoadedSceneIsEditor || atLaunch) SaveState(s.Weapon, n); else foreach (var r in s.Weapon.Resources) r.Save(n.AddNode("RESOURCE"));
            return n;
        }

        // False when the saved state holds other resources or amounts than the part does now. Fuel levels are the fuel page's business.
        public static bool SameResources(Part p, ConfigNode state)
        {
            if (p == null || state == null) return true;
            var rs = state.GetNodes("RESOURCE"); if (rs.Length != p.Resources.Count) return false;
            foreach (var r in rs)
            {
                var have = p.Resources[r.GetValue("name")]; double a;
                if (have == null || !LoadoutMfd.IsFuel(have) && double.TryParse(r.GetValue("amount"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out a) && Math.Abs(have.amount - a) > have.maxAmount * 0.01) return false;
            }
            return true;
        }

        // The saved state with the fuel a store has now, for one that is only put back in place.
        public static ConfigNode KeepFuel(Part p, ConfigNode state)
        {
            if (p == null || state == null) return state;
            var n = state.CreateCopy();
            foreach (var r in n.GetNodes("RESOURCE")) { var have = p.Resources[r.GetValue("name")]; if (have != null && LoadoutMfd.IsFuel(have)) r.SetValue("amount", have.amount.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }
            return n;
        }

        // Applies a saved part's settings to a fresh copy, as a craft file load does, before its modules start.
        public static void ApplyState(Part p, ConfigNode n)
        {
            if (n == null) return;
            int mi = 0;
            foreach (ConfigNode c in n.nodes)
                switch (c.name)
                {
                    case "MODULE": p.LoadModule(c, ref mi); break;
                    case "ACTIONS": p.Actions.OnLoad(c); break;
                    case "PARTDATA": p.OnLoad(c); break;
                    case "RESOURCE": p.SetResource(c); break;
                    case "EVENTS": p.Events.OnLoad(c); break;
                }
            var cd = n.GetValue("cData"); if (cd != null) p.customPartData = cd;
        }

        // The saved settings as a runway part record: the prefab's record with the saved modules, resources and data in place of its own.
        public static ConfigNode WithState(ConfigNode proto, ConfigNode n)
        {
            if (n == null) return proto;
            foreach (var k in n.HasNode("MODULE") ? new[] { "MODULE", "RESOURCE", "PARTDATA", "EVENTS", "ACTIONS" } : new[] { "RESOURCE" }) proto.RemoveNodes(k);
            foreach (ConfigNode c in n.nodes) proto.AddNode(c.CreateCopy());
            var cd = n.GetValue("cData"); if (cd != null) proto.SetValue("cData", cd, true);
            return proto;
        }

        // On the far side of the craft every part of the store is mirrored; with radial symmetry it is turned around the ship.
        public static bool Radial;
        public static bool Mirrored(CustomStore cs, Slot s)
        {
            if (Radial) return false;
            var r = s.Host.vessel != null ? s.Host.vessel.rootPart : EditorLogic.RootPart; if (cs == null || r == null || cs.Side == 0) return false;
            float d = Vector3.Dot(s.WorldPos - r.transform.position, r.transform.right);
            return Mathf.Abs(d) >= 0.05f && (d > 0 ? 1 : -1) == -cs.Side;
        }

        // A part's place relative to the store's top part; mirrored in the top part's side axis, as Trim.Mirrored does for a station.
        public static WeaponPose Place(Part root, ConfigNode n, bool mirrored)
        {
            var t = new Trim { Offset = ConfigNode.ParseVector3(n.GetValue("pos")), Turn = ConfigNode.ParseQuaternion(n.GetValue("rot")) };
            if (mirrored) t = t.Mirrored;
            return new WeaponPose { Pos = root.transform.position + root.transform.rotation * t.Offset, Rot = root.transform.rotation * t.Turn, NodeId = n.GetValue("node") };
        }
        public static int Parent(ConfigNode n) { int i; return int.TryParse(n.GetValue("parent"), out i) ? i : -1; }
        public static bool Srf(ConfigNode n) => n.GetValue("srf") == "True";
    }
}
