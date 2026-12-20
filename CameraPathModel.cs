using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleCamPathPlugin;

public enum CameraCreationMode
{
    ForcedMatrix,
    Cloned,
    Gameplay,
    New,
    Off
}

public enum PathInterpolation
{
    Hold,
    Linear,
    Bezier,
    Easing,
    Smooth
}

public enum EaseType
{
    Sine,
    Quad,
    Cubic,
    Quart,
    Quint,
    Expo,
    Circ
}

[Serializable]
public sealed class CameraKeyframe
{
    public float time;
    public string targetPath = "";
    public Vector3 position;
    public Quaternion rotation = Quaternion.identity;
    public float tilt;
    public float fieldOfView = 60f;
    public bool followTarget;
    public bool followOrientation = true;
    public float positionDamping;
    public float rotationDamping;
    [NonSerialized] public bool hasLastTargetPose;
    [NonSerialized] public Vector3 lastTargetPosition;
    [NonSerialized] public Quaternion lastTargetRotation = Quaternion.identity;
    public bool floppy;
    public bool lookAtTarget;
    public bool autoFieldOfView;
    public float targetFrameHeight = 0.1f;
    public float autoFovSmoothingTime = 0.25f;
    public PathInterpolation interpolation = PathInterpolation.Smooth;
    public EaseType easing = EaseType.Sine;
    public float speedMultiplier = 1f;
    public float smoothness = 1f;
    public float floppyDeceleration = 1f;
    public bool floppyKeepVelocity;
}

[Serializable]
public sealed class CameraPath
{
    public string name = "Camera Path";
    public string targetPath = "";
    public float duration = 10f;
    public List<CameraKeyframe> keyframes = new List<CameraKeyframe>();
}

[Serializable]
public sealed class CameraPathFile
{
    public CameraPath path;
    public List<CameraPath> paths = new List<CameraPath>();
}

public struct EvaluatedCameraPose
{
    public Vector3 position;
    public Vector3 positionVelocity;
    public Quaternion rotation;
    public float tilt;
    public float fieldOfView;
    public bool followTarget;
    public float lookAtBlend;
    public bool isFloppy;
}