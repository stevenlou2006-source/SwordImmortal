using System;
using System.Collections.Generic;
using UnityEngine;

namespace SwordImmortal
{
    /// <summary>
    /// 一剑开天门 · 天降巨剑演出实例（第 5 版：9.0 秒；每个客户端一份，时间线用真实时间 unscaled 驱动，不受 0.05× 时停影响）：
    /// - 本地施法者：临时电影相机多机位混剪 + 双相机剖顶（相机 A 环境/切屋顶，相机 B 叠层只画特效），主相机与 CameraAim 全程零改动。
    /// - 房主/单人：开始触发时停（TimeControlLib，缺失时退化为本地 timeScale 兜底）；7.0s 在落点结算 18m 冲击波并追踪撞墙碾压。
    /// - 视觉由 SwordVfx.SpawnUltimate 负责；音效由 SwordAudio 的 Build/Cut/Drop 负责。
    /// </summary>
    [DefaultExecutionOrder(20000)]
    internal sealed class SwordUltimate : MonoBehaviour
    {
        internal static SwordUltimate Current;
        private bool _localCaster, _master, _cinematicDone, _destroyed;
        private float _start, _trackExpire;
        private Vector3 _landing, _handPos, _dir, _right;
        private Transform _playerRoot;
        private Camera _mainCam, _vfxCam;
        private GameObject _vfxGo;
        private CameraAim _aim;
        private bool _aimWasEnabled, _cineOwned;
        private Vector3 _mainPos, _mainLook, _mainLocalPos;
        private Quaternion _mainLocalRot;
        private float _mainFov, _mainNear, _mainFar = 1000f;
        private int _mainMask = -1;
        private float _mainDepth;
        private CameraClearFlags _mainClear;
        private float _aimVertical, _aimHorizontal;
        private Quaternion _aimPlayerAim, _aimLocalRot;
        private bool _cueCut, _cueDrop, _impactDone;
        private bool _godView;
        private int _lastShot = -1;
        private readonly List<Thrown> _thrown = new List<Thrown>();
        private static readonly RaycastHit[] CastBuf = new RaycastHit[32];
        private static readonly RaycastHit[] CamBuf = new RaycastHit[16];

        private sealed class Thrown
        {
            public Enemy enemy;
            public EnemyHealth health;
            public Rigidbody body;
            public bool crushed;
        }

        private static Camera FindCamera()
        {
            CameraAim aim = CameraAim.Instance;
            Camera c = aim != null ? aim.GetComponentInChildren<Camera>() : null;
            if (c != null) return c;
            return Camera.main;
        }

        internal static void Begin(Vector3 landing, Vector3 handPos, Vector3 dir, bool localCaster)
        {
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0004f) dir = Vector3.forward;
            dir.Normalize();
            if (Current != null) Current.Cancel();
            GameObject go = new GameObject("SwordImmortal_Ultimate");
            SwordUltimate u = go.AddComponent<SwordUltimate>();
            u._landing = landing;
            u._handPos = handPos;
            u._dir = dir;
            u._right = Vector3.Cross(Vector3.up, dir).normalized;
            u._localCaster = localCaster;
            u._master = SemiFunc.IsMasterClientOrSingleplayer();
            u._start = Time.unscaledTime;
            u._trackExpire = u._start + SwordRules.UltimateDuration + 12f;
            u._playerRoot = localCaster && PlayerAvatar.instance != null ? PlayerAvatar.instance.transform : null;
            u._godView = Plugin.UltimateGodView.Value;
            if (localCaster)
            {
                u._aim = CameraAim.Instance;
                u.CreateCineCam();
                if (SwordCore.Instance != null) SwordCore.Instance.SetUltimateActive(true);
            }
            try { SwordVfx.SpawnUltimate(landing, handPos, dir, u._playerRoot); }
            catch (Exception e) { Debug.LogException(e); }
            SwordAudio.PlayUltimateBuild();
            if (u._master) SwordRules.TrySlowWorld(SwordRules.UltimateSlowScale, SwordRules.UltimateDuration);
            Current = u;
            Plugin.Log.LogInfo("[天门] 演出开始 localCaster=" + localCaster + " master=" + u._master + " landing=" + landing.ToString("F1") + " cineCam=" + u._cineOwned + " vfxLayer=" + SwordVfx.VfxLayer);
        }

