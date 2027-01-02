using System.Linq;
using System.Collections.Generic;
using UnityEngine;

namespace BDALoadouts
{
    // Orthographic picture of the craft: dark green fill, bright green wire, black background.
    public class CraftView
    {
        public RenderTexture Texture;
        Material fill, wire, dimFill, dimWire;
        // Parts drawn faint, so another part stands out (the mount in a close-up, with its weapons dimmed).
        readonly HashSet<int> dimIds = new HashSet<int>();
        readonly HashSet<Mesh> dimMeshes = new HashSet<Mesh>();
        public void SetDim(IEnumerable<Part> dim)
        {
            var ids = new HashSet<int>(dim.Where(p => p != null).Select(p => p.GetInstanceID()));
            if (ids.SetEquals(dimIds)) return;
            dimIds.Clear(); dimIds.UnionWith(ids); stale = true;
        }
        // Parts being moved by hand are left out of the merged copy and drawn where they are now, so a drag does not rebuild it.
        readonly HashSet<int> looseIds = new HashSet<int>();
        readonly HashSet<Renderer> loose = new HashSet<Renderer>();
        readonly List<KeyValuePair<Mesh, Transform>> looseMeshes = new List<KeyValuePair<Mesh, Transform>>(); readonly List<Part> looseOwner = new List<Part>();
        // World moves for loose parts shown somewhere other than where they are.
        public Dictionary<Part, Matrix4x4> LooseMoves;
        Material looseFill, looseWire;
        public bool SetLoose(IEnumerable<Part> parts)
        {
            var ids = new HashSet<int>(parts.Where(p => p != null).Select(p => p.GetInstanceID()));
            if (ids.SetEquals(looseIds)) return false;
            looseIds.Clear(); looseIds.UnionWith(ids); FindLoose(); stale = true; return true;
        }
        void FindLoose()
        {
            loose.Clear(); if (looseIds.Count == 0) return;
            foreach (var r in filters.Where(f => f != null).Select(f => f.GetComponent<Renderer>()).Concat(skins.Cast<Renderer>()))
            { var p = r != null ? r.GetComponentInParent<Part>() : null; if (p != null && looseIds.Contains(p.GetInstanceID())) loose.Add(r); }
        }
        public void Regather() => stale = true;
        // Centre is kept relative to the craft's root, so a floating-origin shift between redraws moves it with the craft.
        Vector3 centerLocal, right, up, look;
        Transform root; int shape; bool stale = true;
        readonly HashSet<int> partIds = new HashSet<int>();
        Vector3 center => root != null ? root.TransformPoint(centerLocal) : centerLocal;
        float halfW, halfH;
        readonly List<Mesh> baked = new List<Mesh>();
        readonly List<Mesh> merged = new List<Mesh>();
        readonly List<Vector3> points = new List<Vector3>();
        readonly List<KeyValuePair<Mesh, Matrix4x4>> meshes = new List<KeyValuePair<Mesh, Matrix4x4>>();
        readonly List<MeshFilter> filters = new List<MeshFilter>();
        readonly List<SkinnedMeshRenderer> skins = new List<SkinnedMeshRenderer>();
        readonly List<bool> dimSource = new List<bool>(); // per gathered mesh, before merging

        public Vector3 Right => right;
        public Vector3 Up => up;
        // Points from the craft toward the camera.
        public Vector3 Look => look;
        // 1 = whole craft fits; Pan is metres along screen right and up.
        public float Zoom = 1f;
        public Vector2 Pan;
        // Extra slide, metres, so the picked station clears the weapon list.
        public Vector2 Shift;
        // Shares of the picture's height kept free for text above and below; a craft that fits between them stays centred.
        public float Above, Under;
        public float HalfWidth => halfW;
        public float HalfHeight => halfH;
        // For checks: parts that had a mesh drawn, and the drawn picture's size in metres (screen right, up) before padding.
        public readonly HashSet<Part> DrawnParts = new HashSet<Part>();
        public int DimMeshCount => dimMeshes.Count;
        public Vector2 ContentSize { get; private set; }

