using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;

namespace BDALoadouts
{
    public enum WeaponKind { Missile, Bomb, Underwater, Pod, Rockets, Ecm, Targeting, Dispenser, Custom, Tank, Gun }
    public enum Accepts { Missiles, MissilesAndBombs, Any, Bombs }
    public enum Role { Air, Ground, Bomb, Other, Custom, Tank, Torpedo, Pod, Gun }

    public class WeaponInfo
    {
        public AvailablePart Part;
        public string Name, Title;
        public WeaponKind Kind;
        public Role Role;
        // Further categories it is listed under, such as A-G for a missile set to engage air and ground targets.
        public List<Role> Also = new List<Role>();
        public bool In(Role r) => Role == r || Also.Contains(r);
        public float Mass;
        // Set for a player-built store.
        public CustomStore Custom;
        // Lower-case title and part name without dashes, so "aim 120" finds "AIM-120".
        public string Search;

        public bool Matches(string find)
        {
            if (string.IsNullOrEmpty(find)) return true;
            foreach (var t in find.ToLowerInvariant().Replace("-", "").Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries))
                if (Search.IndexOf(t, System.StringComparison.Ordinal) < 0) return false;
            return true;
        }

        public string KindTag
        {
            get
            {
                switch (Kind)
                {
                    case WeaponKind.Bomb: return "BMB";
                    case WeaponKind.Underwater: return "TRP";
                    case WeaponKind.Pod: return "POD";
                    case WeaponKind.Rockets: return "RKT";
                    case WeaponKind.Gun: return "GUN";
                    case WeaponKind.Ecm: return "ECM";
                    case WeaponKind.Targeting: return "TGT";
                    case WeaponKind.Dispenser: return "CM";
                    case WeaponKind.Custom: return "CUS";
                    case WeaponKind.Tank: return "TNK";
                    default: return "MSL";
                }
            }
        }
    }

    // Reads part configs, so BDArmory types are never referenced directly.
    public static class PartConfig
    {
        public static ConfigNode Module(AvailablePart ap, string name)
        {
            if (ap == null || ap.partConfig == null) return null;
            foreach (var m in ap.partConfig.GetNodes("MODULE"))
                if (m.GetValue("name") == name) return m;
            return null;
        }
    }

    public static class WeaponCatalog
    {
        static List<WeaponInfo> all;
        static Dictionary<string, WeaponInfo> byName;

        public static List<WeaponInfo> All { get { if (all == null) Build(); return all; } }

        public static WeaponInfo Find(string partName)
        {
            if (all == null) Build();
            WeaponInfo w; return partName != null && byName.TryGetValue(partName, out w) ? w : null;
        }

        // A custom store is known by its top part and the parts under it; otherwise by part name.
        public static WeaponInfo InfoOf(Part p, string prefer = null)
        {
            if (p == null || p.partInfo == null) return null;
            return CustomStores.Match(p, prefer)?.Info ?? Find(p.partInfo.name);
        }

        // In career and science games only researched and bought parts can be fitted.
        public static bool Unlocked(WeaponInfo w) => w.Custom == null ? ResearchAndDevelopment.PartModelPurchased(w.Part)
            : w.Custom.Parts.All(n => ResearchAndDevelopment.PartModelPurchased(PartLoader.getPartInfoByName(n.GetValue("part"))));

        public static bool IsWeapon(Part p) => InfoOf(p) != null;

        // A store or any part of a custom store: never a mount for stations.
        public static bool IsStorePart(Part p) => IsWeapon(p) || CustomStores.InStore(p);

        public static void Put(WeaponInfo w)
        {
            if (all == null) Build();
            all.RemoveAll(x => x.Name == w.Name); Add(w); Sort();
        }

        public static void Drop(string name) { if (all == null) return; all.RemoveAll(x => x.Name == name); byName.Remove(name); }

        // Ordnance, a drop tank or a built store of several parts shows it is a hardpoint; sensor and countermeasure pods are often fixed parts of the airframe.
        public static bool MarksStation(Part p) { var w = InfoOf(p); return w != null && (w.Kind <= WeaponKind.Rockets || w.Kind == WeaponKind.Tank || w.Custom != null && w.Custom.Parts.Count > 1); }

        // A drop tank: fuel and its own decoupler in one surface-mounted part, with no engine or controls.
        public static bool IsDropTank(AvailablePart ap)
        {
            var p = ap?.partPrefab; if (p == null || !p.attachRules.srfAttach || p.srfAttachNode == null || !p.Resources.Contains("LiquidFuel")) return false;
            var mods = p.Modules.Cast<PartModule>().ToList();
            return mods.Any(m => m is ModuleDecouplerBase) && !mods.Any(m => m is ModuleEngines || m is ModuleCommand);
        }

        static void Build()
        {
            all = new List<WeaponInfo>(); byName = new Dictionary<string, WeaponInfo>();
            var rules = Rules();
            foreach (var ap in PartLoader.LoadedPartsList)
            {
                if (ap.partPrefab == null || ap.partConfig == null || ap.TechHidden || ap.TechRequired == "Unresearchable") continue;
                var w = Detect(ap);
                var rule = rules.LastOrDefault(r => r.Matches(ap.name));
                if (rule != null) w = Apply(rule, ap, w);
                if (w != null) Add(w);
            }
            foreach (var cs in CustomStores.All) Add(cs.Info);
            Sort();
            Debug.Log("[BDALoadouts] catalog: " + all.Count + " weapons, " + rules.Count + " category rules");
        }

        // What BDArmory's own settings make of a part: its kind of store and the categories it is listed under.
        static WeaponInfo Detect(AvailablePart ap)
        {
            var ml = PartConfig.Module(ap, "MissileLauncher");
            if (ml == null) return Store(ap);
            // Missiles fired from a turret, such as ship point defence, are a fixed mount, not a store.
            if (PartConfig.Module(ap, "MissileTurret") != null || PartConfig.Module(ap, "ModuleTurret") != null) return null;
            string type = Lower(ml, "missileType"); if (type.Length == 0) type = "missile";
            WeaponKind kind; var guide = ml;
            if (type == "launcher")
            {
                // A launcher with no submunition is a reloadable rail: a hardpoint, not a weapon. A pod is listed where the missiles it fires are.
                var mml = PartConfig.Module(ap, "MultiMissileLauncher"); string sub = mml?.GetValue("subMunitionName");
                if (string.IsNullOrEmpty(sub)) return null;
                kind = WeaponKind.Pod;
                guide = PartConfig.Module(PartLoader.getPartInfoByName(sub.Replace('_', '.')), "MissileLauncher") ?? ml;
            }
            else if (type == "bomb") kind = WeaponKind.Bomb;
            else if (type == "torpedo" || type == "depthcharge") kind = WeaponKind.Underwater;
            // BDA's own drop tank is a missile with fuel and no motor.
            else kind = ap.partPrefab.Resources.Contains("LiquidFuel") && Number(ml, "thrust") == 0 && Number(ml, "cruiseThrust") == 0 ? WeaponKind.Tank : WeaponKind.Missile;
            if (kind == WeaponKind.Tank) return Info(ap, kind, Role.Tank);
            var w = Info(ap, kind, RoleOf(kind, guide));
            if ((kind == WeaponKind.Missile || kind == WeaponKind.Pod) && Flag(guide, "engageAir") && Flag(guide, "engageGround")) w.Also.Add(w.Role == Role.Air ? Role.Ground : Role.Air);
            return w;
        }

        static string Lower(ConfigNode n, string k) => (n.GetValue(k) ?? "").Trim().ToLowerInvariant();

        static float Number(ConfigNode n, string k) { float f; return float.TryParse(n.GetValue(k), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out f) ? f : 0f; }

        static void Sort() => all.Sort((a, b) => a.Kind != b.Kind ? a.Kind.CompareTo(b.Kind) : string.Compare(a.Title, b.Title, System.StringComparison.OrdinalIgnoreCase));

        static void Add(WeaponInfo w) { all.Add(w); byName[w.Name] = w; }

        // BDA stores without a missile module: rocket pods, ECM and targeting pods, flare, chaff and smoke dispensers. Guns, turrets and naval decoys are left out.
        static WeaponInfo Store(AvailablePart ap)
        {
            var mw = PartConfig.Module(ap, "ModuleWeapon"); var cm = PartConfig.Module(ap, "CMDropper"); var ecm = PartConfig.Module(ap, "ModuleECMJammer");
            // Every gun is listed under GUNS, built in, in a pod or on a turret; a cockpit with a gun is airframe.
            if (mw != null && Lower(mw, "weaponType") != "rocket") return Airframe(ap) ? null : Info(ap, WeaponKind.Gun, Role.Gun);
            if (PartConfig.Module(ap, "ModuleTurret") != null) return null;
            if (IsDropTank(ap)) return Info(ap, WeaponKind.Tank, Role.Tank);
            WeaponKind kind; Role role = Role.Pod;
            if (mw != null) { kind = WeaponKind.Rockets; role = Role.Ground; }
            else if (PartConfig.Module(ap, "ModuleRadar") != null) return null;
            // Engines, bays, cockpits and probe cores that carry a jammer or camera are airframe, not pods.
            else if (Airframe(ap)) return null;
            // An ECM module that is always on is stealth built into the part.
            else if (ecm != null) { if (Flag(ecm, "alwaysOn")) return null; kind = WeaponKind.Ecm; }
            else if (PartConfig.Module(ap, "ModuleTargetingCamera") != null) kind = WeaponKind.Targeting;
            else if (cm != null && new[] { "flare", "chaff", "smoke" }.Contains(Lower(cm, "countermeasureType"))) kind = WeaponKind.Dispenser;
            else return null;
            return Info(ap, kind, role);
        }

        static bool Airframe(AvailablePart ap) => new[] { "ModuleCommand", "ModuleEngines", "ModuleEnginesFX", "ModuleCargoBay", "KerbalSeat" }.Any(m => PartConfig.Module(ap, m) != null);

        static WeaponInfo Info(AvailablePart ap, WeaponKind kind, Role role) => new WeaponInfo { Part = ap, Name = ap.name, Title = ap.title, Kind = kind, Role = role,
            Mass = ap.partPrefab.mass + ap.partPrefab.GetResourceMass(), Search = (ap.title + " " + ap.name).ToLowerInvariant().Replace("-", "") };

        static bool Flag(ConfigNode n, string key) { var v = n.GetValue(key); return v != null && v.Trim().ToLowerInvariant() == "true"; }

        // BDArmory's engage flags win; without them the guidance says what a missile is for.
        static Role RoleOf(WeaponKind kind, ConfigNode ml)
        {
            if (kind == WeaponKind.Bomb) return Role.Bomb;
            if (kind == WeaponKind.Underwater) return Role.Torpedo;
            if (Flag(ml, "engageAir") || !Flag(ml, "engageGround") && Flag(ml, "engageMissile")) return Role.Air;
            if (Flag(ml, "engageGround")) return Role.Ground;
            string h = Lower(ml, "homingType"), t = Lower(ml, "targetingType");
            if (h == "slw" || Flag(ml, "engageSLW")) return Role.Torpedo;
            if (t == "laser" || t == "gps" || t == "antirad") return Role.Ground;
            if (h.StartsWith("aam") || h == "kappa" || h == "pronav" || h == "closthree" || h == "orbital") return Role.Air;
            return Role.Ground;
        }

        // BDALOADOUTS_CATEGORY nodes, from any mod or a player's own file, set a part's categories by name; the last that matches wins.
        public class CategoryRule
        {
            public string Part; public List<Role> Roles = new List<Role>(); public bool Hide;
            Regex match;
            public bool Matches(string name) => (match ?? (match = new Regex("^" + Regex.Escape(Part.Replace('_', '.')).Replace("\\*", ".*").Replace("\\?", ".") + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).IsMatch(name.Replace('_', '.'));

            public static CategoryRule Read(ConfigNode n)
            {
                string part = n.GetValue("part"), cats = n.GetValue("category");
                if (string.IsNullOrEmpty(part) || cats == null) { Debug.LogWarning("[BDALoadouts] BDALOADOUTS_CATEGORY needs part and category"); return null; }
                var r = new CategoryRule { Part = part.Trim() };
                foreach (var c in cats.Split(','))
                {
                    string k = c.Trim().ToUpperInvariant().Replace("-", "").Replace(" ", "");
                    if (k == "NONE" || k == "HIDE") { r.Hide = true; continue; }
                    Role role;
                    if (Parse(k, out role)) { if (!r.Roles.Contains(role)) r.Roles.Add(role); }
                    else Debug.LogWarning("[BDALoadouts] unknown category '" + c.Trim() + "' for " + part);
                }
                return r.Hide || r.Roles.Count > 0 ? r : null;
            }

            static bool Parse(string k, out Role r)
            {
                switch (k)
                {
                    case "AA": case "AIR": case "AIRTOAIR": r = Role.Air; return true;
                    case "AG": case "GROUND": case "AIRTOGROUND": r = Role.Ground; return true;
                    case "BOMB": case "BOMBS": r = Role.Bomb; return true;
                    case "TORP": case "TORPEDO": case "TORPEDOES": r = Role.Torpedo; return true;
                    case "POD": case "PODS": r = Role.Pod; return true;
                    case "GUN": case "GUNS": r = Role.Gun; return true;
                    case "TANK": case "TANKS": r = Role.Tank; return true;
                    case "OTHER": r = Role.Other; return true;
                    default: r = Role.Other; return false;
                }
            }
        }

        // Rules added in code, after the config nodes.
        public static readonly List<CategoryRule> Extra = new List<CategoryRule>();
        static List<CategoryRule> Rules() =>
            (GameDatabase.Instance?.GetConfigNodes("BDALOADOUTS_CATEGORY") ?? new ConfigNode[0]).Select(CategoryRule.Read).Where(r => r != null).Concat(Extra).ToList();
        public static void Rebuild() { all = null; Build(); }

        // A rule moves a store between categories, hides it, or lists a part BDArmory's settings don't show as a store.
        static WeaponInfo Apply(CategoryRule rule, AvailablePart ap, WeaponInfo w)
        {
            if (rule.Hide) return null;
            var first = rule.Roles[0];
            if (w == null) w = Info(ap, first == Role.Bomb ? WeaponKind.Bomb : first == Role.Tank ? WeaponKind.Tank : first == Role.Torpedo ? WeaponKind.Underwater : first == Role.Gun ? WeaponKind.Gun : WeaponKind.Pod, first);
            w.Role = first; w.Also = rule.Roles.Skip(1).ToList();
            return w;
        }

        public static bool Fits(WeaponInfo w, Accepts a)
        {
            switch (a)
            {
                case Accepts.Missiles: return w.Kind == WeaponKind.Missile;
                case Accepts.MissilesAndBombs: return w.Kind == WeaponKind.Missile || w.Kind == WeaponKind.Bomb;
                case Accepts.Bombs: return w.Kind == WeaponKind.Bomb;
                default: return true;
            }
        }
    }
}