        internal static void CancelCurrent()
        {
            if (Current != null) Current.Cancel();
        }

        private static int ChooseLayer(int mask)
        {
            for (int l = 31; l >= 8; --l) if ((mask & (1 << l)) != 0) return l;
            return 0;
        }

        /// <summary>
        /// 开始大招运镜：复用主相机本身（保留其 PostProcessLayer/后处理调色与全部组件，避免禁用主相机导致画面失去色彩/变黑白），
        /// 保存主相机本地位姿/FOV/近远裁剪/cullingMask/depth/clearFlags 与 CameraAim 内部朝向状态；暂停 CameraAim；玩家根节点朝向由核心锁住。
        /// 另建一台叠层相机 B 只渲染本模组特效专用层（剖顶时巨剑/冲击波不被近裁剪切掉）。
        /// </summary>
        private void CreateCineCam()
        {
            _mainCam = FindCamera();
            if (_mainCam == null) return;
            _mainPos = _mainCam.transform.position;
            Quaternion rot = _mainCam.transform.rotation;
            _mainLook = _mainPos + rot * Vector3.forward * 6f;
            _mainLocalPos = _mainCam.transform.localPosition;
            _mainLocalRot = _mainCam.transform.localRotation;
            _mainFov = _mainCam.fieldOfView;
            _mainNear = Mathf.Max(0.01f, _mainCam.nearClipPlane);
            _mainFar = _mainCam.farClipPlane;
            _mainMask = _mainCam.cullingMask;
            _mainDepth = _mainCam.depth;
            _mainClear = _mainCam.clearFlags;
            if (SwordVfx.VfxLayer < 0) SwordVfx.VfxLayer = SwordVfx.PickVfxLayer();
            if (_aim != null)
            {
                _aimWasEnabled = _aim.enabled;
                _aimVertical = _aim.aimVertical;
                _aimHorizontal = _aim.aimHorizontal;
                _aimPlayerAim = _aim.playerAim;
                _aimLocalRot = _aim.transform.localRotation;
                _aim.enabled = false;
            }
            _vfxGo = new GameObject("SwordImmortal_CineVfx");
            _vfxGo.tag = "Untagged";
            _vfxCam = _vfxGo.AddComponent<Camera>();
            _vfxCam.CopyFrom(_mainCam);
            _vfxCam.clearFlags = CameraClearFlags.Nothing;
            _vfxCam.depth = _mainCam.depth + 20f;
            _vfxCam.cullingMask = 1 << (SwordVfx.VfxLayer >= 0 ? SwordVfx.VfxLayer : 31);
            _vfxCam.nearClipPlane = _mainNear;
            _vfxCam.farClipPlane = _mainFar;
            _vfxCam.transform.SetPositionAndRotation(_mainPos, rot);
            _vfxCam.enabled = false;
            _cineOwned = true;
        }

        private void DestroyCineCam()
        {
            if (!_cineOwned) return;
            _cineOwned = false;
            if (_vfxGo != null) Destroy(_vfxGo);
            _vfxGo = null;
            _vfxCam = null;
            if (_mainCam != null)
            {
                _mainCam.fieldOfView = _mainFov;
                _mainCam.nearClipPlane = _mainNear;
                _mainCam.farClipPlane = _mainFar;
                _mainCam.cullingMask = _mainMask;
                _mainCam.depth = _mainDepth;
                _mainCam.clearFlags = _mainClear;
                _mainCam.transform.localPosition = _mainLocalPos;
                _mainCam.transform.localRotation = _mainLocalRot;
                _mainCam.enabled = true;
            }
            _mainCam = null;
            if (_aim != null)
            {
                try
                {
                    _aim.aimVertical = _aimVertical;
                    _aim.aimHorizontal = _aimHorizontal;
                    _aim.playerAim = _aimPlayerAim;
                    _aim.transform.localRotation = _aimLocalRot;
                    _aim.enabled = _aimWasEnabled;
                }
                catch { }
                _aim = null;
            }
        }

