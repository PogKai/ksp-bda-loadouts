using System;
using System.Linq;
using System.Reflection;
using UnityEngine;

namespace BDALoadouts
{
    // LunaMultiplayer is optional and only read through reflection.
    public static class Lmp
    {
        static bool ready, tried;
        static PropertyInfo networkState, lockQuery, currentSettings;
        static MethodInfo controlBelongs, updateExists, updateBelongs;

        // Found by .NET name: the game's loader can list mod assemblies under other names.
        static Assembly Client => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "LmpClient");

        static void Init()
        {
            if (tried) return; tried = true;
            try
            {
                var asm = Client; if (asm == null) return;
                networkState = asm.GetType("LmpClient.MainSystem")?.GetProperty("NetworkState", BindingFlags.Public | BindingFlags.Static);
                lockQuery = asm.GetType("LmpClient.Systems.Lock.LockSystem")?.GetProperty("LockQuery", BindingFlags.Public | BindingFlags.Static);
                currentSettings = asm.GetType("LmpClient.Systems.SettingsSys.SettingsSystem")?.GetProperty("CurrentSettings", BindingFlags.Public | BindingFlags.Static);
                var lq = lockQuery?.PropertyType;
                controlBelongs = lq?.GetMethod("ControlLockBelongsToPlayer", new[] { typeof(Guid), typeof(string) });
                updateExists = lq?.GetMethod("UpdateLockExists", new[] { typeof(Guid) });
                updateBelongs = lq?.GetMethod("UpdateLockBelongsToPlayer", new[] { typeof(Guid), typeof(string) });
                ready = networkState != null && lockQuery != null && currentSettings != null && controlBelongs != null && updateExists != null && updateBelongs != null;
                Debug.Log("[BDALoadouts] LunaMultiplayer found, lock checks " + (ready ? "on" : "unavailable"));
            }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] LMP lookup failed: " + e.Message); }
        }

        // Connected to a server, whether or not the lock checks could be found.
        public static bool Online
        {
            get
            {
                Init(); if (networkState == null) return false;
                try { return Convert.ToInt32(networkState.GetValue(null, null)) > 0; }
                catch (Exception e) { Debug.LogWarning("[BDALoadouts] LMP state check failed: " + e.Message); return false; }
            }
        }

        static object protoSystem; static MethodInfo delayedSend; static bool sendTried;

        // Sends the craft to the server with a forced reload, so other players redraw it with its new weapons.
        public static void SendCraft(Vessel v)
        {
            if (!Online || v == null) return;
            try
            {
                if (!sendTried)
                {
                    sendTried = true;
                    var asm = Client;
                    var t = asm?.GetType("LmpClient.Systems.VesselProtoSys.VesselProtoSystem");
                    protoSystem = t?.GetProperty("Singleton", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)?.GetValue(null, null);
                    delayedSend = t?.GetMethod("DelayedSendVesselMessage", BindingFlags.Public | BindingFlags.Instance);
                }
                if (protoSystem == null || delayedSend == null) { Debug.LogWarning("[BDALoadouts] LMP craft send unavailable"); return; }
                var ps = delayedSend.GetParameters(); var args = new object[ps.Length];
                for (int i = 0; i < ps.Length; i++)
                {
                    var pt = ps[i].ParameterType;
                    args[i] = pt == typeof(Guid) ? (object)v.id : pt == typeof(float) ? (object)0.5f : pt == typeof(bool) ? (object)true
                        : pt == typeof(string) ? "BDA Loadouts rearm" : ps[i].HasDefaultValue ? ps[i].DefaultValue : (pt.IsValueType ? Activator.CreateInstance(pt) : null);
                }
                delayedSend.Invoke(protoSystem, args);
                Debug.Log("[BDALoadouts] LMP: sent " + v.vesselName + " with " + v.parts.Count + " parts for reload");
            }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] LMP craft send failed: " + e.Message); }
        }

        // Null when this player may change the vessel.
        public static string LockProblem(Vessel v)
        {
            if (!Online) return null;
            // Online but unable to tell who owns the craft: changes stay blocked.
            if (!ready) return "LMP LOCK CHECK UNAVAILABLE";
            try
            {
                var q = lockQuery.GetValue(null, null); var settings = currentSettings.GetValue(null, null);
                var t = settings.GetType();
                var name = (string)(t.GetField("PlayerName")?.GetValue(settings) ?? t.GetProperty("PlayerName")?.GetValue(settings, null));
                if (!(bool)controlBelongs.Invoke(q, new object[] { v.id, name })) return "NO CONTROL LOCK";
                if ((bool)updateExists.Invoke(q, new object[] { v.id }) && !(bool)updateBelongs.Invoke(q, new object[] { v.id, name })) return "ANOTHER PLAYER UPDATES THIS CRAFT";
                return null;
            }
            catch (Exception e) { Debug.LogWarning("[BDALoadouts] LMP lock check failed: " + e.Message); return "LMP LOCK CHECK FAILED"; }
        }
    }
}
