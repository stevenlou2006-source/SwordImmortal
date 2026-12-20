using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static UnityEngine.Mathf;

namespace SwordImmortal
{
    public sealed class SwordFlightFx : MonoBehaviour
    {
        internal SwordCanvas Fx;

        public void SetMounted(bool mounted)
        {
            try
            {
                if (!Fx || gameObject.activeSelf == mounted) return;
                Fx.ResetWake();
                gameObject.SetActive(mounted);
            }
            catch (Exception e) { SwordVfx.Report(e); }
        }

        public void Tick(Vector3 swordPos, Quaternion swordRot, float speed01, float charge01)
        {
            try
            {
                if (!Fx || !isActiveAndEnabled) return;
                transform.SetPositionAndRotation(swordPos, swordRot);
                Fx.Flight(Clamp01(speed01), Clamp01(charge01));
            }
            catch (Exception e) { SwordVfx.Report(e); }
        }
    }

    internal enum SwordKind { Flight, Ultimate, Qi, Charge, Full, Impact, Stasis }

    public static class SwordVfx
    {
        internal static int VfxLayer = -1;
        private static bool _layerLogged;
        private static readonly List<SwordCanvas> Live = new List<SwordCanvas>();
        private static SwordCanvas charge;
        private static bool reported;

        internal static void Report(Exception e)
        {
            if (reported) return;
            reported = true;
            Debug.LogException(e);
        }

        internal static void Forget(SwordCanvas fx)
        {
            Live.Remove(fx);
            if (charge == fx) charge = null;
        }

        /// <summary>
        /// 挑一个「主相机 cullingMask 可见、且当前场景里没有任何 Renderer/Collider 占用」的高编号层（31→8）作为本模组特效专用层；
        /// 这样室内上帝视角的双相机剖顶里，叠层相机 B 只会画到本模组特效，不会把游戏物体重复画出来。找不到空闲层则退回最高可见层（极端情况返回 0）。
        /// </summary>
        internal static int PickVfxLayer()
        {
            try
            {
                Camera mc = Camera.main;
                if (mc == null) return 0;
                int mask = mc.cullingMask;
                Renderer[] rs = UnityEngine.Object.FindObjectsOfType<Renderer>();
                Collider[] cs = UnityEngine.Object.FindObjectsOfType<Collider>();
                int fallback = 0;
                for (int l = 31; l >= 8; --l)
                {
                    if ((mask & (1 << l)) == 0) continue;
                    if (fallback == 0) fallback = l;
                    bool used = false;
                    for (int i = 0; i < rs.Length; i++) if (rs[i] != null && rs[i].gameObject.layer == l) { used = true; break; }
                    if (!used) for (int i = 0; i < cs.Length; i++) if (cs[i] != null && cs[i].gameObject.layer == l) { used = true; break; }
                    if (!used) return l;
                }
                return fallback;
            }
            catch { return 0; }
        }

        private static SwordCanvas Create(SwordKind kind, Transform parent = null)
        {
            var go = new GameObject("SwordImmortal_" + kind);
            try
            {
                // 优先复用电影相机选定的层，普通游玩首次创建时才自行选择。
                if (VfxLayer < 0) VfxLayer = PickVfxLayer();
                if (!_layerLogged) { _layerLogged = true; try { Plugin.Log.LogInfo("[SwordImmortal] 特效专用层 = " + VfxLayer); } catch { } }
                go.layer = VfxLayer;
                if (parent) go.transform.SetParent(parent, false);
                var fx = go.AddComponent<SwordCanvas>();
                fx.Init(kind);
                if (kind != SwordKind.Flight) Live.Add(fx);
                return fx;
            }
            catch { Object.Destroy(go); throw; }
        }

        public static SwordFlightFx CreateFlight(Transform parent)
        {
            SwordCanvas fx = null;
            try
            {
                if (!parent) return null;
                fx = Create(SwordKind.Flight, parent);
                var handle = fx.gameObject.AddComponent<SwordFlightFx>();
                handle.Fx = fx;
                handle.SetMounted(false);
                return handle;
            }
            catch (Exception e) { if (fx) Object.Destroy(fx.gameObject); Report(e); return null; }
        }

        public static void SpawnUltimate(Vector3 landingPoint, Vector3 handPos, Vector3 aimDir, Transform playerRoot)
        {
            SwordCanvas fx = null;
            try
            {
                fx = Create(SwordKind.Ultimate);
                fx.Life = 9.0f;
                fx.SetupSky(landingPoint, handPos, aimDir, playerRoot);
            }
            catch (Exception e) { if (fx) Object.Destroy(fx.gameObject); Report(e); }
        }

        public static void SpawnQi(Vector3 origin, Vector3 direction, float speed, float range, int stage)
        {
            try
            {
                if (speed <= 0 || range <= 0) return;
                var fx = Create(SwordKind.Qi);
                fx.Pose(origin, direction);
                fx.Origin = origin;
                fx.Stage = Clamp(stage, 0, 2);
                fx.Speed = speed;
                fx.FlightTime = range / fx.Speed;
                fx.Life = Max(fx.FlightTime + .15f, fx.Stage == 2 ? 1.2f : 0);
            }
            catch (Exception e) { Report(e); }
        }

        public static void SpawnImpact(Vector3 position, Vector3 normal, float power01)
        {
            try
            {
                var fx = Create(SwordKind.Impact);
                fx.Pose(position, normal);
                fx.Power = Clamp(power01, .1f, 1.6f);
                fx.Life = .44f + .475f * fx.Power;
            }
            catch (Exception e) { Report(e); }
        }

        public static void UpdateCharge(Vector3 anchorPos, float progress01, bool active)
        {
            try
            {
                if (!active)
                {
                    if (charge) charge.gameObject.SetActive(false);
                    return;
                }
                if (!charge) charge = Create(SwordKind.Charge);
                charge.Power = Clamp01(progress01);
                charge.transform.position = anchorPos;
                if (!charge.gameObject.activeSelf) charge.gameObject.SetActive(true);
            }
            catch (Exception e) { Report(e); }
        }

        public static void SpawnChargeFull(Vector3 anchorPos)
        {
            try
            {
                var fx = Create(SwordKind.Full);
                fx.transform.position = anchorPos;
                fx.Life = .55f;
                fx.Power = .65f;
            }
            catch (Exception e) { Report(e); }
        }

        public static void SpawnStasisFx(Transform target, float seconds = 10f)
        {
            try
            {
                if (!target || seconds <= 0) return;
                var fx = Create(SwordKind.Stasis);
                fx.Target = target;
                fx.Life = seconds;
            }
            catch (Exception e) { Report(e); }
        }

        public static void ClearAll()
        {
            try
            {
                charge = null;
                for (int i = Live.Count - 1; i >= 0; --i)
                {
                    SwordCanvas fx = Live[i];
                    if (!fx) continue;
                    fx.gameObject.SetActive(false);
                    Object.Destroy(fx.gameObject);
                }
                Live.Clear();
            }
            catch (Exception e) { Report(e); }
        }
    }

    // 同一张白色遮罩图集，颜色由顶点控制。最后一个使用者退出时释放。
    internal static class SwordInk
    {
        internal static Material LightMat, Metal;
        private static Texture2D atlas;
        private static int users;

