using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace BDALoadouts
{
    public class ManualPoint
    {
        public uint Host, HostPrint; // HostPrint finds the same part again after a reload gives it a new id
        public Vector3 Pos, Normal; // host-local
        public Vector3 CraftPos, CraftNormal; // root-local, to find a new host if the part was replaced
        public bool Learned;
    }

    // A store's adjustment on its station, in the station's axes (see Fit.Frame): a slide of the attach point and a turn about it.
    public class Trim
    {
        public Vector3 Offset = Vector3.zero;
        public Quaternion Turn = Quaternion.identity;
        public bool IsZero => Offset.sqrMagnitude < 1e-6f && Quaternion.Angle(Turn, Quaternion.identity) < 0.05f;
        public bool Same(Trim o) => (Offset - (o ?? Zero).Offset).sqrMagnitude < 1e-6f && Quaternion.Angle(Turn, (o ?? Zero).Turn) < 0.05f;
        public static Trim Zero => new Trim();
        // The twin station's axes are this one's mirrored: its side axis flips.
        public Trim Mirrored => new Trim { Offset = new Vector3(-Offset.x, Offset.y, Offset.z), Turn = new Quaternion(Turn.x, -Turn.y, -Turn.z, Turn.w) };
        public string Write() => ConfigNode.WriteVector(Offset) + "|" + ConfigNode.WriteQuaternion(Turn);
        public static Trim Read(string v)
        {
            if (string.IsNullOrEmpty(v)) return null; int i = v.IndexOf('|'); if (i < 0) return null;
            return new Trim { Offset = ConfigNode.ParseVector3(v.Substring(0, i)), Turn = ConfigNode.ParseQuaternion(v.Substring(i + 1)) };
        }
    }

    // A saved station, with enough detail to find it again after the craft is edited.
    public class SlotRecord
    {
        public string Key, Weapon = "", Host = "", Node = "";
        public Vector3 CraftPos;
        // Null in loadouts saved before adjustments existed: loading one keeps the store's current adjustment.
        public Trim Trim;
        public ConfigNode State; // the store's own settings, see CustomStores.StateOf
    }

    public class Preset
    {
        public string Name;
        public List<SlotRecord> Slots = new List<SlotRecord>();
    }

    // One file per craft. Crafts themselves carry nothing from this mod, so they load without it.
    public class CraftEntry
    {
        public string File, CraftName;
        public HashSet<uint> Fingerprint = new HashSet<uint>();
        public List<ManualPoint> Points = new List<ManualPoint>();
        // Attach nodes that once held a weapon, keyed by the host's Print, so mounts without BDA modules stay stations when emptied.
        public HashSet<string> Nodes = new HashSet<string>();
        // Hardpoint setup, by mount id: nodes switched on or off by hand, and per-mount weapon type and station number.
        public HashSet<string> Added = new HashSet<string>(), Disabled = new HashSet<string>();
        public Dictionary<string, Accepts> Types = new Dictionary<string, Accepts>();
        // Per-mount part lists: the stores each hardpoint may carry, by part name.
        public Dictionary<string, HashSet<string>> Only = new Dictionary<string, HashSet<string>>();
        public Dictionary<string, int> Numbers = new Dictionary<string, int>();
        // The stations the craft had at its last launch, with their numbers.
        public Dictionary<string, int> Launched = new Dictionary<string, int>();
        public string LaunchedVessel = "";
        // Launch records of this design's other vessels, newest last; the fields above hold the active vessel's.
        public List<ConfigNode> Flights = new List<ConfigNode>();
        const int MaxFlights = 30;
        public bool Knows(string vessel) => vessel != null && (LaunchedVessel == vessel || Flights.Any(f => f.GetValue("vessel") == vessel));

        // Puts the given vessel's launch record in front; a vessel this design has no record for starts with none.
        public void UseVessel(string vessel)
        {
            if (vessel == null || LaunchedVessel == vessel || LaunchedVessel.Length == 0 && !Knows(vessel)) return;
            if (LaunchedVessel.Length > 0)
            {
                Flights.RemoveAll(f => f.GetValue("vessel") == LaunchedVessel);
                var n = new ConfigNode("FLIGHT"); n.AddValue("vessel", LaunchedVessel); WriteFlight(n); Flights.Add(n);
                while (Flights.Count > MaxFlights) Flights.RemoveAt(0);
            }
            Launched.Clear(); Fuel.Clear(); Held.Clear(); HeldStates.Clear(); LaunchedVessel = "";
            var mine = Flights.FirstOrDefault(f => f.GetValue("vessel") == vessel);
            if (mine != null) { Flights.Remove(mine); ReadFlight(mine); LaunchedVessel = vessel; }
        }

        // A new design made from this one: its settings, without any vessel's launch record.
        public void ForgetFlights() { Launched.Clear(); Fuel.Clear(); HeldStates.Clear(); LaunchedVessel = ""; Flights.Clear(); }

        void WriteFlight(ConfigNode root)
        {
            foreach (var kv in Held) root.AddValue("held", kv.Key + "|" + kv.Value);
            foreach (var kv in HeldStates) { var n = root.AddNode("HELD_STATE"); n.AddValue("mount", kv.Key); n.AddNode("STATE", kv.Value.CreateCopy()); }
            foreach (var kv in Launched) root.AddValue("launched", kv.Key + "|" + kv.Value);
            foreach (var kv in Fuel) root.AddValue("fuel", kv.Key + "|" + kv.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        void ReadFlight(ConfigNode root)
        {
            foreach (var v in root.GetValues("fuel"))
            { int i = v.LastIndexOf('|'); double d; if (i > 0 && double.TryParse(v.Substring(i + 1), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) Fuel[v.Substring(0, i)] = d; }
            foreach (var v in root.GetValues("held")) { int i = v.IndexOf('|'); if (i > 0) Held[v.Substring(0, i)] = v.Substring(i + 1); }
            foreach (var n in root.GetNodes("HELD_STATE")) { var m = n.GetValue("mount"); var st = n.GetNode("STATE"); if (m != null && st != null) HeldStates[m] = st; }
            foreach (var v in root.GetValues("launched")) { int i = v.LastIndexOf('|'), n; if (i > 0 && int.TryParse(v.Substring(i + 1), out n)) Launched[v.Substring(0, i)] = n; }
        }

        // A removed point leaves the record of every launched craft of the design, or they would report it lost.
        public void ForgetMount(string mount)
        {
            Launched.Remove(mount); SetHeld(mount, null, null);
            foreach (var f in Flights)
            {
                foreach (var k in new[] { "held", "launched" })
                { var keep = f.GetValues(k).Where(v => !v.StartsWith(mount + "|")).ToList(); f.RemoveValues(k); foreach (var v in keep) f.AddValue(k, v); }
                var states = f.GetNodes("HELD_STATE").Where(n => n.GetValue("mount") != mount).ToList();
                f.RemoveNodes("HELD_STATE"); foreach (var n in states) f.AddNode(n);
            }
        }
        public List<Preset> Presets = new List<Preset>();
        // Weapons stocked for reloading in flight, by part name.
        public HashSet<string> Allowed = new HashSet<string>();
        // Store adjustments, by mount id and part name, so each kind of store keeps its own fit on each station.
        public Dictionary<string, Trim> Trims = new Dictionary<string, Trim>();
        public static string TrimKey(string mount, string part) => mount + "|" + part;
        // Symmetry and picture for this craft; null until the first look, which goes by the building it came from. Ring: copies a new point gets, 0 to follow the editor.
        public bool? Radial, Upright;
        public bool SymOff;
        public int Ring;
        // Resources at the last launch, for REARM: by part id, and by part print, which a replacement part shares.
        public Dictionary<string, double> Fuel = new Dictionary<string, double>();
        public void SetFuel(uint part, uint print, string resource, double amount) { Fuel["id" + part + "|" + resource] = amount; Fuel[print + "|" + resource] = amount; }
        public bool FuelLevel(uint part, uint print, string resource, out double amount) => Fuel.TryGetValue("id" + part + "|" + resource, out amount) || Fuel.TryGetValue(print + "|" + resource, out amount);

        // The store the mod last put on each station, as part id and store name, so it is still found after being moved off its spot.
        public Dictionary<string, string> Held = new Dictionary<string, string>();
        // Fuel, scale and colour of the tank or pod on each station, so REARM brings a dropped one back as it was.
        public Dictionary<string, ConfigNode> HeldStates = new Dictionary<string, ConfigNode>();
        public void SetHeld(string mount, Part p, string name, ConfigNode state = null)
        {
            if (p == null) Held.Remove(mount); else Held[mount] = p.persistentId + "|" + name;
            if (p == null || state == null) HeldStates.Remove(mount); else HeldStates[mount] = state;
        }
        public ConfigNode HeldState(string mount) { ConfigNode n; return HeldStates.TryGetValue(mount, out n) ? n : null; }
        public uint HeldId(string mount) { string v; uint id; return Held.TryGetValue(mount, out v) && uint.TryParse(v.Split('|')[0], out id) ? id : 0; }
        public string HeldName(string mount) { string v; return Held.TryGetValue(mount, out v) && v.Contains("|") ? v.Substring(v.IndexOf('|') + 1) : null; }

        public void Save()
        {
            var root = new ConfigNode("BDALOADOUTS_CRAFT");
            root.AddValue("name", CraftName);
            root.AddValue("parts", string.Join(",", Fingerprint.Select(x => x.ToString()).ToArray()));
            if (Radial != null) root.AddValue("radial", Radial.Value);
            if (SymOff) root.AddValue("symmetryOff", true);
            if (Upright != null) root.AddValue("upright", Upright.Value);
            if (Ring > 0) root.AddValue("ring", Ring);
            foreach (var p in Points)
            {
                var n = root.AddNode("POINT");
                n.AddValue("host", p.Host); n.AddValue("pos", ConfigNode.WriteVector(p.Pos)); n.AddValue("normal", ConfigNode.WriteVector(p.Normal)); n.AddValue("learned", p.Learned); n.AddValue("hostPrint", p.HostPrint);
                n.AddValue("craftPos", ConfigNode.WriteVector(p.CraftPos)); n.AddValue("craftNormal", ConfigNode.WriteVector(p.CraftNormal));
            }
            foreach (var k in Nodes) root.AddValue("node", k);
            foreach (var k in Added) root.AddValue("on", k);
            foreach (var k in Disabled) root.AddValue("off", k);
            foreach (var k in Allowed) root.AddValue("allow", k);
            foreach (var kv in Types) root.AddValue("type", kv.Key + "|" + kv.Value);
            foreach (var kv in Only) if (kv.Value.Count > 0) root.AddValue("only", kv.Key + "|" + string.Join(",", kv.Value.OrderBy(x => x).ToArray()));
            foreach (var kv in Numbers) root.AddValue("number", kv.Key + "|" + kv.Value);
            foreach (var kv in Trims) root.AddValue("trim", kv.Key + "|" + kv.Value.Write());
            WriteFlight(root);
            if (LaunchedVessel.Length > 0) root.AddValue("launchedVessel", LaunchedVessel);
            foreach (var f in Flights) root.AddNode(f.CreateCopy());
            foreach (var pr in Presets)
            {
                var n = root.AddNode("PRESET"); n.AddValue("name", pr.Name);
                foreach (var r in pr.Slots)
                {
                    var s = n.AddNode("SLOT"); s.AddValue("key", r.Key); s.AddValue("weapon", r.Weapon); s.AddValue("host", r.Host); s.AddValue("node", r.Node); s.AddValue("craftPos", ConfigNode.WriteVector(r.CraftPos));
                    if (r.Trim != null) s.AddValue("trim", r.Trim.Write());
                    if (r.State != null) s.AddNode("STATE", r.State.CreateCopy());
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(File));
            var wrap = new ConfigNode(); wrap.AddNode(root); wrap.Save(File);
        }

        public static CraftEntry Load(string file)
        {
            var wrap = ConfigNode.Load(file); var root = wrap?.GetNode("BDALOADOUTS_CRAFT"); if (root == null) return null;
            var e = new CraftEntry { File = file, CraftName = root.GetValue("name") ?? "" };
            foreach (var s in (root.GetValue("parts") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)) { uint id; if (uint.TryParse(s, out id)) e.Fingerprint.Add(id); }
            bool flag; if (bool.TryParse(root.GetValue("radial"), out flag)) e.Radial = flag;
            if (bool.TryParse(root.GetValue("upright"), out flag)) e.Upright = flag;
            bool.TryParse(root.GetValue("symmetryOff"), out e.SymOff);
            int.TryParse(root.GetValue("ring"), out e.Ring);
            foreach (var n in root.GetNodes("POINT"))
            {
                uint host; if (!uint.TryParse(n.GetValue("host"), out host)) continue;
                bool learned; bool.TryParse(n.GetValue("learned"), out learned);
                uint hp; uint.TryParse(n.GetValue("hostPrint"), out hp);
                e.Points.Add(new ManualPoint
                {
                    Host = host, Pos = ConfigNode.ParseVector3(n.GetValue("pos")), Normal = ConfigNode.ParseVector3(n.GetValue("normal")), Learned = learned, HostPrint = hp,
                    CraftPos = Vec(n, "craftPos"), CraftNormal = Vec(n, "craftNormal")
                });
            }
            foreach (var k in root.GetValues("node")) e.Nodes.Add(k);
            foreach (var k in root.GetValues("on")) e.Added.Add(k);
            foreach (var k in root.GetValues("off")) e.Disabled.Add(k);
            foreach (var k in root.GetValues("allow")) e.Allowed.Add(k);
            foreach (var v in root.GetValues("type"))
            { int i = v.LastIndexOf('|'); Accepts a; if (i > 0 && Enum.TryParse(v.Substring(i + 1), out a)) e.Types[v.Substring(0, i)] = a; }
            foreach (var v in root.GetValues("only"))
            { int i = v.LastIndexOf('|'); if (i > 0) e.Only[v.Substring(0, i)] = new HashSet<string>(v.Substring(i + 1).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)); }
            foreach (var v in root.GetValues("number"))
            { int i = v.LastIndexOf('|'), n; if (i > 0 && int.TryParse(v.Substring(i + 1), out n)) e.Numbers[v.Substring(0, i)] = n; }
            // mount|part|offset|turn; the last two bars split off the trim.
            foreach (var v in root.GetValues("trim"))
            {
                int b = v.LastIndexOf('|'); int a = b > 0 ? v.LastIndexOf('|', b - 1) : -1; var t = a > 0 ? Trim.Read(v.Substring(a + 1)) : null;
                if (t != null) e.Trims[v.Substring(0, a)] = t;
            }
            e.ReadFlight(root);
            e.LaunchedVessel = root.GetValue("launchedVessel") ?? "";
            foreach (var f in root.GetNodes("FLIGHT")) if (!string.IsNullOrEmpty(f.GetValue("vessel"))) e.Flights.Add(f.CreateCopy());
            foreach (var n in root.GetNodes("PRESET"))
            {
                var pr = new Preset { Name = n.GetValue("name") ?? "Loadout" };
                foreach (var s in n.GetNodes("SLOT"))
                    pr.Slots.Add(new SlotRecord { Key = s.GetValue("key") ?? "", Weapon = s.GetValue("weapon") ?? "", Host = s.GetValue("host") ?? "", Node = s.GetValue("node") ?? "", CraftPos = Vec(s, "craftPos"), Trim = Trim.Read(s.GetValue("trim")), State = s.GetNode("STATE") });
                e.Presets.Add(pr);
            }
            return e;
        }

        static Vector3 Vec(ConfigNode n, string k) { var v = n.GetValue(k); return v == null ? Vector3.zero : ConfigNode.ParseVector3(v); }
    }

    public static class Library
    {
        // Prints of the open craft's parts as last saved. A part on the edge between two grid steps keeps the print it had.
        static HashSet<uint> known = new HashSet<uint>();

        // Part name plus position on the craft (5 cm grid). Unlike persistentIds these survive reloads and launches.
        public static uint Print(Part p, Transform root)
        {
            Vector3 q; Quaternion rot; Place(p, root, out q, out rot); q *= 20f;
            int x = Mathf.RoundToInt(q.x), y = Mathf.RoundToInt(q.y), z = Mathf.RoundToInt(q.z);
            uint first = Hash(p.partInfo.name, x, y, z); if (known.Contains(first)) return first;
            int ax = Other(q.x, x), ay = Other(q.y, y), az = Other(q.z, z);
            for (int i = 1; i < 8; i++)
            {
                if ((i & 1) != 0 && ax == x || (i & 2) != 0 && ay == y || (i & 4) != 0 && az == z) continue;
                uint h = Hash(p.partInfo.name, (i & 1) != 0 ? ax : x, (i & 2) != 0 ? ay : y, (i & 4) != 0 ? az : z);
                if (known.Contains(h)) return h;
            }
            return first;
        }

        // The next grid step when the value is within 1 cm of it.
        static int Other(float v, int near) { float d = v - near; return Mathf.Abs(d) > 0.3f ? near + (d > 0 ? 1 : -1) : near; }

        static uint Hash(string name, int x, int y, int z)
        {
            uint h = 2166136261;
            foreach (char c in name + "@" + x + "," + y + "," + z) { h ^= c; h *= 16777619; }
            return h;
        }

        // A part's built place relative to the root. In flight this leaves out the sag of joints under load.
        public static void Place(Part p, Transform root, out Vector3 pos, out Quaternion rot)
        {
            if (HighLogic.LoadedSceneIsFlight && p.vessel != null && p.vessel.rootPart != null && p.vessel.rootPart.transform == root) { pos = p.orgPos; rot = p.orgRot; return; }
            pos = root.InverseTransformPoint(p.transform.position); rot = Quaternion.Inverse(root.rotation) * p.transform.rotation;
        }

        // Prints of every part, kept steady against the ones the craft's file already has.
        public static HashSet<uint> Prints(IEnumerable<Part> parts, Transform root, CraftEntry entry)
        {
            known = entry != null ? entry.Fingerprint : new HashSet<uint>();
            return new HashSet<uint>(parts.Where(p => p != null && p.partInfo != null).Select(p => Print(p, root)));
        }

        public static string Folder => Path.Combine(KSPUtil.ApplicationRootPath, "GameData/BDALoadouts/PluginData/Library");

        // Names KSP gives to any unsaved craft, so the name alone says nothing.
        static bool IsDefaultName(string n) => n.Length == 0 || n == "Untitled Space Craft" || n == "Auto-Saved Ship";

        // Matches the vessel it launched as, then its name, then the most shared parts. Under a new name it starts with a copy.
        public static CraftEntry For(string craftName, IList<Part> parts, Transform root, string vesselId = null)
        {
            craftName = Clean(craftName);
            var ids = Prints(parts, root, null);
            CraftEntry best = null; int bestScore = 0;
            if (Directory.Exists(Folder))
                foreach (var f in Directory.GetFiles(Folder, "*.cfg"))
                {
                    CraftEntry e; try { e = CraftEntry.Load(f); } catch (Exception ex) { Debug.LogWarning("[BDALoadouts] skipped " + f + ": " + ex.Message); continue; }
                    if (e == null) continue;
                    int shared = ids.Count(e.Fingerprint.Contains), score = shared * 2 >= Math.Max(ids.Count, e.Fingerprint.Count) ? shared : 0;
                    if (e.CraftName == craftName && (score > 0 || !IsDefaultName(craftName))) score = 1000000 + shared;
                    if (e.Knows(vesselId)) score = int.MaxValue;
                    if (score > bestScore) { best = e; bestScore = score; }
                }
            bool launching = HighLogic.LoadedSceneIsFlight && FlightGlobals.ActiveVessel != null && FlightGlobals.ActiveVessel.situation == Vessel.Situations.PRELAUNCH;
            if (best == null) best = new CraftEntry { File = Free(craftName), CraftName = craftName };
            else if (best.CraftName != craftName && bestScore != int.MaxValue && (HighLogic.LoadedSceneIsEditor || launching))
            { best.File = Free(craftName); best.CraftName = craftName; best.ForgetFlights(); }
            best.UseVessel(vesselId);
            best.Fingerprint = Prints(parts, root, best);
            return best;
        }

        // A file no other craft uses; one whose craft was renamed keeps its old file name.
        public static string Free(string name) => Free(Folder, name);
        public static string Free(string folder, string name)
        {
            string at = Path.Combine(folder, Safe(name)), f = at + ".cfg";
            for (int i = 2; File.Exists(f); i++) f = at + " (" + i + ").cfg";
            return f;
        }

        // Names without the characters KSP's config files treat as structure.
        public static string Clean(string name) => (name ?? "").Replace("{", "(").Replace("}", ")").Replace("//", "/").Replace("|", "").Trim();

        public static string Safe(string name)
        {
            if (string.IsNullOrEmpty(name)) name = "Untitled";
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            // Windows keeps these names for devices.
            string stem = name.Split('.')[0].Trim().ToUpperInvariant();
            if (new[] { "CON", "PRN", "AUX", "NUL" }.Contains(stem) || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsDigit(stem[3])) name = "_" + name;
            return name;
        }
    }
}
