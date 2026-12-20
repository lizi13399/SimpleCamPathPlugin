using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace SimpleCamPathPlugin;

public static partial class CameraPathInputInterceptor
{
    private static readonly Dictionary<string, object> KeyboardControls = new Dictionary<string, object>();
    private static Type buttonControlType;
    private static Type inputActionType;
    private static Type keyboardType;
    private static Type gamepadType;
    private static Type mouseType;
    private static Type axisControlType;
    private static Type vector2ControlType;
    private static PropertyInfo currentKeyboardProperty;
    private static PropertyInfo buttonPressedProperty;
    private static PropertyInfo buttonDownProperty;
    private static PropertyInfo buttonUpProperty;
    private static PropertyInfo keyboardKeysProperty;
    private static object cachedKeyboardInstance;
    private static bool inputSystemAvailable;
    [ThreadStatic] private static bool captureRuntimeButton;
    [ThreadStatic] private static bool captureRuntimeVector;

    private static void InitializeInputSystem()
    {
        try
        {
            buttonControlType = FindRuntimeType("UnityEngine.InputSystem.Controls.ButtonControl");
            inputActionType = FindRuntimeType("UnityEngine.InputSystem.InputAction");
            keyboardType = FindRuntimeType("UnityEngine.InputSystem.Keyboard");
            gamepadType = FindRuntimeType("UnityEngine.InputSystem.Gamepad");
            mouseType = FindRuntimeType("UnityEngine.InputSystem.Mouse");
            axisControlType = FindRuntimeType("UnityEngine.InputSystem.Controls.AxisControl");
            vector2ControlType = FindRuntimeType("UnityEngine.InputSystem.Controls.Vector2Control");

            if (buttonControlType == null)
                return;

            inputSystemAvailable = true;
            buttonPressedProperty = buttonControlType.GetProperty("isPressed");
            buttonDownProperty = buttonControlType.GetProperty("wasPressedThisFrame");
            buttonUpProperty = buttonControlType.GetProperty("wasReleasedThisFrame");
            PatchBooleanProperty(buttonPressedProperty, "InputSystem.ButtonControl.isPressed", nameof(PostfixRuntimeButtonPressed));
            PatchBooleanProperty(buttonDownProperty, "InputSystem.ButtonControl.wasPressedThisFrame", nameof(PostfixRuntimeButtonDown));
            PatchBooleanProperty(buttonUpProperty, "InputSystem.ButtonControl.wasReleasedThisFrame", nameof(PostfixRuntimeButtonUp));

            if (inputActionType != null)
            {
                PatchBooleanMethod(inputActionType, "IsPressed");
                PatchBooleanMethod(inputActionType, "IsInProgress");
                PatchBooleanMethod(inputActionType, "WasPressedThisFrame");
                PatchBooleanMethod(inputActionType, "WasPerformedThisFrame");
            }
            if (keyboardType != null)
            {
                currentKeyboardProperty = keyboardType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
                keyboardKeysProperty = keyboardType.GetProperty("allKeys", BindingFlags.Public | BindingFlags.Instance);
            }

            PatchReadValue(axisControlType, typeof(float), nameof(PostfixAxisReadValue), "InputSystem.AxisControl.ReadValue");
            PatchReadValue(vector2ControlType, typeof(Vector2), nameof(PostfixVector2ReadValue), "InputSystem.Vector2Control.ReadValue");
        }
        catch (Exception exception)
        {
            RecordError("Input System initialization failed", exception);
        }
    }

    private static void ShutdownInputSystem()
    {
        KeyboardControls.Clear();
        inputSystemAvailable = false;
        buttonControlType = null;
        inputActionType = null;
        keyboardType = null;
        gamepadType = null;
        mouseType = null;
        cachedKeyboardInstance = null;
        axisControlType = null;
        vector2ControlType = null;
        currentKeyboardProperty = null;
        keyboardKeysProperty = null;
        buttonPressedProperty = null;
        buttonDownProperty = null;
        buttonUpProperty = null;
    }

