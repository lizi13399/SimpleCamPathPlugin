using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleCamPathPlugin;

public sealed class CameraPathWindow : MonoBehaviour
{
    public static bool IsVisible { get; private set; }
    public static bool IsTextFieldFocused { get; private set; }
    public static bool IsWindowFocused { get; private set; }
    public static bool HasInputFocus => IsWindowFocused || IsTextFieldFocused;

    private static int textFieldControlIndex;
    private CameraPathController controller;
    private Rect windowRect = new Rect(30f, 40f, 650f, 880f);
    private Vector2 contentScroll;
    private Vector2 keyframeScroll;
    private Vector2 pathScroll;
    private string fileName = "CameraPath.json";
    private string status = "";
    private List<Camera> cameras = new List<Camera>();
    private GUISkin tabSkin;
    private GUIStyle activeTabStyle;
    private GUIStyle inactiveTabStyle;
    private GUIStyle closeTabStyle;

    private void Awake() => controller = GetComponent<CameraPathController>();

    private void Update()
    {
        if (!IsVisible || controller.IsPlaying)
        {
            IsTextFieldFocused = false;
            if (!IsVisible)
                IsWindowFocused = false;
            if (controller.IsPickingTarget)
            {
                controller.StopTargetPicking();
                status = "Target picking cancelled.";
            }
        }

        if (CameraPathInputInterceptor.GetKeyDown(KeyCode.F7))
        {
            if (controller.IsPlaying)
            {
                controller.StopPlayback();
                IsVisible = true;
                IsWindowFocused = true;
            }
            else
            {
                IsVisible = !IsVisible;
                IsWindowFocused = IsVisible;
            }
        }
        if (controller.IsPlaying && CameraPathInputInterceptor.GetKeyDown(KeyCode.Escape))
        {
            controller.StopPlayback();
            IsVisible = true;
            IsWindowFocused = true;
        }

        if (!IsVisible && controller.IsPickingTarget)
        {
            controller.StopTargetPicking();
            status = "Target picking cancelled.";
        }

        if (controller.IsPickingTarget)
        {
            var mousePosition = Input.mousePosition;
            controller.UpdateTargetHover(mousePosition, false);
        }
    }