        internal static void Acquire()
        {
            if (users++ != 0) return;
            Shader s = Shader.Find("Legacy Shaders/Particles/Additive")
                ?? Shader.Find("Mobile/Particles/Additive") ?? Shader.Find("Particles/Additive");
            Shader sprite = Shader.Find("Sprites/Default");
            Shader flat = Shader.Find("Unlit/Color");
            if (!s && !sprite && !flat) return;
            try
            {
                string path = Path.Combine(Path.GetDirectoryName(typeof(SwordVfx).Assembly.Location),
                    "SwordImmortalAssets", "vfx", "Celestial.png");
                if (File.Exists(path))
                {
                    atlas = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    if (!atlas.LoadImage(File.ReadAllBytes(path), true) || atlas.width != 2048 || atlas.height != 1024)
                        throw new InvalidDataException("SwordImmortal: 特效图集格式不符");
                }
            }
            catch (Exception e)
            {
                SwordVfx.Report(e);
                if (atlas) Object.Destroy(atlas);
                atlas = null;
            }
            if (!atlas) atlas = Fallback();
            atlas.wrapMode = TextureWrapMode.Clamp;
            atlas.filterMode = FilterMode.Trilinear;
            Metal = Make(sprite ?? flat ?? s, 3000);
            // 纯色着色器不支持透明遮罩，只画剑体，避免光晕变成白方块。
            LightMat = Make(s ?? sprite ?? flat, 3001);
        }

        private static Material Make(Shader shader, int queue)
        {
            var m = new Material(shader) { renderQueue = queue };
            if (m.HasProperty("_MainTex")) m.mainTexture = atlas;
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", new Color(.5f, .5f, .5f, .5f));
            return m;
        }

        private static Texture2D Fallback()
        {
            var tex = new Texture2D(512, 256, TextureFormat.RGBA32, true);
            var pixels = new Color32[512 * 256];
            for (int y = 0; y < 256; y++)
            for (int x = 0; x < 512; x++)
            {
                int n = x < 256 ? 256 : y >= 128 ? 128 : 64;
                float u = (x % n + .5f) * 2 / n - 1, v = (y % n + .5f) * 2 / n - 1;
                float r = Sqrt(u * u + v * v), a = Exp(-6 * r * r);
                if (x < 256 || (y >= 128 && x < 384))
                    a = Abs(r - .82f) < .027f || (r > .66f && r < .9f && Cos(48 * Atan2(u, v)) > .88f) ? 1 : 0;
                else if (y >= 128) a = Abs(u) < .13f * (1 - v) || (Abs(v + .45f) < .08f && Abs(u) < .56f) ? 1 : 0;
                else if (y < 64 && x >= 384) a = Exp(-32 * v * v);
                else if (y >= 64 && x >= 448) a = 1;
                pixels[x + 512 * y] = new Color(1, 1, 1, a);
            }
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        internal static void Release()
        {
            if (--users != 0) return;
            if (LightMat) Object.Destroy(LightMat);
            if (Metal) Object.Destroy(Metal);
            if (atlas) Object.Destroy(atlas);
            LightMat = Metal = null;
            atlas = null;
        }
    }

    [DefaultExecutionOrder(21000)] // 电影机位更新后再计算朝向。
    internal sealed class SwordCanvas : MonoBehaviour
    {
        internal float Speed, FlightTime, Power, StartTime, Life;
        internal int Stage;
        internal Vector3 Origin;
        internal Transform Target;
        private SwordKind kind;
        private Mesh mesh;
        private Light lamp;
        private List<Vector3> vertices;
        private List<Vector2> uv;
        private List<Color32> colors;
        private List<int> indices, metalIndices, glowIndices;
        private Vector3 right, up, view, eye;
        private bool acquired, textured;
        private int budget;
        private float time, age;
        private const float Tau = PI * 2;
        private static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward, O = Vector3.zero;
        private static readonly Color Gold = new Color(1, .62f, .14f), Jade = new Color(.1f, .86f, 1),
            Pearl = new Color(1, .95f, .76f), Ink = new Color(.025f, .12f, .21f), Brass = new Color(.61f, .32f, .07f);

        // 图集坐标以左下角为原点；实色面采样白块中央。
        private static readonly Rect Seal = new Rect(0, 0, .5f, 1), Shock = new Rect(.5f, .5f, .25f, .5f),
            Blade = new Rect(.75f, .5f, .25f, .5f), Glow = Tile(4, 1), Star = Tile(5, 1),
            Mist = Tile(6, 1), Solid = new Rect(.9375f, .375f, 0, 0), Rune = Tile(4, 0),
            Fire = Tile(5, 0), Ray = Tile(6, 0), Silk = Tile(7, 0);
        private static Rect Tile(int x, int y) => new Rect(x / 8f, y / 4f, .125f, .25f);
        private static Color A(Color c, float a) { c.a = Clamp01(a); return c; }
        private static float Frac(float x) => x - Floor(x);
        private static float Rand(int i) => Frac(Sin(i * 52.71f + 1.37f) * 6731.21f);
        private static Vector3 Polar(Vector3 x, Vector3 y, float a) => x * Cos(a) + y * Sin(a);

        internal void Pose(Vector3 p, Vector3 d)
        {
            if (d.sqrMagnitude < .00001f) d = Z;
            d.Normalize();
            transform.SetPositionAndRotation(p, Quaternion.LookRotation(d, Abs(d.y) > .995f ? Z : Y));
        }

        internal void Init(SwordKind type)
        {
            kind = type;
            StartTime = type == SwordKind.Ultimate ? Time.unscaledTime : Time.time;
            acquired = true;
            SwordInk.Acquire();
            if (!SwordInk.LightMat) return;
            textured = SwordInk.LightMat.HasProperty("_MainTex");
            bool forged = type == SwordKind.Flight || type == SwordKind.Ultimate;
            budget = type == SwordKind.Ultimate ? 30000 : type == SwordKind.Stasis ? 256 :
                type == SwordKind.Qi || forged ? 4000 : 2400;
            vertices = new List<Vector3>(budget);
            colors = new List<Color32>(budget);
            uv = new List<Vector2>(budget);
            glowIndices = new List<int>(budget * 3 / 2);
            if (forged) metalIndices = new List<int>(type == SwordKind.Ultimate ? 6000 : 3000);
            if (type == SwordKind.Flight) wake = new Sample[32];
            mesh = new Mesh { name = "SwordImmortal_" + type };
            mesh.MarkDynamic();
            gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = gameObject.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            if (forged) renderer.sharedMaterials = new[] { SwordInk.Metal, SwordInk.LightMat };
            else renderer.sharedMaterial = SwordInk.LightMat;
            if (type == SwordKind.Ultimate || type == SwordKind.Qi || type == SwordKind.Full || type == SwordKind.Impact)
            {
                lamp = gameObject.AddComponent<Light>();
                lamp.type = LightType.Point;
                lamp.shadows = LightShadows.None;
                lamp.color = type == SwordKind.Qi ? new Color(.46f, .92f, 1) : Gold;
                lamp.intensity = 0;
            }
        }

        private void OnDestroy()
        {
            SwordVfx.Forget(this);
            if (mesh) Destroy(mesh);
            if (acquired) SwordInk.Release();
        }

        private void Begin()
        {
            vertices.Clear(); colors.Clear(); uv.Clear(); glowIndices.Clear();
            indices = glowIndices;
            var cam = Camera.main;
            Quaternion rot = cam ? Quaternion.Inverse(transform.rotation) * cam.transform.rotation : Quaternion.identity;
            right = rot * X; up = rot * Y; view = rot * Z;
            eye = cam ? transform.InverseTransformPoint(cam.transform.position) : Y * 2;
        }

        private void Flush()
        {
            mesh.Clear();
            mesh.SetVertices(vertices); mesh.SetColors(colors); mesh.SetUVs(0, uv);
            mesh.subMeshCount = metalIndices == null ? 1 : 2;
            if (metalIndices != null) mesh.SetTriangles(metalIndices, 0, false);
            mesh.SetTriangles(glowIndices, mesh.subMeshCount - 1, false);
            mesh.RecalculateBounds();
        }

