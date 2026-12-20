using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SimpleCamPathPlugin;

public static partial class CameraPathInputInterceptor
{
    private const int MaxCachedStates = 1024;
    private static readonly object Sync = new object();
    private static readonly Dictionary<string, bool> LegacyStates = new Dictionary<string, bool>();
    private static readonly Dictionary<string, bool> LegacyMouseButtonStates = new Dictionary<string, bool>();
    private static readonly Dictionary<string, bool> RuntimeButtonStates = new Dictionary<string, bool>();
    private static readonly Dictionary<string, Vector2> RuntimeVectorStates = new Dictionary<string, Vector2>();
    [ThreadStatic] private static bool captureLegacyKeyState;
    [ThreadStatic] private static bool captureLegacyMouseButton;
    private static Harmony harmony;
    private static bool initialized;
    private static bool blockingEnabled;
    private static bool targetPickingCaptureEnabled;
    private static bool mouseDragActive;
    private static bool mousePositionInitialized;
    private static bool mouseInputErrorLogged;
    private static Vector3 previousMousePosition;

    public static bool IsBlockingEnabled => blockingEnabled;
    internal static bool IsMouseDragActive => mouseDragActive;

    public static void Initialize()
    {
        if (initialized)
            return;

        initialized = true;
        try
        {
            harmony = new Harmony(MyPluginInfo.PLUGIN_GUID + ".InputInterceptor");
            PatchLegacyInput("GetKey", typeof(KeyCode), nameof(PostfixGetKeyKeyCode));
            PatchLegacyInput("GetKey", typeof(string), nameof(PostfixGetKeyString));
            PatchLegacyInput("GetKeyDown", typeof(KeyCode), nameof(PostfixGetKeyDownKeyCode));
            PatchLegacyInput("GetKeyDown", typeof(string), nameof(PostfixGetKeyDownString));
            PatchLegacyInput("GetKeyUp", typeof(KeyCode), nameof(PostfixGetKeyUpKeyCode));
            PatchLegacyInput("GetKeyUp", typeof(string), nameof(PostfixGetKeyUpString));
            PatchLegacyInput("GetMouseButton", typeof(int), nameof(PostfixLegacyMouseButton));
            PatchLegacyInput("GetMouseButtonDown", typeof(int), nameof(PostfixLegacyMouseButtonDown));
            PatchLegacyInput("GetMouseButtonUp", typeof(int), nameof(PostfixLegacyMouseButtonUp));
            PatchLegacyInput("GetAxis", typeof(string), nameof(PostfixLegacyMouseAxis));
            PatchLegacyInput("GetAxisRaw", typeof(string), nameof(PostfixLegacyMouseAxis));
            InitializeInputSystem();
            InitializeRewired();
        }
        catch (Exception exception)
        {
            RecordError("Input interceptor initialization failed", exception);
        }
    }

    public static void Shutdown()
    {
        SetTargetPickingCaptureEnabled(false);
        SetBlockingEnabled(false);
        if (harmony != null)
        {
            try
            {
                harmony.UnpatchSelf();
            }
            catch (Exception exception)
            {
                RecordError("Failed to remove input patches", exception);
            }
        }
        ShutdownRewired();

        harmony = null;
        initialized = false;
        lock (Sync)
        {
            LegacyStates.Clear();
            LegacyMouseButtonStates.Clear();
            RuntimeButtonStates.Clear();
            RuntimeVectorStates.Clear();
        }
        ShutdownInputSystem();
    }

    public static void SetBlockingEnabled(bool enabled)
    {
        if (blockingEnabled == enabled)
            return;
        blockingEnabled = enabled;
        if (!enabled)
            SetMouseDragActive(false);
    }

    public static void SetTargetPickingCaptureEnabled(bool enabled)
    {
        if (targetPickingCaptureEnabled == enabled)
            return;

        targetPickingCaptureEnabled = enabled;
        if (enabled)
            SetMouseDragActive(false);
    }

    public static bool UpdateMouseDrag(bool allowCameraControl, out Vector2 delta)
    {
        delta = Vector2.zero;
        var dragging = false;
        var position = Vector3.zero;
        var inputSystemMouseAvailable = TryReadInputSystemMouse(out var inputSystemDragging, out var inputSystemPosition);
        if (inputSystemMouseAvailable)
        {
            dragging = allowCameraControl && inputSystemDragging;
            position = inputSystemPosition;
        }
        else
        {
            try
            {
                dragging = allowCameraControl && GetLegacyMouseButton(1);
                if (dragging)
                    position = Input.mousePosition;
            }
            catch (Exception exception)
            {
                if (!mouseInputErrorLogged)
                {
                    mouseInputErrorLogged = true;
                    RecordError("Mouse drag input query failed", exception);
                }
            }
        }

        SetMouseDragActive(dragging);
        if (!dragging)
        {
            mousePositionInitialized = false;
            return false;
        }

        if (mousePositionInitialized)
            delta = new Vector2(position.x - previousMousePosition.x, position.y - previousMousePosition.y);
        previousMousePosition = position;
        mousePositionInitialized = true;
        return true;
    }

    public static void SetMouseDragActive(bool active)
    {
        mouseDragActive = blockingEnabled && active;
        if (!mouseDragActive)
            mousePositionInitialized = false;
    }

    public static bool GetKey(KeyCode key)
    {
        return GetKeyState("GetKey", key);
    }

