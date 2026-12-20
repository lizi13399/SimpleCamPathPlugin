using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace SimpleCamPathPlugin;

[DefaultExecutionOrder(32000)]
public sealed class CameraPathController : MonoBehaviour
{
    public CameraPathFile project = new CameraPathFile();
    public int currentPathIndex;
    public int selectedKeyframeIndex;
    public float currentTime;
    public bool IsPlaying { get; private set; }
    public bool IsPickingTarget { get; private set; }
    public Collider HoveredTargetCollider { get; private set; }
    public CameraCreationMode CreationMode { get; private set; } = CameraCreationMode.Off;

    private Camera sourceCamera;
    private Camera activeCamera;
    private Camera createdCamera;
    private bool sourceCameraManuallySelected;
    private Camera sourceStateCamera;
    private bool sourceWasEnabled;
    private bool sourceInitialStateCaptured;
    private bool sourceHadCustomViewMatrix;
    private bool sourceHadCustomProjectionMatrix;
    private bool sourceHadCustomCullingMatrix;
    private bool sourceInitialOrthographic;
    private bool sourceInitialUsePhysicalProperties;
    private Vector3 sourceInitialLocalPosition;
    private Quaternion sourceInitialLocalRotation;
    private float sourceInitialFov;
    private float sourceInitialOrthographicSize;
    private float sourceInitialNearClipPlane;
    private float sourceInitialFarClipPlane;
    private float sourceInitialFocalLength;
    private Vector2 sourceInitialSensorSize;
    private Vector2 sourceInitialLensShift;
    private Matrix4x4 sourceInitialViewMatrix;
    private Matrix4x4 sourceInitialProjectionMatrix;
    private Matrix4x4 sourceInitialCullingMatrix;
    private readonly Dictionary<Behaviour, bool> sourceControllerStates = new Dictionary<Behaviour, bool>();
    private readonly List<Transform> scannedTargets = new List<Transform>();
    private readonly List<Camera> scannedCameras = new List<Camera>();
    private readonly List<Renderer> targetRendererBuffer = new List<Renderer>();
    private readonly RaycastHit[] targetPickingHitBuffer = new RaycastHit[128];
    private readonly Dictionary<string, Transform> resolvedTargets = new Dictionary<string, Transform>();
    private bool targetLookupAttempted;
    private Transform sampledTarget;
    private Vector3 sampledTargetAbsolutePosition;
    private Quaternion sampledTargetRotation;
    private float sampledTargetTime;
    private bool hasTargetMotionSample;
    private bool hasTargetVelocitySample;
    private Vector3 targetLinearVelocity;
    private Vector3 targetAngularVelocity;
    private readonly CameraPath evaluationPath = new CameraPath { keyframes = new List<CameraKeyframe>() };
    private readonly List<Transform> evaluationTargets = new List<Transform>();
    private readonly List<FollowTargetDampingState> followTargetDampingStates =
        new List<FollowTargetDampingState>();
    private FloppyPlaybackLatch floppyPlaybackLatch;
    private float lastAppliedPoseTime;
    private bool hasLastAppliedPoseTime;
    private TargetPickingSnapshot targetPickingSnapshot;
    private bool needsInitialFrameCapture = true;
    private bool hasSmoothedAutoFov;
    private float smoothedAutoFov;
    private float lastAutoFovUpdateTime;
    private const float MouseLookSensitivity = 0.15f;
    private float keyboardMovementSpeed;
    private float keyboardMovementAcceleration;
    private Vector3 keyboardMovementDirection;
    private Vector3 previousKeyboardMovementInput;

    private sealed class TargetPickingSnapshot
    {
        public CameraPath path;
        public CameraKeyframe frame;
        public int selectedKeyframeIndex;
        public int keyframeCount;
        public float currentTime;
        public float pathDuration;
        public float frameFieldOfView;
        public bool frameFollowTarget;
        public bool frameFollowOrientation;
        public string frameTargetPath;
        public Vector3 framePosition;
        public Quaternion frameRotation;
        public float worldFieldOfView;
        public Vector3 worldPosition;
        public Quaternion worldRotation;
        public Camera camera;
        public Transform target;
    }

    private sealed class FollowTargetDampingState
    {
        public CameraKeyframe frame;
        public Transform target;
        public Vector3 sampledPosition;
        public Quaternion sampledRotation = Quaternion.identity;
        public Vector3 sampledLinearVelocity;
        public Vector3 sampledAngularVelocity;
        public Vector3 dampedPosition;
        public Vector3 dampedPositionVelocity;
        public Quaternion dampedRotation = Quaternion.identity;
        public Vector3 dampedAngularVelocity;
        public float sampleTime;
        public bool hasVelocitySample;
        public bool initialized;
    }

    public CameraPath CurrentPath
    {
        get
        {
            if (project.paths == null || project.paths.Count == 0)
                NewPath();
            currentPathIndex = Mathf.Clamp(currentPathIndex, 0, project.paths.Count - 1);
            return project.paths[currentPathIndex];
        }
    }