    private static bool TryGetInputSystemKeyState(string query, KeyCode key, out bool state)
    {
        state = false;
        if (!inputSystemAvailable || key == KeyCode.None || keyboardType == null || currentKeyboardProperty == null)
            return false;

        var path = KeyCodeToPath(key);
        if (path == null)
            return false;

        try
        {
            var keyboard = currentKeyboardProperty.GetValue(null, null);
            if (keyboard == null)
                return false;

            RefreshKeyboardControls(keyboard);
            if (!KeyboardControls.TryGetValue(path, out var control))
                return false;

            var propertyName = query == "GetKey" ? "isPressed"
                : query == "GetKeyDown" ? "wasPressedThisFrame" : "wasReleasedThisFrame";
            var property = control.GetType().GetProperty(propertyName) ?? buttonControlType.GetProperty(propertyName);
            if (property == null)
                return false;

            var wasCapturing = captureRuntimeButton;
            bool liveState;
            captureRuntimeButton = true;
            try
            {
                liveState = (bool)property.GetValue(control, null);
            }
            finally
            {
                captureRuntimeButton = wasCapturing;
            }
            var cacheKey = propertyName + ":" + path;
            lock (Sync)
            {
                if (RuntimeButtonStates.TryGetValue(cacheKey, out state))
                    return true;
            }
            state = liveState;
            return true;
        }
        catch (Exception exception)
        {
            RecordError("Input System keyboard query failed for " + path, exception);
            return false;
        }
    }

    private static bool TryReadInputSystemMouse(out bool rightButtonPressed, out Vector3 position)
    {
        rightButtonPressed = false;
        position = Vector3.zero;
        if (mouseType == null)
            return false;

        try
        {
            var currentProperty = mouseType.GetProperty("current", BindingFlags.Public | BindingFlags.Static);
            var mouse = currentProperty?.GetValue(null, null);
            if (mouse == null)
                return false;

            var rightButton = mouseType.GetProperty("rightButton")?.GetValue(mouse, null);
            var pressedProperty = rightButton?.GetType().GetProperty("isPressed") ?? buttonPressedProperty;
            if (rightButton == null || pressedProperty == null)
                return false;

            var wasCapturingButton = captureRuntimeButton;
            bool livePressed;
            captureRuntimeButton = true;
            try
            {
                livePressed = (bool)pressedProperty.GetValue(rightButton, null);
            }
            finally
            {
                captureRuntimeButton = wasCapturingButton;
            }
            var buttonPath = GetControlPath(rightButton);
            lock (Sync)
            {
                rightButtonPressed = RuntimeButtonStates.TryGetValue("isPressed:" + buttonPath, out var cachedPressed)
                    ? cachedPressed : livePressed;
            }

            var positionControl = mouseType.GetProperty("position")?.GetValue(mouse, null);
            var readValue = positionControl?.GetType().GetMethod("ReadValue", Type.EmptyTypes);
            if (positionControl == null || readValue == null)
                return true;

            var wasCapturingVector = captureRuntimeVector;
            Vector2 livePosition;
            captureRuntimeVector = true;
            try
            {
                livePosition = (Vector2)readValue.Invoke(positionControl, null);
            }
            finally
            {
                captureRuntimeVector = wasCapturingVector;
            }
            var positionPath = GetControlPath(positionControl);
            lock (Sync)
            {
                if (RuntimeVectorStates.TryGetValue(positionPath, out var cachedPosition))
                    livePosition = cachedPosition;
            }
            position = new Vector3(livePosition.x, livePosition.y, 0f);
            return true;
        }
        catch (Exception exception)
        {
            if (!mouseInputErrorLogged)
            {
                mouseInputErrorLogged = true;
                RecordError("Input System mouse query failed", exception);
            }
            return false;
        }
    }

