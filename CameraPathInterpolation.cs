using System;
using System.Collections.Generic;
using UnityEngine;

namespace SimpleCamPathPlugin;

internal sealed class FloppyPlaybackLatch
{
    public int frameIndex;
    public CameraKeyframe frame;
    public float startTime;
    public Vector3 startPosition;
    public Vector3 initialVelocity;
    public Quaternion rotation;
    public float tilt;
    public float fieldOfView;
}

internal static class CameraPathInterpolation
{
    public static EvaluatedCameraPose Evaluate(CameraPath path, float time, Transform target,
        Vector3 targetLinearVelocity = default(Vector3), Vector3 targetAngularVelocity = default(Vector3),
        FloppyPlaybackLatch floppyLatch = null)
    {
        if (path.keyframes.Count == 0)
            return new EvaluatedCameraPose { rotation = Quaternion.identity, fieldOfView = 60f };

        if (floppyLatch != null && floppyLatch.frameIndex > 0 &&
            floppyLatch.frameIndex < path.keyframes.Count &&
            path.keyframes[floppyLatch.frameIndex] == floppyLatch.frame &&
            time >= floppyLatch.startTime)
            return EvaluateFloppyLatch(path, floppyLatch, time, target);

        if (time <= path.keyframes[0].time)
        {
            var firstPose = ResolveFrame(path, 0, target, targetLinearVelocity, targetAngularVelocity);
            if (path.keyframes.Count > 1 && !path.keyframes[1].floppy &&
                path.keyframes[0].interpolation == PathInterpolation.Smooth)
                InterpolateSmoothPosition(path, 0, 0f, target, targetLinearVelocity, targetAngularVelocity,
                    out firstPose.positionVelocity);
            return firstPose;
        }
        if (time >= path.keyframes[path.keyframes.Count - 1].time)
        {
            var lastIndex = path.keyframes.Count - 1;
            var lastPose = ResolveFrame(path, lastIndex, target, targetLinearVelocity, targetAngularVelocity, time);
            if (!path.keyframes[lastIndex].floppy && lastIndex > 0 &&
                path.keyframes[lastIndex - 1].interpolation == PathInterpolation.Smooth)
                lastPose.positionVelocity = GetIncomingVelocity(path, lastIndex, target,
                    targetLinearVelocity, targetAngularVelocity);
            return lastPose;
        }

        var index = 0;
        while (index < path.keyframes.Count - 2 && time > path.keyframes[index + 1].time)
            index++;

        var start = path.keyframes[index];
        var end = path.keyframes[index + 1];
        if (end.floppy)
            return ResolveFrame(path, index + 1, target, targetLinearVelocity, targetAngularVelocity, time);

        var span = Mathf.Max(0.0001f, end.time - start.time);
        var amount = Mathf.Clamp01((time - start.time) / span);
        var followChanges = start.followTarget != end.followTarget;
        var lookAtChanges = start.lookAtTarget != end.lookAtTarget;
        if (start.interpolation == PathInterpolation.Hold && !followChanges && !lookAtChanges)
            return ResolveFrame(path, index, target);

        if (start.interpolation == PathInterpolation.Easing)
            amount = Ease(amount, start.easing);

        var startPose = ResolveFrame(path, index, target);
        var endPose = ResolveFrame(path, index + 1, target);
        var sameCoordinateSpace = !start.floppy && !end.floppy && start.followTarget == end.followTarget &&
                                  (!start.followTarget || target != null);

        Vector3 position;
        var positionVelocity = Vector3.zero;
        Quaternion rotation;
        if (start.interpolation == PathInterpolation.Smooth)
        {
            position = InterpolateSmoothPosition(path, index, amount, target, targetLinearVelocity,
                targetAngularVelocity, out positionVelocity);
            rotation = InterpolateSmoothRotation(path, index, amount, target);
        }
        else if (sameCoordinateSpace)
        {
            position = InterpolatePosition(path.keyframes, index, amount, start.interpolation);
            rotation = InterpolateRotation(path.keyframes, index, amount, start.interpolation);
            if (start.followTarget)
            {
                position = target.TransformPoint(position);
                if (start.followOrientation && end.followOrientation)
                {
                    rotation = target.rotation * rotation;
                }
                else
                {
                    var previousPose = index > 0 ? Resolve(path.keyframes[index - 1], target) : startPose;
                    var nextPose = index + 2 < path.keyframes.Count
                        ? Resolve(path.keyframes[index + 2], target)
                        : endPose;
                    rotation = InterpolateRotation(path.keyframes, index, amount, start.interpolation,
                        startPose.rotation, endPose.rotation, previousPose.rotation, nextPose.rotation);
                }
            }
        }
        else
        {
            var previousPose = index > 0 ? Resolve(path.keyframes[index - 1], target) : startPose;
            var nextPose = index + 2 < path.keyframes.Count
                ? Resolve(path.keyframes[index + 2], target)
                : endPose;
            if (start.interpolation == PathInterpolation.Hold && followChanges)
            {
                position = Vector3.Lerp(startPose.position, endPose.position, amount);
                rotation = Quaternion.Slerp(startPose.rotation, endPose.rotation, amount);
            }
            else
            {
                position = InterpolatePosition(path.keyframes, index, amount, start.interpolation,
                    startPose.position, endPose.position, previousPose.position, nextPose.position);
                rotation = InterpolateRotation(path.keyframes, index, amount, start.interpolation,
                    startPose.rotation, endPose.rotation, previousPose.rotation, nextPose.rotation);
            }
        }

        var lookAtBlend = Mathf.Lerp(start.lookAtTarget ? 1f : 0f, end.lookAtTarget ? 1f : 0f, amount);
        var smooth = start.interpolation == PathInterpolation.Smooth;
        return new EvaluatedCameraPose
        {
            position = position,
            positionVelocity = positionVelocity,
            rotation = rotation,
            tilt = smooth
                ? InterpolateSmoothScalar(path, index, amount, frame => frame.tilt, true)
                : Mathf.LerpAngle(start.tilt, end.tilt, amount),
            fieldOfView = smooth
                ? InterpolateSmoothScalar(path, index, amount, frame => frame.fieldOfView, false)
                : Mathf.Lerp(start.fieldOfView, end.fieldOfView, amount),
            followTarget = start.followTarget == end.followTarget
                ? start.followTarget
                : amount < 0.5f ? start.followTarget : end.followTarget,
            lookAtBlend = lookAtBlend
        };
    }

