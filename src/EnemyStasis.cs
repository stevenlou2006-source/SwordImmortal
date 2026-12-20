using System;
using System.Collections.Generic;
using MoreUIPanel;
using UnityEngine;

namespace SwordImmortal
{
    /// <summary>
    /// 怪物定身（一剑开天门刮到的怪物）：
    /// - 用游戏自带的 StateStunned 状态让 AI 停机：每帧把 stunTimer 顶到剩余时间（按真实时间，不受慢动作拉长）。
    /// - 冻结所有 Animator（speed=0）→ 动作定格；护甲/头部摆动等也会因眩晕状态停止。
    /// - 房主端把刚体速度归零；剑墙推它时由 SwordWall 每帧喂速度；撞墙后 HoldInPlace 改成运动学刚体钉住。
    /// - 头顶用 MoreUIPanel 的 HudWorldAPI 显示「定身 9.8s」倒计时；同时把定身事件广播给其它客户端做同款视觉。
    /// </summary>
    internal sealed class EnemyStasis : MonoBehaviour
    {
        internal static readonly List<EnemyStasis> Active = new List<EnemyStasis>();
        private Enemy _enemy;
        private float _endAt;
        private float _duration;
        private bool _authority;
        private bool _ended = true;
        private Animator[] _anims;
        private float[] _speeds;
        private Rigidbody _rb;
        private bool _held;
        private RigidbodyConstraints _savedConstraints;
        private string _textKey;
        private IWorldText _text;
        private float _nextUi;
        private bool _reported;

        internal Enemy Enemy { get { return _enemy; } }
        internal float Remaining { get { return Mathf.Max(0f, _endAt - Time.unscaledTime); } }

        internal static EnemyStasis Freeze(Enemy enemy, float seconds)
        {
            if (enemy == null) return null;
            EnemyStasis st = enemy.GetComponent<EnemyStasis>();
            if (st == null) st = enemy.gameObject.AddComponent<EnemyStasis>();
            st.Begin(enemy, seconds, SemiFunc.IsMasterClientOrSingleplayer());
            return st;
        }

        /// <summary>客机收到房主的定身事件后调用：只做视觉/本地状态，不碰物理也不广播。</summary>
        internal static void FreezeRemote(Enemy enemy, float seconds)
        {
            if (enemy == null) return;
            EnemyStasis st = enemy.GetComponent<EnemyStasis>();
            if (st == null) st = enemy.gameObject.AddComponent<EnemyStasis>();
            st.Begin(enemy, seconds, false);
        }

        private void Begin(Enemy enemy, float seconds, bool authority)
        {
            if (_enemy == null || _enemy != enemy)
            {
                _enemy = enemy;
                _anims = _enemy.GetComponentsInChildren<Animator>(true);
                _speeds = new float[_anims.Length];
                for (int i = 0; i < _anims.Length; i++) _speeds[i] = _anims[i] != null ? _anims[i].speed : 1f;
            }
            _endAt = Time.unscaledTime + seconds;
            _duration = seconds;
            _authority = authority;
            _ended = false;
            KeepStunned();
            _enemy.DisableChase(Mathf.Max(seconds, 0.1f));
            FreezeAnimators();
            _held = false;
            _rb = _authority && _enemy.HasRigidbody && _enemy.Rigidbody != null ? _enemy.Rigidbody.rb : null;
            if (_rb != null) _savedConstraints = _rb.constraints;
            if (!Active.Contains(this)) Active.Add(this);
            try { SwordVfx.SpawnStasisFx(_enemy.transform, seconds); } catch (Exception e) { Report(e); }
            try { SwordAudio.PlayFreeze(); } catch (Exception e) { Report(e); }
            SpawnText();
            if (_authority && _enemy.PhotonView != null)
            {
                SwordCore.RaiseEventPublic(SwordCore.EventFreeze, new object[] { _enemy.PhotonView.ViewID, seconds });
            }
        }

        private void KeepStunned()
        {
            if (_enemy == null || !_enemy.HasStateStunned || _enemy.StateStunned == null) return;
            float remain = Mathf.Max(0.02f, _endAt - Time.unscaledTime);
            if (_enemy.StateStunned.stunTimer < remain) _enemy.StateStunned.stunTimer = remain;
        }

        private void FreezeAnimators()
        {
            if (_anims == null) return;
            for (int i = 0; i < _anims.Length; i++)
            {
                if (_anims[i] != null && _anims[i].speed != 0f) _anims[i].speed = 0f;
            }
        }

        private void RestoreAnimators()
        {
            if (_anims == null) return;
            for (int i = 0; i < _anims.Length; i++)
            {
                if (_anims[i] != null) _anims[i].speed = _speeds[i];
            }
        }

        /// <summary>撞墙后由剑墙调用：停下并把怪物钉在原地，保持定身到 10 秒结束。</summary>
        internal void HoldInPlace()
        {
            if (!_authority || _enemy == null || !_enemy.HasRigidbody || _enemy.Rigidbody == null) return;
            Rigidbody rb = _enemy.Rigidbody.rb;
            if (rb == null) return;
            rb.velocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.constraints = RigidbodyConstraints.FreezeAll;
            _held = true;
        }

        private void Update()
        {
            if (_ended) return;
            if (_enemy == null || _enemy.Health == null || _enemy.Health.dead || Time.unscaledTime >= _endAt) { End(); return; }
            KeepStunned();
            float remain = Remaining;
            if (remain > 0f) _enemy.DisableChase(Mathf.Max(remain, 0.05f));
            FreezeAnimators();
            if (_text != null && Time.unscaledTime >= _nextUi)
            {
                _nextUi = Time.unscaledTime + 0.1f;
                try { _text.Text = "定身 " + remain.ToString("0.0") + "s"; } catch { }
            }
        }

        internal void End()
        {
            if (_ended) return;
            _ended = true;
            RestoreAnimators();
            if (_held && _rb != null) { _rb.constraints = _savedConstraints; _held = false; }
            DespawnText();
            Active.Remove(this);
            Destroy(this);
        }

        private void OnDestroy()
        {
            if (!_ended)
            {
                _ended = true;
                RestoreAnimators();
                if (_held && _rb != null) { _rb.constraints = _savedConstraints; _held = false; }
                DespawnText();
            }
            Active.Remove(this);
        }

        private void SpawnText()
        {
            try
            {
                if (!HudWorldAPI.IsReady || _enemy == null) return;
                _textKey = "SwordImmortal.freeze." + _enemy.GetInstanceID();
                _text = HudWorldAPI.SpawnText(_textKey, "定身 " + _duration.ToString("0.0") + "s", _enemy.transform, new WorldTextOptions
                {
                    FontSize = 26,
                    Color = new Color(1f, 0.88f, 0.5f, 1f),
                    Outline = true,
                    Billboard = true,
                    Offset = new Vector3(0f, 2.0f, 0f),
                    Lifetime = 0f
                });
            }
            catch (Exception e) { Report(e); }
        }

        private void DespawnText()
        {
            try { if (_text != null) _text.Dispose(); } catch { }
            _text = null;
        }

        private void Report(Exception e)
        {
            if (_reported) return;
            _reported = true;
            Debug.LogException(e);
        }

        internal static void ClearAll()
        {
            EnemyStasis[] copy = Active.ToArray();
            Active.Clear();
            for (int i = 0; i < copy.Length; i++) if (copy[i] != null) copy[i].End();
        }
    }
}
