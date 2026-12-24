using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BDALoadouts
{
    // Where a landed craft may rearm: the KSC complex as installed (with any Kerbal Konstructs buildings around it), and any runway.
    public static class Bases
    {
        const double KscMargin = 500, KscMin = 2000, GroupNear = 6000, RunwayMargin = 300, RunwayDefault = 2500, RunwayLongest = 6000;
        public class Zone { public CelestialBody Body; public double Lat, Lon, R; public string Name; public bool Ksc; public int Buildings; }
        static List<Zone> zones;
        public static readonly List<Zone> Buildings = new List<Zone>(), KscSites = new List<Zone>();

        public static List<Zone> Zones { get { if (zones == null) Build(); return zones; } }

        public static Zone At(CelestialBody body, double lat, double lon)
        {
            if (body == null) return null;
            var at = body.GetWorldSurfacePosition(lat, lon, 0);
            return Zones.Where(z => z.Body == body && (Pos(z) - at).magnitude <= z.R).OrderByDescending(z => z.Ksc).FirstOrDefault();
        }
        // Runways placed or moved during play count at once: a craft standing outside every known spot has the list read again, at most every few seconds.
        public static Zone At(Vessel v)
        {
            if (v == null) return null;
            var z = At(v.mainBody, v.latitude, v.longitude);
            if (z != null || unchecked(Environment.TickCount - built) < RereadMs) return z;
            Forget(); return At(v.mainBody, v.latitude, v.longitude);
        }
        public static void Forget() { zones = null; }
        const int RereadMs = 3000; static int built; static string told;
        public static Vector3d Pos(Zone z) => z.Body.GetWorldSurfacePosition(z.Lat, z.Lon, 0);

        static void Build()
        {
            zones = new List<Zone>(); Buildings.Clear(); KscSites.Clear(); built = Environment.TickCount;
            var home = FlightGlobals.GetHomeBody();
            var ksc = new List<Zone>(); var kkNames = new HashSet<string>();
            var kk = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "KerbalKonstructs");
            try { if (kk != null) KkRunways(kk, home, kkNames); }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] Kerbal Konstructs runways unreadable: " + e.Message); }
            try
            {
                // KSC's own runway and pad.
                foreach (var f in PSystemSetup.Instance?.SpaceCenterFacilityLaunchSites ?? new List<PSystemSetup.SpaceCenterFacility>())
                {
                    var body = f.hostBody ?? home;
                    foreach (var sp in f.spawnPoints ?? new PSystemSetup.SpaceCenterFacility.SpawnPoint[0])
                    {
                        double lat, lon, alt; sp.GetSpawnPointLatLonAlt(out lat, out lon, out alt);
                        var z = new Zone { Body = body, Lat = lat, Lon = lon, R = RunwayDefault + RunwayMargin, Name = f.facilityDisplayName ?? f.name };
                        ksc.Add(z); KscSites.Add(z);
                        if (f.editorFacility == EditorFacility.SPH) zones.Add(z);
                    }
                }
                // Other runways that come with the game, such as Making History's.
                foreach (var site in PSystemSetup.Instance?.LaunchSites ?? new List<LaunchSite>())
                {
                    if (site.editorFacility != EditorFacility.SPH || kkNames.Contains(site.name) || kkNames.Contains(site.launchSiteName)) continue;
                    foreach (var sp in site.spawnPoints ?? new LaunchSite.SpawnPoint[0])
                        zones.Add(new Zone { Body = site.Body ?? home, Lat = sp.latitude, Lon = sp.longitude, R = RunwayDefault + RunwayMargin, Name = site.launchSiteName });
                }
            }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] launch sites unreadable: " + e.Message); }
            int buildings = 0;
            try { if (kk != null && ksc.Count > 0) buildings = KkNearKsc(kk, home, ksc); }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] Kerbal Konstructs buildings unreadable: " + e.Message); }
            if (ksc.Count > 0)
            {
                // One circle round KSC's launch sites and every building counted with them.
                var body = ksc[0].Body; var mid = ksc.Aggregate(Vector3d.zero, (a, z) => a + Pos(z)) / ksc.Count;
                double r = ksc.Max(z => (Pos(z) - mid).magnitude) + KscMargin;
                zones.Insert(0, new Zone { Body = body, Lat = body.GetLatitude(mid), Lon = body.GetLongitude(mid), R = Math.Max(r, KscMin), Name = "KSC", Ksc = true, Buildings = buildings });
            }
            var k = zones.FirstOrDefault(z => z.Ksc);
            string tell = "[BDALoadouts] rearm zones: KSC " + (k == null ? "none" : (k.R / 1000).ToString("0.0") + " km round, " + k.Buildings + " added buildings") + "; " + zones.Count(z => !z.Ksc) + " runways";
            if (tell != told) Debug.Log(told = tell);
        }

        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        static object Get(object o, string name)
        {
            var t = o as Type ?? o.GetType(); var target = o is Type ? null : o;
            var f = t.GetField(name, Any); if (f != null) return f.GetValue(target);
            return t.GetProperty(name, Any)?.GetValue(target, null);
        }
        static double Num(object o, string name) { var v = Get(o, name); return v == null ? double.NaN : Convert.ToDouble(v); }

        static void KkRunways(Assembly kk, CelestialBody home, HashSet<string> names)
        {
            var sites = Get(kk.GetType("KerbalKonstructs.Core.LaunchSiteManager"), "AllLaunchSites") as IEnumerable;
            foreach (var s in sites ?? new object[0])
            {
                string name = Convert.ToString(Get(s, "LaunchSiteName")); names.Add(name);
                if (Convert.ToString(Get(s, "sitecategory")) != "Runway" && !IsAirfield(name)) continue;
                double lat, lon, len = Num(s, "LaunchSiteLength"); var inst = Get(s, "staticInstance"); var body = Get(s, "body") as CelestialBody ?? home;
                // The site's own position is only read when the game loads, so a moved one is found by its model.
                if (inst == null || !Where(inst, body, out lat, out lon)) { lat = Num(s, "refLat"); lon = Num(s, "refLon"); }
                if (double.IsNaN(lat) || double.IsNaN(lon)) continue;
                zones.Add(new Zone { Body = body, Lat = lat, Lon = lon, R = Reach(len, inst == null ? 1 : Num(inst, "ModelScale"), name, inst == null ? null : ModelText(inst, "name")), Name = name });
            }
            // Runways without a launch site of their own, or whose site is filed under another category.
            foreach (var st in Statics(kk))
            {
                string model = ModelText(st, "name"), title = ModelText(st, "title"); double lat, lon;
                var body = Get(st, "CelestialBody") as CelestialBody ?? home;
                if (!IsRunway(model, title, ModelText(st, "category")) || !Where(st, body, out lat, out lon)) continue;
                zones.Add(new Zone { Body = body, Lat = lat, Lon = lon, R = Reach(0, Num(st, "ModelScale"), null, model, title), Name = Convert.ToString(Get(st, "Group")) + " " + title });
            }
        }

        static IEnumerable Statics(Assembly kk) => kk.GetType("KerbalKonstructs.Core.StaticDatabase")?.GetMethod("GetAllStatics", Any)?.Invoke(null, null) as IEnumerable ?? new object[0];
        static string ModelText(object st, string field) { var m = Get(st, "model"); return m == null ? "" : Convert.ToString(Get(m, field)); }

        static bool Where(object st, CelestialBody body, out double lat, out double lon)
        {
            lat = Num(st, "RefLatitude"); lon = Num(st, "RefLongitude");
            if (!double.IsNaN(lat) && Math.Abs(lat) <= 90 && (lat != 0 || lon != 0)) return true;
            var go = Get(st, "gameObject") as GameObject; if (go == null) return false;
            lat = body.GetLatitude(go.transform.position); lon = body.GetLongitude(go.transform.position); return true;
        }

        // New launch sites are filed under Other until their maker changes it, so the name counts too.
        public static bool IsAirfield(string site) { string s = (site ?? "").ToLowerInvariant(); return new[] { "runway", "airstrip", "landing strip", "airfield", "airport", "airbase", "air base" }.Any(s.Contains); }

        public static bool IsRunway(string model, string title, string category)
        {
            string s = (model + " " + title).ToLowerInvariant();
            return (s.Contains("runway") || s.Contains("airstrip") || category == "Runways") && !new[] { "light", "mark", "aim point", "sign", "taxi" }.Any(s.Contains);
        }

        // Listed runway lengths are often far off, so only believable ones count, or the one in the runway's name (2500m).
        public static double Reach(double listed, double scale, string site, params string[] models)
        {
            double len = RunwayDefault;
            if (listed <= RunwayLongest) len = Math.Max(len, listed);
            foreach (var n in new[] { site }.Concat(models))
            {
                var m = System.Text.RegularExpressions.Regex.Match(n ?? "", @"(?<!\d)(\d{3,4})\s?m", System.Text.RegularExpressions.RegexOptions.IgnoreCase); if (!m.Success) continue;
                double d = double.Parse(m.Groups[1].Value) * (n == site || !(scale > 1) ? 1 : scale);
                len = Math.Max(len, Math.Min(d, RunwayLongest));
            }
            return len + RunwayMargin;
        }

        // Buildings of every group whose middle lies near KSC (an expanded KSC) count as KSC.
        static int KkNearKsc(Assembly kk, CelestialBody home, List<Zone> ksc)
        {
            var all = new List<Zone>();
            foreach (var st in Statics(kk))
            {
                var body = Get(st, "CelestialBody") as CelestialBody ?? home; if (body != ksc[0].Body) continue;
                double lat, lon; if (!Where(st, body, out lat, out lon)) continue;
                string g = Convert.ToString(Get(st, "Group"));
                all.Add(new Zone { Body = body, Lat = lat, Lon = lon, Name = string.IsNullOrEmpty(g) || g == "Ungrouped" ? "~" + all.Count : g });
            }
            int n = 0;
            foreach (var grp in all.GroupBy(z => z.Name))
            {
                var list = grp.ToList(); var mid = list.Aggregate(Vector3d.zero, (a, z) => a + Pos(z)) / list.Count;
                if (!ksc.Any(k => (Pos(k) - mid).magnitude <= GroupNear)) continue;
                ksc.AddRange(list); Buildings.AddRange(list); n += list.Count;
            }
            return n;
        }
    }
}