    public static int FindFloppyFrameIndex(CameraPath path, float time)
    {
        for (var index = 1; index < path.keyframes.Count; index++)
        {
            if (path.keyframes[index].floppy && time >= path.keyframes[index - 1].time)
                return index;
        }
        return -1;
    }

    public static FloppyPlaybackLatch CaptureFloppyPlaybackLatch(CameraPath path, int frameIndex, float startTime,
        Vector3 startPosition, Vector3 initialVelocity, EvaluatedCameraPose startPose)
    {
        var frame = path.keyframes[frameIndex];

        return new FloppyPlaybackLatch
        {
            frameIndex = frameIndex,
            frame = frame,
            startTime = startTime,
            startPosition = startPosition,
            initialVelocity = initialVelocity,
            rotation = startPose.rotation,
            tilt = startPose.tilt,
            fieldOfView = startPose.fieldOfView
        };
    }

    private static EvaluatedCameraPose EvaluateFloppyLatch(CameraPath path, FloppyPlaybackLatch latch, float time,
        Transform target)
    {
        var frame = path.keyframes[latch.frameIndex];
        var speed = latch.initialVelocity.magnitude;
        if (frame.floppyKeepVelocity)
        {
            var keepElapsed = Mathf.Max(0f, time - latch.startTime);
            var keepAbsolutePosition = latch.startPosition + latch.initialVelocity * keepElapsed;
            return new EvaluatedCameraPose
            {
                position = CameraPathCoordinates.ToFloatingOriginPosition(keepAbsolutePosition),
                positionVelocity = latch.initialVelocity,
                rotation = latch.rotation,
                tilt = latch.tilt,
                fieldOfView = latch.fieldOfView,
                followTarget = false,
                lookAtBlend = frame.lookAtTarget && target != null ? 1f : 0f,
                isFloppy = true
            };
        }
        var availableTime = Mathf.Max(0f, frame.time - latch.startTime);
        var minimumDeceleration = availableTime > 0f ? speed / availableTime : 0f;
        var deceleration = Mathf.Max(Mathf.Max(0f, frame.floppyDeceleration), minimumDeceleration);
        var elapsed = Mathf.Max(0f, time - latch.startTime);
        var movingTime = deceleration > 0f && speed > 0f ? Mathf.Min(elapsed, speed / deceleration) : elapsed;
        var acceleration = speed > 0f && deceleration > 0f
            ? -latch.initialVelocity.normalized * deceleration
            : Vector3.zero;
        var remainingSpeed = Mathf.Max(0f, speed - deceleration * movingTime);
        var displacement = latch.initialVelocity * movingTime +
                           0.5f * acceleration * movingTime * movingTime;
        var absolutePosition = latch.startPosition + displacement;

        return new EvaluatedCameraPose
        {
            position = CameraPathCoordinates.ToFloatingOriginPosition(absolutePosition),
            positionVelocity = speed > 0f ? latch.initialVelocity.normalized * remainingSpeed : Vector3.zero,
            rotation = latch.rotation,
            tilt = latch.tilt,
            fieldOfView = latch.fieldOfView,
            followTarget = false,
            lookAtBlend = frame.lookAtTarget && target != null ? 1f : 0f,
            isFloppy = true
        };
    }

