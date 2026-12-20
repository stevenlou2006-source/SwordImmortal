using System;
using System.Reflection;
using UnityEngine;

namespace SwordImmortal
{
    /// <summary>
    /// 玩法与特效共用的固定规则。参与联机表现同步的数值（大招时间线、冲击波半径、时长、掀飞参数等）写死在这里，
    /// 避免各客户端配置不同导致演出/判定对不上；可调项在 Plugin 的配置里。
    /// </summary>
    internal static class SwordRules
    {
        // 普通剑气三段连击
        internal const float NormalInterval = 0.22f;
        internal const float ComboWindow = 1.0f;
        internal const float QiFanAngle = 15f;

        // 一剑开天门：天降巨剑演出（全部为真实秒，由 unscaled 时间驱动）—— 第 5 版延长到 9.0 秒
        internal const float UltimateDuration = 9.0f;
        internal const float UltimateGrowEnd = 3.6f;      // 巨剑生长结束 / 举剑起
        internal const float UltimateCutAt = 4.0f;       // 挥剑划开天幕
        internal const float UltimateGateOpenStart = 4.4f;
        internal const float UltimateGateOpenEnd = 5.55f;
        internal const float UltimateDropAt = 4.75f;    // 天门落剑音效起
        internal const float UltimateFallStart = 4.9f;   // 巨剑开始下落
        internal const float UltimateFollowStart = 5.8f; // 切到落点后侧跟拍（此前一直仰拍天空，确保看到天门全开与巨剑从门中探出）
        internal const float UltimateImpactAt = 7.0f;    // 落地
        internal const float UltimateBackStart = 8.2f;   // 开始滑回第一人称
        internal const float UltimateSlowScale = 0.05f;

        // 落地冲击波
        internal const float UltimateRadius = 18f;
        internal const float FreezeSeconds = 10f;
        // 撞墙碾压：当前血量 ≤ 150 直接碾死，否则按当前血量打掉 70%。
        internal const float CrushKillThreshold = 150f;
        internal const float CrushRatio = 0.7f;
        // 掀飞初速度（米/秒）：怪物 水平 18 / 上抛 11；物理物体 水平 15 / 上抛 9。
        internal const float ThrowHoriz = 18f;
        internal const float ThrowUp = 11f;
        internal const float ObjThrowHoriz = 15f;
        internal const float ObjThrowUp = 9f;

        private static bool _looked;
        private static bool _warned;
        private static MethodInfo _slow;
        private static bool _fallback;
        private static float _fallbackEndAt;
        private static float _defaultFixed = 0.02f;

        /// <summary>
        /// 触发全房 0.05 倍时停 5.5 秒：优先用用户自己的 TimeControlLib.Slow(scale, duration, broadcast)；
        /// 库未启用/缺失时退化为本地直接设置 Time.timeScale（单人/房主有效，客机不同步），并只警告一次。
        /// </summary>
        internal static void TrySlowWorld(float scale, float duration)
        {
            if (!_looked)
            {
                _looked = true;
                try
                {
                    Type type = Type.GetType("cn_xc.TimeControl.TimeControl, TimeControlLib", false);
                    if (type != null)
                    {
                        _slow = type.GetMethod("Slow", BindingFlags.Public | BindingFlags.Static, null,
                            new Type[] { typeof(float), typeof(float), typeof(bool) }, null);
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning("SwordImmortal: 查找 TimeControlLib 失败: " + e.Message); }
            }
            if (_slow != null)
            {
                try { _slow.Invoke(null, new object[] { scale, duration, true }); return; }
                catch (Exception e)
                {
                    if (!_warned) { _warned = true; Plugin.Log.LogWarning("SwordImmortal: TimeControlLib.Slow 调用失败，改用本地时停兜底: " + e.Message); }
                }
            }
            if (!_warned)
            {
                _warned = true;
                Plugin.Log.LogWarning("SwordImmortal: TimeControlLib 未启用/不可用，已使用本地时停兜底（单人/房主有效；联机客机不会同步时停）。");
            }
            if (Time.timeScale > 0.5f) _defaultFixed = Time.fixedDeltaTime > 0.001f ? Time.fixedDeltaTime : 0.02f;
            Time.timeScale = Mathf.Clamp(scale, 0.05f, 1f);
            Time.fixedDeltaTime = _defaultFixed * Time.timeScale;
            _fallback = true;
            _fallbackEndAt = Time.unscaledTime + duration;
        }

        internal static void TickFallbackSlow()
        {
            if (_fallback && Time.unscaledTime >= _fallbackEndAt) RestoreFallbackSlow();
        }

        internal static void RestoreFallbackSlow()
        {
            if (!_fallback) return;
            _fallback = false;
            if (Time.timeScale < 0.5f)
            {
                Time.timeScale = 1f;
                Time.fixedDeltaTime = _defaultFixed;
            }
        }
    }
}