        private void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Rect tex, Color start, Color end)
        {
            int n = vertices.Count;
            if (n + 4 > budget || (start.a <= 0 && end.a <= 0) || (!textured && indices == glowIndices)) return;
            vertices.Add(a); vertices.Add(b); vertices.Add(c); vertices.Add(d);
            colors.Add(start); colors.Add(end); colors.Add(end); colors.Add(start);
            uv.Add(new Vector2(tex.xMin, tex.yMin)); uv.Add(new Vector2(tex.xMax, tex.yMin));
            uv.Add(new Vector2(tex.xMax, tex.yMax)); uv.Add(new Vector2(tex.xMin, tex.yMax));
            indices.Add(n); indices.Add(n + 1); indices.Add(n + 2);
            indices.Add(n); indices.Add(n + 2); indices.Add(n + 3);
        }

        // x、y 是半轴；长条和粒子都复用同一批顶点与索引。
        private void Stamp(Rect tex, Vector3 p, Vector3 x, Vector3 y, Color tint)
        {
            Quad(p - x - y, p + x - y, p + x + y, p - x + y, tex, tint, tint);
        }

        private void Disk(Rect tex, Vector3 p, Vector3 x, Vector3 y, float radius, float a, Color tint)
        {
            Stamp(tex, p, Polar(x, y, a) * radius, Polar(y, -x, a) * radius, tint);
        }

        private void Flare(Vector3 p, float size, Color tint)
        {
            Stamp(Glow, p, right * size, up * size, A(tint, tint.a * .48f));
            Stamp(Star, p, right * size, up * size * .72f, tint);
        }

        private void Line(Vector3 a, Vector3 b, float width, Color tint, bool taper = true)
        {
            Vector3 edge = Vector3.Cross(b - a, view);
            edge = (edge.sqrMagnitude > .000001f ? edge.normalized : right) * width;
            Quad(a - edge, b - edge, b + edge, a + edge, taper ? Ray : Silk, tint, tint);
        }

        private void LateUpdate()
        {
            try
            {
                if (kind == SwordKind.Flight) return;
                time = kind == SwordKind.Ultimate ? Time.unscaledTime : Time.time;
                age = time - StartTime;
                if ((Life > 0 && age >= Life) || (kind == SwordKind.Stasis && (!Target || !Target.gameObject.activeInHierarchy)))
                {
                    Destroy(gameObject);
                    return;
                }
                if (!mesh) return;
                if (kind == SwordKind.Stasis) transform.position = Target.position;
                if (kind == SwordKind.Qi) transform.position = Origin + transform.forward * (Speed * Min(age, FlightTime));
                Begin();
                switch (kind)
                {
                    case SwordKind.Qi: Crescent(); break;
                    case SwordKind.Ultimate: Heaven(); break;
                    case SwordKind.Charge: Gather(); break;
                    case SwordKind.Stasis: Clock(); break;
                    default: Burst(kind == SwordKind.Full); break;
                }
                Flush();
            }
            catch (Exception e) { SwordVfx.Report(e); Destroy(gameObject); }
        }

        // 由内到外依次是青玉血槽、金线、两面银钢和开刃。根据视点先画背面。
        private static readonly float[] Widths = { 0, .16f, .205f, .66f, .81f, 1 };
        private static readonly float[] Heights = { .092f, .08f, .078f, .047f, .044f, 0 };
        private static readonly float[] Stations = { -1.17f, -.95f, -.71f, 1.76f, 2.18f, 2.78f };
        private static readonly float[] Spans = { .19f, .34f, .28f, .238f, .2f, 0 };

        private static Vector3 Section(int i, int j, int side, int face)
        {
            return new Vector3(Widths[j] * Spans[i] * side, Heights[j] * face * (i == 5 ? 0 : 1), Stations[i]);
        }

        private void Forge(float charge)
        {
            int near = eye.y >= 0 ? 1 : -1;
            indices = metalIndices;
            for (int pass = -1; pass <= 1; pass += 2)
            for (int side = -1; side <= 1; side += 2)
            for (int i = 0; i < 5; i++)
            for (int j = 0; j < 5; j++)
            {
                int f = pass * near;
                Color c = j == 0 ? Ink : j == 1 ? Gold : j == 2 ?
                    (side == f ? new Color(.52f, .77f, .86f) : Pearl) : j == 3 ? new Color(.04f, .42f, .58f) : Jade;
                Color hi = Color.Lerp(c, j == 0 ? Jade : Pearl, .23f + charge * .24f);
                Quad(Section(i,j,side,f), Section(i+1,j,side,f), Section(i+1,j+1,side,f), Section(i,j+1,side,f), Solid, c, hi);
            }
            // 八棱柄、鎏金盘绕、双层挑锋剑格和玉质剑首。
            Rod(-1.93f, -1.12f, .071f, .076f, Ink);
            for (int i = 0; i < 9; i++) Rod(-1.87f + .069f*i, -1.85f + .069f*i, .081f, .076f, i % 3 == 0 ? Gold : Brass);
            Rod(-2.09f, -1.98f, .01f, .15f, Gold);
            Rod(-1.98f, -1.88f, .15f, .08f, Jade);
            Rod(-1.33f, -1.14f, .09f, .24f, Brass);
            Rod(-1.14f, -.96f, .24f, .11f, Gold);
            Rod(-.96f, -.72f, .11f, 0, Jade);
            for (int s = -1; s <= 1; s += 2)
            {
                for (int layer = 0; layer < 2; layer++)
                {
                    Vector3 root = Z * (-1.16f + .08f * layer), tip = X * (s * (.74f - .18f * layer)) - Z * (.74f - .25f * layer);
                    Vector3 ridge = X * s * .42f + root + Z * .13f;
                    Vector3 edge = ridge - Z * .092f, lip = ridge + Z * .12f;
                    for (int f = -1; f <= 1; f += 2)
                    {
                        Vector3 mid = ridge + Y * .088f * f, basePt = root + Y * .14f * f;
                        Quad(root - Z*.12f, edge, mid, basePt, Solid, Brass, Gold);
                        Quad(basePt, mid, lip, root + Z*.16f, Solid, Pearl, layer == 0 ? Gold : Jade);
                        Quad(edge, tip, tip, mid, Solid, Brass, Gold);
                        Quad(mid, tip, tip, lip, Solid, Gold, Pearl);
                    }
                }
            }
            indices = glowIndices;
            float pulse = .64f + .2f * Sin((kind == SwordKind.Ultimate ? SkyBeat : time) * 5) + charge * .35f;
            for (int s = -1; s <= 1; s += 2)
            {
                for (int i = 0; i < 5; i++)
                {
                    Vector3 a = Section(i, 5, s, near), b = Section(i+1, 5, s, near);
                    Line(a, b, .113f, A(Jade, .42f + .23f * charge), false);
                    Line(a, b, .019f, A(Pearl, .94f), false);
                }
                for (int i = 0; i < 7; i++)
                {
                    Vector3 p = new Vector3(s * .07f, near * .08f, -.56f + .385f * i);
                    Vector3 q = p + X * (.09f * s) + Z * .09f;
                    Line(p, q, .009f, Gold, false);
                    Line(q, q + Z * .15f, .007f, Gold, false);
                }
            }
            for (int i = 0; i < 4; ++i)
                Stamp(Rune, Y * (.094f * near) + Z * (-.34f + i * .665f), X * .083f, Z * .33f, A(Gold, pulse));
            Stamp(Fire, Z * .65f, X * .56f, Z * 2.6f, A(Jade, .14f + charge * .38f));
            Flare(Z * -1.12f + Y * near * .24f, .36f, A(Jade, pulse));
            Flare(Z * 2.745f, .29f + .21f * charge, A(Pearl, pulse));
        }