    private static void RefreshKeyboardControls(object keyboard)
    {
        if (ReferenceEquals(keyboard, cachedKeyboardInstance))
            return;

        if (keyboardKeysProperty == null)
            return;
        var controls = keyboardKeysProperty.GetValue(keyboard, null) as IEnumerable;
        if (controls == null)
            return;

        KeyboardControls.Clear();
        foreach (var control in controls)
        {
            if (control == null)
                continue;
            var path = GetControlPath(control);
            if (path.StartsWith("/keyboard/", StringComparison.Ordinal))
                KeyboardControls[path] = control;
        }
        cachedKeyboardInstance = keyboard;
    }

    private static string KeyCodeToPath(KeyCode key)
    {
        var keyName = key.ToString().ToLowerInvariant();
        switch (keyName)
        {
            case "leftcontrol": keyName = "leftctrl"; break;
            case "rightcontrol": keyName = "rightctrl"; break;
            case "keypad0": keyName = "numpad0"; break;
            case "keypad1": keyName = "numpad1"; break;
            case "keypad2": keyName = "numpad2"; break;
            case "keypad3": keyName = "numpad3"; break;
            case "keypad4": keyName = "numpad4"; break;
            case "keypad5": keyName = "numpad5"; break;
            case "keypad6": keyName = "numpad6"; break;
            case "keypad7": keyName = "numpad7"; break;
            case "keypad8": keyName = "numpad8"; break;
            case "keypad9": keyName = "numpad9"; break;
            case "keypadenter": keyName = "numpadenter"; break;
            case "keypaddivide": keyName = "numpaddivide"; break;
            case "keypadmultiply": keyName = "numpadmultiply"; break;
            case "keypadminus": keyName = "numpadminus"; break;
            case "keypadplus": keyName = "numpadplus"; break;
            case "keypadperiod": keyName = "numpadperiod"; break;
            case "keypadequals": keyName = "numpadequals"; break;
            case "alpha0": keyName = "0"; break;
            case "alpha1": keyName = "1"; break;
            case "alpha2": keyName = "2"; break;
            case "alpha3": keyName = "3"; break;
            case "alpha4": keyName = "4"; break;
            case "alpha5": keyName = "5"; break;
            case "alpha6": keyName = "6"; break;
            case "alpha7": keyName = "7"; break;
            case "alpha8": keyName = "8"; break;
            case "alpha9": keyName = "9"; break;
        }
        return "/keyboard/" + keyName;
    }