    private static EvaluatedCameraPose ResolveFrame(CameraPath path, int index, Transform target,
        Vector3 targetLinearVelocity = default(Vector3), Vector3 targetAngularVelocity = default(Vector3),
        float time = float.NaN)
    {
        var frame = path.keyframes[index];
        var pose = Resolve(frame, target);
        if (!frame.floppy)
            return pose;

        pose.isFloppy = true;
        pose.followTarget = false;
        pose.position = CameraPathCoordinates.ToFloatingOriginPosition(frame.position);
        pose.positionVelocity = Vector3.zero;
        if (index == 0)
            return pose;

        var previousPose = ResolveFrame(path, index - 1, target, targetLinearVelocity, targetAngularVelocity);
        var startFrame = path.keyframes[index - 1];
        var incomingWorldVelocity = GetIncomingVelocity(path, index - 1, target,
            targetLinearVelocity, targetAngularVelocity);
        var targetPointVelocity = startFrame.followTarget && target != null
            ? GetTargetPointVelocity(target, target.TransformPoint(startFrame.position),
                targetLinearVelocity, targetAngularVelocity)
            : Vector3.zero;
        var initialPathVelocity = incomingWorldVelocity - targetPointVelocity;
        var absoluteStartPosition = CameraPathCoordinates.ToAbsolutePosition(previousPose.position);
        EvaluateFloppyMotion(path, index, float.IsNaN(time) ? frame.time : time, absoluteStartPosition,
            initialPathVelocity, out pose.position, out pose.positionVelocity);
        pose.positionVelocity += targetPointVelocity;
        pose.position = CameraPathCoordinates.ToFloatingOriginPosition(pose.position);
        pose.rotation = previousPose.rotation;
        pose.tilt = previousPose.tilt;
        pose.fieldOfView = previousPose.fieldOfView;
        pose.lookAtBlend = frame.lookAtTarget && target != null ? 1f : 0f;
        return pose;
    }

    private static void EvaluateFloppyMotion(CameraPath path, int endIndex, float time, Vector3 startPosition,
        Vector3 initialVelocity, out Vector3 position, out Vector3 velocity)
    {
        var startIndex = endIndex - 1;
        var endFrame = path.keyframes[endIndex];
        var startFrame = path.keyframes[startIndex];
        var elapsed = Mathf.Clamp(time - startFrame.time, 0f, Mathf.Max(0f, endFrame.time - startFrame.time));
        if (endFrame.floppyKeepVelocity)
        {
            position = startPosition + initialVelocity * elapsed;
            velocity = initialVelocity;
            return;
        }

        var speed = initialVelocity.magnitude;
        var availableTime = Mathf.Max(0f, endFrame.time - startFrame.time);
        var minimumDeceleration = availableTime > 0f ? speed / availableTime : 0f;
        var deceleration = Mathf.Max(Mathf.Max(0f, endFrame.floppyDeceleration), minimumDeceleration);
        var movingTime = deceleration > 0f && speed > 0f ? Mathf.Min(elapsed, speed / deceleration) : elapsed;
        var acceleration = speed > 0f && deceleration > 0f
            ? -initialVelocity.normalized * deceleration
            : Vector3.zero;
        position = startPosition + initialVelocity * movingTime +
                   0.5f * acceleration * movingTime * movingTime;
        var remainingSpeed = Mathf.Max(0f, speed - deceleration * movingTime);
        velocity = speed > 0f ? initialVelocity.normalized * remainingSpeed : Vector3.zero;
    }