        private void Rod(float z0, float z1, float r0, float r1, Color c)
        {
            for (int i = 0; i < 8; ++i)
            {
                Vector3 a = Polar(X,Y,i*Tau/8), b = Polar(X,Y,(i+1)*Tau/8);
                Color shade = Color.Lerp(c, Pearl, Max(0, a.y + .4f * a.x) * .36f);
                Quad(a*r0 + Z*z0, a*r1 + Z*z1, b*r1 + Z*z1, b*r0 + Z*z0, Solid, c, shade);
            }
        }

        private struct Sample { internal Vector3 Position, Axis; internal float Time; }
        private Sample[] wake;
        private int head, count;

        internal void ResetWake()
        {
            head = count = 0;
            if (mesh) mesh.Clear();
        }

        private void Wake(float speed)
        {
            Vector3 tail = transform.TransformPoint(-Z * 1.8f);
            if (count > 0 && (tail - wake[head].Position).sqrMagnitude > 36) count = 0;
            if (count == 0 || time - wake[head].Time > .012f)
            {
                head = (head + 1) % wake.Length;
                wake[head] = new Sample { Position = tail, Axis = transform.right, Time = time };
                count = Min(wake.Length, count + 1);
            }
            Matrix4x4 inv = transform.worldToLocalMatrix;
            for (int band = -1; band <= 1; band++)
            {
                Vector3 last = -Z * 1.8f + X * (.21f * band), edge = X * (band == 0 ? .3f : .11f);
                float prev = 1;
                for (int i = 0; i < count; i++)
                {
                    Sample sample = wake[(head - i + wake.Length) % wake.Length];
                    float f = Clamp01(1 - (time - sample.Time) / (.2f + speed * .28f));
                    Vector3 side = inv.MultiplyVector(sample.Axis);
                    Vector3 next = inv.MultiplyPoint3x4(sample.Position) + side * band * (.21f + (1-f) * .43f) + Y * .09f * Sin(i*.45f) * band;
                    Vector3 w = side * (.025f + (band == 0 ? .29f : .095f) * f);
                    Color c = band == 0 ? Jade : Gold;
                    Quad(last-edge, next-w, next+w, last+edge, Silk, A(c, prev*speed), A(c, f*speed));
                    last = next; edge = w; prev = f;
                    if (f <= 0) break;
                }
            }
        }

        internal void Flight(float speed, float charge)
        {
            if (!mesh) return;
            time = Time.time;
            Begin();
            metalIndices.Clear();
            Forge(charge);
            Wake(speed);
            Quaternion inv = Quaternion.Inverse(transform.rotation);
            Disk(Seal, inv * (-Y * .14f), inv * X, inv * Z, 1.11f + .29f * charge, time * .46f, A(Gold, .38f + charge*.25f));
            Disk(Shock, -Y * .09f, X, Z, .88f, -time, A(Jade, .42f));
            for (int i = 0; i < 58; i++)
            {
                float u = Frac(Rand(i) + time * (.51f + speed * 1.18f));
                float theta = i * 2.4f + u * 4;
                Vector3 p = Polar(X,Y,theta) * (.34f + .34f * Rand(i+16)) + Z * (2.48f - 5.8f*u);
                Color c = A(i%3 == 0 ? Gold : Jade, Sin(PI*u)*.83f);
                Stamp(Star,p,right*.069f,up*.069f,c);
                Line(p,p+Z*(.27f+speed*.83f),.022f,c);
            }
            if (charge > 0) Spiral(X,Z,Y,.97f,charge);
            if (speed > .55f)
            {
                float gain = (speed-.55f)/.45f;
                for (int i = 1; i <= 3; i++)
                    Stamp(Blade,-Z*i*.99f + Y*.08f*i,X*.98f,Z*2.38f,A(Jade,gain*.32f/i));
                // 视野边缘的流星，不改相机，也不向其挂载组件。
                for (int i = 0; i < 28; i++)
                {
                    Vector3 dir = Polar(right*1.8f,up,i*2.4f);
                    float u = Frac(time*2.1f + Rand(i));
                    Vector3 p = eye + view*1.9f + dir*(.78f+.92f*u);
                    Line(p,p+dir*(.22f+.4f*u),.012f,A(i%4==0 ? Gold : Jade,gain*.31f*Sin(PI*u)));
                }
            }
            Flush();
        }

        private void Crescent()
        {
            float f = Clamp01((FlightTime+.15f-age)/.15f);
            float dist = Speed*Min(age, FlightTime);
            lamp.range = Stage == 2 ? 5 : 3;
            lamp.intensity = (1.7f+Stage)*f;
            if (f > 0)
            {
                if (Stage == 2)
                {
                    Arc(O,Z,X,3.32f,1.44f,dist,f);
                    Arc(O,Z,Y,2.87f,1.24f,dist,f);
                    for (int s = -1; s <= 1; s+=2)
                    {
                        Quaternion yaw = Quaternion.AngleAxis(s*15f,transform.InverseTransformDirection(Y));
                        Vector3 dir = yaw*Z;
                        Arc((dir-Z)*dist,dir,yaw*X,1.86f,.89f,dist,f);
                    }
                }
                else if (Stage == 1) Arc(O,Z,Polar(X,Y,40*Deg2Rad),2.29f,.71f,dist,f);
                else Arc(O,Z,X,2.75f,1,dist,f);
            }
            if (Stage != 2 || age >= 1.2f) return;
            // 收招剑群从施法时的世界原点起跑，不能随主月牙二次平移。
            for (int i = 0; i < 42; ++i)
            {
                float u = Clamp01((age-Rand(i)*.32f)/.88f);
                if (u <= 0 || u >= 1) continue;
                float angle = (Rand(i+11)-.5f)*.64f;
                Vector3 dir = Polar(Z,X,angle);
                Vector3 start = X*(Rand(i+7)-.5f)*5 + Y*(1+Rand(i+22)*2.6f) - Z*(1+Rand(i+2)*2);
                Vector3 p = start*(1-SmoothStep(0,1,u)) + dir*(u*Speed*FlightTime) - Z*dist;
                float alpha = Clamp01(u*10)*Clamp01((1-u)*6);
                Vector3 axis = (dir - Y*(.36f*(1-u))).normalized;
                Stamp(Blade,p,Polar(X,-Z,angle)*.42f,axis*.94f,A(Gold,alpha));
                Line(p,p-axis*3,.112f,A(Gold,alpha*.76f));
                Flare(p+axis*.74f,.22f,A(Pearl,alpha));
            }
        }

        private void Arc(Vector3 center, Vector3 dir, Vector3 axis, float span, float size, float dist, float f)
        {
            bool reverse = Stage == 1;
            float tail = Min(dist,reverse ? 9 : 5.5f);
            Vector3 rise = Vector3.Cross(dir,axis);
            Vector3 sweep = (rise*(reverse ? -.57f : .39f) + dir*1.09f)*size;
            Vector3 last = center-axis*span-sweep;
            float prev = 0;
            int segments = Stage == 2 ? 26 : 42;
            for (int i = 1; i <= segments; i++)
            {
                float u = 2f*i/segments-1, w = 1-u*u;
                Vector3 p = center + axis*(span*u) - sweep*(u*u);
                Color edge = A(reverse ? Gold : Jade,f);
                Vector3 back = sweep*(reverse ? .23f : .44f);
                Quad(last,p,p-back*w,last-back*prev,Solid,A(Jade,.61f*f*prev),A(Jade,.61f*f*w));
                Line(last,p,size*(.24f*w+.014f),A(Jade,f*.79f),false);
                Line(last,p,size*(.074f*w+.007f),A(Pearl,f),false);
                Line(last-back*prev,p-back*w,.038f*w,edge,false);
                Line(last-dir*.29f,p-dir*.29f,.017f,A(Gold,f*.79f),false);
                Quad(last,p,p-dir*tail,last-dir*tail,Fire,A(Jade,.28f*f*prev),A(Jade,.28f*f*w));
                last = p; prev = w;
            }
            for (int i = 0; i < 16; i++)
            {
                float u = Rand(i)*2-1, t = Frac(time*(reverse ? 7 : 4)+Rand(i+2));
                Vector3 p = center+axis*(u*span)-sweep*(u*u)-dir*(tail*t)+rise*(Rand(i+11)-.5f)*t;
                Color c = A(i%2==0 ? Gold : Jade, (1-t)*f);
                Stamp(Star,p,right*.094f,up*.094f,c);
                Line(p,p-dir*tail*.39f,.026f,c);
            }
            Stamp(Ray,center,axis*span,rise*(reverse ? .17f : .3f),A(Pearl,f));
            Flare(center,size*.73f,A(Pearl,f));
        }