        public CraftView(int w, int h)
        {
            Texture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 }; Texture.Create();
            var sh = Shader.Find("Hidden/Internal-Colored");
            fill = Make(sh, new Color(0.02f, 0.22f, 0.05f, 1f), 1, 4);
            wire = Make(sh, new Color(0.25f, 1f, 0.35f, 0.55f), 0, 4);
            dimFill = Make(sh, new Color(0.01f, 0.08f, 0.02f, 1f), 1, 4);
            dimWire = Make(sh, new Color(0.25f, 1f, 0.35f, 0.16f), 0, 4);
            looseFill = Make(sh, new Color(0.06f, 0.36f, 0.12f, 1f), 1, 4);
            looseWire = Make(sh, new Color(0.7f, 1f, 0.75f, 0.8f), 0, 4);
            fuelMat = new[] { Make(sh, new Color(0.08f, 0.55f, 0.18f, 1f), 1, 4), Make(sh, new Color(0.6f, 0.36f, 0.04f, 1f), 1, 4), Make(sh, new Color(0.8f, 1f, 0.8f, 1f), 0, 4), Make(sh, new Color(1f, 0.75f, 0.2f, 1f), 0, 4) };
        }

        // Fuel page: the tanks are drawn over the faint craft, with their liquid and a line around each at its level.
        public class Level { public Part Part; public float Share; public bool Picked; }
        class Shell { public Part Part; public Vector3 Mid; public List<Vector3> V = new List<Vector3>(); public List<int> T = new List<int>(); }
        List<Level> fuel; Vector3 fuelUp; bool fuelStale;
        readonly List<Shell> shells = new List<Shell>();
        // Liquid, liquid of a low tank, line, line of a picked tank.
        readonly Mesh[] fuelMesh = new Mesh[4]; Material[] fuelMat;
        readonly List<KeyValuePair<Part, KeyValuePair<Mesh, Matrix4x4>>> sources = new List<KeyValuePair<Part, KeyValuePair<Mesh, Matrix4x4>>>();
        public int FuelTriangles => fuelMesh[0] == null ? 0 : (int)(fuelMesh[0].GetIndexCount(0) + fuelMesh[1].GetIndexCount(0)) / 3;

        public void SetFuel(List<Level> levels, Vector3 upInRoot)
        {
            bool same = levels != null && fuel != null && upInRoot == fuelUp && levels.Count == fuel.Count
                && !levels.Where((l, i) => l.Part != fuel[i].Part || l.Picked != fuel[i].Picked || Mathf.Abs(l.Share - fuel[i].Share) > 0.002f).Any();
            if (same) return;
            fuel = levels; fuelUp = upInRoot; fuelStale = true;
        }

        // Keeps what lies below the cut, in root space, and gives the outline where the surface crosses it.
        public static void Below(List<Vector3> v, List<int> t, Vector3 axis, float cut, List<Vector3> outV, List<int> outT, List<Vector3> line)
        {
            for (int i = 0; i + 2 < t.Count; i += 3)
            {
                int start = outV.Count, n = 0; Vector3 c0 = Vector3.zero, c1 = Vector3.zero; int crossings = 0;
                for (int k = 0; k < 3; k++)
                {
                    Vector3 a = v[t[i + k]], b = v[t[i + (k + 1) % 3]]; float ha = Vector3.Dot(a, axis) - cut, hb = Vector3.Dot(b, axis) - cut;
                    if (ha <= 0) { outV.Add(a); n++; }
                    if (ha <= 0 == hb <= 0) continue;
                    var x = a + (b - a) * (ha / (ha - hb)); outV.Add(x); n++;
                    if (crossings++ == 0) c0 = x; else c1 = x;
                }
                for (int k = 2; k < n; k++) { outT.Add(start); outT.Add(start + k - 1); outT.Add(start + k); }
                if (crossings == 2) { line.Add(c0); line.Add(c1); }
            }
        }

        static void Span(Shell s, Vector3 axis, out float low, out float high)
        {
            low = float.MaxValue; high = float.MinValue;
            foreach (var i in s.T) { float h = Vector3.Dot(s.V[i], axis); if (h < low) low = h; if (h > high) high = h; }
        }