    private static Vector3 GetVelocityBeforeFrame(CameraPath path, int frameIndex, Transform target,
        Vector3 targetLinearVelocity, Vector3 targetAngularVelocity)
    {
        var frame = path.keyframes[frameIndex];
        if (frameIndex <= 0)
        {
            return frame.followTarget && target != null
                ? GetTargetPointVelocity(target, target.TransformPoint(frame.position),
                    targetLinearVelocity, targetAngularVelocity)
                : Vector3.zero;
        }

        var previousFrame = path.keyframes[frameIndex - 1];
        var span = frame.time - previousFrame.time;
        if (span <= 0.0001f)
            return Vector3.zero;
        if (previousFrame.interpolation == PathInterpolation.Hold &&
            previousFrame.followTarget == frame.followTarget &&
            previousFrame.lookAtTarget == frame.lookAtTarget)
        {
            return frame.followTarget && target != null
                ? GetTargetPointVelocity(target, target.TransformPoint(frame.position),
                    targetLinearVelocity, targetAngularVelocity)
                : Vector3.zero;
        }

        var sampleSpan = Mathf.Min(0.01f, span * 0.5f);
        var framePosition = ResolveFrame(path, frameIndex, target).position;
        var earlierPosition = Evaluate(path, frame.time - sampleSpan, target,
            targetLinearVelocity, targetAngularVelocity).position;
        var frameAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(framePosition);
        var earlierAbsolutePosition = CameraPathCoordinates.ToAbsolutePosition(earlierPosition);
        var velocity = (frameAbsolutePosition - earlierAbsolutePosition) / sampleSpan;
        if (frame.followTarget && target != null)
            velocity += GetTargetPointVelocity(target, framePosition, targetLinearVelocity, targetAngularVelocity);
        return velocity;
    }

    public static Vector3 GetIncomingVelocity(CameraPath path, int frameIndex, Transform target,
        Vector3 targetLinearVelocity = default(Vector3), Vector3 targetAngularVelocity = default(Vector3))
    {
        if (frameIndex <= 0)
        {
            var firstFrame = path.keyframes[0];
            return firstFrame.followTarget && target != null
                ? GetTargetPointVelocity(target, target.TransformPoint(firstFrame.position),
                    targetLinearVelocity, targetAngularVelocity)
                : Vector3.zero;
        }

        var startIndex = frameIndex - 1;
        var startFrame = path.keyframes[startIndex];
        var endFrame = path.keyframes[frameIndex];
        var span = endFrame.time - startFrame.time;
        if (span <= 0.0001f)
            return Vector3.zero;

        if (startFrame.interpolation == PathInterpolation.Smooth && endFrame.followTarget && target != null)
        {
            var relativeVelocity = target.TransformVector(GetFollowRelativeTangent(path, frameIndex));
            var followedPosition = target.TransformPoint(endFrame.position);
            return relativeVelocity + GetTargetPointVelocity(target, followedPosition,
                targetLinearVelocity, targetAngularVelocity);
        }

        if (startFrame.interpolation == PathInterpolation.Smooth)
            return GetPositionTangent(path, frameIndex, target);

        var start = ResolveFrame(path, startIndex, target).position;
        var end = ResolveFrame(path, frameIndex, target).position;
        if (startFrame.interpolation == PathInterpolation.Hold &&
            startFrame.followTarget == endFrame.followTarget &&
            startFrame.lookAtTarget == endFrame.lookAtTarget)
            return AddTargetPointVelocity(Vector3.zero, startFrame, endFrame, target,
                targetLinearVelocity, targetAngularVelocity);

        if (startFrame.interpolation == PathInterpolation.Easing)
        {
            const float sampleAmount = 0.001f;
            var easingSlope = (1f - Ease(1f - sampleAmount, startFrame.easing)) /
                              (sampleAmount * span);
            var absoluteStart = CameraPathCoordinates.ToAbsolutePosition(start);
            var absoluteEnd = CameraPathCoordinates.ToAbsolutePosition(end);
            return AddTargetPointVelocity((absoluteEnd - absoluteStart) * easingSlope, startFrame, endFrame, target,
                targetLinearVelocity, targetAngularVelocity);
        }

        if (startFrame.interpolation == PathInterpolation.Bezier)
        {
            var next = frameIndex + 1 < path.keyframes.Count && !path.keyframes[frameIndex + 1].floppy
                ? ResolveFrame(path, frameIndex + 1, target).position
                : end;
            var absoluteStart = CameraPathCoordinates.ToAbsolutePosition(start);
            var absoluteNext = CameraPathCoordinates.ToAbsolutePosition(next);
            return AddTargetPointVelocity((absoluteNext - absoluteStart) * (0.5f / span), startFrame, endFrame, target,
                targetLinearVelocity, targetAngularVelocity);
        }

        var linearStart = CameraPathCoordinates.ToAbsolutePosition(start);
        var linearEnd = CameraPathCoordinates.ToAbsolutePosition(end);
        return AddTargetPointVelocity((linearEnd - linearStart) / span, startFrame, endFrame, target,
            targetLinearVelocity, targetAngularVelocity);
    }