        // 螺线由外向内收束，粒子沿同一曲线跑动。
        private void Spiral(Vector3 x, Vector3 y, Vector3 z, float r, float gain)
        {
            for (int arm = 0; arm < 5; arm++)
            {
                float a = time*3 + Tau*arm/5;
                Vector3 last = O;
                Color c = arm%2==0 ? Jade : Gold;
                for (int i = 1; i <= 24; ++i)
                {
                    float t = i/24f;
                    Vector3 p = (Polar(x,y,a-t*4.8f)*t+z*(t*t*.44f))*r;
                    Line(last,p,r*.022f,A(c,gain*(1-t)*.87f),false);
                    last = p;
                }
                for (int i = 0; i < 9; i++)
                {
                    float t = Frac(Rand(i+arm*9)-time*1.22f);
                    Vector3 p = (Polar(x,y,a-t*4.8f)*t+z*(t*t*.44f))*r;
                    Stamp(Star,p,right*r*.07f,up*r*.07f,A(c,gain*Sin(PI*t)));
                }
            }
        }

        private void Gather()
        {
            float r = .17f + .41f * Power, f = .26f + .74f*Power;
            Spiral(right,up,view,r*1.35f,f);
            Disk(Seal,O,right,up,r,time*(1+Power),A(Gold,f*.83f));
            Disk(Shock,view*.06f,right,up,r*.74f,-time*2,A(Jade,f*.66f));
            Disk(Seal,view*.1f,right,up,r*.44f,-time*1.5f,A(Jade,f*.74f));
            Flare(O,r*(.41f+.046f*Sin(time*13)),A(Pearl,f));
        }

        private void Burst(bool full)
        {
            float t = Clamp01(age/Life), f = 1-t, k = 1-f*f*f;
            bool heavy = Power >= 1.45f;
            float scale = full ? .62f : Power * (heavy ? 3.3f : 1.78f);
            float r = scale*(.12f+k);
            Vector3 x = full ? right : X, y = full ? up : Y;
            lamp.intensity = (heavy ? 8 : 3)*f*f*f; lamp.range = 2+scale;
            Disk(Shock,O,x,y,r,age,A(Gold,f));
            Disk(Shock,O,right,up,r*.77f,-age,A(Pearl,f*f));
            Disk(Seal,O,x,y,r*.57f,age*.42f,A(Gold,f*f*.66f));
            Flare(O,scale*(.8f+.35f*f),A(Pearl,f*f));
            Stamp(Ray,O,right*r*1.7f,up*r*.18f,A(Pearl,f*f*f));
            int sparks = full ? 26 : heavy ? 108 : 48;
            for (int i = 0; i < sparks; i++)
            {
                Vector3 dir = (Polar(x,y,i*2.4f) + (full ? view : Z)*Rand(i+53)*.76f).normalized;
                Vector3 p = dir*r*(Rand(i)+.25f) - (full ? O : y)*(scale*t*t*.36f);
                float size = .028f + scale*.026f*Rand(i+4);
                Color c = A(i%4==0 ? Pearl : Gold,f);
                Line(p,p-dir*scale*f*.31f,size*.53f,c);
                Stamp(Star,p,right*size,up*size,c);
            }
            if (!heavy) return;
            Vector3 vertical = transform.InverseTransformDirection(Y);
            Vector3 cross = Vector3.Cross(vertical,view).normalized;
            if (cross.sqrMagnitude < .01f) cross = right;
            Disk(Shock,O,cross,Vector3.Cross(vertical,cross),r*1.38f,age,A(Gold,f));
            for (int i = -2; i <= 2; i++)
            {
                Vector3 p = cross*(i*r*.34f);
                float h = (9-Abs(i)*2)*(.32f+k*.68f);
                Stamp(Fire,p+vertical*h*.47f,cross*(1.3f-Abs(i)*.34f),vertical*h*.74f,A(Gold,f));
                Stamp(Ray,p+vertical*h*.47f,vertical*h*.7f,cross*.27f,A(Pearl,f));
            }
            for (int i = 0; i < 38; i++)
            {
                Vector3 dir = Polar(right,up,i*2.4f);
                Vector3 p = (dir+view*(Rand(i+11)-.5f))*r*(.51f+Rand(i));
                Stamp(Blade,p,Vector3.Cross(dir,view)*.44f,dir*(.64f+Rand(i+7)),A(i%3==0 ? Pearl : Gold,f));
            }
        }

        private void Clock()
        {
            float f = Min(Clamp01(age*8),Clamp01((Life-age)*3));
            Vector3 center = Y*1.07f;
            Disk(Seal,Y*.12f,X,Z,.97f,time*.31f,A(Jade,.7f*f));
            Disk(Seal,center,right,up,1.06f,-age*.11f,A(Gold,.52f*f));
            Disk(Shock,Y*1.9f,X,Z,.68f,-time*.4f,A(Gold,.72f*f));
            for (int i = 0; i < 12; ++i)
            {
                Vector3 dir = Polar(right,up,i*Tau/12);
                Line(center+dir*.85f,center+dir*.97f,.027f,A(Pearl,f));
            }
            // 指针在施法时刻停住，外轮和寒芒仍缓慢转动。
            Line(center,center+Polar(right,up,StartTime)*.72f,.026f,A(Gold,f),false);
            Line(center,center+Polar(right,up,StartTime*.083f)*.42f,.042f,A(Jade,f),false);
            for (int i = 0; i < 19; ++i)
            {
                Vector3 p = Polar(X,Z,i*2.4f)*.69f+Y*(.21f+1.67f*Rand(i));
                Color c = A(i%3==0 ? Gold : Jade,f*(.6f+.28f*Sin(time*1.5f+i)));
                Stamp(Star,p,right*.059f,up*.126f,c);
                Line(p,p+Y*.17f,.014f,c);
            }
        }

        // 演出对象固定在落点，局部坐标轴与世界平行。只在施法时读取一次玩家位置。
        private Vector3 hand, aim, sky, cut, crossCut, horizon, side;
        private bool localCast;

        internal void SetupSky(Vector3 landing, Vector3 grip, Vector3 direction, Transform root)
        {
            transform.position = landing;
            localCast = root != null;
            hand = grip-landing;
            Vector3 origin = localCast ? root.position-landing : hand;
            aim = direction.sqrMagnitude < .0001f ? Z : direction.normalized;
            horizon = new Vector3(aim.x,0,aim.z);
            horizon = horizon.sqrMagnitude < .0001f ? Z : horizon.normalized;
            side = Vector3.Cross(Y,horizon);
            sky = origin+horizon*24+Y*34+side*4;
            Vector3 normal = (sky-origin).normalized;
            Vector3 across = Vector3.Cross(Y,normal).normalized;
            cut = Polar(across,Vector3.Cross(normal,across),35*Deg2Rad);
            crossCut = Vector3.Cross(normal,cut);
        }