        void BuildFuel()
        {
            fuelStale = false;
            if (fuel == null) { foreach (var m in fuelMesh) if (m != null) Object.Destroy(m); System.Array.Clear(fuelMesh, 0, 4); shells.Clear(); return; }
            if (shells.Count == 0)
            {
                var wanted = new HashSet<Part>(fuel.Select(l => l.Part)); var tmpV = new List<Vector3>(); var tmpT = new List<int>();
                foreach (var g in sources.Where(s => s.Key != null && wanted.Contains(s.Key) && s.Value.Key != null && s.Value.Key.isReadable).GroupBy(s => s.Key))
                {
                    var sh = new Shell { Part = g.Key };
                    foreach (var kv in g)
                    {
                        var mesh = kv.Value.Key; int at = sh.V.Count; mesh.GetVertices(tmpV); foreach (var q in tmpV) sh.V.Add(kv.Value.Value.MultiplyPoint3x4(q));
                        for (int i = 0; i < mesh.subMeshCount; i++) if (mesh.GetTopology(i) == MeshTopology.Triangles) { mesh.GetTriangles(tmpT, i); foreach (var x in tmpT) sh.T.Add(x + at); }
                    }
                    if (sh.T.Count == 0) continue;
                    Vector3 lo = Vector3.one * float.MaxValue, hi = -lo; foreach (var i in sh.T) { lo = Vector3.Min(lo, sh.V[i]); hi = Vector3.Max(hi, sh.V[i]); }
                    sh.Mid = (lo + hi) / 2; shells.Add(sh);
                }
            }
            var v = new[] { new List<Vector3>(), new List<Vector3>(), new List<Vector3>(), new List<Vector3>() }; var t = new[] { new List<int>(), new List<int>() };
            foreach (var l in fuel)
            {
                var s = shells.FirstOrDefault(x => x.Part == l.Part); if (s == null) continue;
                float low, high; Span(s, fuelUp, out low, out high);
                int kind = l.Share <= 0.25f ? 1 : 0; if (l.Share <= 0) continue;
                Below(s.V, s.T, fuelUp, l.Share >= 1 ? high + 1 : Mathf.Lerp(low, high, l.Share), v[kind], t[kind], v[l.Picked ? 3 : 2]);
            }
            for (int i = 0; i < 4; i++)
            {
                if (fuelMesh[i] == null) fuelMesh[i] = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                fuelMesh[i].Clear(); fuelMesh[i].SetVertices(v[i]);
                if (i < 2) fuelMesh[i].SetTriangles(t[i], 0); else fuelMesh[i].SetIndices(Enumerable.Range(0, v[i].Count).ToArray(), MeshTopology.Lines, 0);
            }
        }

        // The middle of a tank in the world, for its label.
        public bool FuelCentre(Part p, out Vector3 mid)
        {
            mid = Vector3.zero; var s = shells.FirstOrDefault(x => x.Part == p); if (s == null || root == null) return false;
            mid = root.TransformPoint(s.Mid); return true;
        }

        // The tank a ray meets first.
        public Part FuelAt(Ray world)
        {
            if (root == null) return null;
            Vector3 o = root.InverseTransformPoint(world.origin), d = root.InverseTransformVector(world.direction), n; float best = float.MaxValue; Part hit = null;
            foreach (var s in shells) { float at = Meet(s.V, s.T, o, d, out n); if (at < best) { best = at; hit = s.Part; } }
            return hit;
        }

        // How far along a ray the nearest triangle is, MaxValue when it misses.
        static float Meet(IList<Vector3> v, IList<int> t, Vector3 o, Vector3 d, out Vector3 normal)
        {
            float best = float.MaxValue; normal = Vector3.zero;
            for (int i = 0; i < t.Count; i += 3)
            {
                Vector3 a = v[t[i]], e1 = v[t[i + 1]] - a, e2 = v[t[i + 2]] - a, p = Vector3.Cross(d, e2);
                float det = Vector3.Dot(e1, p); if (Mathf.Abs(det) < 1e-12f) continue;
                var s = o - a; float u = Vector3.Dot(s, p) / det; if (u < 0 || u > 1) continue;
                var q = Vector3.Cross(s, e1); float w = Vector3.Dot(d, q) / det; if (w < 0 || u + w > 1) continue;
                float at = Vector3.Dot(e2, q) / det; if (at > 0 && at < best) { best = at; normal = Vector3.Cross(e1, e2); }
            }
            return best;
        }