    private static Vector3 AddTargetPointVelocity(Vector3 velocity, CameraKeyframe startFrame,
        CameraKeyframe endFrame, Transform target, Vector3 targetLinearVelocity, Vector3 targetAngularVelocity)
    {
        if (endFrame.followTarget && target != null)
        {
            var followedPosition = target.TransformPoint(endFrame.position);
            return velocity + GetTargetPointVelocity(target, followedPosition,
                targetLinearVelocity, targetAngularVelocity);
        }
        return velocity;
    }

    private static Vector3 InterpolateSmoothPosition(CameraPath path, int index, float amount, Transform target,
        Vector3 targetLinearVelocity, Vector3 targetAngularVelocity, out Vector3 velocity)
    {
        var startFrame = path.keyframes[index];
        var endFrame = path.keyframes[index + 1];
        var start = ResolveFrame(path, index, target).position;
        var end = ResolveFrame(path, index + 1, target).position;
        var duration = Mathf.Max(0.0001f, path.keyframes[index + 1].time - path.keyframes[index].time);
        var startFollows = startFrame.followTarget && target != null;
        var endFollows = endFrame.followTarget && target != null;
        var mixedCoordinates = startFrame.followTarget != endFrame.followTarget && target != null;
        var startTangent = startFollows
            ? target.TransformVector(GetFollowRelativeTangent(path, index))
            : GetPositionTangent(path, index, target);
        var endTangent = endFollows && mixedCoordinates
            ? target.TransformVector(GetFollowRelativeTangent(path, index + 1))
            : GetPositionTangent(path, index + 1, target);
        var startVelocity = mixedCoordinates && startFollows
            ? GetTargetPointVelocity(target, start, targetLinearVelocity, targetAngularVelocity)
            : Vector3.zero;
        var endVelocity = mixedCoordinates && endFollows
            ? GetTargetPointVelocity(target, end, targetLinearVelocity, targetAngularVelocity)
            : Vector3.zero;
        var scaledStartTangent = startTangent * duration;
        var scaledEndTangent = endTangent * duration;
        var position = Hermite(start, end, scaledStartTangent, scaledEndTangent, amount);
        velocity = HermiteDerivative(start, end, scaledStartTangent, scaledEndTangent, amount) / duration;
        if (mixedCoordinates)
        {
            var t2 = amount * amount;
            var startWeight = 2f * t2 * amount - 3f * t2 + 1f;
            var endWeight = -2f * t2 * amount + 3f * t2;
            velocity += startWeight * startVelocity + endWeight * endVelocity;
        }
        return position;
    }

    private static Vector3 GetFollowRelativeTangent(CameraPath path, int frameIndex)
    {
        var frame = path.keyframes[frameIndex];
        var hasPrevious = frameIndex > 0 && path.keyframes[frameIndex - 1].followTarget;
        var hasNext = frameIndex + 1 < path.keyframes.Count && path.keyframes[frameIndex + 1].followTarget;
        var previousRate = Vector3.zero;
        var nextRate = Vector3.zero;
        var previousSpan = 0f;
        var nextSpan = 0f;
        if (hasPrevious)
        {
            previousSpan = Mathf.Max(0.0001f, frame.time - path.keyframes[frameIndex - 1].time);
            previousRate = (frame.position - path.keyframes[frameIndex - 1].position) / previousSpan;
        }
        if (hasNext)
        {
            nextSpan = Mathf.Max(0.0001f, path.keyframes[frameIndex + 1].time - frame.time);
            nextRate = (path.keyframes[frameIndex + 1].position - frame.position) / nextSpan;
        }

        if (!hasPrevious && !hasNext)
            return Vector3.zero;
        if (!hasPrevious)
            return nextRate * Mathf.Max(0f, frame.speedMultiplier);
        if (!hasNext)
            return previousRate * Mathf.Max(0f, frame.speedMultiplier);

        var centralRate = (previousRate * previousSpan + nextRate * nextSpan) /
                          (previousSpan + nextSpan);
        return Vector3.Lerp(nextRate, centralRate, Mathf.Clamp01(frame.smoothness)) *
               Mathf.Max(0f, frame.speedMultiplier);
    }

    private static Vector3 GetTargetPointVelocity(Transform target, Vector3 worldPoint,
        Vector3 targetLinearVelocity, Vector3 targetAngularVelocity)
    {
        return targetLinearVelocity + Vector3.Cross(targetAngularVelocity, worldPoint - target.position);
    }

    private static Vector3 HermiteDerivative(Vector3 start, Vector3 end, Vector3 startTangent,
        Vector3 endTangent, float amount)
    {
        var t2 = amount * amount;
        return (6f * t2 - 6f * amount) * start +
               (3f * t2 - 4f * amount + 1f) * startTangent +
               (-6f * t2 + 6f * amount) * end +
               (3f * t2 - 2f * amount) * endTangent;
    }