        // 阶段按真实秒对齐镜头；流纹、雷光与粒子的周期按整段时长等比放慢。
        private float SkyBeat => age * (5.5f / 9f);
        private float Phase(float start, float end) => Clamp01((age-start)/(end-start));

        // 多圈云带沿切口平面收束。用金属批次打暗云底，仅在向光面叠金边。
        private void Storm(float strength)
        {
            Vector3 normal = Vector3.Cross(cut,crossCut);
            for (int i = 0; i < 96; ++i)
            {
                float u = Frac(i/96f+SkyBeat*.095f);
                float a = i*Tau/6 + u*3.7f - SkyBeat*.94f;
                Vector3 radial = Polar(cut,crossCut,a), tangent = Polar(crossCut,-cut,a+.25f);
                Vector3 p = sky + radial*(32-19*u) + normal*(6-8*u+Rand(i)*3);
                float w = 5+4*Rand(i+13), f = strength*Sin(PI*u);
                indices = metalIndices;
                Stamp(Mist,p,tangent*w,radial*5,A(Ink,.97f*f));
                indices = glowIndices;
                Stamp(Mist,p-radial*1.8f,tangent*w,radial*3,A(Color.Lerp(Jade,Gold,u),f*.59f));
                Stamp(Ray,p-radial*3,tangent*w,radial*.56f,A(Gold,f*.34f));
            }
            for (int i = 0; i < 7; i++)
            {
                float a = i*Tau/7-SkyBeat*.65f, u = Frac(SkyBeat*2.2f+Rand(i));
                Vector3 radial = Polar(cut,crossCut,a);
                Vector3 p = sky+radial*20;
                float f = strength*Clamp01(1-u*2.4f);
                if (f <= 0) continue;
                Bolt(p,sky+Polar(cut,crossCut,a+.94f)*23,radial,f,i+22);
                Flare(p,6,A(Jade,f));
                if (i%2==0) Bolt(p,Polar(X,Z,a)*15,side,f,i+11);
            }
        }

        // 门柱用暗金侧面和流金花纹保留轮廓，错开两扇门的门环。
        private void Portal(float open, float f)
        {
            Vector3 normal = Vector3.Cross(cut,crossCut);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 p = sky + cut*(s*12*open);
                indices = metalIndices;
                Stamp(Solid,p,cut*1.24f,crossCut*10,A(Brass,.95f*f));
                Stamp(Solid,p,cut*.77f,crossCut*10,A(Ink,.88f*f));
                indices = glowIndices;
                for (int j = -1; j <= 1; j+=2)
                {
                    Vector3 cap = p+crossCut*j*9.5f;
                    Stamp(Ray,p+cut*j,crossCut*14,cut*.56f,A(Gold,f));
                    Stamp(Seal,cap,cut*2.7f,crossCut*1.8f,A(Gold,f));
                    Line(cap,cap+cut*s*3+crossCut*j*1.6f,.38f,A(Pearl,f),false);
                    Line(cap,sky+crossCut*j*9.5f,.46f,A(Gold,f),false);
                }
                for (int j = -3; j <= 3; j++)
                {
                    Vector3 relief = p+crossCut*j*2.56f;
                    Stamp(Rune,relief,cut*.92f,crossCut*1.29f,A(Pearl,f));
                    Disk(Shock,relief,cut,crossCut,1.4f,SkyBeat,A(Gold,f*.7f));
                }
                Vector3 ring = p-cut*s*2.85f;
                Disk(Seal,ring,cut,crossCut,2.8f,s*SkyBeat,A(Gold,f));
                Disk(Shock,ring,cut,crossCut,3.1f,-SkyBeat,A(Pearl,f));
                Vector3 last = sky+cut*17;
                for (int j = 1; j <= 72; j++)
                {
                    float a = Tau*j/72;
                    Vector3 next = sky+cut*(17*Cos(a))+crossCut*(12*Sin(a))+normal*(2*s*Sin(3*a+SkyBeat*4));
                    Line(last,next,.22f,A(s>0 ? Gold : Jade,f*.8f),false);
                    if (j%4==0) Stamp(Rune,next,Polar(cut,crossCut,a)*.7f,Polar(crossCut,-cut,a)*1.1f,A(Gold,f));
                    last = next;
                }
            }
            for (int i = 0; i < 36; i++)
            {
                float u = Frac(SkyBeat*.93f+Rand(i)), w = (Rand(i+27)-.5f)*20;
                Vector3 p = sky+cut*w-normal*(u*10)-Y*(u*u*11);
                Vector3 along = (normal+Y*(2*u)).normalized;
                float fade = Sin(u*PI)*f*(.12f+.58f*Abs(w)*.1f);
                Stamp(Fire,p,cut*.76f,along*6,A(Gold,fade));
                Stamp(Ray,p,along*5,cut*.13f,A(Pearl,fade));
            }
        }

        // 剑脊双龙：曲线、鳞片、分叉角与游动的篆文都在剑体局部空间绘制。
        private void Dragon(float power)
        {
            float face = eye.y >= 0 ? 1 : -1;
            for (int s = -1; s <= 1; s+=2)
            {
                Vector3 last = new Vector3(.11f*s,.091f*face,-.77f);
                for (int j = 1; j <= 60; j++)
                {
                    float t = j/60f, a = t*Tau*2.6f-SkyBeat*2;
                    Vector3 p = new Vector3(s*(.117f+.044f*Sin(a)),.093f*face,-.77f+2.59f*t);
                    float flash = .64f+.36f*Cos(a-SkyBeat*6);
                    Line(last,p,.019f,A(Gold,flash),false);
                    if (j%3==0) Line(p,p+X*(s*.041f)-Z*.048f,.011f,A(Pearl,flash),false);
                    last = p;
                }
                Stamp(Star,last,X*.05f,Z*.074f,Pearl);
                Line(last,last+Z*.14f-X*(.09f*s),.019f,Gold,false);
                for (int k = 1; k <= 3; k++)
                    Line(last,last+X*(.023f*k*s)-Z*(.17f-.033f*k),.01f,Gold,false);
                Vector3 prev = -Z*.89f;
                for (int j = 1; j <= 45; j++)
                {
                    float u = j/45f, a = u*10-SkyBeat*5+s*PI*.5f;
                    Vector3 radial = Polar(X,Y,a);
                    Vector3 p = Z*(3.52f*u-.89f)+radial*(.42f*Sin(PI*u));
                    Line(prev,p,.035f,A(s>0 ? Jade : Gold,.74f),false);
                    if (j%3==0) Stamp(Fire,p,right*.14f,Z*.39f,A(Gold,.57f*power));
                    prev = p;
                }
            }
            for (int i = 0; i < 5; i++)
            {
                float u = Frac(i*.2f+SkyBeat*.52f);
                Stamp(Rune,Y*face*.103f+Z*(2.75f*u-.72f),X*.088f,Z*.24f,A(Pearl,Sin(PI*u)));
            }
        }