        private void Update()
        {
            if (_cinematicDone)
            {
                if (!_master || _thrown.Count == 0 || Time.unscaledTime > _trackExpire) Destroy(gameObject);
                return;
            }
            float t = Time.unscaledTime - _start;
            if (!_cueCut && t >= SwordRules.UltimateCutAt)
            {
                _cueCut = true;
                SwordAudio.PlayUltimateCut();
                Vector3 sp = _playerRoot != null ? _playerRoot.position : _handPos;
                SwordCore.Shake(2.5f, 2f, 25f, sp, 0.2f);
            }
            if (!_cueDrop && t >= SwordRules.UltimateDropAt)
            {
                _cueDrop = true;
                SwordAudio.PlayUltimateDrop();
            }
            if (!_impactDone && t >= SwordRules.UltimateImpactAt)
            {
                _impactDone = true;
                OnImpact();
            }
            if (t >= SwordRules.UltimateDuration) FinishCinematic();
        }

        private void OnImpact()
        {
            SwordCore.Shake(8f, 4f, 90f, _landing, 0.6f);
            if (!_master) return;
            SwordCore.BroadcastImpact(_landing + Vector3.up * 0.3f, Vector3.up, 1.6f);
            SwordAudio.PlayWallCrush();
            ApplyShockwave();
        }

        private void ApplyShockwave()
        {
            Vector3 c = _landing;
            float r = SwordRules.UltimateRadius;
            float maxD = r + 1.5f;
            float maxD2 = maxD * maxD;
            int enemyCount = 0;
            Enemy[] enemies = FindObjectsOfType<Enemy>();
            for (int i = 0; i < enemies.Length; i++)
            {
                Enemy e = enemies[i];
                if (e == null || e.Health == null || e.Health.dead) continue;
                Vector3 p = e.CenterTransform != null ? e.CenterTransform.position : e.transform.position;
                Vector3 delta = p - c;
                if (delta.sqrMagnitude > maxD2) continue;
                Vector3 hitDir = delta.sqrMagnitude < 0.01f ? Vector3.up : delta.normalized;
                e.Health.Hurt(Plugin.HeavenHitDamage.Value, hitDir);
                enemyCount++;
                if (e.Health.dead) continue;
                EnemyStasis.Freeze(e, SwordRules.FreezeSeconds);
                if (e.HasRigidbody && e.Rigidbody != null && e.Rigidbody.rb != null)
                {
                    Rigidbody rb = e.Rigidbody.rb;
                    rb.isKinematic = false;
                    Vector3 flat = p - c;
                    flat.y = 0f;
                    float fd = flat.magnitude;
                    if (fd < 0.2f) flat = _dir;
                    else flat /= fd;
                    float lift = Mathf.Lerp(SwordRules.ThrowUp, SwordRules.ThrowUp * 0.55f, Mathf.Clamp01(fd / r));
                    rb.velocity = flat * SwordRules.ThrowHoriz + Vector3.up * lift;
                    rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 5f;
                    rb.WakeUp();
                    _thrown.Add(new Thrown { enemy = e, health = e.Health, body = rb });
                }
            }
            int objCount = 0;
            PhysGrabObject[] objects = FindObjectsOfType<PhysGrabObject>();
            float r2 = r * r;
            for (int i = 0; i < objects.Length; i++)
            {
                PhysGrabObject po = objects[i];
                if (po == null || po.rb == null || po.rb.isKinematic) continue;
                if (po.GetComponentInParent<EnemyParent>() != null || po.GetComponentInParent<Enemy>() != null) continue;
                if (po.playerGrabbing != null && po.playerGrabbing.Count > 0) continue;
                Vector3 p = po.centerPoint;
                if (p == Vector3.zero) p = po.transform.position;
                if ((p - c).sqrMagnitude > r2) continue;
                Vector3 flat = p - c;
                flat.y = 0f;
                if (flat.sqrMagnitude < 0.04f) flat = _dir;
                flat.Normalize();
                Vector3 v = po.rb.velocity;
                po.rb.velocity = new Vector3(flat.x * SwordRules.ObjThrowHoriz, Mathf.Max(v.y, 0f) + SwordRules.ObjThrowUp, flat.z * SwordRules.ObjThrowHoriz);
                po.rb.angularVelocity = UnityEngine.Random.insideUnitSphere * 6f;
                po.rb.WakeUp();
                objCount++;
            }
            Plugin.Log.LogInfo("[天门] 落点冲击波：半径=" + r + "m 范围怪物=" + enemyCount + " 被掀飞物体=" + objCount);
        }

