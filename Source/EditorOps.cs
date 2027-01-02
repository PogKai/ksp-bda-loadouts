using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace BDALoadouts
{
    // Uses the editor's own attach and detach steps, so the craft saves exactly as if the part had been placed by hand.
    public static class EditorOps
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly MethodInfo attachPart = typeof(EditorLogic).GetMethod("attachPart", Any);
        static readonly MethodInfo detachPart = typeof(EditorLogic).GetMethod("detachPart", Any);
        static readonly MethodInfo deletePart = typeof(EditorLogic).GetMethod("deletePart", Any);
        static readonly Type attachmentType = typeof(EditorLogic).Assembly.GetType("Attachment");

        public static bool Ready => attachPart != null && detachPart != null && deletePart != null && attachmentType != null;

        public static Part Attach(Slot s, WeaponInfo w, Quaternion craftRot, Vector3 nose, Trim trim = null)
        {
            var pose = Fit.Pose(s, w.Part, craftRot, nose, trim);
            var cs = w.Custom;
            var root = Attach(s.Host, s.HostNode, w.Part, pose, s.Type == SlotType.Node ? AttachModes.STACK : AttachModes.SRF_ATTACH, cs != null ? cs.Parts[0] : s.State);
            if (cs == null) return root;
            // The rest of a custom store, each part on its saved parent where it sat relative to the top part.
            var made = new List<Part> { root }; bool mir = CustomStores.Mirrored(cs, s);
            for (int i = 1; i < cs.Parts.Count; i++)
            {
                var n = cs.Parts[i]; var parent = made[CustomStores.Parent(n)]; bool srf = CustomStores.Srf(n);
                var ap = PartLoader.getPartInfoByName(n.GetValue("part"));
                var at = CustomStores.Place(root, n, mir);
                var pn = srf ? null : parent.FindAttachNode(n.GetValue("parentNode"));
                made.Add(Attach(parent, pn, ap, at, srf || pn == null ? AttachModes.SRF_ATTACH : AttachModes.STACK, n));
            }
            return root;
        }

        public static Part Attach(Part host, AttachNode hostNode, AvailablePart ap, WeaponPose pose, AttachModes mode, ConfigNode state = null)
        {
            var el = EditorLogic.fetch;
            var p = UnityEngine.Object.Instantiate(ap.partPrefab);
            p.gameObject.SetActive(true);
            p.name = ap.name;
            p.persistentId = FlightGlobals.CheckPartpersistentId(p.persistentId, p, false, true);
            CustomStores.ApplyState(p, state);
            p.InitializeModules();
            p.transform.SetPositionAndRotation(pose.Pos, pose.Rot);
            p.attachMode = mode;
            var callerNode = pose.NodeId == "srfAttach" ? p.srfAttachNode : p.FindAttachNode(pose.NodeId);

            var a = Activator.CreateInstance(attachmentType, true);
            Set(a, "possible", true);
            Set(a, "mode", p.attachMode);
            Set(a, "potentialParent", host);
            Set(a, "caller", p);
            Set(a, "callerPartNode", callerNode);
            Set(a, "otherPartNode", hostNode);
            Set(a, "position", pose.Pos);
            Set(a, "rotation", pose.Rot);
            attachPart.Invoke(el, new[] { (object)p, a });
            p.gameObject.SetLayerRecursive(0, true, 2097152);
            GameEvents.onEditorPartEvent.Fire(ConstructionEventType.PartAttached, p);
            return p;
        }

        public static void Remove(Part w)
        {
            var el = EditorLogic.fetch;
            // Every part going away leaves its symmetry partners first, or the craft would save links to deleted parts.
            foreach (var x in CustomStores.Subtree(w))
            {
                foreach (var c in x.symmetryCounterparts) c.symmetryCounterparts.Remove(x);
                x.symmetryCounterparts.Clear();
            }
            detachPart.Invoke(el, new object[] { w });
            GameEvents.onEditorPartEvent.Fire(ConstructionEventType.PartDetached, w);
            deletePart.Invoke(el, new object[] { w, false, false });
        }

        // Moves an attached store the way the editor's offset and rotate tools do, so its own reset and save keep working.
        public static void Place(Part w, WeaponPose pose)
        {
            w.transform.SetPositionAndRotation(pose.Pos, pose.Rot);
            w.attPos = w.transform.localPosition - w.attPos0;
            w.attRotation = w.attRotation * Quaternion.Inverse(w.attRotation0) * w.transform.localRotation;
            w.attRotation0 = w.transform.localRotation;
            GameEvents.onEditorPartEvent.Fire(ConstructionEventType.PartOffset, w);
            GameEvents.onEditorPartEvent.Fire(ConstructionEventType.PartRotated, w);
        }

        // One undo step for a whole change.
        public static void Commit() => EditorLogic.fetch.SetBackup();

        static void Set(object o, string field, object v) => attachmentType.GetField(field, Any).SetValue(o, v);
    }
}