        private void GroundSeal()
        {
            float grow = SmoothStep(0,1,Phase(0,.7f));
            float r = 1+17*grow, f = Phase(0,.7f)*(1-Phase(7.56f,9f));
            Vector3 floor = Y*.085f;
            Disk(Seal,floor,X,Z,r*1.05f,SkyBeat*.18f,A(Gold,f*.83f));
            Disk(Seal,floor,X,Z,r*.63f,-SkyBeat*.37f,A(Jade,f*.87f));
            Disk(Shock,floor,X,Z,r/.825f,-SkyBeat,A(Jade,f*.75f));
            for (int i = 0; i < 24; i++)
            {
                float a = i*Tau/24-SkyBeat*.12f;
                Vector3 radial = Polar(X,Z,a);
                Stamp(Rune,floor+radial*(r*.71f),Polar(Z,-X,a)*(.034f*r),radial*(.068f*r),A(Pearl,f));
            }
            // 俯拍剖顶近裁剪可能切去举起的剑，用贴地剑印保留蓄势方向。
            if (localCast && age < 3.27f)
            {
                Vector3 p = hand-Y*hand.y+floor+horizon*(4*grow);
                Stamp(Blade,p,side*(.9f+grow*1.7f),horizon*(1.2f+grow*6),A(Jade,f*(1-Phase(2.7f,3.27f))));
            }
        }

        private void Fracture(float t, float r)
        {
            Vector3 floor = Y*.105f;
            float f = 1-SmoothStep(0,1,Phase(8.18f,9f));
            indices = metalIndices;
            Stamp(Glow,floor,X*r*.8f,Z*r*.8f,A(Ink,.93f*f));
            indices = glowIndices;
            for (int j = 1; j <= 3; j++)
            {
                float u = Clamp01((t-j*.085f)*1.45f);
                float size = 18*(1-(1-u)*(1-u));
                if (size > 0) Disk(Shock,floor,X,Z,size/.825f,SkyBeat*j,A(j==2 ? Jade : Gold,(1-u)*f));
            }
            // 固定裂纹节点，按波前逐段揭开，避免焦痕随冲击环滑动。
            for (int i = 0; i < 22; i++)
            {
                float a = i*Tau/22;
                Vector3 radial = Polar(X,Z,a), tangent = Polar(Z,-X,a);
                Vector3 last = floor;
                for (int j = 1; j <= 14; j++)
                {
                    float dist = j*(.78f+.49f*Rand(i));
                    if (dist > r) break;
                    float w = .26f*(1-j*.054f);
                    Vector3 p = floor+radial*dist+tangent*((Rand(i*15+j)-.5f)*1.3f);
                    indices = metalIndices;
                    Quad(last-tangent*w,p-tangent*w,p+tangent*w,last+tangent*w,Solid,A(Ink,f),A(Ink,f));
                    indices = glowIndices;
                    Line(last,p,w*.57f,A(Gold,.91f*f),false);
                    if (j%3==0) Line(p,p+(radial+tangent*(j%2==0 ? 1 : -1))*1.18f,w*.36f,A(Pearl,.75f*f),false);
                    last = p;
                }
            }
            for (int i = 0; i < 82; i++)
            {
                float a = i*2.4f, u = Rand(i+31);
                Vector3 radial = Polar(X,Z,a), tangent = Polar(Z,-X,a);
                Vector3 dust = floor + radial*r*(.85f+.17f*u);
                Vector3 chip = floor+radial*(r*Rand(i+12))+Y*(Sin(PI*t)*(.44f+u*3.4f));
                Vector3 spin = Polar(right,up,a+t*10)*(.12f+.38f*u);
                Vector3 edge = Vector3.Cross(spin,view)*.67f;
                indices = metalIndices;
                Stamp(Mist,dust,tangent*3,radial*2.3f,A(Brass,.73f*f));
                Quad(chip-spin,chip+edge,chip+spin,chip-edge*.59f,Solid,A(Ink,f),A(Brass,f));
                indices = glowIndices;
                Line(chip+edge,chip+spin,.06f,A(Gold,f));
                Stamp(Mist,dust-radial*.6f,tangent*2,radial*1.2f,A(Gold,.41f*f));
            }
        }

        private void Heaven()
        {
            metalIndices.Clear();
            if (localCast || age >= 3.6f) GroundSeal();
            if (age >= (localCast ? 2.55f : 3.6f) && age < 7.63f)
                Storm(Phase(localCast ? 2.55f : 3.6f,6.65f)*(1-Phase(6.65f,7.63f)));
            if (localCast && age < 4.9f) RaiseSword();
            if (age < 3.6f) return;
            if (age < 8.1f) Gate();
            if (age >= 4.9f && age < 7f) Descend();
            if (age >= 7f) Cataclysm();
        }

        // 剑柄或剑尖作枢轴，只变换本次 Forge 追加的顶点，不改变整座天门的变换。
        private void GreatSword(Vector3 pivot, Vector3 axis, float length, float anchor, float power, float alpha)
        {
            int first = vertices.Count;
            Vector3 face = Vector3.ProjectOnPlane(eye-pivot,axis);
            if (face.sqrMagnitude < .001f) face = Abs(axis.y) > .98f ? horizon : Y;
            Quaternion q = Quaternion.LookRotation(axis,face);
            Quaternion inv = Quaternion.Inverse(q);
            Vector3 r = right, u = up, v = view, e = eye;
            float scale = length/4.87f;
            right = inv*r; up = inv*u; view = inv*v; eye = inv*(e-pivot)/scale + Z*anchor;
            Forge(power);
            Dragon(power);
            right = r; up = u; view = v; eye = e;
            for (int i = first; i < vertices.Count; ++i)
            {
                Vector3 p = vertices[i]-Z*anchor;
                p.x *= 1.65f;
                vertices[i] = pivot + q*(p*scale);
                Color32 color = colors[i];
                color.a = (byte)(color.a*alpha);
                colors[i] = color;
            }
        }

        private void RaiseSword()
        {
            float g = SmoothStep(0,1,Phase(0,3.6f)), swing = SmoothStep(0,1,Phase(3.6f,4.07f));
            float length = Lerp(2.7f,16.8f,g), fade = 1-Phase(4.3f,4.9f);
            Vector3 raised = (Y*.9f+horizon*.42f-side*.17f).normalized;
            Vector3 axis = Vector3.Slerp(aim,raised,g);
            axis = Vector3.Slerp(axis,(sky-cut*17-hand).normalized,swing);
            axis = Vector3.Slerp(axis,(sky+cut*17-hand).normalized,SmoothStep(0,1,Phase(4.07f,4.66f)));
            GreatSword(hand,axis,length,-1.55f,g,fade);
            Vector3 tip = hand+axis*(length*4.33f/4.87f);
            Vector3 x = Vector3.Cross(axis,side).normalized, y = Vector3.Cross(axis,x);
            float gain = (.12f+.88f*g)*fade;
            Disk(Seal,hand+axis*.8f,x,y,.5f+2*g,SkyBeat*1.8f,A(Gold,.72f*gain));
            Disk(Shock,hand+axis*2,x,y,.8f+g,-SkyBeat*3,A(Jade,gain));
            Flare(tip,.28f+g*1.68f,A(Pearl,gain));
            for (int i = 0; i < 5; i++)
            {
                Vector3 last = tip;
                for (int j = 1; j <= 32; j++)
                {
                    float t = j/32f;
                    Vector3 radial = Polar(x,y,i*Tau/5+SkyBeat*4-t*8);
                    Vector3 p = tip-axis*t*length*.81f + radial*(.1f+t*t*3)*g;
                    Color c = A(i%2==0 ? Gold : Jade, gain*(1-t*.82f));
                    Line(last,p,.054f,c,false);
                    if (j%4==0) Stamp(Star,p,right*.24f,up*.24f,c);
                    last = p;
                }
                Vector3 a = Polar(x,y,i*Tau/5+SkyBeat*2);
                Bolt(hand+a*g*2,tip,a,gain*.63f,i);
            }
            if (age >= 4f)
            {
                Vector3 target = sky+cut*Lerp(-17,17,Phase(4f,4.74f));
                Vector3 head = Vector3.Lerp(tip,target,Phase(4f,4.29f));
                Line(tip,head,1.66f,A(Gold,fade));
                Line(tip,head,.43f,A(Pearl,fade));
                Flare(head,3,A(Pearl,fade));
            }
        }

