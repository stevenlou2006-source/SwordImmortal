using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace SwordImmortal
{
    [BepInPlugin(Guid, Name, Version)]
    [BepInProcess("REPO.exe")]
    // MoreUIPanel 用来做「剑仙」面板/蓄力条/定身倒计时（硬依赖：装了本模组就必须有 MoreUIPanel）。
    [BepInDependency("cn_xc.MoreUIPanel", BepInDependency.DependencyFlags.HardDependency)]
    // TimeControlLib 只用来做「一剑开天门」释放瞬间的全房慢动作；没启用/没装时自动跳过，不影响其它功能。
    [BepInDependency("cn_xc.TimeControlLib", BepInDependency.DependencyFlags.SoftDependency)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "cn_xc.SwordImmortal";
        public const string Name = "Sword Immortal";
        public const string Version = "0.1.0";
        internal static Plugin Instance;
        internal static ManualLogSource Log;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<string> FlyKeyName;
        internal static ConfigEntry<string> QiKeyName;
        internal static ConfigEntry<string> ChargeKeyName;
        internal static ConfigEntry<float> CruiseSpeed;
        internal static ConfigEntry<float> BoostSpeed;
        internal static ConfigEntry<float> VerticalSpeed;
        internal static ConfigEntry<float> StrafeSpeed;
        internal static ConfigEntry<float> HoverSink;
        internal static ConfigEntry<int> NormalDamage;
        internal static ConfigEntry<float> NormalBatteryCost;
        internal static ConfigEntry<float> ChargeTime;
        internal static ConfigEntry<float> HeavenCooldown;
        internal static ConfigEntry<float> HeavenBatteryCost;
        internal static ConfigEntry<int> HeavenHitDamage;
        internal static ConfigEntry<bool> UltimateGodView;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            Enabled = Config.Bind("常规", "启用", true, "总开关。关掉后原版剑恢复原样。");
            FlyKeyName = Config.Bind("按键", "御剑按键", "R", "手持原版剑时按这个键踏上飞剑 / 落地。装备进快捷栏不算。");
            QiKeyName = Config.Bind("按键", "普通剑气按键", "E", "手持原版剑时按这个键立刻斩出普通剑气。");
            ChargeKeyName = Config.Bind("按键", "蓄力按键", "Mouse1", "按住蓄力（蓄满 3 秒），松开释放一剑开天门；没蓄满就松开 = 取消。");
            CruiseSpeed = Config.Bind("御剑", "巡航速度", 12f, new ConfigDescription("按住 W 前进的速度（米/秒）。", new AcceptableValueRange<float>(2f, 40f)));
            BoostSpeed = Config.Bind("御剑", "冲刺速度", 26f, new ConfigDescription("W + Shift 冲刺的速度（米/秒）。", new AcceptableValueRange<float>(4f, 80f)));
            VerticalSpeed = Config.Bind("御剑", "升降速度", 8f, new ConfigDescription("空格上升 / Ctrl 下降的速度（米/秒）。", new AcceptableValueRange<float>(1f, 30f)));
            StrafeSpeed = Config.Bind("御剑", "横移速度", 8f, new ConfigDescription("A / D 横移的速度（米/秒）。", new AcceptableValueRange<float>(1f, 30f)));
            HoverSink = Config.Bind("御剑", "悬停缓降速度", 0.6f, new ConfigDescription("没按前进和升降时的缓慢下沉速度（米/秒）。", new AcceptableValueRange<float>(0f, 5f)));
            NormalDamage = Config.Bind("剑气", "普通剑气伤害", 60, new ConfigDescription("普通剑气命中单个敌人的伤害。", new AcceptableValueRange<int>(1, 99999)));
            NormalBatteryCost = Config.Bind("剑气", "普通剑气耗电", 2.5f, new ConfigDescription("普通剑气每次消耗的原版剑电量（0~100）。", new AcceptableValueRange<float>(0f, 100f)));
            ChargeTime = Config.Bind("天门斩", "蓄满时间", 3f, new ConfigDescription("按住蓄力键多久蓄满（秒）。", new AcceptableValueRange<float>(0.5f, 10f)));
            HeavenCooldown = Config.Bind("天门斩", "冷却时间", 30f, new ConfigDescription("一剑开天门释放后的冷却（秒）。", new AcceptableValueRange<float>(0f, 300f)));
            HeavenBatteryCost = Config.Bind("天门斩", "天门斩耗电", 50f, new ConfigDescription("一剑开天门每次消耗的原版剑电量。", new AcceptableValueRange<float>(0f, 100f)));
            HeavenHitDamage = Config.Bind("天门斩", "落点初始伤害", 100, new ConfigDescription("天降巨剑落地冲击波对范围内怪物先造成的一次伤害；被掀飞撞墙后再结算碾压伤害。", new AcceptableValueRange<int>(1, 99999)));

            UltimateGodView = Config.Bind("大招", "启用上帝视角（剖顶俯拍）", true, "开=true：两段高空镜头始终在屋顶之上俯拍（近裁剪切掉屋顶/上层墙体，并用叠层相机完整渲染本模组特效）；关=false：不切屋顶，机位限制在房间内尽可能高处（低矮房间会更低，更像室内高位俯拍）。");

            Harmony harmony = new Harmony(Guid);
            harmony.PatchAll(typeof(Plugin).Assembly);

            GameObject runner = new GameObject("SwordImmortal_Runner");
            DontDestroyOnLoad(runner);
            runner.AddComponent<SwordCore>();
            runner.AddComponent<SwordUi>();
            Log.LogInfo(Name + " " + Version + " loaded.");
        }
    }
}