    private CameraKeyframe GetSelectedKeyframe()
    {
        var path = CurrentPath;
        if (path.keyframes == null || path.keyframes.Count == 0)
            return null;
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, path.keyframes.Count - 1);
        return path.keyframes[selectedKeyframeIndex];
    }

    public string GetTargetPath(CameraKeyframe frame)
    {
        return frame == null ? "" : frame.targetPath ?? "";
    }

    private CameraKeyframe GetFrameBeforeTime(float time)
    {
        var frames = CurrentPath.keyframes;
        CameraKeyframe previous = null;
        foreach (var frame in frames)
        {
            if (frame.time > time)
                break;
            previous = frame;
        }
        if (previous == null && frames.Count > 0)
            previous = frames[0];
        return previous;
    }

    public Camera ActiveCamera => activeCamera;
    public Camera SourceCamera => sourceCamera;
    public Camera TargetPickingCamera => activeCamera != null ? activeCamera : sourceCamera != null ? sourceCamera : Camera.main;
    public bool HasCamera => activeCamera != null;
    public bool CanClearTarget
    {
        get
        {
            var frame = GetSelectedKeyframe();
            return frame == null || !frame.followTarget;
        }
    }
    public string SelectedTargetPath => GetSelectedKeyframe()?.targetPath ?? "";
    public static bool KeyboardControlsEnabled => CameraPathWindow.IsVisible &&
                                                   CameraPathWindow.IsWindowFocused &&
                                                   !CameraPathWindow.IsTextFieldFocused;

    private void Awake()
    {
        if (project.paths == null)
            project.paths = new List<CameraPath>();
        if (project.paths.Count == 0)
            NewPath();
        Camera.onPreCull -= OnCameraPreCull;
        Camera.onPreCull += OnCameraPreCull;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        RebuildCamera();
        TryCaptureInitialFrame();
    }

    private void Update()
    {
        if (CreationMode != CameraCreationMode.Off && sourceCamera == null)
            RebuildCamera();
        TryCaptureInitialFrame();
        UpdateInputBlocking();

        var canControlCamera = CreationMode != CameraCreationMode.Off && !IsPlaying &&
                               (IsPickingTarget || KeyboardControlsEnabled) && activeCamera != null;
        var isMouseDragging = CameraPathInputInterceptor.UpdateMouseDrag(canControlCamera, out var mouseDelta);

        if (IsPlaying)
        {
            ResetKeyboardMovement();
        }
        else if (canControlCamera)
        {
            HandleKeyboardControls(mouseDelta, isMouseDragging);
        }
        else
        {
            ResetKeyboardMovement();
        }
        UpdateTargetMotionSample();
        UpdateInputBlocking();
    }
    private void FixedUpdate()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null || !IsPlaying)
            return;

        UpdatePlaybackTime();
        ApplyCurrentPose();
    }

    private void LateUpdate()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null)
            return;

        EnforceCameraOwnership();
    }

    private void OnCameraPreCull(Camera renderingCamera)
    {
        if (CreationMode == CameraCreationMode.Off)
            return;
        EnforceCameraOwnership();
        if (renderingCamera != activeCamera)
            return;
        ApplyCurrentPose();
    }

    private void OnBeginCameraRendering(ScriptableRenderContext context, Camera renderingCamera)
    {
        OnCameraPreCull(renderingCamera);
    }

    public void SetCreationMode(CameraCreationMode mode)
    {
        if (CreationMode == mode)
            return;
        var enteringCameraMode = CreationMode == CameraCreationMode.Off && mode != CameraCreationMode.Off;
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        if (mode == CameraCreationMode.Off)
            IsPlaying = false;
        CreationMode = mode;
        UpdateInputBlocking();
        RebuildCamera();
        if (enteringCameraMode && sourceCamera != null)
        {
            CaptureGameViewAsStartFrame(sourceCamera);
            needsInitialFrameCapture = false;
        }
        TryCaptureInitialFrame();
    }

    public void DisableCamera()
    {
        StopTargetPicking();
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        IsPlaying = false;
        CreationMode = CameraCreationMode.Off;
        UpdateInputBlocking();
        RestoreModeCamera();
    }

    public void NewPath()
    {
        ClearFloppyPlaybackLatch();
        if (project.paths == null)
            project.paths = new List<CameraPath>();
        var path = new CameraPath { name = "Camera Path " + (project.paths.Count + 1) };
        path.keyframes.Add(new CameraKeyframe());
        project.paths.Add(path);
        currentPathIndex = project.paths.Count - 1;
        selectedKeyframeIndex = 0;
        currentTime = 0f;
        ResetFollowPoseDamping();
        if (activeCamera != null)
        {
            var initialFrame = CaptureCurrentKeyframe();
            initialFrame.time = 0f;
            path.keyframes[0] = initialFrame;
        }
    }

    public void DeleteCurrentPath()
    {
        DeletePathAt(currentPathIndex);
    }

    public void DeletePathAt(int index)
    {
        if (project.paths == null || project.paths.Count <= 1 || index < 0 || index >= project.paths.Count)
            return;
        ClearFloppyPlaybackLatch();
        project.paths.RemoveAt(index);
        if (currentPathIndex > index)
            currentPathIndex--;
        else if (currentPathIndex == index)
            currentPathIndex = Mathf.Clamp(index - 1, 0, project.paths.Count - 1);
        selectedKeyframeIndex = 0;
        currentTime = 0f;
        resolvedTargets.Clear();
        targetLookupAttempted = false;
        ResetFollowPoseDamping();
        ApplyCurrentPose();
    }

    public void SelectPath(int index)
    {
        if (project.paths == null || index < 0 || index >= project.paths.Count)
            return;
        ClearFloppyPlaybackLatch();
        currentPathIndex = index;
        selectedKeyframeIndex = 0;
        currentTime = 0f;
        ResetFollowPoseDamping();
        ApplyCurrentPose();
    }

    public void SetKeyframeTime(CameraKeyframe frame, float time)
    {
        if (frame == null || !CurrentPath.keyframes.Contains(frame))
            return;
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        var lastIndex = CurrentPath.keyframes.Count - 1;
        if (frame.floppy && lastIndex > 0)
            time = Mathf.Max(time, CurrentPath.keyframes[lastIndex - 1].time + 0.001f);
        else if (lastIndex > 0 && CurrentPath.keyframes[lastIndex].floppy)
            time = Mathf.Min(time, CurrentPath.keyframes[lastIndex].time - 0.001f);
        frame.time = Mathf.Max(0f, time);
        CurrentPath.keyframes.Sort((left, right) => left.time.CompareTo(right.time));
        selectedKeyframeIndex = CurrentPath.keyframes.IndexOf(frame);
        CurrentPath.duration = Mathf.Max(CurrentPath.duration, frame.time);
        ApplyCurrentPose();
    }

    public void SetCurrentTime(float time)
    {
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        currentTime = Mathf.Clamp(time, 0f, Mathf.Max(0f, CurrentPath.duration));
        ApplyCurrentPose();
    }

    public void TogglePlayback()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null)
            return;
        if (IsPlaying)
        {
            IsPlaying = false;
            ResetFollowPoseDamping();
            UpdateInputBlocking();
            return;
        }
        if (CurrentPath.keyframes.Count == 0)
            return;
        StopTargetPicking();
        if (currentTime >= CurrentPath.duration)
        {
            currentTime = 0f;
            ClearFloppyPlaybackLatch();
        }
        hasLastAppliedPoseTime = false;
        ResetFollowPoseDamping();
        IsPlaying = true;
        UpdateInputBlocking();
    }

    public void StopPlayback()
    {
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        IsPlaying = false;
        currentTime = 0f;
        UpdateInputBlocking();
        ApplyCurrentPose();
    }

    private void UpdateInputBlocking()
    {
        CameraPathInputInterceptor.SetTargetPickingCaptureEnabled(IsPickingTarget);
        var shouldBlock = IsPickingTarget ||
                          (CreationMode != CameraCreationMode.Off && !IsPlaying &&
                           CameraPathWindow.HasInputFocus);
        CameraPathInputInterceptor.SetBlockingEnabled(shouldBlock);
    }

    private void UpdatePlaybackTime()
    {
        currentTime += Time.fixedUnscaledDeltaTime;
        if (currentTime >= Mathf.Max(0.01f, CurrentPath.duration))
        {
            currentTime = Mathf.Max(0f, CurrentPath.duration);
            IsPlaying = false;
            UpdateInputBlocking();
        }
    }

    private void ClearFloppyPlaybackLatch()
    {
        floppyPlaybackLatch = null;
        hasLastAppliedPoseTime = false;
    }

    public void AddKeyframe()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null)
            return;

        ClearFloppyPlaybackLatch();
        var lastIndex = CurrentPath.keyframes.Count - 1;
        if (lastIndex >= 0 && CurrentPath.keyframes[lastIndex].floppy &&
            currentTime >= CurrentPath.keyframes[lastIndex].time)
            return;

        var frame = CaptureCameraKeyframe(activeCamera, GetFrameBeforeTime(currentTime));
        frame.floppy = false;
        frame.time = currentTime;
        CurrentPath.keyframes.Add(frame);
        CurrentPath.keyframes.Sort((left, right) => left.time.CompareTo(right.time));
        selectedKeyframeIndex = CurrentPath.keyframes.IndexOf(frame);
        CurrentPath.duration = Mathf.Max(CurrentPath.duration, currentTime);
    }

    public void CaptureIntoSelectedKeyframe()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null)
            return;

        if (CurrentPath.keyframes.Count == 0)
        {
            AddKeyframe();
            return;
        }
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1);
        ClearFloppyPlaybackLatch();
        var oldFrame = CurrentPath.keyframes[selectedKeyframeIndex];
        var captured = CaptureCurrentKeyframe();
        captured.time = oldFrame.time;
        captured.interpolation = oldFrame.interpolation;
        captured.easing = oldFrame.easing;
        captured.floppy = oldFrame.floppy;
        captured.speedMultiplier = oldFrame.speedMultiplier;
        captured.smoothness = oldFrame.smoothness;
        captured.floppyDeceleration = oldFrame.floppyDeceleration;
        captured.floppyKeepVelocity = oldFrame.floppyKeepVelocity;
        captured.autoFieldOfView = oldFrame.autoFieldOfView;
        captured.targetFrameHeight = oldFrame.targetFrameHeight;
        captured.autoFovSmoothingTime = oldFrame.autoFovSmoothingTime;
        CurrentPath.keyframes[selectedKeyframeIndex] = captured;
    }

    public void DeleteSelectedKeyframe()
    {
        if (CurrentPath.keyframes.Count <= 1)
            return;
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        CurrentPath.keyframes.RemoveAt(Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1));
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1);
        ApplyCurrentPose();
    }

    public void UseLoadedPath(CameraPath path)
    {
        if (path == null || path.keyframes == null)
            return;
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        path.keyframes.Sort((left, right) => left.time.CompareTo(right.time));
        if (!string.IsNullOrEmpty(path.targetPath))
        {
            foreach (var frame in path.keyframes)
            {
                if (frame != null && string.IsNullOrEmpty(frame.targetPath))
                    frame.targetPath = path.targetPath;
            }
        }
        NormalizeFloppyFrames(path);
        if (project.paths == null)
            project.paths = new List<CameraPath>();
        resolvedTargets.Clear();
        targetLookupAttempted = false;
        foreach (var frame in path.keyframes)
        {
            if (frame == null || !frame.followTarget)
                continue;

            var target = ResolveTarget(frame);
            if (target == null)
            {
                ClearMissingTarget(frame);
                frame.position = Vector3.zero;
            }
            else
                CacheTargetPose(frame, target);
        }
        if (!HasFollowTarget(path))
            path.targetPath = "";
        project.paths.Add(path);
        currentPathIndex = project.paths.Count - 1;
        selectedKeyframeIndex = 0;
        currentTime = 0f;
    }

    public void SetTarget(Transform target)
    {
        if (target == null && !CanClearTarget)
            return;

        var pickingSnapshot = IsPickingTarget ? EndTargetPicking() : null;
        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        hasTargetMotionSample = false;
        var frame = GetSelectedKeyframe();
        if (frame == null)
            return;

        frame.targetPath = target == null ? "" : GetHierarchyPath(target);
        if (selectedKeyframeIndex == 0)
            CurrentPath.targetPath = frame.targetPath;
        if (target != null)
            resolvedTargets[frame.targetPath] = target;
        else
            resolvedTargets.Remove(frame.targetPath);
        if (pickingSnapshot != null)
            RestoreTargetPickingPose(pickingSnapshot, target, true);
    }

    public bool StartTargetPicking()
    {
        if (IsPlaying || TargetPickingCamera == null)
            return false;

        targetPickingSnapshot = CreationMode != CameraCreationMode.Off && activeCamera != null
            ? CaptureTargetPickingSnapshot()
            : null;
        IsPickingTarget = true;
        HoveredTargetCollider = null;
        UpdateInputBlocking();
        return true;
    }

    public void UpdateTargetHover(Vector3 screenPosition, bool pointerOverWindow)
    {
        if (!IsPickingTarget)
            return;

        HoveredTargetCollider = null;
        if (pointerOverWindow)
            return;

        var camera = TargetPickingCamera;
        if (camera == null)
            return;

        var ray = camera.ScreenPointToRay(screenPosition);
        Physics.Raycast(ray, out RaycastHit hit, 1000f);
        HoveredTargetCollider = hit.collider;
        // var hitCount = Physics.RaycastNonAlloc(ray, targetPickingHitBuffer, camera.farClipPlane,
        //     camera.cullingMask);
        // var nearestDistance = float.MaxValue;
        // for (var index = 0; index < hitCount; index++)
        // {
        //     var hit = targetPickingHitBuffer[index];
        //     if (hit.distance >= nearestDistance)
        //         continue;
        //     HoveredTargetCollider = hit.collider;
        //     nearestDistance = hit.distance;
        // }
    }

    public bool SelectHoveredTarget()
    {
        var target = HoveredTargetCollider;
        if (!IsPickingTarget || target == null || !target.enabled || !target.gameObject.activeInHierarchy)
            return false;

        SetTarget(target.transform);
        return true;
    }

    public void StopTargetPicking()
    {
        if (!IsPickingTarget && HoveredTargetCollider == null)
            return;

        var snapshot = EndTargetPicking();
        if (snapshot != null)
            RestoreTargetPickingPose(snapshot, snapshot.target, false);
    }

    private TargetPickingSnapshot EndTargetPicking()
    {
        var snapshot = targetPickingSnapshot;
        IsPickingTarget = false;
        HoveredTargetCollider = null;
        targetPickingSnapshot = null;
        UpdateInputBlocking();
        return snapshot;
    }

    private TargetPickingSnapshot CaptureTargetPickingSnapshot()
    {
        var path = CurrentPath;
        var frame = path.keyframes.Count > 0
            ? path.keyframes[Mathf.Clamp(selectedKeyframeIndex, 0, path.keyframes.Count - 1)]
            : null;
        var camera = activeCamera;
        return new TargetPickingSnapshot
        {
            path = path,
            frame = frame,
            selectedKeyframeIndex = frame != null ? path.keyframes.IndexOf(frame) : 0,
            keyframeCount = path.keyframes.Count,
            currentTime = currentTime,
            pathDuration = path.duration,
            frameFieldOfView = frame != null ? frame.fieldOfView : 0f,
            frameFollowTarget = frame != null && frame.followTarget,
            frameFollowOrientation = frame != null && frame.followOrientation,
            frameTargetPath = frame != null ? frame.targetPath : "",
            framePosition = frame != null ? frame.position : Vector3.zero,
            frameRotation = frame != null ? frame.rotation : Quaternion.identity,
            worldFieldOfView = camera != null ? camera.fieldOfView : 0f,
            worldPosition = camera != null ? camera.transform.position : Vector3.zero,
            worldRotation = camera != null ? camera.transform.rotation : Quaternion.identity,
            camera = camera,
            target = ResolveTarget(frame)
        };
    }

    private void RestoreTargetPickingPose(TargetPickingSnapshot snapshot, Transform target, bool targetWasSelected)
    {
        if (snapshot.path != null && project.paths != null)
        {
            var pathIndex = project.paths.IndexOf(snapshot.path);
            if (pathIndex >= 0)
            {
                currentPathIndex = pathIndex;
                selectedKeyframeIndex = snapshot.selectedKeyframeIndex;
                currentTime = snapshot.currentTime;
                snapshot.path.duration = snapshot.pathDuration;
                while (snapshot.path.keyframes.Count > snapshot.keyframeCount)
                    snapshot.path.keyframes.RemoveAt(snapshot.path.keyframes.Count - 1);

                if (snapshot.frame != null && snapshot.path.keyframes.Contains(snapshot.frame))
                {
                    var frame = snapshot.frame;
                    frame.followOrientation = snapshot.frameFollowOrientation;
                    if (!targetWasSelected)
                        frame.targetPath = snapshot.frameTargetPath;
                    frame.fieldOfView = snapshot.frameFieldOfView;
                    frame.followTarget = snapshot.frameFollowTarget &&
                                         (targetWasSelected ? target != null : snapshot.target != null);
                    var restoreTarget = targetWasSelected ? target : snapshot.target;
                    if (frame.followTarget && restoreTarget != null)
                    {
                        frame.position = restoreTarget.InverseTransformPoint(snapshot.worldPosition);
                        frame.rotation = frame.followOrientation
                            ? Quaternion.Inverse(restoreTarget.rotation) * snapshot.worldRotation
                            : snapshot.worldRotation;
                        CacheTargetPose(frame, restoreTarget);
                    }
                    else if (!targetWasSelected)
                    {
                        frame.position = snapshot.framePosition;
                        frame.rotation = snapshot.frameRotation;
                    }
                    else
                    {
                        frame.position = CameraPathCoordinates.ToAbsolutePosition(snapshot.worldPosition);
                        frame.rotation = snapshot.worldRotation;
                    }
                }
            }
        }

        ClearFloppyPlaybackLatch();
        ResetFollowPoseDamping();
        if (snapshot.camera != null)
        {
            snapshot.camera.transform.position = snapshot.worldPosition;
            snapshot.camera.transform.rotation = snapshot.worldRotation;
            snapshot.camera.fieldOfView = snapshot.worldFieldOfView;
        }
        if (snapshot.frame != null &&
            (targetWasSelected || !snapshot.frameFollowTarget || snapshot.target != null))
            ApplyCurrentPose();
    }

    private bool IsPickableTargetCollider(Collider collider)
    {
        if (collider == null || !collider.enabled || !collider.gameObject.activeInHierarchy ||
            !collider.gameObject.scene.IsValid() || collider.transform == transform ||
            collider.transform.IsChildOf(transform))
            return false;

        targetRendererBuffer.Clear();
        collider.GetComponentsInChildren(true, targetRendererBuffer);
        var hasVisibleRenderer = false;
        foreach (var renderer in targetRendererBuffer)
        {
            if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy && renderer.isVisible)
            {
                hasVisibleRenderer = true;
                break;
            }
        }
        targetRendererBuffer.Clear();
        return hasVisibleRenderer;
    }

    public void SetSelectedFollowTarget(bool enabled)
    {
        if (CurrentPath.keyframes.Count == 0)
            return;
        var frame = CurrentPath.keyframes[Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1)];
        if (frame.followTarget == enabled && !frame.floppy)
            return;

        var target = ResolveTarget(frame);
        if (enabled && target == null)
        {
            frame.followTarget = false;
            return;
        }

        ClearFloppyPlaybackLatch();
        EvaluatedCameraPose pose;
        if (activeCamera != null)
        {
            pose = new EvaluatedCameraPose
            {
                position = activeCamera.transform.position,
                rotation = activeCamera.transform.rotation
            };
        }
        else if (frame.followTarget && target == null)
        {
            if (!TryGetOriginalGameViewPose(out pose))
                return;
        }
        else
        {
            pose = EvaluateWorldPathAt(frame.time);
        }
        var worldPosition = pose.position;
        var worldRotation = pose.rotation;
        if (enabled)
        {
            frame.position = target.InverseTransformPoint(worldPosition);
            frame.rotation = frame.followOrientation
                ? Quaternion.Inverse(target.rotation) * worldRotation
                : worldRotation;
            CacheTargetPose(frame, target);
        }
        else
        {
            frame.position = CameraPathCoordinates.ToAbsolutePosition(worldPosition);
            frame.rotation = worldRotation;
        }
        frame.floppy = false;
        frame.followTarget = enabled;
        ResetFollowPoseDamping();
        ApplyCurrentPose();
    }

    public void SetSelectedFollowOrientation(bool enabled)
    {
        var frame = GetSelectedKeyframe();
        if (frame == null || !frame.followTarget || frame.followOrientation == enabled)
            return;

        var target = ResolveTarget(frame);
        var worldRotation = activeCamera != null
            ? activeCamera.transform.rotation
            : target != null && frame.followOrientation
                ? target.rotation * frame.rotation
                : frame.rotation;
        frame.followOrientation = enabled;
        if (enabled && target != null)
            frame.rotation = Quaternion.Inverse(target.rotation) * worldRotation;
        else
            frame.rotation = worldRotation;

        if (target != null)
            CacheTargetPose(frame, target);
        ResetFollowPoseDamping();
        ApplyCurrentPose();
    }

    private bool TryGetOriginalGameViewPose(out EvaluatedCameraPose pose)
    {
        var camera = sourceStateCamera != null ? sourceStateCamera :
            sourceCamera != null ? sourceCamera : Camera.main;
        if (camera == null)
        {
            pose = default(EvaluatedCameraPose);
            return false;
        }

        var localPosition = sourceInitialStateCaptured && camera == sourceStateCamera
            ? sourceInitialLocalPosition
            : camera.transform.localPosition;
        var localRotation = sourceInitialStateCaptured && camera == sourceStateCamera
            ? sourceInitialLocalRotation
            : camera.transform.localRotation;
        var parent = camera.transform.parent;
        pose = new EvaluatedCameraPose
        {
            position = parent != null ? parent.TransformPoint(localPosition) : localPosition,
            rotation = parent != null ? parent.rotation * localRotation : localRotation,
            fieldOfView = sourceInitialStateCaptured && camera == sourceStateCamera
                ? sourceInitialFov : camera.fieldOfView
        };
        return true;
    }

    public void SetSelectedFloppy(bool enabled)
    {
        if (CurrentPath.keyframes.Count == 0)
            return;
        var frame = CurrentPath.keyframes[Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1)];
        if (frame.floppy == enabled)
            return;
        if (enabled && selectedKeyframeIndex != CurrentPath.keyframes.Count - 1)
            return;

        ClearFloppyPlaybackLatch();
        var pose = activeCamera != null
            ? new EvaluatedCameraPose
            {
                position = activeCamera.transform.position,
                rotation = activeCamera.transform.rotation
            }
            : EvaluateWorldPathAt(frame.time);
        frame.position = CameraPathCoordinates.ToAbsolutePosition(pose.position);
        frame.rotation = pose.rotation;
        frame.followTarget = false;
        frame.floppy = enabled;
        ResetFollowPoseDamping();
        if (enabled && selectedKeyframeIndex > 0)
        {
            frame.time = Mathf.Max(frame.time, CurrentPath.keyframes[selectedKeyframeIndex - 1].time + 0.001f);
            CurrentPath.duration = Mathf.Max(CurrentPath.duration, frame.time);
        }
        ApplyCurrentPose();
    }

    public void ResetSelectedFollowPosition()
    {
        if (CurrentPath.keyframes == null || CurrentPath.keyframes.Count == 0)
            return;
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1);
        var frame = CurrentPath.keyframes[selectedKeyframeIndex];
        if (!frame.followTarget)
            return;
        var target = ResolveTarget(frame);
        if (target == null || !TryGetOriginalGameViewPose(out var originalPose))
            return;
        frame.position = target.InverseTransformPoint(originalPose.position);
        if (frame.followOrientation)
            frame.rotation = Quaternion.Inverse(target.rotation) * originalPose.rotation;
        frame.fieldOfView = originalPose.fieldOfView;
        ResetFollowPoseDamping();
        ApplyCurrentPose();
    }

    public void SetSelectedLookAtTarget(bool enabled)
    {
        if (CurrentPath.keyframes.Count == 0)
            return;
        var frame = CurrentPath.keyframes[Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1)];
        frame.lookAtTarget = enabled;
        ApplyCurrentPose();
    }

    public List<Transform> ScanSceneTargets()
    {
        scannedTargets.Clear();
        var all = Resources.FindObjectsOfTypeAll<Transform>();
        foreach (var item in all)
        {
            if (item == null || !item.gameObject.activeInHierarchy ||
                !item.gameObject.scene.IsValid() || item.name == "SimpleCamPathPlugin")
                continue;
            scannedTargets.Add(item);
        }
        scannedTargets.Sort((left, right) => string.Compare(GetHierarchyPath(left), GetHierarchyPath(right), StringComparison.OrdinalIgnoreCase));
        resolvedTargets.Clear();
        targetLookupAttempted = false;
        return new List<Transform>(scannedTargets);
    }

    public List<Camera> ScanAvailableCameras()
    {
        scannedCameras.Clear();
        Camera[] cameras;
        try
        {
            cameras = Camera.allCameras;
        }
        catch
        {
            cameras = Resources.FindObjectsOfTypeAll<Camera>();
        }

        foreach (var camera in cameras)
        {
            if (camera == null || !camera.gameObject.activeInHierarchy ||
                !camera.gameObject.scene.IsValid() || camera.gameObject == gameObject ||
                camera.gameObject.name.StartsWith("SimpleCamPath_", StringComparison.Ordinal))
                continue;
            if (!scannedCameras.Contains(camera))
                scannedCameras.Add(camera);
        }
        if (sourceCamera != null && !scannedCameras.Contains(sourceCamera))
            scannedCameras.Add(sourceCamera);
        if (Camera.main != null && !scannedCameras.Contains(Camera.main))
            scannedCameras.Add(Camera.main);

        scannedCameras.Sort((left, right) => string.Compare(GetHierarchyPath(left.transform),
            GetHierarchyPath(right.transform), StringComparison.OrdinalIgnoreCase));
        return new List<Camera>(scannedCameras);
    }

    public void SelectSourceCamera(Camera camera)
    {
        if (camera == null || camera == sourceCamera)
            return;

        var mode = CreationMode;
        if (mode != CameraCreationMode.Off)
        {
            IsPlaying = false;
            RestoreModeCamera();
        }

        sourceCamera = camera;
    sourceCameraManuallySelected = true;
        ResetFollowPoseDamping();
        resolvedTargets.Clear();
        targetLookupAttempted = false;
        if (mode != CameraCreationMode.Off)
        {
            CreationMode = mode;
            RebuildCamera();
            TryCaptureInitialFrame();
        }
    }

    public void ApplyCurrentPose()
    {
        if (CreationMode == CameraCreationMode.Off || activeCamera == null ||
            CurrentPath.keyframes == null || CurrentPath.keyframes.Count == 0)
            return;

        PrepareEvaluationPath(CurrentPath);
        ResolveLookAt(CurrentPath, currentTime, out var lookAtPosition, out var lookAtBlend);
        var useSharedTarget = TryGetSharedFollowTarget(CurrentPath, out var sharedTarget);
        var pathToEvaluate = useSharedTarget ? CurrentPath : evaluationPath;
        var target = useSharedTarget ? sharedTarget : null;
        var linearVelocity = useSharedTarget ? targetLinearVelocity : Vector3.zero;
        var angularVelocity = useSharedTarget ? targetAngularVelocity : Vector3.zero;
        if (useSharedTarget &&
            TryGetTargetRigidbodyVelocity(target, out var rigidbodyLinearVelocity,
                out var rigidbodyAngularVelocity))
        {
            linearVelocity = rigidbodyLinearVelocity;
            angularVelocity = rigidbodyAngularVelocity;
        }
        if (IsPlaying)
        {
            var floppyIndex = CameraPathInterpolation.FindFloppyFrameIndex(pathToEvaluate, currentTime);
            if (floppyIndex >= 0 &&
                (floppyPlaybackLatch == null ||
                 floppyPlaybackLatch.frame != pathToEvaluate.keyframes[floppyIndex]))
            {
                var previousFrame = pathToEvaluate.keyframes[floppyIndex - 1];
                var startPose = CameraPathInterpolation.Evaluate(pathToEvaluate, currentTime,
                    target, linearVelocity, angularVelocity);
                var inheritedTargetVelocity = target == null
                    ? GetFollowTargetVelocityAtFrame(floppyIndex - 1)
                    : Vector3.zero;
                var initialVelocity = startPose.positionVelocity + inheritedTargetVelocity;
                var incomingVelocity = CameraPathInterpolation.GetIncomingVelocity(pathToEvaluate,
                    floppyIndex - 1, target, linearVelocity, angularVelocity) + inheritedTargetVelocity;
                if (currentTime <= previousFrame.time + 0.0001f)
                    initialVelocity = incomingVelocity;
                var latchStartTime = currentTime;
                var latchStartPosition = CameraPathCoordinates.ToAbsolutePosition(startPose.position);
                if (hasLastAppliedPoseTime && lastAppliedPoseTime < currentTime &&
                    currentTime - lastAppliedPoseTime <= 0.5f)
                {
                    if (lastAppliedPoseTime <= previousFrame.time)
                    {
                        initialVelocity = incomingVelocity;
                        var timeToBoundary = Mathf.Max(0f, previousFrame.time - lastAppliedPoseTime);
                        latchStartTime = previousFrame.time;
                        latchStartPosition = CameraPathCoordinates.ToAbsolutePosition(
                            activeCamera.transform.position) + initialVelocity * timeToBoundary;
                    }
                    else
                    {
                        latchStartTime = lastAppliedPoseTime;
                        latchStartPosition = CameraPathCoordinates.ToAbsolutePosition(
                            activeCamera.transform.position);
                    }
                }
                floppyPlaybackLatch = CameraPathInterpolation.CaptureFloppyPlaybackLatch(pathToEvaluate,
                    floppyIndex, latchStartTime, latchStartPosition, initialVelocity, startPose);
            }
        }

        var pose = CameraPathInterpolation.Evaluate(pathToEvaluate, currentTime, target,
            linearVelocity, angularVelocity, floppyPlaybackLatch);
        pose.lookAtBlend = lookAtBlend;
        var rotation = pose.rotation;
        if (pose.lookAtBlend > 0f)
        {
            var direction = lookAtPosition - pose.position;
            if (direction.sqrMagnitude > 0.0001f)
            {
                direction.Normalize();
                var up = Vector3.ProjectOnPlane(Vector3.up, direction);
                if (up.sqrMagnitude < 0.0001f)
                    up = Vector3.ProjectOnPlane(Vector3.forward, direction);
                if (up.sqrMagnitude < 0.0001f)
                    up = Vector3.ProjectOnPlane(pose.rotation * Vector3.up, direction);
                var aimedRotation = Quaternion.LookRotation(direction, up.normalized);
                rotation = Quaternion.Slerp(pose.rotation, aimedRotation, pose.lookAtBlend);
            }
        }
        rotation *= Quaternion.AngleAxis(pose.tilt, Vector3.forward);
        activeCamera.transform.rotation = rotation;
        activeCamera.transform.position = pose.position;
        var fieldOfView = pose.fieldOfView;
        if (TryResolveAutoFov(CurrentPath, currentTime, lookAtPosition, pose.position, fieldOfView,
                out var targetFieldOfView, out var autoFovBlend, out var smoothingTime))
        {
            fieldOfView = SmoothAutoFov(Mathf.Lerp(fieldOfView, targetFieldOfView, autoFovBlend),
                smoothingTime);
        }
        else
        {
            hasSmoothedAutoFov = false;
        }
        activeCamera.fieldOfView = Mathf.Clamp(fieldOfView, 1f, 179f);
        if (CreationMode == CameraCreationMode.ForcedMatrix)
            activeCamera.worldToCameraMatrix = Matrix4x4.TRS(pose.position, rotation, Vector3.one).inverse;
        else
            activeCamera.ResetWorldToCameraMatrix();
        lastAppliedPoseTime = currentTime;
        hasLastAppliedPoseTime = true;
    }

    private void PrepareEvaluationPath(CameraPath path)
    {
        evaluationPath.name = path.name;
        evaluationPath.duration = path.duration;
        evaluationPath.targetPath = "";
        while (evaluationPath.keyframes.Count < path.keyframes.Count)
            evaluationPath.keyframes.Add(new CameraKeyframe());
        while (evaluationPath.keyframes.Count > path.keyframes.Count)
            evaluationPath.keyframes.RemoveAt(evaluationPath.keyframes.Count - 1);
        while (evaluationTargets.Count < path.keyframes.Count)
            evaluationTargets.Add(null);
        while (evaluationTargets.Count > path.keyframes.Count)
            evaluationTargets.RemoveAt(evaluationTargets.Count - 1);
        while (followTargetDampingStates.Count < path.keyframes.Count)
            followTargetDampingStates.Add(new FollowTargetDampingState());
        while (followTargetDampingStates.Count > path.keyframes.Count)
            followTargetDampingStates.RemoveAt(followTargetDampingStates.Count - 1);

        for (var index = 0; index < path.keyframes.Count; index++)
        {
            var source = path.keyframes[index];
            var evaluated = evaluationPath.keyframes[index];
            var target = ResolveTarget(source);
            if (source.followTarget && target == null)
                ClearMissingTarget(source);
            else if (source.followTarget && target != null)
                CacheTargetPose(source, target);
            CopyKeyframe(source, evaluated);
            evaluationTargets[index] = target;
            if (!source.followTarget)
            {
                followTargetDampingStates[index].initialized = false;
                continue;
            }

            if (target != null)
            {
                var dampingState = followTargetDampingStates[index];
                UpdateFollowTargetDamping(dampingState, source, target);
                var worldPosition = target.TransformPoint(source.position);
                var targetOffset = worldPosition - target.position;
                if (source.followOrientation && source.rotationDamping > 0f)
                {
                    targetOffset = dampingState.dampedRotation *
                                   (Quaternion.Inverse(target.rotation) * targetOffset);
                }
                worldPosition = CameraPathCoordinates.ToFloatingOriginPosition(dampingState.dampedPosition) +
                                targetOffset;
                evaluated.position = CameraPathCoordinates.ToAbsolutePosition(worldPosition);
                evaluated.rotation = source.followOrientation
                    ? dampingState.dampedRotation * source.rotation
                    : source.rotation;
                CacheTargetPose(source, evaluated.position, evaluated.rotation);
            }
        }

        if (!HasFollowTarget(path))
            path.targetPath = "";
    }

    private static void CopyKeyframe(CameraKeyframe source, CameraKeyframe destination)
    {
        destination.time = source.time;
        destination.targetPath = source.targetPath;
        destination.position = source.position;
        destination.rotation = source.rotation;
        destination.tilt = source.tilt;
        destination.fieldOfView = source.fieldOfView;
        destination.followTarget = source.followTarget;
        destination.followOrientation = source.followOrientation;
        destination.positionDamping = source.positionDamping;
        destination.rotationDamping = source.rotationDamping;
        destination.hasLastTargetPose = source.hasLastTargetPose;
        destination.lastTargetPosition = source.lastTargetPosition;
        destination.lastTargetRotation = source.lastTargetRotation;
        destination.floppy = source.floppy;
        destination.lookAtTarget = source.lookAtTarget;
        destination.autoFieldOfView = source.autoFieldOfView;
        destination.targetFrameHeight = source.targetFrameHeight;
        destination.autoFovSmoothingTime = source.autoFovSmoothingTime;
        destination.interpolation = source.interpolation;
        destination.easing = source.easing;
        destination.speedMultiplier = source.speedMultiplier;
        destination.smoothness = source.smoothness;
        destination.floppyDeceleration = source.floppyDeceleration;
        destination.floppyKeepVelocity = source.floppyKeepVelocity;
    }

    private void ResolveLookAt(CameraPath path, float time, out Vector3 position, out float blend)
    {
        position = Vector3.zero;
        blend = 0f;
        if (path.keyframes.Count == 0)
            return;

        if (time <= path.keyframes[0].time)
        {
            var target = evaluationTargets[0];
            if (path.keyframes[0].lookAtTarget && target != null)
            {
                position = target.position;
                blend = 1f;
            }
            return;
        }

        var lastIndex = path.keyframes.Count - 1;
        if (time >= path.keyframes[lastIndex].time)
        {
            var target = evaluationTargets[lastIndex];
            if (path.keyframes[lastIndex].lookAtTarget && target != null)
            {
                position = target.position;
                blend = 1f;
            }
            return;
        }

        var index = 0;
        while (index < lastIndex - 1 && time > path.keyframes[index + 1].time)
            index++;
        var startFrame = path.keyframes[index];
        var endFrame = path.keyframes[index + 1];
        var amount = Mathf.Clamp01((time - startFrame.time) /
                                   Mathf.Max(0.0001f, endFrame.time - startFrame.time));
        var startTarget = startFrame.lookAtTarget ? evaluationTargets[index] : null;
        var endTarget = endFrame.lookAtTarget ? evaluationTargets[index + 1] : null;
        var hasStart = startTarget != null;
        var hasEnd = endTarget != null;
        if (hasStart && hasEnd)
            position = Vector3.Lerp(startTarget.position, endTarget.position, amount);
        else if (hasStart)
            position = startTarget.position;
        else if (hasEnd)
            position = endTarget.position;

        blend = Mathf.Lerp(hasStart ? 1f : 0f, hasEnd ? 1f : 0f, amount);
    }

    private bool TryResolveAutoFov(CameraPath path, float time, Vector3 targetPosition, Vector3 cameraPosition,
        float baseFieldOfView, out float fieldOfView, out float blend, out float smoothingTime)
    {
        fieldOfView = baseFieldOfView;
        blend = 0f;
        smoothingTime = 0f;
        if (path.keyframes.Count == 0)
            return false;

        if (time <= path.keyframes[0].time)
            return TryResolveFrameAutoFov(path.keyframes[0], evaluationTargets[0], targetPosition, cameraPosition,
                out fieldOfView, out blend, out smoothingTime);

        var lastIndex = path.keyframes.Count - 1;
        if (time >= path.keyframes[lastIndex].time)
            return TryResolveFrameAutoFov(path.keyframes[lastIndex], evaluationTargets[lastIndex], targetPosition,
                cameraPosition,
                out fieldOfView, out blend, out smoothingTime);

        var index = 0;
        while (index < lastIndex - 1 && time > path.keyframes[index + 1].time)
            index++;
        var amount = Mathf.Clamp01((time - path.keyframes[index].time) /
                                   Mathf.Max(0.0001f, path.keyframes[index + 1].time - path.keyframes[index].time));
        var hasStart = IsAutoFovEnabled(path.keyframes[index], evaluationTargets[index]);
        var hasEnd = IsAutoFovEnabled(path.keyframes[index + 1], evaluationTargets[index + 1]);
        var startWeight = hasStart ? 1f - amount : 0f;
        var endWeight = hasEnd ? amount : 0f;
        blend = startWeight + endWeight;
        if (blend <= 0f)
            return false;

        var frameHeight = 0f;
        var smoothing = 0f;
        if (hasStart)
        {
            frameHeight += path.keyframes[index].targetFrameHeight * startWeight;
            smoothing += path.keyframes[index].autoFovSmoothingTime * startWeight;
        }
        if (hasEnd)
        {
            frameHeight += path.keyframes[index + 1].targetFrameHeight * endWeight;
            smoothing += path.keyframes[index + 1].autoFovSmoothingTime * endWeight;
        }
        frameHeight = Mathf.Clamp(frameHeight / blend, 0.01f, 100f);
        smoothingTime = Mathf.Clamp(smoothing / blend, 0f, 2f);
        fieldOfView = CalculateAutoFov(cameraPosition, targetPosition, frameHeight);
        return true;
    }

    private bool TryResolveFrameAutoFov(CameraKeyframe frame, Transform target, Vector3 targetPosition,
        Vector3 cameraPosition, out float fieldOfView, out float blend, out float smoothingTime)
    {
        fieldOfView = frame.fieldOfView;
        blend = 0f;
        smoothingTime = Mathf.Clamp(frame.autoFovSmoothingTime, 0f, 2f);
        if (!IsAutoFovEnabled(frame, target))
            return false;

        blend = 1f;
        var frameHeight = Mathf.Clamp(frame.targetFrameHeight, 0.01f, 100f);
        fieldOfView = CalculateAutoFov(cameraPosition, targetPosition, frameHeight);
        return true;
    }

    private static bool IsAutoFovEnabled(CameraKeyframe frame, Transform target)
    {
        return frame != null && frame.lookAtTarget && frame.autoFieldOfView && target != null;
    }

    private static float CalculateAutoFov(Vector3 cameraPosition, Vector3 targetPosition, float frameHeight)
    {
        var distance = Vector3.Distance(cameraPosition, targetPosition);
        if (distance <= 0.0001f)
            return 179f;

        return 2f * Mathf.Atan(frameHeight / (2f * distance)) * Mathf.Rad2Deg;
    }

    private float SmoothAutoFov(float targetFieldOfView, float smoothingTime)
    {
        var currentTime = Time.unscaledTime;
        if (!hasSmoothedAutoFov)
        {
            smoothedAutoFov = activeCamera.fieldOfView;
            hasSmoothedAutoFov = true;
            lastAutoFovUpdateTime = currentTime;
        }

        if (smoothingTime <= 0f)
        {
            smoothedAutoFov = targetFieldOfView;
        }
        else
        {
            var deltaTime = Mathf.Max(0f, currentTime - lastAutoFovUpdateTime);
            var amount = 1f - Mathf.Exp(-deltaTime / smoothingTime);
            smoothedAutoFov = Mathf.Lerp(smoothedAutoFov, targetFieldOfView, amount);
        }
        lastAutoFovUpdateTime = currentTime;
        return smoothedAutoFov;
    }

    private EvaluatedCameraPose EvaluateWorldPathAt(float time)
    {
        PrepareEvaluationPath(CurrentPath);
        return CameraPathInterpolation.Evaluate(evaluationPath, time, null);
    }

    private void RebuildCamera()
    {
        RestoreModeCamera();
        if (CreationMode == CameraCreationMode.Off)
            return;

        if (!sourceCameraManuallySelected)
        {
            var mainCamera = Camera.main;
            if (mainCamera != null)
                sourceCamera = mainCamera;
        }
        if (sourceCamera == null)
        {
            sourceCamera = Camera.main;
            if (sourceCamera == null)
                return;
        }

        CaptureSourceCameraState();
        DisableGameCameraControllers();

        if (CreationMode == CameraCreationMode.Gameplay || CreationMode == CameraCreationMode.ForcedMatrix)
        {
            activeCamera = sourceCamera;
            activeCamera.enabled = true;
            activeCamera.ResetWorldToCameraMatrix();
            return;
        }

        var cameraObject = new GameObject(CreationMode == CameraCreationMode.Cloned
            ? "SimpleCamPath_ClonedCamera"
            : "SimpleCamPath_NewCamera");
        DontDestroyOnLoad(cameraObject);
        createdCamera = cameraObject.AddComponent<Camera>();
        if (CreationMode == CameraCreationMode.Cloned)
        {
            createdCamera.CopyFrom(sourceCamera);
            cameraObject.transform.position = sourceCamera.transform.position;
            cameraObject.transform.rotation = sourceCamera.transform.rotation;
            createdCamera.ResetWorldToCameraMatrix();
        }
        else
        {
            cameraObject.transform.position = sourceCamera.transform.position;
            cameraObject.transform.rotation = sourceCamera.transform.rotation;
            createdCamera.clearFlags = sourceCamera.clearFlags;
            createdCamera.backgroundColor = sourceCamera.backgroundColor;
            createdCamera.nearClipPlane = sourceCamera.nearClipPlane;
            createdCamera.farClipPlane = sourceCamera.farClipPlane;
            createdCamera.fieldOfView = sourceCamera.fieldOfView;
            createdCamera.cullingMask = sourceCamera.cullingMask;
            createdCamera.depth = sourceCamera.depth;
        }
        createdCamera.enabled = true;
        sourceCamera.enabled = false;
        activeCamera = createdCamera;
    }

    private void RestoreModeCamera()
    {
        if (createdCamera != null)
        {
            createdCamera.enabled = false;
            Destroy(createdCamera.gameObject);
            createdCamera = null;
        }
        activeCamera = null;
        RestoreSourceCameraState();
    }

    private void OnDestroy()
    {
        Camera.onPreCull -= OnCameraPreCull;
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        DisableCamera();
    }

    private void EnforceCameraOwnership()
    {
        if (activeCamera != null && !activeCamera.enabled)
            activeCamera.enabled = true;
        if (sourceCamera == null)
            return;

        if (activeCamera != sourceCamera && sourceCamera.enabled)
            sourceCamera.enabled = false;
        foreach (var state in sourceControllerStates)
        {
            if (state.Key != null && state.Key.enabled)
                state.Key.enabled = false;
        }
    }

    private void CaptureSourceCameraState()
    {
        if (sourceCamera == null || (sourceInitialStateCaptured && sourceStateCamera == sourceCamera))
            return;

        sourceStateCamera = sourceCamera;
        sourceWasEnabled = sourceCamera.enabled;
        sourceInitialLocalPosition = sourceCamera.transform.localPosition;
        sourceInitialLocalRotation = sourceCamera.transform.localRotation;
        sourceInitialFov = sourceCamera.fieldOfView;
        sourceInitialOrthographic = sourceCamera.orthographic;
        sourceInitialOrthographicSize = sourceCamera.orthographicSize;
        sourceInitialNearClipPlane = sourceCamera.nearClipPlane;
        sourceInitialFarClipPlane = sourceCamera.farClipPlane;
        sourceInitialUsePhysicalProperties = sourceCamera.usePhysicalProperties;
        sourceInitialSensorSize = sourceCamera.sensorSize;
        sourceInitialLensShift = sourceCamera.lensShift;
        sourceInitialFocalLength = sourceCamera.focalLength;
        sourceInitialViewMatrix = sourceCamera.worldToCameraMatrix;
        sourceInitialProjectionMatrix = sourceCamera.projectionMatrix;
        sourceInitialCullingMatrix = sourceCamera.cullingMatrix;
        sourceCamera.ResetWorldToCameraMatrix();
        var defaultViewMatrix = sourceCamera.worldToCameraMatrix;
        sourceHadCustomViewMatrix = MatricesDiffer(sourceInitialViewMatrix, defaultViewMatrix);
        if (sourceHadCustomViewMatrix)
            sourceCamera.worldToCameraMatrix = sourceInitialViewMatrix;
        sourceCamera.ResetProjectionMatrix();
        sourceHadCustomProjectionMatrix = MatricesDiffer(sourceInitialProjectionMatrix, sourceCamera.projectionMatrix);
        if (sourceHadCustomProjectionMatrix)
            sourceCamera.projectionMatrix = sourceInitialProjectionMatrix;
        sourceCamera.ResetCullingMatrix();
        sourceHadCustomCullingMatrix = MatricesDiffer(sourceInitialCullingMatrix, sourceCamera.cullingMatrix);
        if (sourceHadCustomCullingMatrix)
            sourceCamera.cullingMatrix = sourceInitialCullingMatrix;
        sourceInitialStateCaptured = true;
    }

    private void DisableGameCameraControllers()
    {
        sourceControllerStates.Clear();
        if (sourceCamera == null)
            return;

        var components = sourceCamera.GetComponents<Behaviour>();
        foreach (var component in components)
        {
            if (component == null || component == sourceCamera ||
                component.GetType().Name.IndexOf("CinemachineBrain", StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            sourceControllerStates[component] = component.enabled;
            component.enabled = false;
        }
    }

    private void RestoreSourceCameraState()
    {
        var camera = sourceStateCamera;
        foreach (var state in sourceControllerStates)
        {
            if (state.Key != null)
                state.Key.enabled = state.Value;
        }
        sourceControllerStates.Clear();

        if (camera != null && sourceInitialStateCaptured)
        {
            camera.transform.localPosition = sourceInitialLocalPosition;
            camera.transform.localRotation = sourceInitialLocalRotation;
            camera.orthographic = sourceInitialOrthographic;
            camera.orthographicSize = sourceInitialOrthographicSize;
            camera.usePhysicalProperties = sourceInitialUsePhysicalProperties;
            camera.sensorSize = sourceInitialSensorSize;
            camera.lensShift = sourceInitialLensShift;
            camera.focalLength = sourceInitialFocalLength;
            camera.nearClipPlane = sourceInitialNearClipPlane;
            camera.farClipPlane = sourceInitialFarClipPlane;
            camera.fieldOfView = sourceInitialFov;
            if (sourceHadCustomViewMatrix)
                camera.worldToCameraMatrix = sourceInitialViewMatrix;
            else
                camera.ResetWorldToCameraMatrix();
            if (sourceHadCustomProjectionMatrix)
                camera.projectionMatrix = sourceInitialProjectionMatrix;
            else
                camera.ResetProjectionMatrix();
            if (sourceHadCustomCullingMatrix)
                camera.cullingMatrix = sourceInitialCullingMatrix;
            else
                camera.ResetCullingMatrix();
            camera.enabled = sourceWasEnabled;
        }

        sourceStateCamera = null;
        sourceInitialStateCaptured = false;
        sourceHadCustomViewMatrix = false;
        sourceHadCustomProjectionMatrix = false;
        sourceHadCustomCullingMatrix = false;
    }

    private static bool MatricesDiffer(Matrix4x4 left, Matrix4x4 right)
    {
        for (var index = 0; index < 16; index++)
        {
            if (Mathf.Abs(left[index] - right[index]) > 0.0001f)
                return true;
        }
        return false;
    }

    private Transform ResolveTarget(CameraKeyframe frame)
    {
        var targetPath = GetTargetPath(frame);
        if (string.IsNullOrEmpty(targetPath))
            return null;

        if (resolvedTargets.TryGetValue(targetPath, out var cached) &&
            cached != null && cached.gameObject.activeInHierarchy && cached.gameObject.scene.IsValid() &&
            HierarchyPathMatches(cached, targetPath))
            return cached;

        resolvedTargets.Remove(targetPath);
        if (!targetLookupAttempted)
        {
            ScanSceneTargets();
            targetLookupAttempted = true;
        }

        foreach (var item in scannedTargets)
        {
            if (item == null || !item.gameObject.activeInHierarchy || !item.gameObject.scene.IsValid() ||
                !HierarchyPathMatches(item, targetPath))
                continue;
            resolvedTargets[targetPath] = item;
            return item;
        }
        return null;
    }

    private static void CacheTargetPose(CameraKeyframe frame, Transform target)
    {
        if (frame == null || target == null || !frame.followTarget)
            return;

        var position = CameraPathCoordinates.ToAbsolutePosition(target.TransformPoint(frame.position));
        var rotation = frame.followOrientation
            ? target.rotation * frame.rotation
            : frame.rotation;
        CacheTargetPose(frame, position, rotation);
    }

    private static void CacheTargetPose(CameraKeyframe frame, Vector3 absolutePosition, Quaternion worldRotation)
    {
        if (frame == null || !frame.followTarget)
            return;

        frame.lastTargetPosition = absolutePosition;
        frame.lastTargetRotation = worldRotation;
        frame.hasLastTargetPose = true;
    }

    private static void ClearMissingTarget(CameraKeyframe frame)
    {
        if (frame == null)
            return;

        if (frame.hasLastTargetPose)
        {
            frame.position = frame.lastTargetPosition;
            frame.rotation = frame.lastTargetRotation;
        }
        frame.followTarget = false;
        frame.targetPath = "";
        frame.hasLastTargetPose = false;
    }

    private static bool HasFollowTarget(CameraPath path)
    {
        if (path == null || path.keyframes == null)
            return false;

        foreach (var frame in path.keyframes)
        {
            if (frame != null && frame.followTarget)
                return true;
        }
        return false;
    }

    private bool TryGetSharedFollowTarget(CameraPath path, out Transform sharedTarget)
    {
        sharedTarget = null;
        var foundFollowFrame = false;
        foreach (var frame in path.keyframes)
        {
            if (!frame.followTarget)
                continue;

            if (frame.positionDamping > 0f ||
                (frame.followOrientation && frame.rotationDamping > 0f))
            {
                sharedTarget = null;
                return false;
            }

            var target = ResolveTarget(frame);
            if (target == null)
                return false;
            if (!foundFollowFrame)
            {
                sharedTarget = target;
                foundFollowFrame = true;
            }
            else if (sharedTarget != target)
            {
                return false;
            }
        }
        return foundFollowFrame;
    }

    private Transform ResolveFollowTargetAtTime(CameraPath path, float time)
    {
        if (path.keyframes.Count == 0)
            return null;

        var lastIndex = path.keyframes.Count - 1;
        if (time <= path.keyframes[0].time)
            return path.keyframes[0].followTarget ? ResolveTarget(path.keyframes[0]) : null;
        if (time >= path.keyframes[lastIndex].time)
            return path.keyframes[lastIndex].followTarget ? ResolveTarget(path.keyframes[lastIndex]) : null;

        var index = 0;
        while (index < lastIndex - 1 && time > path.keyframes[index + 1].time)
            index++;
        var startFrame = path.keyframes[index];
        var endFrame = path.keyframes[index + 1];
        var amount = Mathf.Clamp01((time - startFrame.time) /
                                   Mathf.Max(0.0001f, endFrame.time - startFrame.time));
        if (startFrame.followTarget && endFrame.followTarget)
            return ResolveTarget(amount < 0.5f ? startFrame : endFrame);
        if (startFrame.followTarget)
            return ResolveTarget(startFrame);
        return endFrame.followTarget ? ResolveTarget(endFrame) : null;
    }

    private void ResetFollowPoseDamping()
    {
        foreach (var state in followTargetDampingStates)
            state.initialized = false;
    }

    private Vector3 GetFollowTargetVelocityAtFrame(int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= CurrentPath.keyframes.Count ||
            frameIndex >= evaluationTargets.Count || frameIndex >= followTargetDampingStates.Count)
            return Vector3.zero;

        var frame = CurrentPath.keyframes[frameIndex];
        var target = evaluationTargets[frameIndex];
        var state = followTargetDampingStates[frameIndex];
        if (!frame.followTarget || target == null || !state.initialized || state.frame != frame)
            return Vector3.zero;

        var worldPoint = CameraPathCoordinates.ToFloatingOriginPosition(
            evaluationPath.keyframes[frameIndex].position);
        var targetPosition = CameraPathCoordinates.ToFloatingOriginPosition(state.dampedPosition);
        var linearVelocity = Vector3.zero;
        var angularVelocity = Vector3.zero;
        if (!TryGetTargetRigidbodyVelocity(target, out linearVelocity, out angularVelocity))
        {
            linearVelocity = frame.positionDamping > 0f
                ? state.dampedPositionVelocity
                : state.sampledLinearVelocity;
            angularVelocity = frame.followOrientation && frame.rotationDamping > 0f
                ? state.dampedAngularVelocity
                : state.sampledAngularVelocity;
        }
        return linearVelocity + Vector3.Cross(angularVelocity, worldPoint - targetPosition);
    }

    private static bool TryGetTargetRigidbodyVelocity(Transform target, out Vector3 linearVelocity,
        out Vector3 angularVelocity)
    {
        linearVelocity = Vector3.zero;
        angularVelocity = Vector3.zero;
        if (target == null)
            return false;

        var rigidbody = target.GetComponent<Rigidbody>();
        if (rigidbody == null)
            rigidbody = target.GetComponentInParent<Rigidbody>();
        if (rigidbody == null)
            return false;

        linearVelocity = rigidbody.linearVelocity;
        angularVelocity = rigidbody.angularVelocity;
        return true;
    }

    private void UpdateFollowTargetDamping(FollowTargetDampingState state, CameraKeyframe frame,
        Transform target)
    {
        var now = Time.unscaledTime;
        var targetPosition = CameraPathCoordinates.ToAbsolutePosition(target.position);
        var targetRotation = target.rotation;
        if (!state.initialized || state.frame != frame || state.target != target)
        {
            var hasInitialVelocity = target == sampledTarget && hasTargetVelocitySample;
            var initialLinearVelocity = hasInitialVelocity
                ? this.targetLinearVelocity
                : Vector3.zero;
            var initialAngularVelocity = hasInitialVelocity
                ? this.targetAngularVelocity
                : Vector3.zero;
            state.frame = frame;
            state.target = target;
            state.sampledPosition = targetPosition;
            state.sampledRotation = targetRotation;
            state.sampledLinearVelocity = initialLinearVelocity;
            state.sampledAngularVelocity = initialAngularVelocity;
            state.dampedPosition = targetPosition;
            state.dampedPositionVelocity = initialLinearVelocity;
            state.dampedRotation = targetRotation;
            state.dampedAngularVelocity = initialAngularVelocity;
            state.sampleTime = now;
            state.hasVelocitySample = hasInitialVelocity;
            state.initialized = true;
            return;
        }

        var deltaTime = now - state.sampleTime;
        if (deltaTime <= 0f)
            return;

        var targetLinearVelocity = (targetPosition - state.sampledPosition) / deltaTime;
        var targetAngularVelocity =
            ToRotationVector(targetRotation * Quaternion.Inverse(state.sampledRotation)) / deltaTime;
        var positionSmoothTime = frame.positionDamping > 0f
            ? Mathf.Max(0.0001f, frame.positionDamping)
            : 0f;
        var rotationSmoothTime = frame.rotationDamping > 0f
            ? Mathf.Max(0.0001f, frame.rotationDamping)
            : 0f;

        if (!state.hasVelocitySample)
        {
            state.dampedPosition = targetPosition;
            state.dampedPositionVelocity = targetLinearVelocity;
            state.dampedRotation = targetRotation;
            state.dampedAngularVelocity = targetAngularVelocity;
            state.sampledLinearVelocity = targetLinearVelocity;
            state.sampledAngularVelocity = targetAngularVelocity;
            state.hasVelocitySample = true;
        }
        else
        {
            if (positionSmoothTime > 0f)
                UpdateDampedVector(ref state.dampedPosition, ref state.dampedPositionVelocity,
                    state.sampledPosition, targetPosition, targetLinearVelocity, positionSmoothTime, deltaTime);
            else
            {
                state.dampedPosition = targetPosition;
                state.dampedPositionVelocity = targetLinearVelocity;
            }

            if (rotationSmoothTime > 0f)
                UpdateDampedRotation(state, state.sampledRotation, targetRotation, targetAngularVelocity,
                    rotationSmoothTime, deltaTime);
            else
            {
                state.dampedRotation = targetRotation;
                state.dampedAngularVelocity = targetAngularVelocity;
            }
        }

        state.sampledPosition = targetPosition;
        state.sampledRotation = targetRotation;
        state.sampledLinearVelocity = targetLinearVelocity;
        state.sampledAngularVelocity = targetAngularVelocity;
        state.sampleTime = now;
    }

    private static void UpdateDampedVector(ref Vector3 dampedPosition, ref Vector3 dampedVelocity,
        Vector3 sampledTargetPosition, Vector3 targetPosition, Vector3 targetVelocity,
        float smoothTime, float deltaTime)
    {
        var omega = 2f / smoothTime;
        var positionError = dampedPosition - sampledTargetPosition;
        var velocityError = dampedVelocity - targetVelocity;
        var temp = (velocityError + omega * positionError) * deltaTime;
        var decay = Mathf.Exp(-omega * deltaTime);
        dampedPosition = targetPosition + (positionError + temp) * decay;
        dampedVelocity = targetVelocity + (velocityError - omega * temp) * decay;
    }

    private static void UpdateDampedRotation(FollowTargetDampingState state, Quaternion sampledTargetRotation,
        Quaternion targetRotation, Vector3 targetAngularVelocity, float smoothTime, float deltaTime)
    {
        var omega = 2f / smoothTime;
        var rotationError = ToRotationVector(state.dampedRotation * Quaternion.Inverse(sampledTargetRotation));
        var angularVelocityError = state.dampedAngularVelocity - targetAngularVelocity;
        var temp = (angularVelocityError + omega * rotationError) * deltaTime;
        var decay = Mathf.Exp(-omega * deltaTime);
        var dampedRotationError = (rotationError + temp) * decay;
        state.dampedAngularVelocity = targetAngularVelocity + (angularVelocityError - omega * temp) * decay;
        state.dampedRotation = FromRotationVector(dampedRotationError) * targetRotation;
    }

    private static Vector3 ToRotationVector(Quaternion rotation)
    {
        rotation.ToAngleAxis(out var angle, out var axis);
        if (angle > 180f)
            angle -= 360f;
        if (Mathf.Abs(angle) <= 0.0001f || axis.sqrMagnitude <= 0.0001f)
            return Vector3.zero;
        return axis.normalized * (angle * Mathf.Deg2Rad);
    }

    private static Quaternion FromRotationVector(Vector3 rotationVector)
    {
        var angle = rotationVector.magnitude;
        return angle <= 0.0001f
            ? Quaternion.identity
            : Quaternion.AngleAxis(angle * Mathf.Rad2Deg, rotationVector / angle);
    }

    private void UpdateTargetMotionSample()
    {
        var path = CurrentPath;
        foreach (var frame in path.keyframes)
        {
            if (frame == null || !frame.followTarget)
                continue;

            var frameTarget = ResolveTarget(frame);
            if (frameTarget == null)
                ClearMissingTarget(frame);
            else
                CacheTargetPose(frame, frameTarget);
        }
        if (!HasFollowTarget(path))
            path.targetPath = "";

        var target = ResolveFollowTargetAtTime(path, currentTime);
        var sampleTime = Time.unscaledTime;
        if (target == null)
        {
            sampledTarget = null;
            hasTargetMotionSample = false;
            hasTargetVelocitySample = false;
            targetLinearVelocity = Vector3.zero;
            targetAngularVelocity = Vector3.zero;
            return;
        }

        if (TryGetTargetRigidbodyVelocity(target, out var rigidbodyLinearVelocity,
                out var rigidbodyAngularVelocity))
        {
            sampledTarget = target;
            sampledTargetAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(target.position);
            sampledTargetRotation = target.rotation;
            sampledTargetTime = sampleTime;
            hasTargetMotionSample = true;
            hasTargetVelocitySample = true;
            targetLinearVelocity = rigidbodyLinearVelocity;
            targetAngularVelocity = rigidbodyAngularVelocity;
            return;
        }

        if (!hasTargetMotionSample || sampledTarget != target)
        {
            sampledTarget = target;
            sampledTargetAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(target.position);
            sampledTargetRotation = target.rotation;
            sampledTargetTime = sampleTime;
            hasTargetMotionSample = true;
            hasTargetVelocitySample = false;
            targetLinearVelocity = Vector3.zero;
            targetAngularVelocity = Vector3.zero;
            return;
        }

        var deltaTime = sampleTime - sampledTargetTime;
        if (deltaTime > 0.0001f && deltaTime <= 0.5f)
        {
            hasTargetVelocitySample = true;
            var targetAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(target.position);
            targetLinearVelocity = (targetAbsolutePosition - sampledTargetAbsolutePosition) / deltaTime;
            var deltaRotation = target.rotation * Quaternion.Inverse(sampledTargetRotation);
            deltaRotation.ToAngleAxis(out var angle, out var axis);
            if (angle > 180f)
                angle -= 360f;
            targetAngularVelocity = axis.sqrMagnitude > 0.0001f
                ? axis.normalized * (angle * Mathf.Deg2Rad / deltaTime)
                : Vector3.zero;
        }
        else
        {
            hasTargetVelocitySample = false;
            targetLinearVelocity = Vector3.zero;
            targetAngularVelocity = Vector3.zero;
        }

        sampledTargetAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(target.position);
        sampledTargetRotation = target.rotation;
        sampledTargetTime = sampleTime;
    }

    private CameraKeyframe CaptureCurrentKeyframe()
    {
        return CaptureCameraKeyframe(activeCamera);
    }

    private static void NormalizeFloppyFrames(CameraPath path)
    {
        for (var index = 0; index < path.keyframes.Count - 1; index++)
            path.keyframes[index].floppy = false;

        var lastIndex = path.keyframes.Count - 1;
        if (lastIndex > 0 && path.keyframes[lastIndex].floppy)
            path.keyframes[lastIndex].time = Mathf.Max(path.keyframes[lastIndex].time,
                path.keyframes[lastIndex - 1].time + 0.001f);
        if (lastIndex >= 0)
            path.duration = Mathf.Max(path.duration, path.keyframes[lastIndex].time);
    }

    private CameraKeyframe CaptureCameraKeyframe(Camera camera, CameraKeyframe template = null)
    {
        var frame = new CameraKeyframe { time = currentTime };
        if (camera == null)
            return frame;
        var previousFrame = template ?? GetSelectedKeyframe();
        frame.targetPath = GetTargetPath(previousFrame);
        var target = ResolveTarget(previousFrame);
        frame.followTarget = target != null && previousFrame != null && previousFrame.followTarget;
        frame.followOrientation = previousFrame == null || previousFrame.followOrientation;
        frame.floppy = previousFrame != null && previousFrame.floppy;
        if (frame.floppy)
            frame.followTarget = false;
        frame.lookAtTarget = previousFrame != null && previousFrame.lookAtTarget;
        frame.autoFieldOfView = previousFrame != null && previousFrame.autoFieldOfView;
        if (previousFrame != null)
        {
            frame.positionDamping = previousFrame.positionDamping;
            frame.rotationDamping = previousFrame.rotationDamping;
            frame.targetFrameHeight = previousFrame.targetFrameHeight;
            frame.autoFovSmoothingTime = previousFrame.autoFovSmoothingTime;
            frame.floppyKeepVelocity = previousFrame.floppyKeepVelocity;
            frame.floppyDeceleration = previousFrame.floppyDeceleration;
        }
        if (frame.followTarget)
        {
            frame.position = target.InverseTransformPoint(camera.transform.position);
            frame.rotation = frame.followOrientation
                ? Quaternion.Inverse(target.rotation) * camera.transform.rotation
                : camera.transform.rotation;
            CacheTargetPose(frame, target);
        }
        else
        {
            frame.position = CameraPathCoordinates.ToAbsolutePosition(camera.transform.position);
            frame.rotation = camera.transform.rotation;
        }
        frame.fieldOfView = camera.fieldOfView;
        return frame;
    }

    private void TryCaptureInitialFrame()
    {
        if (!needsInitialFrameCapture || sourceCamera == null || CurrentPath.keyframes.Count == 0)
            return;
        var frame = CaptureCameraKeyframe(sourceCamera);
        frame.time = 0f;
        CurrentPath.keyframes[0] = frame;
        needsInitialFrameCapture = false;
    }

    private void CaptureGameViewAsStartFrame(Camera gameViewCamera)
    {
        if (gameViewCamera == null || CurrentPath.keyframes == null || CurrentPath.keyframes.Count == 0)
            return;

        var frame = CurrentPath.keyframes[0];
        frame.time = 0f;
        var target = ResolveTarget(frame);
        if (frame.followTarget && target != null)
        {
            frame.position = target.InverseTransformPoint(gameViewCamera.transform.position);
            frame.rotation = frame.followOrientation
                ? Quaternion.Inverse(target.rotation) * gameViewCamera.transform.rotation
                : gameViewCamera.transform.rotation;
            CacheTargetPose(frame, target);
        }
        else
        {
            frame.followTarget = false;
            frame.position = CameraPathCoordinates.ToAbsolutePosition(gameViewCamera.transform.position);
            frame.rotation = gameViewCamera.transform.rotation;
        }
        frame.fieldOfView = gameViewCamera.fieldOfView;
        currentTime = 0f;
        ResetFollowPoseDamping();
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1);
        ClearFloppyPlaybackLatch();
        ApplyCurrentPose();
    }

    private void HandleKeyboardControls(Vector2 mouseDelta, bool isMouseDragging)
    {
        var forward = (CameraPathInputInterceptor.GetKey(KeyCode.W) ? 1f : 0f) - (CameraPathInputInterceptor.GetKey(KeyCode.S) ? 1f : 0f);
        var side = (CameraPathInputInterceptor.GetKey(KeyCode.D) ? 1f : 0f) - (CameraPathInputInterceptor.GetKey(KeyCode.A) ? 1f : 0f);
        var vertical = (CameraPathInputInterceptor.GetKey(KeyCode.E) ? 1f : 0f) - (CameraPathInputInterceptor.GetKey(KeyCode.Q) ? 1f : 0f);
        var rotationZ = (CameraPathInputInterceptor.GetKey(KeyCode.X) ? 1f : 0f) - (CameraPathInputInterceptor.GetKey(KeyCode.Z) ? 1f : 0f);
        var fov = (CameraPathInputInterceptor.GetKey(KeyCode.Equals) ? 1f : 0f) - (CameraPathInputInterceptor.GetKey(KeyCode.Minus) ? 1f : 0f);
        var movementInput = new Vector3(side, vertical, forward);
        var hasMovementInput = movementInput.sqrMagnitude > 0f;
        var shiftPressed = CameraPathInputInterceptor.GetKey(KeyCode.LeftShift);
        var maxSpeed = shiftPressed ? 200f : 8f;
        var acceleration = shiftPressed ? maxSpeed / 2.5f : maxSpeed / 0.9f;
        var deacceleration =  200f / 0.3f;
        if (hasMovementInput)
        {
            var movementDirection = activeCamera.transform.forward * forward +
                                    activeCamera.transform.right * side +
                                    Vector3.up * vertical;
            movementDirection.Normalize();
            var directionChanged = movementInput != previousKeyboardMovementInput;
            var mouseLookChanged = isMouseDragging && mouseDelta.sqrMagnitude > 0f;
            if (keyboardMovementSpeed == 0f || directionChanged || mouseLookChanged)
                keyboardMovementDirection = movementDirection;

            if (keyboardMovementSpeed > maxSpeed)
                acceleration = deacceleration;
            keyboardMovementSpeed = Mathf.MoveTowards(
                keyboardMovementSpeed, maxSpeed, acceleration * Time.unscaledDeltaTime);
            keyboardMovementAcceleration = acceleration;
            previousKeyboardMovementInput = movementInput;
        }
        else
        {
            keyboardMovementSpeed = Mathf.MoveTowards(
                keyboardMovementSpeed, 0f, deacceleration * Time.unscaledDeltaTime);
            previousKeyboardMovementInput = Vector3.zero;
            if (keyboardMovementSpeed == 0f)
                keyboardMovementDirection = Vector3.zero;
        }
        if (!hasMovementInput && keyboardMovementSpeed == 0f && rotationZ == 0f && fov == 0f &&
            (!isMouseDragging || mouseDelta.sqrMagnitude == 0f))
            return;

        var frame = GetOrCreateCurrentKeyframe();
        var speed = keyboardMovementSpeed;
        var displacement = keyboardMovementDirection * (speed * Time.unscaledDeltaTime);
        var target = ResolveTarget(frame);
        frame.position += frame.followTarget && target != null
            ? target.InverseTransformVector(displacement)
            : displacement;
        if (isMouseDragging)
        {
            var worldRotation = frame.followTarget && frame.followOrientation && target != null
                ? target.rotation * frame.rotation
                : frame.rotation;
            worldRotation = Quaternion.AngleAxis(mouseDelta.x * MouseLookSensitivity, Vector3.up) * worldRotation;
            worldRotation = Quaternion.AngleAxis(-mouseDelta.y * MouseLookSensitivity,
                worldRotation * Vector3.right) * worldRotation;
            frame.rotation = frame.followTarget && frame.followOrientation && target != null
                ? Quaternion.Inverse(target.rotation) * worldRotation
                : worldRotation;
        }
        var euler = frame.rotation.eulerAngles;
        euler.z += rotationZ * (60f * Time.unscaledDeltaTime);
        frame.rotation = Quaternion.Euler(euler);
        frame.fieldOfView = Mathf.Clamp(frame.fieldOfView - fov * 35f * Time.unscaledDeltaTime, 1f, 179f);
        CurrentPath.duration = Mathf.Max(CurrentPath.duration, currentTime);
    }

    private void ResetKeyboardMovement()
    {
        keyboardMovementSpeed = 0f;
        keyboardMovementAcceleration = 0f;
        keyboardMovementDirection = Vector3.zero;
        previousKeyboardMovementInput = Vector3.zero;
    }

    private CameraKeyframe GetOrCreateCurrentKeyframe()
    {
        if (CurrentPath.keyframes.Count == 0)
        {
            AddKeyframe();
            return CurrentPath.keyframes[0];
        }
        selectedKeyframeIndex = Mathf.Clamp(selectedKeyframeIndex, 0, CurrentPath.keyframes.Count - 1);
        return CurrentPath.keyframes[selectedKeyframeIndex];
    }

    private static string GetHierarchyPath(Transform item)
    {
        var segments = new Stack<string>();
        while (item != null)
        {
            segments.Push(item.name);
            item = item.parent;
        }

        var builder = new StringBuilder();
        while (segments.Count > 0)
        {
            if (builder.Length > 0)
                builder.Append('/');
            builder.Append(segments.Pop());
        }
        return builder.ToString();
    }

    private static bool HierarchyPathMatches(Transform item, string targetPath)
    {
        if (item == null || string.IsNullOrEmpty(targetPath))
            return false;

        var end = targetPath.Length;
        while (item != null)
        {
            var separator = end > 0 ? targetPath.LastIndexOf('/', end - 1) : -1;
            var segmentStart = separator + 1;
            var name = item.name;
            var segmentLength = end - segmentStart;
            if (segmentLength != name.Length ||
                string.Compare(targetPath, segmentStart, name, 0, segmentLength, StringComparison.Ordinal) != 0)
                return false;

            item = item.parent;
            if (item == null)
                return separator < 0;
            if (separator < 0)
                return false;
            end = separator;
        }
        return false;
    }
}