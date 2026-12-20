using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SimpleCamPathPlugin;

public static partial class CameraPathInputInterceptor
{
    private static readonly BindingFlags RewiredMethodFlags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
    private static Type rewiredPlayerType;

    private static void InitializeRewired()
    {
        rewiredPlayerType = FindRuntimeType("Rewired.Player");
        if (rewiredPlayerType == null)
            return;

        var candidates = rewiredPlayerType.GetMethods(RewiredMethodFlags);
        foreach (var target in candidates)
        {
            if (!IsRewiredInputQuery(target))
                continue;

            string postfixName;
            if (target.ReturnType == typeof(bool))
                postfixName = nameof(PostfixRewiredBoolean);
            else if (target.ReturnType == typeof(float))
                postfixName = nameof(PostfixRewiredSingle);
            else if (target.ReturnType == typeof(double))
                postfixName = nameof(PostfixRewiredDouble);
            else if (target.ReturnType == typeof(Vector2))
                postfixName = nameof(PostfixRewiredVector2);
            else
                continue;

            try
            {
                harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(CameraPathInputInterceptor), postfixName)));
            }
            catch
            {
            }
        }
    }

    private static void ShutdownRewired()
    {
        rewiredPlayerType = null;
    }

    private static bool IsRewiredInputQuery(MethodInfo method)
    {
        var name = method.Name;
        return name.StartsWith("GetButton", StringComparison.Ordinal) ||
               name.StartsWith("GetNegativeButton", StringComparison.Ordinal) ||
               name.StartsWith("GetAxis", StringComparison.Ordinal);
    }

    private static void PostfixRewiredBoolean(ref bool __result)
    {
        if (blockingEnabled)
            __result = false;
    }

    private static void PostfixRewiredSingle(ref float __result)
    {
        if (blockingEnabled)
            __result = 0f;
    }

    private static void PostfixRewiredDouble(ref double __result)
    {
        if (blockingEnabled)
            __result = 0d;
    }

    private static void PostfixRewiredVector2(ref Vector2 __result)
    {
        if (blockingEnabled)
            __result = Vector2.zero;
    }
}