    private static Vector3 GetPositionTangent(CameraPath path, int frameIndex, Transform target)
    {
        var frame = path.keyframes[frameIndex];
        var current = ResolveFrame(path, frameIndex, target).position;
        var hasPrevious = frameIndex > 0;
        var hasNext = frameIndex + 1 < path.keyframes.Count && !path.keyframes[frameIndex + 1].floppy;
        Vector3 previousRate = Vector3.zero;
        Vector3 nextRate = Vector3.zero;
        var previousSpan = 0f;
        var nextSpan = 0f;
        if (hasPrevious)
        {
            previousSpan = Mathf.Max(0.0001f, frame.time - path.keyframes[frameIndex - 1].time);
            var previousPosition = ResolveFrame(path, frameIndex - 1, target).position;
            var absoluteCurrent = CameraPathCoordinates.ToAbsolutePosition(current);
            var absolutePrevious = CameraPathCoordinates.ToAbsolutePosition(previousPosition);
            previousRate = (absoluteCurrent - absolutePrevious) / previousSpan;
        }
        if (hasNext)
        {
            nextSpan = Mathf.Max(0.0001f, path.keyframes[frameIndex + 1].time - frame.time);
            var nextPosition = ResolveFrame(path, frameIndex + 1, target).position;
            var absoluteCurrent = CameraPathCoordinates.ToAbsolutePosition(current);
            var absoluteNext = CameraPathCoordinates.ToAbsolutePosition(nextPosition);
            nextRate = (absoluteNext - absoluteCurrent) / nextSpan;
        }

        Vector3 tangent;
        if (!hasPrevious)
            tangent = nextRate;
        else if (!hasNext)
            tangent = previousRate;
        else
        {
            var centralRate = (previousRate * previousSpan + nextRate * nextSpan) /
                              (previousSpan + nextSpan);
            tangent = Vector3.Lerp(nextRate, centralRate, Mathf.Clamp01(frame.smoothness));
        }
        return tangent * Mathf.Max(0f, frame.speedMultiplier);
    }

    private static Quaternion InterpolateSmoothRotation(CameraPath path, int index, float amount, Transform target)
    {
        var start = ResolveFrame(path, index, target).rotation;
        var end = ResolveFrame(path, index + 1, target).rotation;
        var duration = Mathf.Max(0.0001f, path.keyframes[index + 1].time - path.keyframes[index].time);
        var firstControl = start * QuaternionExp(GetRotationTangent(path, index, target) * (duration / 3f));
        var secondControl = end * QuaternionExp(-GetRotationTangent(path, index + 1, target) * (duration / 3f));
        var first = Quaternion.Slerp(start, firstControl, amount);
        var second = Quaternion.Slerp(firstControl, secondControl, amount);
        var third = Quaternion.Slerp(secondControl, end, amount);
        return Quaternion.Slerp(Quaternion.Slerp(first, second, amount),
            Quaternion.Slerp(second, third, amount), amount);
    }

    private static Vector3 GetRotationTangent(CameraPath path, int frameIndex, Transform target)
    {
        var frame = path.keyframes[frameIndex];
        var current = ResolveFrame(path, frameIndex, target).rotation;
        var hasPrevious = frameIndex > 0;
        var hasNext = frameIndex + 1 < path.keyframes.Count;
        Vector3 previousRate = Vector3.zero;
        Vector3 nextRate = Vector3.zero;
        var previousSpan = 0f;
        var nextSpan = 0f;
        if (hasPrevious)
        {
            previousSpan = Mathf.Max(0.0001f, frame.time - path.keyframes[frameIndex - 1].time);
            previousRate = -QuaternionLog(Quaternion.Inverse(current) *
                ResolveFrame(path, frameIndex - 1, target).rotation) / previousSpan;
        }
        if (hasNext)
        {
            nextSpan = Mathf.Max(0.0001f, path.keyframes[frameIndex + 1].time - frame.time);
            nextRate = QuaternionLog(Quaternion.Inverse(current) *
                ResolveFrame(path, frameIndex + 1, target).rotation) / nextSpan;
        }

        Vector3 tangent;
        if (!hasPrevious)
            tangent = nextRate;
        else if (!hasNext)
            tangent = previousRate;
        else
        {
            var centralRate = (previousRate * previousSpan + nextRate * nextSpan) /
                              (previousSpan + nextSpan);
            tangent = Vector3.Lerp(nextRate, centralRate, Mathf.Clamp01(frame.smoothness));
        }
        return tangent * Mathf.Max(0f, frame.speedMultiplier);
    }

