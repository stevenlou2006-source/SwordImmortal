using System;
using MoreUIPanel;
using UnityEngine;

namespace SwordImmortal
{
    /// <summary>
    /// 用用户自己的 MoreUIPanel 做「剑仙」HUD：
    /// - 独立可拖动面板（默认右下角，F2 可拖，位置由 MoreUIPanel 持久化），只在手持原版剑时显示；
    /// - 状态行 / 剑电量 / 一剑开天门冷却与就绪 / 蓄力胶囊进度条（蓄满变金显示「一剑开天门」）；
    /// - 快捷键提示写进面板，不再贴屏幕底部压原版 UI。
    /// 被定身怪物的头顶倒计时由 EnemyStasis 用 HudWorldAPI 负责。
    /// </summary>
    internal sealed class SwordUi : MonoBehaviour
    {
        private const string PanelId = "SwordImmortal.Hud";
        private IHudPanel _panel;
        private IProgressBarWidget _chargeBar;
        private float _retryAt;
        private Color _lastFill;
        private bool _reported;

        private void Update()
        {
            if (!HudAPI.IsReady) return;
            if (_panel == null)
            {
                if (Time.unscaledTime < _retryAt) return;
                _retryAt = Time.unscaledTime + 0.5f;
                Build();
                if (_panel == null) return;
            }
            SwordCore core = SwordCore.Instance;
            bool show = core != null && Plugin.Enabled.Value && core.HasSword;
            if (_panel.Visible != show) _panel.Visible = show;
            if (!show) return;
            bool charging = core.Charging;
            if (_chargeBar != null)
            {
                if (_chargeBar.Visible != charging) _chargeBar.Visible = charging;
                if (charging)
                {
                    bool full = core.Charge01 >= 0.999f;
                    Color c = full ? new Color(1f, 0.93f, 0.55f, 1f) : new Color(1f, 0.72f, 0.28f, 1f);
                    if (c != _lastFill)
                    {
                        _lastFill = c;
                        try { _chargeBar.SetFillColor(c); } catch { }
                    }
                }
            }
        }

        private void Build()
        {
            try
            {
                _panel = HudAPI.GetOrCreatePanel(PanelId, new PanelOptions
                {
                    Title = "剑仙",
                    DefaultAnchor = HudAnchor.BottomRight,
                    MinWidth = 300f,
                    MaxWidth = 420f,
                    AccentColor = new Color(1f, 0.82f, 0.38f, 1f)
                });
                if (_panel == null) return;
                _panel.AddKeyValue("state", "状态", () =>
                {
                    SwordCore c = SwordCore.Instance;
                    if (c == null) return "";
                    if (!string.IsNullOrEmpty(c.Notice)) return c.Notice;
                    return c.StatusText;
                }, order: 0);
                _panel.AddKeyValue("battery", "剑电量", () =>
                {
                    SwordCore c = SwordCore.Instance;
                    if (c == null || c.BatteryLife < 0f) return "--";
                    return Mathf.RoundToInt(c.BatteryLife) + "%";
                }, order: 1);
                _panel.AddKeyValue("heaven", "一剑开天门", () =>
                {
                    SwordCore c = SwordCore.Instance;
                    if (c == null) return "";
                    if (c.CooldownRemaining > 0.02f) return "冷却 " + Mathf.CeilToInt(c.CooldownRemaining) + "s";
                    float cost = Plugin.HeavenBatteryCost.Value;
                    if (c.BatteryLife >= 0f && c.BatteryLife < cost) return "电量不足(需" + Mathf.RoundToInt(cost) + ")";
                    return "就绪";
                }, order: 2);
                _chargeBar = _panel.AddProgressBar("charge", "蓄力", () =>
                {
                    SwordCore c = SwordCore.Instance;
                    return c != null ? c.Charge01 : 0f;
                }, new Color(1f, 0.72f, 0.28f, 1f), () =>
                {
                    SwordCore c = SwordCore.Instance;
                    if (c == null || !c.Charging) return "";
                    float p = c.Charge01;
                    return p >= 0.999f ? "一剑开天门" : "蓄力 " + Mathf.FloorToInt(p * 100f) + "%";
                }, order: 3);
                if (_chargeBar != null) _chargeBar.Visible = false;
                _panel.AddText("hint1", () => "R 御剑 · W 前进 · Shift 冲刺 · 空格/Ctrl 升降 · A/D 横移", fontSize: 12, order: 4);
                _panel.AddText("hint2", () => "E 普通剑气 · 右键蓄力 3 秒，松开：一剑开天门", fontSize: 12, order: 5);
                _panel.Visible = false;
            }
            catch (Exception e)
            {
                _panel = null;
                if (!_reported) { _reported = true; Debug.LogException(e); }
            }
        }
    }
}