    private void OnGUI()
    {
        if (!IsVisible || controller.IsPlaying)
            return;
        windowRect.width = Mathf.Min(windowRect.width, Screen.width - 20f);
        windowRect.height = Mathf.Min(windowRect.height, Screen.height - 20f);
        windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - windowRect.width));
        windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - windowRect.height));
        var currentEvent = Event.current;
        if (controller.IsPickingTarget && currentEvent.type == EventType.KeyDown &&
            currentEvent.keyCode == KeyCode.Escape)
        {
            controller.StopTargetPicking();
            status = "Target picking cancelled.";
            currentEvent.Use();
        }
        else if (controller.IsPickingTarget && currentEvent.type == EventType.MouseDown &&
                 currentEvent.button == 0)
        {
            var screenPosition = new Vector3(currentEvent.mousePosition.x,
                Screen.height - currentEvent.mousePosition.y, 0f);
            controller.UpdateTargetHover(screenPosition, false);
            if (controller.SelectHoveredTarget())
                status = "Target selected: " + controller.SelectedTargetPath;
            else
                status = "No selectable Collider under the cursor. Keep picking or cancel.";
            IsWindowFocused = false;
            IsTextFieldFocused = false;
            currentEvent.Use();
        }

        DrawTargetHighlight();
        if (controller.IsPickingTarget)
        {
            IsWindowFocused = false;
            IsTextFieldFocused = false;
            return;
        }

        if (currentEvent.type == EventType.MouseDown && currentEvent.button == 0)
        {
            IsWindowFocused = windowRect.Contains(currentEvent.mousePosition);
            if (!IsWindowFocused)
                IsTextFieldFocused = false;
        }
        windowRect = GUI.Window(7731, windowRect, DrawWindow, "Camera Path Editor");
    }

    private void DrawWindow(int windowId)
    {
        textFieldControlIndex = 0;
        GUILayout.BeginHorizontal();
        GUILayout.FlexibleSpace();
        if (GUILayout.Button("Close editor", GUILayout.Width(100f)))
        {
            controller.StopTargetPicking();
            IsVisible = false;
            IsWindowFocused = false;
            IsTextFieldFocused = false;
        }
        GUILayout.EndHorizontal();
        contentScroll = GUILayout.BeginScrollView(contentScroll, GUILayout.Height(windowRect.height - 40f));
        GUILayout.BeginVertical();
        var editorEnabled = GUI.enabled;
        GUI.enabled = editorEnabled && !controller.IsPickingTarget;
        DrawPathTabs();
        var path = controller.CurrentPath;
        GUILayout.BeginVertical(GUI.skin.box);
        DrawPathHeader(path);
        path = controller.CurrentPath;
        DrawCameraMode();
        DrawTimeline(path);
        DrawKeyframes(path);
        DrawSelectedFrame(path);
        GUI.enabled = editorEnabled;
        DrawTargetPicker(path);
        GUI.enabled = editorEnabled && !controller.IsPickingTarget;
        DrawFileOperations(path);
        GUI.enabled = editorEnabled;
        if (!string.IsNullOrEmpty(status))
            GUILayout.Label(status);
        GUILayout.EndVertical();
        GUILayout.EndVertical();
        GUILayout.EndScrollView();
        var focusedControl = GUI.GetNameOfFocusedControl();
        IsTextFieldFocused = !controller.IsPickingTarget &&
                             !string.IsNullOrEmpty(focusedControl) &&
                             focusedControl.StartsWith("CameraPathTextInput_", StringComparison.Ordinal);
        GUI.DragWindow(new Rect(0f, 0f, 10000f, 24f));
    }

    private void DrawPathHeader(CameraPath path)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Path", GUILayout.Width(45f));
        path.name = TextField(path.name, GUILayout.Width(180f));
        GUILayout.FlexibleSpace();
        GUILayout.Label("Duration", GUILayout.Width(62f));
        path.duration = Mathf.Max(0.1f, EditFloat(path.duration, 70f));
        GUILayout.EndHorizontal();
    }

    private void DrawPathTabs()
    {
        EnsureTabStyles();
        var paths = controller.project.paths;
        var oldBackground = GUI.backgroundColor;
        pathScroll = GUILayout.BeginScrollView(pathScroll, false, false, GUILayout.Height(54f));
        GUI.backgroundColor = new Color(0.12f, 0.13f, 0.15f);
        GUILayout.BeginHorizontal(GUI.skin.box);
        for (var index = 0; index < paths.Count; index++)
        {
            if (DrawPathTab(index, paths[index], paths.Count > 1))
                break;
        }
        GUI.backgroundColor = new Color(0.26f, 0.28f, 0.31f);
        if (GUILayout.Button("+", GUI.skin.button, GUILayout.Width(38f), GUILayout.Height(36f)))
            controller.NewPath();
        GUILayout.EndHorizontal();
        GUILayout.EndScrollView();
        GUI.backgroundColor = oldBackground;
    }

    private void EnsureTabStyles()
    {
        if (tabSkin == GUI.skin && activeTabStyle != null)
            return;
        tabSkin = GUI.skin;
        activeTabStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            fontStyle = FontStyle.Bold,
            clipping = TextClipping.Clip
        };
        inactiveTabStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleLeft,
            clipping = TextClipping.Clip
        };
        closeTabStyle = new GUIStyle(GUI.skin.label)
        {
            alignment = TextAnchor.MiddleCenter,
            fontStyle = FontStyle.Bold
        };
    }

    private bool DrawPathTab(int index, CameraPath path, bool canClose)
    {
        var isActive = index == controller.currentPathIndex;
        var tabRect = GUILayoutUtility.GetRect(190f, 36f, GUILayout.Width(190f), GUILayout.Height(36f));
        var oldBackground = GUI.backgroundColor;
        GUI.backgroundColor = isActive ? new Color(0.30f, 0.33f, 0.37f) : new Color(0.19f, 0.20f, 0.22f);
        GUI.Box(tabRect, GUIContent.none, GUI.skin.box);
        GUI.backgroundColor = oldBackground;

        var closeWidth = canClose ? 28f : 8f;
        var titleRect = new Rect(tabRect.x + 12f, tabRect.y + 2f, tabRect.width - closeWidth - 16f, tabRect.height - 4f);
        GUI.Label(titleRect, path.name, isActive ? activeTabStyle : inactiveTabStyle);
        var closeRect = new Rect(tabRect.xMax - 30f, tabRect.y + 5f, 24f, tabRect.height - 10f);
        if (canClose)
            GUI.Label(closeRect, "x", closeTabStyle);

        var currentEvent = Event.current;
        if (currentEvent.type != EventType.MouseDown || currentEvent.button != 0)
            return false;

        if (canClose && closeRect.Contains(currentEvent.mousePosition))
        {
            controller.DeletePathAt(index);
            currentEvent.Use();
            return true;
        }
        if (tabRect.Contains(currentEvent.mousePosition))
        {
            controller.SelectPath(index);
            currentEvent.Use();
        }
        return false;
    }

    private void DrawCameraMode()
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Camera model", GUILayout.Width(100f));
        var selected = (int)controller.CreationMode;
        var modes = Enum.GetNames(typeof(CameraCreationMode));
        var next = GUILayout.SelectionGrid(selected, modes, 5);
        if (next != selected)
            controller.SetCreationMode((CameraCreationMode)next);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(controller.CreationMode == CameraCreationMode.Off
                ? "Enable camera (Gameplay)"
                : "Close plugin camera and restore game view"))
        {
            controller.SetCreationMode(controller.CreationMode == CameraCreationMode.Off
                ? CameraCreationMode.Gameplay
                : CameraCreationMode.Off);
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Game camera", GUILayout.Width(100f));
        var sourceCamera = controller.SourceCamera != null ? controller.SourceCamera : Camera.main;
        GUILayout.Label(sourceCamera == null ? "None" : GetHierarchyPath(sourceCamera.transform));
        if (GUILayout.Button("Scan cameras", GUILayout.Width(125f)))
            cameras = controller.ScanAvailableCameras();
        GUILayout.EndHorizontal();

        if (cameras.Count > 0)
        {
            var cameraNames = new string[cameras.Count];
            var selectedCamera = cameras.IndexOf(controller.SourceCamera != null ? controller.SourceCamera : Camera.main);
            for (var index = 0; index < cameras.Count; index++)
                cameraNames[index] = GetHierarchyPath(cameras[index].transform);
            var nextCamera = GUILayout.SelectionGrid(selectedCamera, cameraNames, Mathf.Min(4, cameraNames.Length));
            if (nextCamera >= 0 && nextCamera != selectedCamera)
                controller.SelectSourceCamera(cameras[nextCamera]);
        }
    }

    private void DrawTimeline(CameraPath path)
    {
        GUILayout.BeginHorizontal();
        if (GUILayout.Button(controller.IsPlaying ? "Pause" : "Play", GUILayout.Width(65f)))
            controller.TogglePlayback();
        if (GUILayout.Button("Stop", GUILayout.Width(55f)))
            controller.StopPlayback();
        GUILayout.Label(controller.currentTime.ToString("F2") + " s", GUILayout.Width(60f));
        var time = GUILayout.HorizontalSlider(controller.currentTime, 0f, Mathf.Max(0.1f, path.duration));
        if (Mathf.Abs(time - controller.currentTime) > 0.001f)
            controller.SetCurrentTime(time);
        GUILayout.Label(path.duration.ToString("F1") + " s", GUILayout.Width(55f));
        GUILayout.EndHorizontal();
    }

    private void DrawKeyframes(CameraPath path)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Keyframes", GUILayout.Width(78f));
        var oldEnabled = GUI.enabled;
        var lastFrameIndex = path.keyframes.Count - 1;
        var canAddKeyframe = lastFrameIndex < 0 || !path.keyframes[lastFrameIndex].floppy ||
                             controller.currentTime < path.keyframes[lastFrameIndex].time;
        GUI.enabled = oldEnabled && canAddKeyframe && controller.HasCamera;
        if (GUILayout.Button("Add at playhead", GUILayout.Width(120f)))
            controller.AddKeyframe();
        GUI.enabled = oldEnabled && controller.HasCamera;
        if (GUILayout.Button("Capture camera", GUILayout.Width(120f)))
            controller.CaptureIntoSelectedKeyframe();
        GUI.enabled = oldEnabled;
        if (GUILayout.Button("Remove selected", GUILayout.Width(120f)))
            controller.DeleteSelectedKeyframe();
        GUILayout.EndHorizontal();

        keyframeScroll = GUILayout.BeginScrollView(keyframeScroll, GUILayout.Height(230f));
        for (var index = 0; index < path.keyframes.Count; index++)
        {
            var frame = path.keyframes[index];
            var label = (index == controller.selectedKeyframeIndex ? ">  " : "") +
                        "Keyframe " + index + "   |   " + frame.time.ToString("F2") + " s   |   " +
                        (frame.floppy ? "Floppy" : frame.followTarget ? "Follow" : "World");
            if (GUILayout.Button(label, GUILayout.ExpandWidth(true), GUILayout.Height(28f)))
            {
                controller.selectedKeyframeIndex = index;
                controller.SetCurrentTime(frame.time);
            }
        }
        GUILayout.EndScrollView();
    }

    private void DrawSelectedFrame(CameraPath path)
    {
        if (path.keyframes.Count == 0)
            return;
        controller.selectedKeyframeIndex = Mathf.Clamp(controller.selectedKeyframeIndex, 0, path.keyframes.Count - 1);
        var frame = path.keyframes[controller.selectedKeyframeIndex];
        GUILayout.BeginHorizontal();
        GUILayout.Label("Frame time", GUILayout.Width(95f));
        var editedTime = EditFloat(frame.time, 80f);
        if (Mathf.Abs(editedTime - frame.time) > 0.001f)
            controller.SetKeyframeTime(frame, editedTime);
        if (!frame.floppy)
        {
            GUILayout.Label("Interpolation", GUILayout.Width(95f));
            frame.interpolation = (PathInterpolation)EnumPopup((int)frame.interpolation, typeof(PathInterpolation));
        }
        GUILayout.EndHorizontal();

        if (!frame.floppy && frame.interpolation == PathInterpolation.Easing)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Easing", GUILayout.Width(95f));
            frame.easing = (EaseType)EnumPopup((int)frame.easing, typeof(EaseType));
            GUILayout.EndHorizontal();
        }

        if (!frame.floppy && frame.interpolation == PathInterpolation.Smooth)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Smoothness", GUILayout.Width(95f));
            frame.smoothness = Mathf.Clamp01(EditFloat(frame.smoothness, 80f));
            GUILayout.Label("Speed x", GUILayout.Width(55f));
            frame.speedMultiplier = Mathf.Clamp(EditFloat(frame.speedMultiplier, 80f), 0f, 10f);
            GUILayout.EndHorizontal();
        }
        if (frame.floppy)
        {
            var keepVelocity = GUILayout.Toggle(frame.floppyKeepVelocity, "Keep previous velocity");
            if (keepVelocity != frame.floppyKeepVelocity)
            {
                frame.floppyKeepVelocity = keepVelocity;
                controller.ApplyCurrentPose();
            }
            if (!frame.floppyKeepVelocity)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Deceleration", GUILayout.Width(95f));
                frame.floppyDeceleration = Mathf.Max(0f, EditFloat(frame.floppyDeceleration, 80f));
                GUILayout.Label("units/s^2 (minimum required to stop by frame time)");
                GUILayout.EndHorizontal();
            }
        }

        GUILayout.BeginHorizontal();
        GUILayout.Label(frame.followTarget ? "Local position" : "Absolute position", GUILayout.Width(120f));
        var position = EditVector3(frame.position);
        if ((position - frame.position).sqrMagnitude > 0f)
        {
            frame.position = position;
            controller.ApplyCurrentPose();
        }
        if (frame.followTarget && GUILayout.Button("Reset to game view", GUILayout.Width(150f)))
            controller.ResetSelectedFollowPosition();
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label(frame.followTarget && frame.followOrientation ? "Local direction" : "Direction",
            GUILayout.Width(95f));
        var euler = EditVector3(frame.rotation.eulerAngles);
        var rotation = Quaternion.Euler(euler);
        if (Quaternion.Angle(frame.rotation, rotation) > 0.001f)
        {
            frame.rotation = rotation;
            controller.ApplyCurrentPose();
        }
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Tilt", GUILayout.Width(95f));
        frame.tilt = EditFloat(frame.tilt, 80f);
        GUILayout.Label("FOV", GUILayout.Width(45f));
        frame.fieldOfView = Mathf.Clamp(EditFloat(frame.fieldOfView, 80f), 1f, 179f);
        GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal();
        GUILayout.Label("Frame type", GUILayout.Width(95f));
        if (GUILayout.Button(frame.followTarget ? "> Follow" : "Follow", GUILayout.Width(90f)))
            controller.SetSelectedFollowTarget(true);
        if (GUILayout.Button(!frame.followTarget && !frame.floppy ? "> World" : "World", GUILayout.Width(90f)))
            controller.SetSelectedFollowTarget(false);
        var oldEnabled = GUI.enabled;
        GUI.enabled = oldEnabled && (frame.floppy || controller.selectedKeyframeIndex == path.keyframes.Count - 1);
        if (GUILayout.Button(frame.floppy ? "> Floppy" : "Floppy", GUILayout.Width(90f)))
            controller.SetSelectedFloppy(true);
        GUI.enabled = oldEnabled;
        GUILayout.EndHorizontal();
        if (!frame.floppy && controller.selectedKeyframeIndex != path.keyframes.Count - 1)
            GUILayout.Label("Floppy is available only on the final keyframe.");
        if (frame.followTarget)
        {
            var followOrientation = GUILayout.Toggle(frame.followOrientation, "Follow Orientation");
            if (followOrientation != frame.followOrientation)
                controller.SetSelectedFollowOrientation(followOrientation);

            GUILayout.BeginHorizontal();
            GUILayout.Label("Position speed damping", GUILayout.Width(145f));
            var positionDamping = Mathf.Max(0f, EditFloat(frame.positionDamping, 80f));
            GUILayout.Label("s (0 = off)");
            GUILayout.EndHorizontal();
            if (Mathf.Abs(positionDamping - frame.positionDamping) > 0.0001f)
            {
                frame.positionDamping = positionDamping;
                controller.ApplyCurrentPose();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Rotation speed damping", GUILayout.Width(145f));
            var rotationDamping = Mathf.Max(0f, EditFloat(frame.rotationDamping, 80f));
            GUILayout.Label("s (0 = off)");
            GUILayout.EndHorizontal();
            if (Mathf.Abs(rotationDamping - frame.rotationDamping) > 0.0001f)
            {
                frame.rotationDamping = rotationDamping;
                controller.ApplyCurrentPose();
            }
            if (!frame.followOrientation)
                GUILayout.Label("Rotation damping applies when Follow Orientation is enabled.");
            GUILayout.Label("Filters target speed changes; constant-speed motion follows without steady lag.");
        }
        var lookAt = GUILayout.Toggle(frame.lookAtTarget, "Look at selected target");
        if (lookAt != frame.lookAtTarget)
            controller.SetSelectedLookAtTarget(lookAt);
        if (frame.lookAtTarget)
        {
            frame.autoFieldOfView = GUILayout.Toggle(frame.autoFieldOfView, "Automatically adjust FOV");
            if (frame.autoFieldOfView)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("View height at target", GUILayout.Width(155f));
                var logFrameHeight = GUILayout.HorizontalSlider(
                    Mathf.Log10(Mathf.Clamp(frame.targetFrameHeight, 0.01f, 100f)), -2f, 2f);
                frame.targetFrameHeight = Mathf.Pow(10f, logFrameHeight);
                GUILayout.Label(frame.targetFrameHeight.ToString("G3") + " m", GUILayout.Width(55f));
                GUILayout.EndHorizontal();
                GUILayout.Label("Vertical view span at target distance; ignores target bounds.");
                GUILayout.BeginHorizontal();
                GUILayout.Label("FOV smoothing (0=instant)", GUILayout.Width(155f));
                frame.autoFovSmoothingTime = GUILayout.HorizontalSlider(
                    Mathf.Clamp(frame.autoFovSmoothingTime, 0f, 2f), 0f, 2f);
                GUILayout.Label(frame.autoFovSmoothingTime.ToString("F2") + " s", GUILayout.Width(40f));
                GUILayout.EndHorizontal();
                GUILayout.Label("Requires a selected target.");
            }
        }
        GUILayout.Label(frame.floppy
            ? "Position carries the incoming velocity and decelerates in world space."
            : frame.followTarget
                ? frame.followOrientation
                    ? "Position and direction use target-local coordinates."
                    : "Position follows the target; direction uses world coordinates."
                : "Position uses stable absolute world coordinates.");
    }

    private void DrawTargetPicker(CameraPath path)
    {
        var selectedFrame = path.keyframes.Count == 0
            ? null
            : path.keyframes[Mathf.Clamp(controller.selectedKeyframeIndex, 0, path.keyframes.Count - 1)];
        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("Target for selected keyframe");
        GUILayout.BeginHorizontal();
        GUILayout.Label("Target", GUILayout.Width(95f));
        var targetPath = controller.GetTargetPath(selectedFrame);
        GUILayout.Label(string.IsNullOrEmpty(targetPath) ? "None" : targetPath);
        var oldEnabled = GUI.enabled;
        GUI.enabled = oldEnabled && !controller.IsPickingTarget && controller.CanClearTarget;
        if (GUILayout.Button("Clear", GUILayout.Width(60f)))
            controller.SetTarget(null);
        GUI.enabled = oldEnabled;
        GUILayout.EndHorizontal();
        if (!controller.CanClearTarget)
            GUILayout.Label("Clear is unavailable while this keyframe uses Follow. Switch it to World first.");

        if (controller.IsPickingTarget)
        {
            if (GUILayout.Button("Cancel mouse picking"))
            {
                controller.StopTargetPicking();
                status = "Target picking cancelled.";
            }
            var hovered = controller.HoveredTargetCollider;
            GUILayout.Label(hovered == null
                ? "Move over a visible Collider, then click it. Esc cancels."
                : "Hovering: " + GetHierarchyPath(hovered.transform) + "  |  Left-click to select.");
            GUILayout.Label("Temporary camera controls: WASD/EQ move, right-drag look, X/Z roll, +/- FOV. Pose is restored on exit.");
        }
        else if (GUILayout.Button("Pick target with mouse"))
        {
            if (controller.StartTargetPicking())
            {
                IsTextFieldFocused = false;
                status = "Mouse picking active. Hover a Collider and left-click to select; Esc cancels.";
            }
            else
                status = "Cannot start target picking while playing or without a camera.";
        }
        GUILayout.EndVertical();
    }

    private void DrawTargetHighlight()
    {
        if (Event.current.type != EventType.Repaint || !controller.IsPickingTarget)
            return;

        var collider = controller.HoveredTargetCollider;
        var camera = controller.TargetPickingCamera;
        if (collider == null || camera == null)
            return;

        var bounds = collider.bounds;
        var minimum = new Vector2(float.MaxValue, float.MaxValue);
        var maximum = new Vector2(float.MinValue, float.MinValue);
        var hasVisibleCorner = false;
        for (var index = 0; index < 8; index++)
        {
            var worldPoint = new Vector3(
                (index & 1) == 0 ? bounds.min.x : bounds.max.x,
                (index & 2) == 0 ? bounds.min.y : bounds.max.y,
                (index & 4) == 0 ? bounds.min.z : bounds.max.z);
            var screenPoint = camera.WorldToScreenPoint(worldPoint);
            if (screenPoint.z <= 0f)
                continue;

            var point = new Vector2(screenPoint.x, Screen.height - screenPoint.y);
            minimum = Vector2.Min(minimum, point);
            maximum = Vector2.Max(maximum, point);
            hasVisibleCorner = true;
        }

        if (!hasVisibleCorner || maximum.x < 0f || maximum.y < 0f ||
            minimum.x > Screen.width || minimum.y > Screen.height)
            return;

        minimum.x = Mathf.Clamp(minimum.x, 0f, Screen.width);
        minimum.y = Mathf.Clamp(minimum.y, 0f, Screen.height);
        maximum.x = Mathf.Clamp(maximum.x, 0f, Screen.width);
        maximum.y = Mathf.Clamp(maximum.y, 0f, Screen.height);
        var rectangle = Rect.MinMaxRect(minimum.x, minimum.y, maximum.x, maximum.y);
        var oldColor = GUI.color;
        GUI.color = new Color(0.1f, 0.9f, 1f, 0.95f);
        DrawHighlightBorder(rectangle, 3f);
        GUI.Label(new Rect(rectangle.x, Mathf.Max(0f, rectangle.y - 22f),
            Mathf.Max(100f, rectangle.width), 22f), collider.name, GUI.skin.box);
        GUI.color = oldColor;
    }

    private static void DrawHighlightBorder(Rect rectangle, float thickness)
    {
        var texture = Texture2D.whiteTexture;
        GUI.DrawTexture(new Rect(rectangle.x, rectangle.y, rectangle.width, thickness), texture);
        GUI.DrawTexture(new Rect(rectangle.x, rectangle.yMax - thickness, rectangle.width, thickness), texture);
        GUI.DrawTexture(new Rect(rectangle.x, rectangle.y, thickness, rectangle.height), texture);
        GUI.DrawTexture(new Rect(rectangle.xMax - thickness, rectangle.y, thickness, rectangle.height), texture);
    }

    private void DrawFileOperations(CameraPath path)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label("Path file", GUILayout.Width(95f));
        fileName = TextField(fileName);
        if (GUILayout.Button("Save", GUILayout.Width(70f)))
        {
            try
            {
                var currentPath = controller.CurrentPath;
                var targetStatus = string.IsNullOrEmpty(controller.SelectedTargetPath)
                    ? "None" : controller.SelectedTargetPath;
                status = "Saved: " + CameraPathStorage.Save(currentPath, fileName) + " | Target: " + targetStatus;
            }
            catch (Exception exception)
            {
                status = "Save failed: " + exception.Message;
            }
        }
        if (GUILayout.Button("Load", GUILayout.Width(70f)))
        {
            try
            {
                var loaded = CameraPathStorage.Load(fileName);
                if (loaded == null)
                    status = "File not found.";
                else
                {
                    controller.UseLoadedPath(loaded);
                    status = "Loaded: " + fileName;
                }
            }
            catch (Exception exception)
            {
                status = "Load failed: " + exception.Message;
            }
        }
        GUILayout.EndHorizontal();
    }

    private static int EnumPopup(int selected, Type enumType)
    {
        var values = Enum.GetNames(enumType);
        var safeSelected = Mathf.Clamp(selected, 0, values.Length - 1);
        return GUILayout.SelectionGrid(safeSelected, values, values.Length);
    }

    private static float EditFloat(float value, float width)
    {
        var formattedValue = value.ToString("F2");
        var text = TextField(formattedValue, GUILayout.Width(width));
        if (text == formattedValue)
            return value;

        float parsed;
        return float.TryParse(text, out parsed) ? parsed : value;
    }

    private static string TextField(string value, params GUILayoutOption[] options)
    {
        GUI.SetNextControlName("CameraPathTextInput_" + textFieldControlIndex++);
        return GUILayout.TextField(value, options);
    }

    private static Vector3 EditVector3(Vector3 value)
    {
        value.x = EditFloat(value.x, 70f);
        value.y = EditFloat(value.y, 70f);
        value.z = EditFloat(value.z, 70f);
        return value;
    }

    private static string GetHierarchyPath(Transform item)
    {
        var path = item.name;
        while (item.parent != null)
        {
            item = item.parent;
            path = item.name + "/" + path;
        }
        return path;
    }
}