    private static float InterpolateSmoothScalar(CameraPath path, int index, float amount,
        Func<CameraKeyframe, float> getValue, bool angle)
    {
        var startFrame = path.keyframes[index];
        var endFrame = path.keyframes[index + 1];
        var start = getValue(startFrame);
        var end = getValue(endFrame);
        if (angle)
            end = start + Mathf.DeltaAngle(start, end);

        var duration = Mathf.Max(0.0001f, endFrame.time - startFrame.time);
        var startTangent = GetScalarTangent(path, index, getValue, angle);
        var endTangent = GetScalarTangent(path, index + 1, getValue, angle);
        return Hermite(start, end, startTangent * duration, endTangent * duration, amount);
    }

    private static float GetScalarTangent(CameraPath path, int frameIndex, Func<CameraKeyframe, float> getValue,
        bool angle)
    {
        var frame = path.keyframes[frameIndex];
        var current = getValue(frame);
        var hasPrevious = frameIndex > 0;
        var hasNext = frameIndex + 1 < path.keyframes.Count;
        var previousRate = 0f;
        var nextRate = 0f;
        var previousSpan = 0f;
        var nextSpan = 0f;
        if (hasPrevious)
        {
            var previous = getValue(path.keyframes[frameIndex - 1]);
            if (angle)
                previous = current + Mathf.DeltaAngle(current, previous);
            previousSpan = Mathf.Max(0.0001f, frame.time - path.keyframes[frameIndex - 1].time);
            previousRate = (current - previous) / previousSpan;
        }
        if (hasNext)
        {
            var next = getValue(path.keyframes[frameIndex + 1]);
            if (angle)
                next = current + Mathf.DeltaAngle(current, next);
            nextSpan = Mathf.Max(0.0001f, path.keyframes[frameIndex + 1].time - frame.time);
            nextRate = (next - current) / nextSpan;
        }

        float tangent;
        float maximumRate;
        if (!hasPrevious)
        {
            tangent = nextRate;
            maximumRate = 1.5f * Mathf.Abs(nextRate);
        }
        else if (!hasNext)
        {
            tangent = previousRate;
            maximumRate = 1.5f * Mathf.Abs(previousRate);
        }
        else
        {
            var centralRate = (previousRate * previousSpan + nextRate * nextSpan) /
                              (previousSpan + nextSpan);
            tangent = Mathf.Lerp(nextRate, centralRate, Mathf.Clamp01(frame.smoothness));
            if (previousRate * nextRate <= 0f)
                tangent = 0f;
            maximumRate = 1.5f * Mathf.Min(Mathf.Abs(previousRate), Mathf.Abs(nextRate));
        }
        tangent *= Mathf.Max(0f, frame.speedMultiplier);
        return Mathf.Clamp(tangent, -maximumRate, maximumRate);
    }

    private static Vector3 Hermite(Vector3 start, Vector3 end, Vector3 startTangent, Vector3 endTangent,
        float amount)
    {
        var t2 = amount * amount;
        var t3 = t2 * amount;
        return (2f * t3 - 3f * t2 + 1f) * start + (t3 - 2f * t2 + amount) * startTangent +
               (-2f * t3 + 3f * t2) * end + (t3 - t2) * endTangent;
    }

    private static float Hermite(float start, float end, float startTangent, float endTangent, float amount)
    {
        var t2 = amount * amount;
        var t3 = t2 * amount;
        return (2f * t3 - 3f * t2 + 1f) * start + (t3 - 2f * t2 + amount) * startTangent +
               (-2f * t3 + 3f * t2) * end + (t3 - t2) * endTangent;
    }

    private static Vector3 QuaternionLog(Quaternion rotation)
    {
        rotation = rotation.normalized;
        if (rotation.w < 0f)
            rotation = new Quaternion(-rotation.x, -rotation.y, -rotation.z, -rotation.w);
        var vector = new Vector3(rotation.x, rotation.y, rotation.z);
        var magnitude = vector.magnitude;
        if (magnitude < 0.000001f)
            return Vector3.zero;
        var angle = 2f * Mathf.Atan2(magnitude, Mathf.Clamp(rotation.w, -1f, 1f));
        return vector * (angle / magnitude);
    }

    private static Quaternion QuaternionExp(Vector3 vector)
    {
        var angle = vector.magnitude;
        if (angle < 0.000001f)
            return Quaternion.identity;
        var halfAngle = angle * 0.5f;
        var scale = Mathf.Sin(halfAngle) / angle;
        return new Quaternion(vector.x * scale, vector.y * scale, vector.z * scale, Mathf.Cos(halfAngle));
    }

