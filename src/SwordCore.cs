using System;
using System.Collections.Generic;
using ExitGames.Client.Photon;
using HarmonyLib;
using Photon.Pun;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SwordImmortal
{
    /// <summary>
    /// 核心玩法（第三版）：
    /// - 只认【正常手持】的原版剑（PhysGrabber 抓着且 isEquipped == false）；装备进快捷栏不算。
    /// - R 御剑/落地（W 前进、Shift 冲刺、空格/Ctrl 升降、A/D 横移，松开减速悬停缓降；镜头完全原版）。
    /// - E 普通剑气三段连击：横斩 → 反手斜斩 → 十字大月牙 + 扇形三连 + 小万剑归宗；每段耗电 2.5。
    /// - 右键蓄力 3 秒后松开 = 一剑开天门：约 5.5 秒天降巨剑演出（0.05× 时停、第三人称侧后运镜、巨剑从手中暴涨、
    ///   举剑斜划天幕、天门洞开、通天巨剑坠落）；落点自动选准星前方 25m 内最近敌群中心（无敌人则前方 15m 地面）；
    ///   落地 18m 冲击波：怪物先受伤 → 定身 10 秒 → 被掀飞，撞墙碾压；物理物体被掀飞不定身。耗电 50、冷却 30 秒。
    /// 核心负责输入/时间线/时停/运镜/落点/伤害判定；SwordVfx 负责视觉，SwordAudio 负责音效，SwordUltimate 负责本场演出实例。
    /// </summary>
    internal sealed class SwordCore : MonoBehaviour
    {
        internal static SwordCore Instance;
        internal const byte EventQi = 221;
        internal const byte EventFreeze = 222;
        internal const byte EventImpact = 223;

        private ItemEquippable _sword;
        private ItemBattery _battery;
        private float _scanTimer;
        private bool _flying;
        private SwordFlightFx _flightFx;
        private float _flightSpeed01;
        private bool _charging;
        private float _charge01;
        private bool _fullCue;
        private int _chargeStep = -1;
        private int _comboStage;
        private float _comboExpiresAt;
        private bool _ultActive;
        private Quaternion _ultRootRot = Quaternion.identity;
        private float _heavenReadyAt;
        private float _normalReadyAt;
        private int _sceneHandle = int.MinValue;
        private KeyCode _flyKey = KeyCode.R;
        private KeyCode _qiKey = KeyCode.E;
        private KeyCode _chargeKey = KeyCode.Mouse1;
        private readonly List<Renderer> _hidden = new List<Renderer>();
        private bool _loggedCam;
        private string _notice = "";
        private float _noticeUntil;

        internal bool HasSword { get { return _sword != null; } }
        internal bool Flying { get { return _flying; } }
        internal bool Charging { get { return _charging; } }
        internal bool UltimateActive { get { return _ultActive; } }
        internal float Charge01 { get { return _charging ? _charge01 : 0f; } }
        internal float CooldownRemaining { get { return Mathf.Max(0f, _heavenReadyAt - Time.unscaledTime); } }
        internal float BatteryLife { get { return _battery != null ? _battery.batteryLife : -1f; } }
        internal string Notice { get { return Time.unscaledTime < _noticeUntil ? _notice : ""; } }

        internal string StatusText
        {
            get
            {
                if (!Plugin.Enabled.Value) return "已禁用";
                if (_sword == null) return "未手持原版剑";
                if (_ultActive) return "一剑开天门 · 天降巨剑";
                if (_charging) return _charge01 >= 0.999f ? "一剑开天门 · 蓄满！" : "蓄力中 " + Mathf.FloorToInt(_charge01 * 100f) + "%";
                if (CooldownRemaining > 0.02f) return "天门斩冷却 " + Mathf.CeilToInt(CooldownRemaining) + "s";
                if (_flying) return "御剑中";
                return "待命";
            }
        }

        private void Awake()
        {
            Instance = this;
            _flyKey = ParseKey(Plugin.FlyKeyName.Value, KeyCode.R);
            _qiKey = ParseKey(Plugin.QiKeyName.Value, KeyCode.E);
            _chargeKey = ParseKey(Plugin.ChargeKeyName.Value, KeyCode.Mouse1);
            try { PhotonNetwork.NetworkingClient.EventReceived += OnPhotonEvent; }
            catch (Exception e) { Plugin.Log.LogWarning("事件订阅失败: " + e.Message); }
        }

        private void OnDestroy()
        {
            try { PhotonNetwork.NetworkingClient.EventReceived -= OnPhotonEvent; } catch { }
            if (Instance == this) Instance = null;
        }

        private static KeyCode ParseKey(string name, KeyCode fallback)
        {
            KeyCode key;
            if (!string.IsNullOrEmpty(name) && Enum.TryParse<KeyCode>(name.Trim(), true, out key)) return key;
            return fallback;
        }

        internal static bool IsGameplay()
        {
            return PlayerController.instance != null && PlayerAvatar.instance != null
                && GameDirector.instance != null && GameDirector.instance.currentState == GameDirector.gameState.Main;
        }

        private static bool IsAlive()
        {
            PlayerAvatar pa = PlayerAvatar.instance;
            if (pa == null || pa.isTumbling) return false;
            if (pa.playerHealth != null && pa.playerHealth.health <= 0) return false;
            return true;
        }

        private static Transform GetCam(PlayerController pc)
        {
            if (pc == null) return null;
            if (pc.cameraGameObjectLocal != null) return pc.cameraGameObjectLocal.transform;
            if (pc.cameraGameObject != null) return pc.cameraGameObject.transform;
            Camera cam = Camera.main;
            if (cam != null) return cam.transform;
            return pc.transform;
        }

        private static Vector3 FlatForward(Transform cam)
        {
            Vector3 f = cam != null ? cam.forward : Vector3.forward;
            f.y = 0f;
            if (f.sqrMagnitude < 0.0004f)
            {
                f = cam != null && cam.parent != null ? cam.parent.forward : Vector3.forward;
                f.y = 0f;
            }
            if (f.sqrMagnitude < 0.0004f) f = Vector3.forward;
            return f.normalized;
        }

        internal static bool IsDynamicCollider(Collider c)
        {
            if (c == null) return true;
            if (c.GetComponentInParent<EnemyParent>() != null) return true;
            if (c.GetComponentInParent<Enemy>() != null) return true;
            if (c.GetComponentInParent<PhysGrabObject>() != null) return true;
            if (c.GetComponentInParent<PlayerAvatar>() != null) return true;
            if (c.GetComponentInParent<PlayerController>() != null) return true;
            return false;
        }

        private void ShowNotice(string text)
        {
            _notice = text;
            _noticeUntil = Time.unscaledTime + 2.2f;
        }

        internal void SetUltimateActive(bool active)
        {
            _ultActive = active;
            PlayerController pc = PlayerController.instance;
            if (pc == null) return;
            if (active)
            {
                _ultRootRot = pc.transform.rotation;
                return;
            }
            pc.transform.rotation = _ultRootRot;
            if (pc.rb != null)
            {
                pc.rb.useGravity = true;
                pc.rb.velocity = Vector3.zero;
            }
        }

        private void Update()
        {
            Scene scene = SceneManager.GetActiveScene();
            if (scene.handle != _sceneHandle)
            {
                _sceneHandle = scene.handle;
                ResetForScene();
            }
            SwordRules.TickFallbackSlow();
            if (!_loggedCam)
            {
                Camera mc = Camera.main;
                if (mc != null)
                {
                    _loggedCam = true;
                    Component[] comps = mc.GetComponents<Component>();
                    string cn = "";
                    for (int i = 0; i < comps.Length; i++) if (comps[i] != null) cn += comps[i].GetType().Name + ",";
                    Plugin.Log.LogInfo("[SwordImmortal] mainCam cullingMask=0x" + mc.cullingMask.ToString("X8") + " near=" + mc.nearClipPlane + " comps=" + cn + " vfxLayer=" + SwordVfx.VfxLayer);
                }
            }

            if (!Plugin.Enabled.Value) { if (_flying) StopFlight(); CancelCharge(); return; }
            if (!IsGameplay() || !IsAlive())
            {
                if (_flying) StopFlight();
                CancelCharge();
                return;
            }
            if (_ultActive) return;

            _scanTimer -= Time.unscaledDeltaTime;
            if (_scanTimer <= 0f || _sword == null)
            {
                _scanTimer = 0.15f;
                _sword = FindLocalSword();
                _battery = _sword != null ? _sword.GetComponent<ItemBattery>() : null;
            }
            if (_sword != null && !IsStillHeld(_sword))
            {
                _sword = null;
                _battery = null;
            }
            if (_sword == null)
            {
                if (_flying) StopFlight();
                CancelCharge();
                _comboStage = 0;
                _comboExpiresAt = 0f;
                return;
            }

            if (Input.GetKeyDown(_flyKey))
            {
                if (_flying) StopFlight();
                else StartFlight();
            }

            // E：普通剑气三段连击
            if (Input.GetKeyDown(_qiKey)) TryFireNormal();

            // 右键：按住蓄力 3 秒，松开释放天降巨剑；未蓄满松开 = 取消
            if (!_charging && Input.GetKeyDown(_chargeKey)) StartCharge();
            if (_charging)
            {
                if (Input.GetKey(_chargeKey))
                {
                    _charge01 = Mathf.Min(1f, _charge01 + Time.unscaledDeltaTime / Mathf.Max(0.1f, Plugin.ChargeTime.Value));
                    Vector3 anchor = GetChargeAnchor();
                    SwordVfx.UpdateCharge(anchor, _charge01, true);
                    int step = Mathf.FloorToInt(_charge01 * 12f);
                    if (step != _chargeStep)
                    {
                        _chargeStep = step;
                        if (_charge01 < 1f) SwordAudio.PlayChargeStep(_charge01);
                    }
                    if (_charge01 >= 1f && !_fullCue)
                    {
                        _fullCue = true;
                        SwordVfx.SpawnChargeFull(anchor);
                        SwordAudio.PlayChargeFull();
                        Shake(2.5f, 2f, 8f, anchor, 0.12f);
                    }
                }
                else
                {
                    bool full = _charge01 >= 0.999f;
                    _charging = false;
                    _charge01 = 0f;
                    _chargeStep = -1;
                    _fullCue = false;
                    SwordVfx.UpdateCharge(Vector3.zero, 0f, false);
                    if (full) TryCastHeaven();
                }
            }
        }

        private void StartCharge()
        {
            if (CooldownRemaining > 0.02f)
            {
                ShowNotice("一剑开天门冷却中，还需 " + Mathf.CeilToInt(CooldownRemaining) + " 秒");
                return;
            }
            float cost = Plugin.HeavenBatteryCost.Value;
            if (_battery != null && _battery.batteryLife < cost)
            {
                ShowNotice("电量不足：一剑开天门需要 " + Mathf.RoundToInt(cost) + " 电量");
                return;
            }
            _charging = true;
            _charge01 = 0f;
            _fullCue = false;
            _chargeStep = -1;
            SwordAudio.PlayChargeStart();
        }

        private void TryFireNormal()
        {
            if (Time.unscaledTime < _normalReadyAt) return;
            float cost = Plugin.NormalBatteryCost.Value;
            if (_battery != null && _battery.batteryLife < cost)
            {
                ShowNotice("电量不足：普通剑气需要 " + cost.ToString("0.#") + " 电量");
                return;
            }
            PlayerController pc = PlayerController.instance;
            if (pc == null) return;
            Transform cam = GetCam(pc);
            if (cam == null) return;
            float now = Time.unscaledTime;
            if (now > _comboExpiresAt) _comboStage = 0;
            int stage = _comboStage;
            if (_battery != null) _battery.batteryLife = Mathf.Max(0f, _battery.batteryLife - cost);
            _normalReadyAt = now + SwordRules.NormalInterval;
            Vector3 dir = cam.forward.normalized;
            Vector3 origin = cam.position + dir * 1.5f - cam.up * 0.15f;
            LaunchNormal(stage, origin, dir);
            if (PhotonNetwork.InRoom) RaiseEventPublic(EventQi, new object[] { false, origin, dir, Vector3.zero, stage });
            if (stage >= 2) { _comboStage = 0; _comboExpiresAt = 0f; }
            else { _comboStage = stage + 1; _comboExpiresAt = now + SwordRules.ComboWindow; }
        }

        private void TryCastHeaven()
        {
            if (CooldownRemaining > 0.02f) { ShowNotice("一剑开天门冷却中"); return; }
            float cost = Plugin.HeavenBatteryCost.Value;
            if (_battery != null && _battery.batteryLife < cost)
            {
                ShowNotice("电量不足：一剑开天门需要 " + Mathf.RoundToInt(cost) + " 电量，已取消");
                return;
            }
            PlayerController pc = PlayerController.instance;
            if (pc == null) return;
            Transform cam = GetCam(pc);
            if (cam == null) return;
            if (_flying) StopFlight();
            if (_battery != null) _battery.batteryLife = Mathf.Max(0f, _battery.batteryLife - cost);
            _heavenReadyAt = Time.unscaledTime + Plugin.HeavenCooldown.Value;
            Vector3 dir = FlatForward(cam);
            Vector3 landing = ComputeUltimateLanding(pc, cam, dir);
            Vector3 handPos;
            if (_sword != null)
            {
                Transform st = _sword.transform;
                handPos = st.position + st.forward * 0.35f + st.up * 0.15f;
            }
            else handPos = cam.position + cam.forward * 0.8f - cam.up * 0.25f;
            LaunchUltimate(landing, handPos, dir, true);
            if (PhotonNetwork.InRoom) RaiseEventPublic(EventQi, new object[] { true, landing, handPos, dir, 0 });
            ShowNotice("一剑开天门！");
        }

        private static void LaunchNormal(int stage, Vector3 origin, Vector3 dir)
        {
            if (stage == 0)
            {
                SwordVfx.SpawnQi(origin, dir, 38f, 52f, 0);
                SwordAudio.PlayQiNormal(0);
                SwordQiProjectile.Launch(origin, dir, 50, 38f, 52f, 2.6f);
            }
            else if (stage == 1)
            {
                SwordVfx.SpawnQi(origin, dir, 46f, 62f, 1);
                SwordAudio.PlayQiNormal(1);
                SwordQiProjectile.Launch(origin, dir, 60, 46f, 62f, 2.3f);
            }
            else
            {
                SwordVfx.SpawnQi(origin, dir, 40f, 66f, 2);
                SwordAudio.PlayQiNormal(2);
                Quaternion yaw = Quaternion.AngleAxis(SwordRules.QiFanAngle, Vector3.up);
                SwordQiProjectile.Launch(origin, yaw * dir, 60, 40f, 66f, 2.8f);
                SwordQiProjectile.Launch(origin, dir, 65, 40f, 66f, 3.0f);
                SwordQiProjectile.Launch(origin, Quaternion.Inverse(yaw) * dir, 60, 40f, 66f, 2.8f);
                // 小万剑归宗：一道略快略宽的剑气洪流补伤害
                SwordQiProjectile.Launch(origin, dir, 45, 55f, 60f, 5.0f);
            }
        }

        private static void LaunchUltimate(Vector3 landing, Vector3 handPos, Vector3 dir, bool localCaster)
        {
            SwordUltimate.Begin(landing, handPos, dir, localCaster);
        }

        private static bool RaycastStaticDown(Vector3 from, float dist, out Vector3 point)
        {
            point = from;
            RaycastHit[] hits = Physics.RaycastAll(from, Vector3.down, dist, ~0, QueryTriggerInteraction.Ignore);
            float best = float.MaxValue;
            bool found = false;
            for (int i = 0; i < hits.Length; i++)
            {
                if (hits[i].collider == null || IsDynamicCollider(hits[i].collider)) continue;
                if (hits[i].distance < best) { best = hits[i].distance; point = hits[i].point; found = true; }
            }
            return found;
        }

        /// <summary>准星前方 25m 内最近的怪物 → 取其 5m 内敌群平均中心 → 向下贴到静态地面；没有敌人则落在玩家前方 15m 地面。</summary>
        private static Vector3 ComputeUltimateLanding(PlayerController pc, Transform cam, Vector3 dir)
        {
            Vector3 origin = pc.transform.position;
            Vector3 landing = origin + dir * 15f;
            Vector3 camPos = cam != null ? cam.position : pc.transform.position + Vector3.up * 1.5f;
            Enemy[] enemies = FindObjectsOfType<Enemy>();
            Enemy nearest = null;
            float bestD2 = 25f * 25f;
            for (int i = 0; i < enemies.Length; i++)
            {
                Enemy e = enemies[i];
                if (e == null || e.Health == null || e.Health.dead) continue;
                Vector3 p = e.CenterTransform != null ? e.CenterTransform.position : e.transform.position;
                Vector3 v = p - camPos;
                float d2 = v.sqrMagnitude;
                if (d2 > 25f * 25f) continue;
                Vector3 flat = new Vector3(v.x, 0f, v.z);
                if (flat.sqrMagnitude < 0.01f) continue;
                if (Vector3.Dot(flat.normalized, dir) < 0.5f) continue;
                if (d2 < bestD2) { bestD2 = d2; nearest = e; }
            }
            if (nearest != null)
            {
                Vector3 nc = nearest.CenterTransform != null ? nearest.CenterTransform.position : nearest.transform.position;
                Vector3 sum = nc;
                int cnt = 1;
                for (int i = 0; i < enemies.Length; i++)
                {
                    Enemy e2 = enemies[i];
                    if (e2 == null || e2 == nearest || e2.Health == null || e2.Health.dead) continue;
                    Vector3 p2 = e2.CenterTransform != null ? e2.CenterTransform.position : e2.transform.position;
                    if ((p2 - nc).sqrMagnitude <= 25f) { sum += p2; cnt++; }
                }
                Vector3 center = sum / cnt;
                Vector3 ground;
                if (RaycastStaticDown(center + Vector3.up * 3f, 60f, out ground)) landing = ground;
                else landing = new Vector3(center.x, origin.y, center.z);
            }
            else
            {
                Vector3 ground;
                if (RaycastStaticDown(origin + dir * 15f + Vector3.up * 3f, 40f, out ground)) landing = ground;
            }
            return landing;
        }

        /// <summary>Harmony 在 PlayerController.FixedUpdate 之后调用：御剑时接管刚体速度；大招演出时锁住玩家。</summary>
        internal void FlightPhysics(PlayerController pc)
        {
            if (pc == null || pc.rb == null) return;
            if (_ultActive)
            {
                pc.rb.velocity = Vector3.zero;
                pc.rb.angularVelocity = Vector3.zero;
                pc.rb.useGravity = false;
                // 演出期间锁住玩家根节点朝向：主相机被我们的运镜临时改写，PlayerController.FixedUpdate 会读相机 yaw 来转根节点，这里强行还原，防止镜头结束后朝向/侧倾被污染。
                pc.transform.rotation = _ultRootRot;
                return;
            }
            if (!_flying || !IsGameplay()) return;
            Transform cam = GetCam(pc);
            if (cam == null) return;
            Vector3 fwd = FlatForward(cam);
            Vector3 right = Vector3.Cross(Vector3.up, fwd).normalized;
            bool w = Input.GetKey(KeyCode.W);
            bool sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            float targetSpeed = w ? (sprint ? Plugin.BoostSpeed.Value : Plugin.CruiseSpeed.Value) : 0f;
            float strafe = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            float vertical = (Input.GetKey(KeyCode.Space) ? 1f : 0f) - ((Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.C)) ? 1f : 0f);
            float verticalTarget = vertical > 0f ? Plugin.VerticalSpeed.Value : (vertical < 0f ? -Plugin.VerticalSpeed.Value : -Plugin.HoverSink.Value);
            Vector3 planarTarget = fwd * targetSpeed + right * (strafe * Plugin.StrafeSpeed.Value);
            Rigidbody rb = pc.rb;
            rb.useGravity = false;
            rb.drag = 0f;
            float dt = Time.fixedDeltaTime;
            Vector3 v = rb.velocity;
            Vector3 planar = new Vector3(v.x, 0f, v.z);
            planar = Vector3.MoveTowards(planar, planarTarget, (w ? 70f : 45f) * dt);
            float vy = Mathf.MoveTowards(v.y, verticalTarget, 50f * dt);
            rb.velocity = new Vector3(planar.x, vy, planar.z);
            _flightSpeed01 = Mathf.Clamp01(planar.magnitude / Mathf.Max(1f, Plugin.BoostSpeed.Value));
            if (pc.CollisionController != null) pc.CollisionController.fallDistance = 0f;
        }

        private void LateUpdate()
        {
            if (_ultActive || !_flying || _flightFx == null) return;
            PlayerController pc = PlayerController.instance;
            PlayerAvatar pa = PlayerAvatar.instance;
            if (pc == null || pa == null) return;
            Transform camT = GetCam(pc);
            if (camT == null) return;
            Vector3 fwd = FlatForward(camT);
            float strafe = (Input.GetKey(KeyCode.D) ? 1f : 0f) - (Input.GetKey(KeyCode.A) ? 1f : 0f);
            float bank = -strafe * 14f;
            float bob = Mathf.Sin(Time.time * 2.4f) * 0.03f;
            Vector3 pos = pa.transform.position + Vector3.up * 0.08f + fwd * 0.30f + Vector3.up * bob;
            Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up) * Quaternion.Euler(3f, 0f, bank);
            _flightFx.Tick(pos, rot, _flightSpeed01, _charging ? _charge01 : 0f);
        }

        private void StartFlight()
        {
            PlayerController pc = PlayerController.instance;
            PlayerAvatar pa = PlayerAvatar.instance;
            if (pc == null || pc.rb == null || pa == null) return;
            if (pa.isTumbling || (pa.playerHealth != null && pa.playerHealth.health <= 0)) return;
            _flying = true;
            if (_flightFx == null) _flightFx = SwordVfx.CreateFlight(pa.transform);
            if (_flightFx != null) _flightFx.SetMounted(true);
            HideSword(true);
            pc.rb.useGravity = false;
            pc.rb.drag = 0f;
            _flightSpeed01 = 0f;
            SwordAudio.PlayMount();
            Plugin.Log.LogInfo("御剑：起飞");
        }

        private void StopFlight()
        {
            if (!_flying) return;
            _flying = false;
            _flightSpeed01 = 0f;
            if (_flightFx != null) _flightFx.SetMounted(false);
            RestoreSword();
            PlayerController pc = PlayerController.instance;
            if (pc != null && pc.rb != null)
            {
                pc.rb.useGravity = true;
                pc.rb.drag = 0f;
                pc.rb.velocity = pc.rb.velocity * 0.3f;
                if (pc.CollisionController != null) pc.CollisionController.fallDistance = 0f;
            }
            SwordAudio.PlayUnmount();
            Plugin.Log.LogInfo("御剑：落地");
        }

        private void CancelCharge()
        {
            if (!_charging) return;
            _charging = false;
            _charge01 = 0f;
            _chargeStep = -1;
            _fullCue = false;
            SwordVfx.UpdateCharge(Vector3.zero, 0f, false);
        }

        private void ResetForScene()
        {
            _flying = false;
            _charging = false;
            _charge01 = 0f;
            _chargeStep = -1;
            _fullCue = false;
            _comboStage = 0;
            _comboExpiresAt = 0f;
            _ultActive = false;
            _sword = null;
            _battery = null;
            _scanTimer = 0f;
            _hidden.Clear();
            if (_flightFx != null)
            {
                Destroy(_flightFx.gameObject);
                _flightFx = null;
            }
            SwordVfx.UpdateCharge(Vector3.zero, 0f, false);
            SwordUltimate.CancelCurrent();
            EnemyStasis.ClearAll();
            SwordVfx.ClearAll();
            SwordRules.RestoreFallbackSlow();
        }

        /// <summary>只认本地玩家【正常手持】的原版剑：PhysGrabber 抓着、对应同一个 PhysGrabObject、且没有装备进快捷栏。</summary>
        private static ItemEquippable FindLocalSword()
        {
            PhysGrabber pg = PhysGrabber.instance;
            if (pg == null || !pg.grabbed) return null;
            PhysGrabObject held = pg.grabbedPhysGrabObject;
            if (held == null) return null;
            ItemEquippable eq = held.GetComponent<ItemEquippable>();
            if (eq == null || eq.isEquipped) return null;
            if (eq.physGrabObject != null && eq.physGrabObject != held) return null;
            return IsSword(eq) ? eq : null;
        }

        private static bool IsStillHeld(ItemEquippable eq)
        {
            if (eq == null || eq.isEquipped) return false;
            PhysGrabber pg = PhysGrabber.instance;
            if (pg == null || !pg.grabbed || pg.grabbedPhysGrabObject == null) return false;
            return eq.physGrabObject != null && pg.grabbedPhysGrabObject == eq.physGrabObject;
        }

        private static bool IsSword(ItemEquippable eq)
        {
            if (eq.itemEmojiIcon == SemiFunc.emojiIcon.weapon_sword) return true;
            ItemAttributes attr = eq.GetComponent<ItemAttributes>();
            string n = (attr != null && attr.item != null) ? attr.item.itemName : eq.name;
            return !string.IsNullOrEmpty(n) && n.IndexOf("sword", StringComparison.OrdinalIgnoreCase) >= 0
                && n.IndexOf("wizard", StringComparison.OrdinalIgnoreCase) < 0;
        }

        private void HideSword(bool hide)
        {
            if (!hide) { RestoreSword(); return; }
            _hidden.Clear();
            if (_sword == null) return;
            Renderer[] rs = _sword.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rs.Length; i++)
            {
                if (rs[i] == null || !rs[i].enabled) continue;
                rs[i].enabled = false;
                _hidden.Add(rs[i]);
            }
        }

        private void RestoreSword()
        {
            for (int i = 0; i < _hidden.Count; i++)
            {
                if (_hidden[i] != null) _hidden[i].enabled = true;
            }
            _hidden.Clear();
        }

        private Vector3 GetChargeAnchor()
        {
            PlayerController pc = PlayerController.instance;
            if (pc == null) return Vector3.zero;
            Transform cam = GetCam(pc);
            if (cam == null) return pc.transform.position;
            return cam.position + cam.forward * 0.9f - cam.up * 0.35f;
        }

        internal static void RaiseEventPublic(byte code, object[] payload)
        {
            if (!PhotonNetwork.InRoom) return;
            PhotonNetwork.RaiseEvent(code, payload,
                new Photon.Realtime.RaiseEventOptions { Receivers = Photon.Realtime.ReceiverGroup.Others },
                new ExitGames.Client.Photon.SendOptions { Reliability = true });
        }

        internal static void Shake(float strength, float min, float max, Vector3 pos, float time)
        {
            if (GameDirector.instance != null && GameDirector.instance.CameraImpact != null)
                GameDirector.instance.CameraImpact.ShakeDistance(strength, min, max, pos, time);
        }

        /// <summary>在本地播放命中特效并广播给其他人（只由房主调用以避免重复）。</summary>
        internal static void BroadcastImpact(Vector3 pos, Vector3 normal, float power)
        {
            SwordVfx.SpawnImpact(pos, normal, power);
            if (PhotonNetwork.InRoom) RaiseEventPublic(EventImpact, new object[] { pos, normal, power });
        }

        private void OnPhotonEvent(EventData data)
        {
            if (data == null) return;
            try
            {
                if (PhotonNetwork.LocalPlayer != null && data.Sender == PhotonNetwork.LocalPlayer.ActorNumber) return;
                object[] arr = data.CustomData as object[];
                if (arr == null) return;
                if (data.Code == EventQi && arr.Length >= 5)
                {
                    bool full = arr[0] is bool && (bool)arr[0];
                    Vector3 a = (Vector3)arr[1];
                    Vector3 b = (Vector3)arr[2];
                    Vector3 c = ((Vector3)arr[3]).normalized;
                    int stage = arr[4] is int ? (int)arr[4] : 0;
                    if (full)
                    {
                        Vector3 dir = c == Vector3.zero ? Vector3.forward : c;
                        LaunchUltimate(a, b, dir, false);
                    }
                    else
                    {
                        Vector3 dir = b.normalized;
                        if (dir == Vector3.zero) return;
                        LaunchNormal(stage, a, dir);
                    }
                }
                else if (data.Code == EventFreeze && arr.Length >= 2)
                {
                    int viewId = arr[0] is int ? (int)arr[0] : 0;
                    float seconds = arr[1] is float ? (float)arr[1] : SwordRules.FreezeSeconds;
                    PhotonView pv = PhotonView.Find(viewId);
                    if (pv != null)
                    {
                        Enemy enemy = pv.GetComponent<Enemy>();
                        if (enemy == null) enemy = pv.GetComponentInParent<Enemy>();
                        if (enemy != null) EnemyStasis.FreezeRemote(enemy, seconds);
                    }
                }
                else if (data.Code == EventImpact && arr.Length >= 3)
                {
                    Vector3 pos = (Vector3)arr[0];
                    Vector3 normal = (Vector3)arr[1];
                    float power = arr[2] is float ? (float)arr[2] : 1f;
                    SwordVfx.SpawnImpact(pos, normal, power);
                    if (power >= 1.5f) SwordAudio.PlayWallCrush();
                    if (power >= 1.5f) Shake(5f, 3f, 40f, pos, 0.25f);
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning("剑仙事件处理失败: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(PlayerController), "FixedUpdate")]
    internal static class PlayerController_FixedUpdate_Patch
    {
        private static void Postfix(PlayerController __instance)
        {
            SwordCore core = SwordCore.Instance;
            if (core != null) core.FlightPhysics(__instance);
        }
    }
}