        private void Bolt(Vector3 a, Vector3 b, Vector3 across, float f, int seed)
        {
            int index = FloorToInt(SkyBeat*13)*47+seed*29;
            float width = Clamp((b-a).magnitude*.006f,.022f,.14f);
            Vector3 last = a;
            for (int j = 1; j <= 15; j++)
            {
                float u = j/15f;
                Vector3 p = Vector3.Lerp(a,b,u) + across*(Rand(index+j)-.5f)*(Sin(u*PI)*width*15);
                Line(last,p,width,A(Pearl,f),false);
                Line(last,p,width*3.5f,A(Jade,f*.41f),false);
                last = p;
            }
        }

        // 斜向切口先延展，再从两侧拉开；远端也可完整看到蓄势的星芒。
        private void Gate()
        {
            float slash = Phase(4f,4.74f), open = SmoothStep(0,1,Phase(4.4f,5.55f));
            float f = 1-Phase(6.91f,8.1f);
            Vector3 start = sky-cut*18, end = start+cut*(36*slash);
            Flare(end,1+5*Phase(3.6f,4.09f),A(Pearl,Phase(3.6f,4f)*(1-open)));
            if (slash <= 0) return;
            Line(start,end,2.75f,A(Gold,f));
            Line(start,end,.49f,A(Pearl,f),false);
            if (open <= 0) return;
            float strength = f*open;
            Portal(open,strength);
            Stamp(Glow,sky,cut*23,crossCut*(13*open),A(Gold,strength*.71f));
            Stamp(Seal,sky,cut*17,crossCut*(12*open),A(Gold,strength));
            Disk(Seal,sky,cut,crossCut,10*open,SkyBeat*.74f,A(Pearl,strength*.84f));
            Disk(Shock,sky,cut,crossCut,8*open,-SkyBeat*2,A(Jade,strength));
            for (int s = -1; s <= 1; s+=2)
            {
                Vector3 last = start;
                for (int i = 1; i <= 32; i++)
                {
                    float u = i/32f;
                    Vector3 p = start+cut*(36*u)+crossCut*(s*open*Sin(u*PI)*(8+.35f*Sin(u*59+SkyBeat*5)));
                    Line(last,p,.63f,A(Gold,strength),false);
                    Line(last,p,.18f,A(Pearl,strength),false);
                    if (i%2==0) Stamp(Rune,p+crossCut*s*1.1f,cut*.57f,crossCut*.94f,A(Gold,strength));
                    last = p;
                }
            }
            for (int i = 0; i < 80; ++i)
            {
                float a = i*Tau/80+SkyBeat*.27f, u = Frac(SkyBeat*.92f+Rand(i));
                Vector3 radial = Polar(cut,crossCut,a);
                Vector3 p = sky+(cut*Cos(a)*15+crossCut*Sin(a)*9)*open;
                Line(p,p+radial*(5+17*Rand(i+7)),.13f+Rand(i)*.55f,A(Gold,strength*(1-u)));
                Stamp(Blade,p+radial*(u*4),Polar(crossCut,-cut,a)*.74f,radial*2.3f,A(Pearl,strength*Sin(PI*u)));
            }
        }

        private void Descend()
        {
            float t = Phase(4.9f,7f), fall = t*(.16f+.84f*t), f = Phase(4.9f,5.2f);
            Vector3 dir = sky.sqrMagnitude > .01f ? -sky.normalized : -Y;
            Vector3 tip = sky*(1-fall);
            Vector3 x = Vector3.Cross(dir,view);
            x = x.sqrMagnitude < .001f ? right : x.normalized;
            Vector3 y = Vector3.Cross(dir,x).normalized;
            float length = Lerp(9,66,SmoothStep(0,1,t));
            GreatSword(tip,dir,length,2.78f,1,f);
            Flare(tip,2+t*4,A(Pearl,f));
            Vector3 tail = tip-dir*length*.64f;
            Stamp(Fire,tail,x*(3+t*4),dir*length*.83f,A(Gold,f*.68f));
            Line(tip,sky-dir*8,1+t*2,A(Gold,.61f*f));
            for (int i = 0; i < 4; i++)
            {
                float u = Frac(SkyBeat*1.62f+i*.25f);
                Disk(Shock,tip-dir*(length*u),x,y,2+u*9,SkyBeat+i,A(Pearl,f*(1-u)));
                Vector3 offset = Polar(x,y,i*Tau/4+SkyBeat)*5;
                Bolt(tip+offset*.23f,tail+offset,offset.normalized,f*.82f,i);
            }
            for (int i = 0; i < 144; ++i)
            {
                float u = Frac(Rand(i)+SkyBeat*.87f);
                Vector3 radial = Polar(x,y,i*2.4f+SkyBeat*.5f);
                Vector3 p = tip-dir*((1-u)*length)+radial*(3+Rand(i+8)*9)*(1-u*.52f);
                Color c = A(i%5==0 ? Jade : Gold,f*Sin(PI*u));
                Stamp(Blade,p,x*1.05f,(dir-radial*.21f)*3.2f,c);
                Line(p,p-dir*(11+Rand(i)*8),.29f,c);
            }
        }

        private void Cataclysm()
        {
            float t = Phase(7f,9f), f = 1-t, shock = 1-f*f*f*f;
            float r = Lerp(2,18,shock);
            Fracture(t,r);
            lamp.range = 24; lamp.intensity = 19*f*f*f;
            Vector3 basePt = Y*.14f;
            Vector3 x = Vector3.Cross(Y,view);
            x = x.sqrMagnitude < .001f ? side : x.normalized;
            Flare(Y*.18f,19,A(Pearl,f*f*f));
            Stamp(Ray,Y,right*32,up*3,A(Pearl,f*f));
            // 图集中冲击纹理的主环在半径 0.825 处。
            Disk(Shock,basePt,X,Z,r/.825f,SkyBeat,A(Pearl,f));
            Disk(Shock,basePt+Y*.38f,X,Z,r,SkyBeat*2,A(Gold,f));
            Disk(Seal,basePt,X,Z,18,SkyBeat*.24f,A(Gold,f*.83f));
            Disk(Shock,Y,right,up,r*.94f,-SkyBeat,A(Gold,f*f));
            for (int i = -4; i <= 4; i++)
            {
                float height = (64-Abs(i)*9)*(1-.38f*t);
                Vector3 p = x*(i*r*.19f) + Y*(height*.43f);
                Stamp(Fire,p,x*(i==0 ? 7 : 2),Y*(height*.69f),A(Gold,f));
                Stamp(Ray,p,Y*(height*.71f),x*(i==0 ? 2.8f : .45f),A(Pearl,f*f));
            }
            for (int i = 0; i < 112; i++)
            {
                Vector3 radial = Polar(X,Z,i*2.4f);
                Vector3 dir = (radial+Y*(.16f+Rand(i+12)*1.3f)).normalized;
                Vector3 p = dir*r*(.45f+Rand(i)) - Y*(t*t*6);
                Vector3 edge = Vector3.Cross(dir,view).normalized;
                Color c = A(i%4==0 ? Pearl : Gold,f);
                Stamp(Blade,p,edge*.82f,dir*(1.5f+Rand(i+31)),c);
                Line(p,p-dir*(4*f),.22f,c);
                Vector3 chip = radial*r*Rand(i+8)+Y*Sin(t*PI)*Rand(i+10)*9;
                Stamp(Solid,chip,Polar(right,up,i+SkyBeat*6)*.19f*f,up*.42f*f,c);
                if (i%9==0) Bolt(basePt,radial*r+Y*3,Y,f,i);
            }
        }
    }
}