    public static float Ease(float amount, EaseType type)
    {
        var t = Mathf.Clamp01(amount);
        switch (type)
        {
            case EaseType.Quad: return t < 0.5f ? 2f * t * t : 1f - Mathf.Pow(-2f * t + 2f, 2f) / 2f;
            case EaseType.Cubic: return t < 0.5f ? 4f * t * t * t : 1f - Mathf.Pow(-2f * t + 2f, 3f) / 2f;
            case EaseType.Quart: return t < 0.5f ? 8f * Mathf.Pow(t, 4f) : 1f - Mathf.Pow(-2f * t + 2f, 4f) / 2f;
            case EaseType.Quint: return t < 0.5f ? 16f * Mathf.Pow(t, 5f) : 1f - Mathf.Pow(-2f * t + 2f, 5f) / 2f;
            case EaseType.Expo:
                var smoothT = t * t * (3f - 2f * t);
                if (smoothT == 0f || smoothT == 1f) return smoothT;
                return smoothT < 0.5f
                    ? Mathf.Pow(2f, 20f * smoothT - 10f) / 2f
                    : (2f - Mathf.Pow(2f, -20f * smoothT + 10f)) / 2f;
            case EaseType.Circ: return t < 0.5f
                ? (1f - Mathf.Sqrt(1f - Mathf.Pow(2f * t, 2f))) / 2f
                : (Mathf.Sqrt(1f - Mathf.Pow(-2f * t + 2f, 2f)) + 1f) / 2f;
            default: return -(Mathf.Cos(Mathf.PI * t) - 1f) / 2f;
        }
    }

    private static EvaluatedCameraPose Resolve(CameraKeyframe frame, Transform target)
    {
        var pose = new EvaluatedCameraPose
        {
            position = frame.position,
            rotation = frame.rotation,
            tilt = frame.tilt,
            fieldOfView = frame.fieldOfView,
            followTarget = frame.followTarget && target != null,
            lookAtBlend = frame.lookAtTarget && target != null ? 1f : 0f
        };
        if (pose.followTarget)
        {
            pose.position = target.TransformPoint(frame.position);
            if (frame.followOrientation)
                pose.rotation = target.rotation * frame.rotation;
        }
        else
        {
            pose.position = CameraPathCoordinates.ToFloatingOriginPosition(frame.position);
        }
        return pose;
    }

    private static Vector3 InterpolatePosition(List<CameraKeyframe> frames, int index, float amount,
        PathInterpolation method, Vector3? resolvedStart = null, Vector3? resolvedEnd = null,
        Vector3? resolvedPrevious = null, Vector3? resolvedNext = null)
    {
        var start = resolvedStart ?? frames[index].position;
        var end = resolvedEnd ?? frames[index + 1].position;
        if (method != PathInterpolation.Bezier)
            return Vector3.Lerp(start, end, amount);

        var previous = resolvedPrevious ?? (index > 0 ? frames[index - 1].position : start);
        var next = resolvedNext ?? (index + 2 < frames.Count ? frames[index + 2].position : end);
        var firstControl = start + (end - previous) / 6f;
        var secondControl = end - (next - start) / 6f;
        var inverse = 1f - amount;
        return inverse * inverse * inverse * start + 3f * inverse * inverse * amount * firstControl +
               3f * inverse * amount * amount * secondControl + amount * amount * amount * end;
    }

    private static Quaternion InterpolateRotation(List<CameraKeyframe> frames, int index, float amount,
        PathInterpolation method, Quaternion? resolvedStart = null, Quaternion? resolvedEnd = null,
        Quaternion? resolvedPrevious = null, Quaternion? resolvedNext = null)
    {
        var start = resolvedStart ?? frames[index].rotation;
        var end = resolvedEnd ?? frames[index + 1].rotation;
        if (method != PathInterpolation.Bezier)
            return Quaternion.Slerp(start, end, amount);

        var previous = resolvedPrevious ?? (index > 0 ? frames[index - 1].rotation : start);
        var next = resolvedNext ?? (index + 2 < frames.Count ? frames[index + 2].rotation : end);
        var firstControl = Quaternion.Slerp(start, next, 1f / 6f);
        var secondControl = Quaternion.Slerp(end, previous, 1f / 6f);
        var first = Quaternion.Slerp(start, firstControl, amount);
        var second = Quaternion.Slerp(firstControl, secondControl, amount);
        var third = Quaternion.Slerp(secondControl, end, amount);
        return Quaternion.Slerp(Quaternion.Slerp(first, second, amount), Quaternion.Slerp(second, third, amount), amount);
    }
}