    private static Type FindRuntimeType(string fullName)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            var type = assembly.GetType(fullName, false);
            if (type != null)
                return type;
        }
        return null;
    }

    private static void PatchBooleanProperty(PropertyInfo property, string patchName, string postfixName)
    {
        if (property == null || property.GetGetMethod() == null)
            return;
        PatchRuntimeMethod(property.GetGetMethod(), postfixName, patchName);
    }

    private static void PatchBooleanMethod(Type targetType, string methodName)
    {
        var target = FindParameterlessBooleanMethod(targetType, methodName);
        var patchName = "InputSystem.InputAction." + methodName;
        if (target == null)
            return;
        PatchRuntimeMethod(target, nameof(PostfixRuntimeAction), patchName);
    }

    private static MethodInfo FindParameterlessBooleanMethod(Type targetType, string methodName)
    {
        foreach (var method in targetType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
        {
            if (method.Name == methodName && method.ReturnType == typeof(bool) && method.GetParameters().Length == 0)
                return method;
        }
        return null;
    }

    private static void PatchReadValue(Type controlType, Type returnType, string postfixName, string patchName)
    {
        if (controlType == null)
            return;

        var target = controlType.GetMethod("ReadValue", BindingFlags.Public | BindingFlags.Instance,
            null, Type.EmptyTypes, null);
        if (target == null || target.ReturnType != returnType)
            return;
        PatchRuntimeMethod(target, postfixName, patchName);
    }

    private static void PatchRuntimeMethod(MethodInfo target, string postfixName, string patchName)
    {
        try
        {
            harmony.Patch(target, postfix: new HarmonyMethod(AccessTools.Method(typeof(CameraPathInputInterceptor), postfixName)));
        }
        catch (Exception exception)
        {
            RecordError("Failed to patch " + patchName, exception);
        }
    }

    private static void PostfixRuntimeButtonPressed(object __instance, ref bool __result)
    {
        StoreRuntimeButton("isPressed", __instance, ref __result);
    }

    private static void PostfixRuntimeButtonDown(object __instance, ref bool __result)
    {
        StoreRuntimeButton("wasPressedThisFrame", __instance, ref __result);
    }

    private static void PostfixRuntimeButtonUp(object __instance, ref bool __result)
    {
        StoreRuntimeButton("wasReleasedThisFrame", __instance, ref __result);
    }

    private static void PostfixRuntimeAction(object __instance, ref bool __result)
    {
        if (!blockingEnabled)
            return;
        try
        {
            var activeControl = __instance?.GetType().GetProperty("activeControl")?.GetValue(__instance, null);
            if (activeControl != null && IsBlockableControl(activeControl))
                __result = false;
        }
        catch (Exception exception)
        {
            RecordError("Input System action postfix failed", exception);
        }
    }

    private static void StoreRuntimeButton(string query, object instance, ref bool result)
    {
        if (instance == null)
            return;

        if (captureRuntimeButton)
        {
            StoreBoundedState(RuntimeButtonStates, query + ":" + GetControlPath(instance), result);
            return;
        }

        if (!blockingEnabled)
            return;
        if (result && IsRightMouseButtonControl(instance))
            SetMouseDragActive(true);
        if (!IsBlockableControl(instance))
            return;

        result = false;
    }

    private static void PostfixAxisReadValue(object __instance, ref float __result)
    {
        if (!blockingEnabled || __instance == null || !IsBlockableControl(__instance))
            return;
        __result = 0f;
    }

    private static void PostfixVector2ReadValue(object __instance, ref Vector2 __result)
    {
        if (__instance == null)
            return;
        if (captureRuntimeVector)
        {
            StoreBoundedState(RuntimeVectorStates, GetControlPath(__instance), __result);
            return;
        }
        if (blockingEnabled && IsBlockableControl(__instance))
            __result = Vector2.zero;
    }

    private static bool IsBlockableControl(object control)
    {
        try
        {
            var device = control.GetType().GetProperty("device", BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(control, null);
                 return device != null &&
                     ((keyboardType != null && keyboardType.IsInstanceOfType(device)) ||
                      (gamepadType != null && gamepadType.IsInstanceOfType(device)) ||
                      ((mouseDragActive || targetPickingCaptureEnabled) &&
                       mouseType != null && mouseType.IsInstanceOfType(device)));
        }
        catch (Exception exception)
        {
            RecordError("Input System device detection failed", exception);
            return false;
        }
    }

    private static bool IsRightMouseButtonControl(object control)
    {
        try
        {
            if (mouseType == null)
                return false;
            var device = control.GetType().GetProperty("device", BindingFlags.Public | BindingFlags.Instance)
                ?.GetValue(control, null);
            return device != null && mouseType.IsInstanceOfType(device) &&
                   GetControlPath(control).EndsWith("/rightbutton", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static string GetControlPath(object instance)
    {
        try
        {
            var type = instance.GetType();
            var pathProperty = type.GetProperty("path", BindingFlags.Public | BindingFlags.Instance);
            var path = pathProperty?.GetValue(instance, null) as string;
            if (!string.IsNullOrEmpty(path))
                return path.ToLowerInvariant();
            var nameProperty = type.GetProperty("name", BindingFlags.Public | BindingFlags.Instance);
            var name = nameProperty?.GetValue(instance, null) as string;
            return string.IsNullOrEmpty(name) ? type.FullName : name.ToLowerInvariant();
        }
        catch
        {
            return instance.GetType().FullName;
        }
    }
}
