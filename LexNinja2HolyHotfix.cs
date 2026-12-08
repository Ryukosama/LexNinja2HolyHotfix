// LexNinja2HolyHotfix — 修复 LexNinja2 在非战斗状态下抛出 NullReferenceException 导致的黑屏。
//
// 问题背景（详见 README.md）：
//   LexNinja2 的 HolySingleton.AfterDamageGiven 第一行是无条件的
//       CurrentCombatState.Players[0]
//   而 RunModel.CombatState 只在进入战斗后才有值（"Only set when we are in combat"），
//   在"非战斗但已生成内部战斗状态"的场景（例如建筑师这类 EventLayoutType.Combat 的事件房），
//   该字段为 null，于是空引用。
//
//   这个异常会打断 RunManager.EnterNextAct() 的换幕协程：
//   FadeOut() 已经执行、FadeIn() 永远等不到 → 画面永久停在黑幕上。
//
// 本补丁用 Harmony Finalizer 兜住该方法抛出的 NullReferenceException，
// 让它返回 Task.CompletedTask，从而不改变任何正常逻辑（在该场景下原实现本来也会直接
// return Task.CompletedTask），只是不再让异常冒泡到换幕流程。

using System;
using System.Reflection;
using System.Threading.Tasks;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace LexNinja2HolyHotfix
{
    [ModInitializer(nameof(Initialize))]
    public static class HotfixEntry
    {
        private const string ModId = "LexNinja2HolyHotfix";
        private const string TargetTypeName = "LexNinja2.LexNinja2Code.Singleton.HolySingleton";
        private const string TargetMethodName = "AfterDamageGiven";

        // 单个 Harmony 实例，id 固定，便于在 Harmony 调试输出里辨认。
        private static readonly Harmony HarmonyInstance = new Harmony("dsh.sts2." + ModId);

        private static MethodBase _patchedTarget;
        private static bool _assemblyLoadHooked;
        private static int _suppressedLogged;

        /// <summary>mod 加载时由 ModManager 调用。</summary>
        public static void Initialize()
        {
            try
            {
                if (TryPatch())
                {
                    return;
                }

                // 本地 mods 目录比 Steam 创意工坊先扫描，通常此时 LexNinja2 还没加载，
                // 等它的程序集加载进来再补。
                HookAssemblyLoad();
            }
            catch (Exception ex)
            {
                Log.Error("[" + ModId + "] 初始化失败: " + ex);
            }
        }

        private static void HookAssemblyLoad()
        {
            if (_assemblyLoadHooked)
            {
                return;
            }

            _assemblyLoadHooked = true;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            Log.Info("[" + ModId + "] 等待 LexNinja2 程序集加载后再打补丁。");
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            try
            {
                Assembly assembly = args?.LoadedAssembly;
                if (assembly == null)
                {
                    return;
                }

                string name = assembly.GetName().Name;
                if (!string.Equals(name, "LexNinja2", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (TryPatch())
                {
                    AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                }
            }
            catch (Exception ex)
            {
                Log.Error("[" + ModId + "] AssemblyLoad 回调异常: " + ex);
            }
        }

        /// <summary>找到 HolySingleton.AfterDamageGiven 并挂上 finalizer。找到并处理过则返回 true。</summary>
        private static bool TryPatch()
        {
            if (_patchedTarget != null)
            {
                return true;
            }

            Type type = AccessTools.TypeByName(TargetTypeName);
            if (type == null)
            {
                return false;
            }

            MethodInfo target = FindTarget(type);
            if (target == null)
            {
                // 类型在但方法签名变了：报错并停止等待，避免反复尝试。
                Log.Error(
                    "[" + ModId + "] 找到类型 " + TargetTypeName + "，但找不到方法 " + TargetMethodName +
                    "，补丁未生效（LexNinja2 可能已自行修复或改版）。");
                return true;
            }

            HarmonyMethod finalizer = new HarmonyMethod(
                typeof(HotfixEntry).GetMethod(nameof(AfterDamageGivenFinalizer), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic));

            HarmonyInstance.Patch(target, finalizer: finalizer);
            _patchedTarget = target;

            Log.Info("[" + ModId + "] 已为 " + TargetTypeName + "." + TargetMethodName + " 挂上异常兜底补丁。");
            return true;
        }

        private static MethodInfo FindTarget(Type type)
        {
            MethodInfo direct = AccessTools.Method(type, TargetMethodName);
            if (direct != null)
            {
                return direct;
            }

            // 万一以后出现重载，按参数个数挑：AfterDamageGiven(choiceContext, dealer, result, props, target, cardSource)
            foreach (MethodInfo method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                if (method.Name == TargetMethodName && method.GetParameters().Length == 6)
                {
                    return method;
                }
            }

            return null;
        }

        /// <summary>
        /// 兜底：只吞掉该方法的 NullReferenceException，其余异常原样抛出。
        /// 正常情况下（战斗中、有神圣牌来源）该方法不会抛异常，finalizer 只是原样返回 null。
        /// </summary>
        public static Exception AfterDamageGivenFinalizer(Exception __exception, ref Task __result)
        {
            if (!(__exception is NullReferenceException))
            {
                return __exception;
            }

            __result = Task.CompletedTask;

            if (_suppressedLogged < 5)
            {
                _suppressedLogged++;
                Log.Warn(
                    "[" + ModId + "] 已拦截 LexNinja2 HolySingleton.AfterDamageGiven 的空引用" +
                    "（非战斗状态下的伤害钩子，通常是 Terminal 词条/战斗型事件房触发）。换幕流程继续。");
            }

            return null; // 抑制异常
        }
    }
}