    public static bool GetKeyDown(KeyCode key)
    {
        return GetKeyState("GetKeyDown", key);
    }

    public static bool GetKeyUp(KeyCode key)
    {
        return GetKeyState("GetKeyUp", key);
    }

    private static bool GetKeyState(string query, KeyCode key)
    {
        if (TryGetInputSystemKeyState(query, key, out var runtimeState))
            return runtimeState;

        var cacheKey = query + ":" + key;
        var wasCapturing = captureLegacyKeyState;
        captureLegacyKeyState = true;
        try
        {
            bool inputState;
            switch (query)
            {
                case "GetKey": inputState = Input.GetKey(key); break;
                case "GetKeyDown": inputState = Input.GetKeyDown(key); break;
                default: inputState = Input.GetKeyUp(key); break;
            }
            lock (Sync)
                return LegacyStates.TryGetValue(cacheKey, out var state) ? state : inputState;
        }
        catch (Exception exception)
        {
            RecordError("Legacy input query failed for " + cacheKey, exception);
            return false;
        }
        finally
        {
            captureLegacyKeyState = wasCapturing;
        }
    }

    private static void PatchLegacyInput(string methodName, Type argumentType, string postfixName)
    {
        var target = typeof(Input).GetMethod(methodName, BindingFlags.Public | BindingFlags.Static,
            null, new[] { argumentType }, null);
        if (target == null)
            return;

        try
        {
            var postfix = AccessTools.Method(typeof(CameraPathInputInterceptor), postfixName);
            harmony.Patch(target, postfix: new HarmonyMethod(postfix));
        }
        catch (Exception exception)
        {
            RecordError("Failed to patch Input." + methodName, exception);
        }
    }

    private static void PostfixGetKeyKeyCode(KeyCode key, ref bool __result)
    {
        StoreLegacyState("GetKey", key.ToString(), ref __result);
    }

    private static void PostfixGetKeyString(string name, ref bool __result)
    {
        StoreLegacyState("GetKey", name, ref __result);
    }

    private static void PostfixGetKeyDownKeyCode(KeyCode key, ref bool __result)
    {
        StoreLegacyState("GetKeyDown", key.ToString(), ref __result);
    }

    private static void PostfixGetKeyDownString(string name, ref bool __result)
    {
        StoreLegacyState("GetKeyDown", name, ref __result);
    }

    private static void PostfixGetKeyUpKeyCode(KeyCode key, ref bool __result)
    {
        StoreLegacyState("GetKeyUp", key.ToString(), ref __result);
    }

    private static void PostfixGetKeyUpString(string name, ref bool __result)
    {
        StoreLegacyState("GetKeyUp", name, ref __result);
    }

    private static void PostfixLegacyMouseButton(int button, ref bool __result)
    {
        StoreLegacyMouseButton("GetMouseButton", button, ref __result);
    }

    private static void PostfixLegacyMouseButtonDown(int button, ref bool __result)
    {
        StoreLegacyMouseButton("GetMouseButtonDown", button, ref __result);
    }

    private static void PostfixLegacyMouseButtonUp(int button, ref bool __result)
    {
        StoreLegacyMouseButton("GetMouseButtonUp", button, ref __result);
    }

    private static void StoreLegacyMouseButton(string query, int button, ref bool result)
    {
        if (captureLegacyMouseButton)
        {
            StoreBoundedState(LegacyMouseButtonStates, query + ":" + button, result);
            return;
        }
        if (blockingEnabled && button == 1 && result)
            SetMouseDragActive(true);
        if ((blockingEnabled && mouseDragActive) || targetPickingCaptureEnabled)
            result = false;
    }

    private static void PostfixLegacyMouseAxis(string axisName, ref float __result)
    {
        if (blockingEnabled && (mouseDragActive || targetPickingCaptureEnabled) &&
            (string.Equals(axisName, "Mouse X", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(axisName, "Mouse Y", StringComparison.OrdinalIgnoreCase)))
            __result = 0f;
    }

    private static bool GetLegacyMouseButton(int button)
    {
        var wasCapturing = captureLegacyMouseButton;
        captureLegacyMouseButton = true;
        try
        {
            var liveState = Input.GetMouseButton(button);
            lock (Sync)
                return LegacyMouseButtonStates.TryGetValue("GetMouseButton:" + button, out var cachedState)
                    ? cachedState : liveState;
        }
        finally
        {
            captureLegacyMouseButton = wasCapturing;
        }
    }

    private static void StoreLegacyState(string query, string key, ref bool result)
    {
        if (captureLegacyKeyState)
        {
            StoreBoundedState(LegacyStates, query + ":" + key, result);
            return;
        }

        if (blockingEnabled)
            result = false;
    }

    private static void StoreBoundedState<T>(Dictionary<string, T> states, string key, T value)
    {
        lock (Sync)
        {
            if (!states.ContainsKey(key) && states.Count >= MaxCachedStates)
            {
                string oldestKey = null;
                foreach (var existingKey in states.Keys)
                {
                    oldestKey = existingKey;
                    break;
                }
                if (oldestKey != null)
                    states.Remove(oldestKey);
            }
            states[key] = value;
        }
    }

    private static void RecordError(string message, Exception exception)
    {
        if (Plugin.Logger != null)
            Plugin.Logger.LogError(message + ": " + exception);
    }
}