        // New picture size; the craft copy is kept.
        public void Resize(int w, int h)
        {
            Texture.Release(); Object.Destroy(Texture);
            Texture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 }; Texture.Create();
        }

        static Material Make(Shader sh, Color c, int zWrite, int zTest)
        {
            var m = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_Cull", 0); m.SetInt("_ZWrite", zWrite); m.SetInt("_ZTest", zTest);
            m.SetColor("_Color", c);
            return m;
        }

        // Remembers the craft's mesh objects, as procedural wings replace theirs after load. Copies are rebuilt only when shapes change.
        public void Collect(IList<Part> parts, Transform craftRoot)
        {
            var ids = new HashSet<int>(parts.Where(p => p != null).Select(p => p.GetInstanceID()));
            if (craftRoot == root && ids.SetEquals(partIds)) return;
            root = craftRoot; partIds.Clear(); partIds.UnionWith(ids); stale = true;
            filters.Clear(); skins.Clear();
            foreach (var p in parts)
            {
                if (p == null || IsDecal(p)) continue;
                filters.AddRange(p.FindModelComponents<MeshFilter>().Where(m => !IsGlow(m.GetComponent<Renderer>())));
                skins.AddRange(p.FindModelComponents<SkinnedMeshRenderer>().Where(r => !IsGlow(r)));
            }
            FindLoose();
        }

        // Cheap fingerprint of every mesh and its place on the craft; procedural wings and moving parts change it.
        int Shape()
        {
            var inv = root != null ? root.worldToLocalMatrix : Matrix4x4.identity; int h = 17;
            foreach (var mf in filters)
            {
                if (mf == null) { h = h * 31 + 1; continue; }
                var m = mf.sharedMesh; var r = mf.GetComponent<MeshRenderer>();
                if (r != null && loose.Contains(r)) continue;
                bool on = m != null && mf.gameObject.activeInHierarchy && r != null && r.enabled;
                h = h * 31 + (on ? m.GetInstanceID() * 7 + m.vertexCount : 3);
                if (!on) continue;
                var q = inv * mf.transform.localToWorldMatrix;
                for (int i = 0; i < 12; i++) h = h * 31 + Mathf.RoundToInt(q[i % 3, i / 3] * 200f);
            }
            foreach (var sr in skins) h = h * 31 + (sr != null && sr.enabled && sr.gameObject.activeInHierarchy ? sr.GetInstanceID() : 5);
            return h;
        }

        // For checks: how many times the craft copy was rebuilt.
        public int Gathers;

        void Gather()
        {
            Gathers++;
            var inv = root != null ? root.worldToLocalMatrix : Matrix4x4.identity;
            solid.Clear(); meshes.Clear(); DrawnParts.Clear(); dimMeshes.Clear(); dimSource.Clear(); looseMeshes.Clear(); looseOwner.Clear(); sources.Clear(); shells.Clear(); fuelStale = true;
            foreach (var m in baked) Object.Destroy(m); baked.Clear();
            foreach (var mf in filters)
            {
                if (mf == null || mf.sharedMesh == null || !mf.gameObject.activeInHierarchy) continue;
                var r = mf.GetComponent<MeshRenderer>();
                if (r == null || !r.enabled) continue;
                if (loose.Contains(r)) { looseMeshes.Add(new KeyValuePair<Mesh, Transform>(mf.sharedMesh, mf.transform)); looseOwner.Add(mf.GetComponentInParent<Part>()); continue; }
                meshes.Add(new KeyValuePair<Mesh, Matrix4x4>(mf.sharedMesh, inv * mf.transform.localToWorldMatrix));
                var owner = mf.GetComponentInParent<Part>(); if (owner != null) DrawnParts.Add(owner);
                dimSource.Add(owner != null && dimIds.Contains(owner.GetInstanceID())); sources.Add(new KeyValuePair<Part, KeyValuePair<Mesh, Matrix4x4>>(owner, meshes[meshes.Count - 1]));
            }
            foreach (var sr in skins)
            {
                if (sr == null || !sr.enabled || !sr.gameObject.activeInHierarchy || sr.sharedMesh == null) continue;
                var m = new Mesh(); sr.BakeMesh(m); baked.Add(m);
                if (loose.Contains(sr)) { looseMeshes.Add(new KeyValuePair<Mesh, Transform>(m, sr.transform)); looseOwner.Add(sr.GetComponentInParent<Part>()); continue; }
                meshes.Add(new KeyValuePair<Mesh, Matrix4x4>(m, inv * sr.transform.localToWorldMatrix));
                var owner = sr.GetComponentInParent<Part>(); if (owner != null) DrawnParts.Add(owner);
                dimSource.Add(owner != null && dimIds.Contains(owner.GetInstanceID())); sources.Add(new KeyValuePair<Part, KeyValuePair<Mesh, Matrix4x4>>(owner, meshes[meshes.Count - 1]));
            }
            Merge();
        }

        // Copied, because procedural wing panels did not draw reliably from their own meshes.
        void Merge()
        {
            var keep = new List<KeyValuePair<Mesh, Matrix4x4>>();
            var v = new List<Vector3>(); var t = new List<int>(); var tmpV = new List<Vector3>(); var tmpT = new List<int>();
            merged.Clear(); points.Clear();
            bool dimPass = false;
            System.Action flush = () =>
            {
                if (v.Count == 0) return;
                var m = new Mesh { indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
                m.SetVertices(v); m.SetTriangles(t, 0); baked.Add(m); merged.Add(m); points.AddRange(v);
                keep.Add(new KeyValuePair<Mesh, Matrix4x4>(m, Matrix4x4.identity));
                if (dimPass) dimMeshes.Add(m);
                v.Clear(); t.Clear();
            };
            for (int pass = 0; pass < 2; pass++)
            {
            dimPass = pass == 1;
            for (int k = 0; k < meshes.Count; k++)
            {
                if (dimSource[k] != dimPass) continue;
                var kv = meshes[k]; var mesh = kv.Key;
                if (!mesh.isReadable) { keep.Add(kv); if (dimPass) dimMeshes.Add(mesh); continue; }
                tmpV.Clear(); mesh.GetVertices(tmpV);
                // Only vertices a triangle uses: spare ones are invisible but would stretch the fit.
                var remap = new int[tmpV.Count];
                for (int i = 0; i < remap.Length; i++) remap[i] = -1;
                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    if (mesh.GetTopology(i) != MeshTopology.Triangles) continue;
                    tmpT.Clear(); mesh.GetTriangles(tmpT, i);
                    foreach (var x in tmpT)
                    {
                        if (remap[x] < 0) { remap[x] = v.Count; v.Add(kv.Value.MultiplyPoint3x4(tmpV[x])); }
                        t.Add(remap[x]);
                    }
                }
                if (v.Count > 500000) flush();
            }
            flush();
            }
            meshes.Clear(); meshes.AddRange(keep);
            // Loose parts still count toward the fit, from where they were at the last rebuild.
            var toRoot = root != null ? root.worldToLocalMatrix : Matrix4x4.identity;
            foreach (var kv in looseMeshes.Where(x => x.Key.isReadable && x.Value != null))
            { kv.Key.GetVertices(tmpV); var at = toRoot * kv.Value.localToWorldMatrix; foreach (var q in tmpV) points.Add(at.MultiplyPoint3x4(q)); }
        }

        // Flares and glows have no surface and would draw as solid plates. Blending particle shaders are also glass, so of those only flat discs go.
        public static bool IsGlow(Renderer r)
        {
            if (r == null) return false;
            if (r.shadowCastingMode == UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly) return true;
            var ms = r.sharedMaterials; if (ms.Length == 0) return false;
            var mesh = r is SkinnedMeshRenderer ? ((SkinnedMeshRenderer)r).sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
            var size = mesh != null ? mesh.bounds.size : Vector3.zero; bool flat = Mathf.Min(size.x, Mathf.Min(size.y, size.z)) < 0.001f;
            return ms.All(m => m != null && m.shader != null && (m.shader.name.Contains("Additive") || flat && m.shader.name.Contains("Particles/")));
        }

        // Decals change how a surface looks, not its shape; their projection boxes would draw as solid panels.
        public static bool IsDecal(Part p) => p.Modules.Cast<PartModule>().Any(m => m.moduleName.StartsWith("ModuleConformal"));

        public void Draw(Vector3 toCamera, Vector3 screenUp)
        {
            look = toCamera.normalized; up = Vector3.ProjectOnPlane(screenUp, look).normalized;
            right = Vector3.Cross(up, -look);
            int now = Shape();
            if (stale || now != shape) { Gather(); shape = now; stale = false; }
            if (fuelStale) BuildFuel();
            if (meshes.Count == 0) return;
            var toWorld = root != null ? root.localToWorldMatrix : Matrix4x4.identity;
            // Screen axes in root space, plus the root's offset along them, so stored points need no conversion.
            Vector3 rl = toWorld.transpose.MultiplyVector(right), ul = toWorld.transpose.MultiplyVector(up), ll = toWorld.transpose.MultiplyVector(look);
            Vector3 t0 = toWorld.GetColumn(3); float ro = Vector3.Dot(t0, right), uo = Vector3.Dot(t0, up), lo = Vector3.Dot(t0, look);

            // Fit tightly to the craft as seen from this angle.
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = -min; float dMin = float.MaxValue, dMax = float.MinValue;
            // Fitted by actual vertices, as a box around merged copies tilts against the craft in flight.
            foreach (var q in points)
            {
                var sp = new Vector2(Vector3.Dot(q, rl) + ro, Vector3.Dot(q, ul) + uo); float d = Vector3.Dot(q, ll) + lo;
                min = Vector2.Min(min, sp); max = Vector2.Max(max, sp); dMin = Mathf.Min(dMin, d); dMax = Mathf.Max(dMax, d);
            }
            foreach (var kv in meshes.Where(x => !merged.Contains(x.Key)))
                for (int i = 0; i < 8; i++)
                {
                    var b = kv.Key.bounds; var e = b.extents;
                    var q = (toWorld * kv.Value).MultiplyPoint3x4(b.center + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z));
                    var sp = new Vector2(Vector3.Dot(q, right), Vector3.Dot(q, up)); float d = Vector3.Dot(q, look);
                    min = Vector2.Min(min, sp); max = Vector2.Max(max, sp); dMin = Mathf.Min(dMin, d); dMax = Mathf.Max(dMax, d);
                }
            float aspect = (float)Texture.width / Texture.height;
            ContentSize = max - min;
            Vector2 mid = (min + max) / 2, ext = (max - min) / 2 * 1.12f;
            float tall = (max.y - min.y) / 2 * 1.03f, fitW = Mathf.Max(ext.x, ext.y * aspect, 0.5f); fitW = Mathf.Max(fitW, tall / (1 - Above - Under) * aspect);
            float fitH = fitW / aspect; mid.y += Mathf.Clamp(0, tall - fitH * (1 - 2 * Above), fitH * (1 - 2 * Under) - tall);
            halfW = fitW / Mathf.Max(Zoom, 1f); halfH = halfW / aspect;
            mid += Pan + Shift;
            var c = right * mid.x + up * mid.y + look * ((dMin + dMax) / 2);
            centerLocal = root != null ? root.InverseTransformPoint(c) : c;
            var camPos = right * mid.x + up * mid.y + look * (dMax + 5f);
            var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(camPos, Quaternion.LookRotation(-look, up), Vector3.one).inverse;
            var proj = Matrix4x4.Ortho(-halfW, halfW, -halfH, halfH, 0.1f, dMax - dMin + 10f);

            // A command buffer lets Unity adapt the matrices to the graphics API (flipped Y, reversed depth).
            using (var cb = new UnityEngine.Rendering.CommandBuffer { name = "BDALoadouts view" })
            {
                cb.SetRenderTarget(Texture);
                cb.ClearRenderTarget(true, true, Color.black);
                cb.SetViewProjectionMatrices(view, proj);
                foreach (var kv in meshes) for (int i = 0; i < kv.Key.subMeshCount; i++) cb.DrawMesh(kv.Key, toWorld * kv.Value, dimMeshes.Contains(kv.Key) ? dimFill : fill, i);
                DrawLoose(cb, looseFill);
                Graphics.ExecuteCommandBuffer(cb);
            }
            using (var cb = new UnityEngine.Rendering.CommandBuffer { name = "BDALoadouts wire" })
            {
                cb.SetRenderTarget(Texture);
                cb.SetViewProjectionMatrices(view, proj);
                foreach (var kv in meshes) for (int i = 0; i < kv.Key.subMeshCount; i++) cb.DrawMesh(kv.Key, toWorld * kv.Value, dimMeshes.Contains(kv.Key) ? dimWire : wire, i);
                DrawLoose(cb, looseWire);
                GL.wireframe = true; Graphics.ExecuteCommandBuffer(cb); GL.wireframe = false;
            }
            if (fuel == null) return;
            // Tanks show through the craft around them, so depth starts over; liquid sits a hair in front of the tank's own skin.
            var tanks = meshes.Where(kv => !dimMeshes.Contains(kv.Key)).ToList(); var front = Matrix4x4.Translate(look * 0.01f) * toWorld;
            using (var cb = new UnityEngine.Rendering.CommandBuffer { name = "BDALoadouts fuel" })
            {
                cb.SetRenderTarget(Texture); cb.ClearRenderTarget(true, false, Color.black); cb.SetViewProjectionMatrices(view, proj);
                foreach (var kv in tanks) for (int i = 0; i < kv.Key.subMeshCount; i++) cb.DrawMesh(kv.Key, toWorld * kv.Value, fill, i);
                for (int i = 0; i < 2; i++) cb.DrawMesh(fuelMesh[i], front, fuelMat[i], 0);
                Graphics.ExecuteCommandBuffer(cb);
            }
            using (var cb = new UnityEngine.Rendering.CommandBuffer { name = "BDALoadouts fuel lines" })
            {
                cb.SetRenderTarget(Texture); cb.SetViewProjectionMatrices(view, proj); float px = 2 * halfH / Texture.height;
                foreach (var kv in tanks) for (int i = 0; i < kv.Key.subMeshCount; i++) cb.DrawMesh(kv.Key, Matrix4x4.Translate(look * 0.02f) * toWorld * kv.Value, dimWire, i);
                for (int i = 2; i < 4; i++) for (int k = -1; k <= 1; k++) cb.DrawMesh(fuelMesh[i], Matrix4x4.Translate(look * 0.03f + up * k * px) * toWorld, fuelMat[i], 0);
                GL.wireframe = true; Graphics.ExecuteCommandBuffer(cb); GL.wireframe = false;
            }
        }

        void DrawLoose(UnityEngine.Rendering.CommandBuffer cb, Material m)
        {
            for (int k = 0; k < looseMeshes.Count; k++)
            {
                var kv = looseMeshes[k]; if (kv.Key == null || kv.Value == null) continue;
                Matrix4x4 move, at = kv.Value.localToWorldMatrix; if (LooseMoves != null && looseOwner[k] != null && LooseMoves.TryGetValue(looseOwner[k], out move)) at = move * at;
                for (int i = 0; i < kv.Key.subMeshCount; i++) cb.DrawMesh(kv.Key, at, m, i);
            }
        }

        // 0..1 across the picture, origin top-left for GUI use.
        // A ray into the craft through a point of the picture (0..1, top-left origin).
        public Ray RayAt(Vector2 uv)
        {
            var o = center + right * ((uv.x * 2 - 1) * halfW) + up * ((1 - uv.y * 2) * halfH) + look * 1000f;
            return new Ray(o, -look);
        }

        // The drawn surface a ray meets first, faint parts left out; the normal faces the viewer.
        readonly Dictionary<Mesh, KeyValuePair<Vector3[], int[]>> solid = new Dictionary<Mesh, KeyValuePair<Vector3[], int[]>>();
        public bool Surface(Ray world, out Vector3 pos, out Vector3 normal)
        {
            pos = normal = Vector3.zero; if (root == null) return false;
            Vector3 o = root.InverseTransformPoint(world.origin), d = root.InverseTransformVector(world.direction); float best = float.MaxValue; var n = Vector3.zero;
            foreach (var m in merged)
            {
                if (dimMeshes.Contains(m)) continue;
                KeyValuePair<Vector3[], int[]> g; if (!solid.TryGetValue(m, out g)) solid[m] = g = new KeyValuePair<Vector3[], int[]>(m.vertices, m.triangles);
                Vector3 facing; float at = Meet(g.Key, g.Value, o, d, out facing); if (at < best) { best = at; n = facing; }
            }
            if (best == float.MaxValue) return false;
            if (Vector3.Dot(n, d) > 0) n = -n;
            pos = root.TransformPoint(o + d * best); normal = root.TransformDirection(n.normalized);
            return true;
        }

        public Vector2 ToScreen(Vector3 world)
        {
            var d = world - center;
            return new Vector2((Vector3.Dot(d, right) / halfW + 1) / 2, 1 - (Vector3.Dot(d, up) / halfH + 1) / 2);
        }

        public void Dispose()
        {
            foreach (var m in baked) Object.Destroy(m); baked.Clear();
            if (Texture != null) { Texture.Release(); Object.Destroy(Texture); }
            foreach (var m in fuelMesh) if (m != null) Object.Destroy(m); foreach (var m in fuelMat) Object.Destroy(m);
            Object.Destroy(fill); Object.Destroy(wire); Object.Destroy(dimFill); Object.Destroy(dimWire); Object.Destroy(looseFill); Object.Destroy(looseWire);
        }
    }
}