        private void FixedUpdate()
        {
            if (!_master || _thrown.Count == 0) return;
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f) return;
            float now = Time.unscaledTime;
            for (int i = _thrown.Count - 1; i >= 0; i--)
            {
                Thrown th = _thrown[i];
                if (th.enemy == null || th.health == null || th.health.dead) { _thrown.RemoveAt(i); continue; }
                if (th.crushed) { if (now > _trackExpire) _thrown.RemoveAt(i); continue; }
                Rigidbody rb = th.body;
                if (rb == null) { _thrown.RemoveAt(i); continue; }
                Vector3 v = rb.velocity;
                float speed = v.magnitude;
                if (speed > 2.5f)
                {
                    Vector3 dir = v / speed;
                    float dist = Mathf.Max(1.0f, speed * dt + 0.7f);
                    Vector3 origin = th.enemy.CenterTransform != null ? th.enemy.CenterTransform.position : th.enemy.transform.position;
                    int n = Physics.SphereCastNonAlloc(origin, 0.5f, dir, CastBuf, dist, ~0, QueryTriggerInteraction.Ignore);
                    float best = float.MaxValue;
                    RaycastHit bestHit = default(RaycastHit);
                    bool hitFound = false;
                    for (int k = 0; k < n; k++)
                    {
                        RaycastHit h = CastBuf[k];
                        if (h.collider == null || SwordCore.IsDynamicCollider(h.collider)) continue;
                        if (Mathf.Abs(h.normal.y) > 0.6f) continue;
                        if (h.distance < best) { best = h.distance; bestHit = h; hitFound = true; }
                    }
                    if (hitFound)
                    {
                        Vector3 pt = bestHit.point == Vector3.zero ? origin + dir * dist : bestHit.point;
                        Crush(th, pt, dir);
                    }
                }
                if (now > _trackExpire && !th.crushed) _thrown.RemoveAt(i);
            }
        }

        private void Crush(Thrown th, Vector3 point, Vector3 dir)
        {
            if (th.crushed) return;
            th.crushed = true;
            EnemyHealth h = th.health;
            if (h == null || h.dead) return;
            int dmg;
            if (h.healthCurrent <= SwordRules.CrushKillThreshold) dmg = 999999;
            else dmg = Mathf.Max(150, Mathf.CeilToInt(h.healthCurrent * SwordRules.CrushRatio));
            h.Hurt(dmg, dir);
            if (th.enemy != null)
            {
                EnemyStasis st = th.enemy.GetComponent<EnemyStasis>();
                if (st != null) st.HoldInPlace();
            }
            Vector3 p = point + Vector3.up * 0.2f;
            SwordCore.BroadcastImpact(p, -dir, 1.6f);
            SwordCore.Shake(5f, 3f, 40f, p, 0.25f);
            SwordAudio.PlayWallCrush();
            Plugin.Log.LogInfo("[天门] 撞墙碾压: " + (th.enemy != null ? th.enemy.name : "?") + " 碾压伤害=" + dmg + " 剩余血量=" + h.healthCurrent);
        }

        private void FinishCinematic()
        {
            if (_cinematicDone) return;
            _cinematicDone = true;
            DestroyCineCam();
            if (_localCaster && SwordCore.Instance != null) SwordCore.Instance.SetUltimateActive(false);
            if (_master) SwordRules.RestoreFallbackSlow();
            if (Current == this) Current = null;
            if (!_master || _thrown.Count == 0) Destroy(gameObject);
            else _trackExpire = Time.unscaledTime + 10f;
        }

        private void Cancel()
        {
            if (_destroyed) return;
            _destroyed = true;
            if (!_cinematicDone)
            {
                _cinematicDone = true;
                DestroyCineCam();
                if (_localCaster && SwordCore.Instance != null) SwordCore.Instance.SetUltimateActive(false);
                if (_master) SwordRules.RestoreFallbackSlow();
            }
            if (Current == this) Current = null;
            Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (!_cinematicDone)
            {
                _cinematicDone = true;
                DestroyCineCam();
                if (_localCaster && SwordCore.Instance != null) SwordCore.Instance.SetUltimateActive(false);
                if (_master) SwordRules.RestoreFallbackSlow();
            }
            if (Current == this) Current = null;
        }

        private static float Smooth(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        /// <summary>低角度/跟拍机位：从锚点射向期望机位，碰到静态墙体就缩短距离（室内合法机位）。</summary>
        private static Vector3 ResolveCam(Vector3 anchor, Vector3 desired, out bool blocked)
        {
            blocked = false;
            Vector3 d = desired - anchor;
            float len = d.magnitude;
            if (len < 0.01f) return desired;
            d /= len;
            int n = Physics.RaycastNonAlloc(anchor, d, CamBuf, len, ~0, QueryTriggerInteraction.Ignore);
            float best = len;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = CamBuf[i];
                if (h.collider == null || SwordCore.IsDynamicCollider(h.collider)) continue;
                float hd = h.distance - 0.25f;
                if (hd < best) best = hd;
            }
            if (best < 0.7f) best = 0.7f;
            if (best > len) best = len;
            blocked = best < len - 0.05f;
            return anchor + d * best;
        }

        /// <summary>在两个候选机位里选离锚点更远（被墙缩短得更少）的一个，避免低角度/跟拍机位贴墙。</summary>
        private static Vector3 ResolveCamBest(Vector3 anchor, Vector3 a, Vector3 b, out bool blocked)
        {
            bool ba, bb;
            Vector3 ra = ResolveCam(anchor, a, out ba);
            Vector3 rb = ResolveCam(anchor, b, out bb);
            if ((rb - anchor).sqrMagnitude > (ra - anchor).sqrMagnitude) { blocked = bb; return rb; }
            blocked = ba; return ra;
        }

        /// <summary>高空上帝视角（强制剖顶）：相机固定在期望高空位置，近裁剪面拉到 相机→玩家胸口 距离−0.8m，切掉屋顶/上层墙体；特效由叠层相机正常渲染。</summary>
        private void Overhead(Vector3 anchor, Vector3 desired, Vector3 lookAt, float fov, out Vector3 pos, out Vector3 look, out float outFov, out float near)
        {
            pos = desired;
            look = lookAt;
            outFov = fov;
            float dist = Vector3.Distance(desired, anchor);
            near = Mathf.Max(_mainNear + 0.05f, dist - 0.8f);
        }

        /// <summary>不切屋顶的室内合法高位机位（关掉上帝视角开关时用）：向上找天花板，机位高度取天花板下方，再从玩家胸口向期望机位做射线收缩避免穿墙。</summary>
        private void IndoorOverhead(Vector3 P, Vector3 F, Vector3 R, Vector3 lookPoint, out Vector3 pos, out Vector3 look, out float outFov, out float near)
        {
            Vector3 anchor = P + Vector3.up * 1.4f;
            float avail = 6f;
            RaycastHit[] hits = Physics.RaycastAll(anchor, Vector3.up, 30f, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == null || SwordCore.IsDynamicCollider(hits[i].collider)) continue;
                if (hits[i].distance < best) best = hits[i].distance;
            }
            if (best < float.MaxValue) avail = Mathf.Max(0.6f, best - 0.55f);
            float h = Mathf.Clamp(avail, 0.8f, 8f);
            Vector3 desired = anchor + Vector3.up * h - F * Mathf.Lerp(4.8f, 3.4f, Mathf.Clamp01(h / 8f)) + R * Mathf.Lerp(3.0f, 2.0f, Mathf.Clamp01(h / 8f));
            bool blocked;
            pos = ResolveCam(anchor, desired, out blocked);
            look = lookPoint;
            outFov = Mathf.Lerp(74f, 58f, Mathf.Clamp01(h / 6f));
            near = _mainNear;
        }

        private void SetShot(Vector3 pos, Vector3 look, float fov, float nearClip, bool overlay, bool onTop)
        {
            Vector3 d = look - pos;
            if (d.sqrMagnitude < 0.0001f) return;
            Quaternion rot = Quaternion.LookRotation(d.normalized, Vector3.up);
            _mainCam.transform.SetPositionAndRotation(pos, rot);
            _mainCam.fieldOfView = Mathf.Clamp(fov, 1f, 150f);
            _mainCam.nearClipPlane = Mathf.Clamp(nearClip, 0.001f, 4000f);
            _mainCam.farClipPlane = nearClip > _mainNear + 0.01f ? Mathf.Max(_mainFar, _mainCam.nearClipPlane + 400f) : _mainFar;
            bool useOverlay = overlay && _vfxCam != null && SwordVfx.VfxLayer > 0;
            int vfxMask = 1 << (SwordVfx.VfxLayer >= 0 ? SwordVfx.VfxLayer : 31);
            _mainCam.cullingMask = useOverlay ? (_mainMask & ~vfxMask) : _mainMask;
            if (useOverlay)
            {
                _vfxCam.transform.SetPositionAndRotation(pos, rot);
                _vfxCam.fieldOfView = _mainCam.fieldOfView;
                _vfxCam.nearClipPlane = _mainNear;
                _vfxCam.farClipPlane = _mainCam.farClipPlane;
                _vfxCam.cullingMask = vfxMask;
                _vfxCam.depth = _mainCam.depth + 20f;
                // onTop=true：清深度后再画特效层（特效无视场景遮挡，室内能看到天花板前的天空天门/坠落巨剑）；false：沿用主相机深度（剖顶俯拍时地面法阵/冲击波仍被地面/角色正确遮挡）。
                _vfxCam.clearFlags = onTop ? CameraClearFlags.Depth : CameraClearFlags.Nothing;
                _vfxCam.enabled = true;
            }
            else if (_vfxCam != null) _vfxCam.enabled = false;
        }

        // 9.0 秒上帝视角多机位混剪：
        // [0,3.6) 高空俯拍巨剑生长 → [3.6,4.9) 低角度仰拍（4.0 划天，4.4 天门张开）
        // → [4.9,7.0) 落点后侧广角跟拍巨剑坠落 → [7.0,9.0) 高空俯拍冲击波扩散（8.2~9.0 滑回第一人称）
        private void LateUpdate()
        {
            if (_cinematicDone || !_localCaster || !_cineOwned || _mainCam == null) return;
            float t = Time.unscaledTime - _start;
            Vector3 P = _playerRoot != null ? _playerRoot.position : _handPos - Vector3.up * 1.5f;
            Vector3 F = _dir;
            Vector3 R = _right;
            Vector3 up = Vector3.up;
            Vector3 sky = P + F * 24f + up * 34f + R * 4f;
            Vector3 midPL = P + (_landing - P) * 0.42f;
            int shot = t < SwordRules.UltimateGrowEnd ? 0 : t < SwordRules.UltimateFollowStart ? 1 : t < SwordRules.UltimateImpactAt ? 2 : 3;
            if (shot != _lastShot)
            {
                _lastShot = shot;
                string kind = shot == 0 || shot == 3 ? (_godView ? "上帝视角剖顶俯拍" : "室内合法高位俯拍") : (shot == 1 ? "低角度仰拍" : "落点后侧跟拍坠落");
                bool ov = (shot == 0 || shot == 3) ? _godView : true; bool onTop = (shot == 1 || shot == 2); Plugin.Log.LogInfo("[天门] 镜头" + shot + "：" + kind + " overlay=" + ov + (onTop ? " onTop=True" : "") + " vfxLayer=" + SwordVfx.VfxLayer);
            }

            if (t < SwordRules.UltimateGrowEnd)
            {
                float k = Mathf.Clamp01(t / SwordRules.UltimateGrowEnd);
                Vector3 desired = P + up * Mathf.Lerp(18f, 22.5f, k) - F * Mathf.Lerp(5f, 9.5f, k) + R * Mathf.Lerp(6f, 4.2f, k);
                Vector3 lookAt = midPL + up * 0.8f + F * Mathf.Lerp(0f, 1.5f, k);
                Vector3 pos, look;
                float fov, near;
                if (_godView)
                {
                    Overhead(P + up * 1.2f, desired, lookAt, 58f, out pos, out look, out fov, out near);
                    SetShot(pos, look, fov, near, true, false);
                }
                else
                {
                    IndoorOverhead(P, F, R, lookAt, out pos, out look, out fov, out near);
                    SetShot(pos, look, fov, near, false, false);
                }
                return;
            }
            if (t < SwordRules.UltimateFollowStart)
            {
                // 仰拍一直持续到 5.8s：完整看到 4.4~5.55s 天门张开、以及 4.9s 起巨剑从门内探出下坠。
                float k = Mathf.Clamp01((t - SwordRules.UltimateGrowEnd) / (SwordRules.UltimateFollowStart - SwordRules.UltimateGrowEnd));
                Vector3 desiredR = P - F * Mathf.Lerp(4.8f, 4.2f, k) + R * 2.3f + up * 0.9f;
                Vector3 desiredL = P - F * Mathf.Lerp(4.8f, 4.2f, k) - R * 2.3f + up * 0.9f;
                bool blocked;
                Vector3 pos = ResolveCamBest(P + up * 1.5f, desiredR, desiredL, out blocked);
                // 室内天花板会挡住天空特效：本段开启「叠层无视遮挡」（clearFlags=Depth，只画特效层），让天裂/天门/云涡在室内也能看到。
                SetShot(pos, sky, Mathf.Lerp(78f, 70f, k), _mainNear, true, true);
                return;
            }
            if (t < SwordRules.UltimateImpactAt)
            {
                float k = Mathf.Clamp01((t - SwordRules.UltimateFollowStart) / (SwordRules.UltimateImpactAt - SwordRules.UltimateFollowStart));
                Vector3 desiredR = _landing - F * 8.5f + R * 4.5f + up * 1.9f;
                Vector3 desiredL = _landing - F * 8.5f - R * 4.5f + up * 1.9f;
                bool blocked;
                Vector3 pos = ResolveCamBest(_landing + up * 1.8f, desiredR, desiredL, out blocked);
                // 巨剑下落进度按 VFX 的 4.9~7.0s 时间线计算（与画面同步），镜头从天空平滑过渡到跟着剑身。
                float ft = Mathf.Clamp01((t - SwordRules.UltimateFallStart) / (SwordRules.UltimateImpactAt - SwordRules.UltimateFallStart));
                float fall = ft * (0.16f + 0.84f * ft);
                Vector3 swordPos = Vector3.Lerp(sky, _landing, fall);
                Vector3 look = Vector3.Lerp(sky, swordPos + up * 0.4f, Mathf.Clamp01((t - SwordRules.UltimateFollowStart) / 0.3f));
                // 跟拍段同样让特效叠层无视遮挡：巨剑会从天花板前一路砸向落点，不会消失在屋顶后。
                SetShot(pos, look, Mathf.Lerp(74f, 64f, k), _mainNear, true, true);
                return;
            }
            // 7.0~9.0 高空俯拍冲击波；8.2~9.0 滑回第一人称机位
            float kd = Mathf.Clamp01((t - SwordRules.UltimateImpactAt) / (SwordRules.UltimateDuration - SwordRules.UltimateImpactAt));
            Vector3 desiredD = P + up * Mathf.Lerp(19f, 23f, kd) - F * Mathf.Lerp(5f, 10f, kd) + R * Mathf.Lerp(5.5f, 3.8f, kd);
            Vector3 lookD = Vector3.Lerp(_landing, P, 0.12f) + up * 0.6f;
            Vector3 oPos, oLook;
            float oFov, oNear;
            if (_godView) Overhead(P + up * 1.2f, desiredD, lookD, 58f, out oPos, out oLook, out oFov, out oNear);
            else IndoorOverhead(P, F, R, lookD, out oPos, out oLook, out oFov, out oNear);
            float backK = Smooth(Mathf.Clamp01((t - SwordRules.UltimateBackStart) / (SwordRules.UltimateDuration - SwordRules.UltimateBackStart)));
            Vector3 posF = Vector3.Lerp(oPos, _mainPos, backK);
            Vector3 lookF = Vector3.Lerp(oLook, _mainLook, backK);
            float fovF = Mathf.Lerp(oFov, _mainFov, backK);
            float nearF = Mathf.Lerp(oNear, _mainNear, backK);
            SetShot(posF, lookF, fovF, nearF, _godView, false);
        }
    }
}
