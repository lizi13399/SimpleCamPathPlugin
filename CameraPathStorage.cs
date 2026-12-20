using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using BepInEx;
using UnityEngine;

namespace SimpleCamPathPlugin;

internal static class CameraPathStorage
{
    private static string DirectoryPath => Path.Combine(Paths.ConfigPath, "SimpleCamPathPlugin", "Paths");

    public static string Save(CameraPath path, string fileName)
    {
        if (path == null || path.keyframes == null || path.keyframes.Count == 0)
            throw new InvalidDataException("Cannot save a camera path without keyframes.");

        var filePath = ResolvePath(fileName);
        var directory = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var document = ToDocument(path);
        var serializer = new DataContractJsonSerializer(typeof(PathDocument));
        string json;
        using (var stream = new MemoryStream())
        {
            serializer.WriteObject(stream, document);
            json = Encoding.UTF8.GetString(stream.ToArray());
        }

        PathDocument roundTripDocument;
        using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            roundTripDocument = serializer.ReadObject(stream) as PathDocument;
        var roundTrip = FromDocument(roundTripDocument);
        if (!IsValidPath(roundTrip) || roundTrip.keyframes.Count != path.keyframes.Count)
            throw new InvalidDataException("Camera path JSON did not preserve its keyframes.");
        for (var index = 0; index < path.keyframes.Count; index++)
        {
            var expected = path.keyframes[index];
            var actual = roundTrip.keyframes[index];
            if ((expected.targetPath ?? "") != actual.targetPath || expected.position != actual.position || expected.floppy != actual.floppy ||
                expected.rotation != actual.rotation ||
                expected.followOrientation != actual.followOrientation ||
                expected.positionDamping != actual.positionDamping ||
                expected.rotationDamping != actual.rotationDamping ||
                expected.speedMultiplier != actual.speedMultiplier ||
                expected.smoothness != actual.smoothness || expected.floppyDeceleration != actual.floppyDeceleration ||
                expected.floppyKeepVelocity != actual.floppyKeepVelocity ||
                expected.autoFieldOfView != actual.autoFieldOfView ||
                expected.targetFrameHeight != actual.targetFrameHeight ||
                expected.autoFovSmoothingTime != actual.autoFovSmoothingTime)
                throw new InvalidDataException("Camera path JSON did not preserve its frame position or motion settings.");
        }
        File.WriteAllText(filePath, json);
        return filePath;
    }

    public static CameraPath Load(string fileName)
    {
        var filePath = ResolvePath(fileName);
        if (!File.Exists(filePath))
            return null;
        var json = File.ReadAllText(filePath);

        try
        {
            var serializer = new DataContractJsonSerializer(typeof(PathDocument));
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var document = serializer.ReadObject(stream) as PathDocument;
                if (document != null &&
                    (document.formatVersion == 1 || document.formatVersion == 2 ||
                     document.formatVersion == 3 || document.formatVersion == 4 ||
                     document.formatVersion == 5 || document.formatVersion == 6 ||
                     document.formatVersion == 7 || document.formatVersion == 8))
                {
                    var currentFormatPath = FromDocument(document);
                    if (IsValidPath(currentFormatPath))
                        return currentFormatPath;
                }
            }
        }
        catch (SerializationException)
        {
        }

        var legacyFile = JsonUtility.FromJson<CameraPathFile>(json);
        if (IsValidPath(legacyFile == null ? null : legacyFile.path))
        {
            SetLegacyMotionDefaults(legacyFile.path);
            return legacyFile.path;
        }

        var path = JsonUtility.FromJson<CameraPath>(json);
        if (IsValidPath(path))
        {
            SetLegacyMotionDefaults(path);
            return path;
        }
        throw new InvalidDataException("The file exists but does not contain a valid camera path with keyframes.");
    }

    private static string ResolvePath(string fileName)
    {
        var path = string.IsNullOrWhiteSpace(fileName) ? "CameraPath.json" : fileName.Trim();
        if (!path.EndsWith(".json", System.StringComparison.OrdinalIgnoreCase))
            path += ".json";

        var basePath = Path.IsPathRooted(path) ? path : Path.Combine(DirectoryPath, path);
        return Path.GetFullPath(basePath);
    }

    private static bool IsValidPath(CameraPath path)
    {
        return path != null && !string.IsNullOrWhiteSpace(path.name) &&
               path.keyframes != null && path.keyframes.Count > 0;
    }

    private static PathDocument ToDocument(CameraPath path)
    {
        var document = new PathDocument
        {
            formatVersion = 8,
            name = path.name,
            targetPath = path.keyframes.Count > 0
                ? path.keyframes[0].targetPath ?? ""
                : path.targetPath ?? "",
            duration = path.duration,
            keyframes = new List<KeyframeDocument>()
        };

        foreach (var frame in path.keyframes)
        {
            if (frame == null)
                continue;
            document.keyframes.Add(new KeyframeDocument
            {
                time = frame.time,
                targetPath = frame.targetPath ?? "",
                positionX = frame.position.x,
                positionY = frame.position.y,
                positionZ = frame.position.z,
                rotationX = frame.rotation.x,
                rotationY = frame.rotation.y,
                rotationZ = frame.rotation.z,
                rotationW = frame.rotation.w,
                tilt = frame.tilt,
                fieldOfView = frame.fieldOfView,
                followTarget = frame.followTarget,
                followOrientation = frame.followOrientation,
                positionDamping = frame.positionDamping,
                rotationDamping = frame.rotationDamping,
                lookAtTarget = frame.lookAtTarget,
                interpolation = (int)frame.interpolation,
                easing = (int)frame.easing,
                floppy = frame.floppy,
                speedMultiplier = frame.speedMultiplier,
                smoothness = frame.smoothness,
                floppyDeceleration = frame.floppyDeceleration,
                floppyKeepVelocity = frame.floppyKeepVelocity,
                autoFieldOfView = frame.autoFieldOfView,
                targetFrameHeight = frame.targetFrameHeight,
                autoFovSmoothingTime = frame.autoFovSmoothingTime
            });
        }
        return document;
    }

    private static CameraPath FromDocument(PathDocument document)
    {
        if (document == null ||
            (document.formatVersion != 1 && document.formatVersion != 2 &&
             document.formatVersion != 3 && document.formatVersion != 4 &&
             document.formatVersion != 5 && document.formatVersion != 6 &&
             document.formatVersion != 7 && document.formatVersion != 8) ||
            document.keyframes == null)
            return null;

        var path = new CameraPath
        {
            name = document.name,
            targetPath = document.formatVersion >= 4 ? "" : document.targetPath ?? "",
            duration = document.duration,
            keyframes = new List<CameraKeyframe>()
        };
        foreach (var frame in document.keyframes)
        {
            if (frame == null)
                continue;
            path.keyframes.Add(new CameraKeyframe
            {
                time = frame.time,
                targetPath = document.formatVersion >= 4 ? frame.targetPath ?? "" : document.targetPath ?? "",
                position = new Vector3(frame.positionX, frame.positionY, frame.positionZ),
                rotation = new Quaternion(frame.rotationX, frame.rotationY, frame.rotationZ, frame.rotationW),
                tilt = frame.tilt,
                fieldOfView = frame.fieldOfView,
                followTarget = frame.followTarget,
                followOrientation = document.formatVersion >= 8 ? frame.followOrientation : true,
                positionDamping = document.formatVersion >= 8 ? frame.positionDamping : 0f,
                rotationDamping = document.formatVersion >= 8 ? frame.rotationDamping : 0f,
                lookAtTarget = frame.lookAtTarget,
                interpolation = (PathInterpolation)frame.interpolation,
                easing = (EaseType)frame.easing,
                floppy = document.formatVersion >= 2 && frame.floppy,
                speedMultiplier = document.formatVersion >= 2 ? frame.speedMultiplier : 1f,
                smoothness = document.formatVersion >= 2 ? frame.smoothness : 1f,
                floppyDeceleration = document.formatVersion >= 2 ? frame.floppyDeceleration : 1f,
                floppyKeepVelocity = document.formatVersion >= 7 && frame.floppyKeepVelocity,
                autoFieldOfView = document.formatVersion >= 5 && frame.autoFieldOfView,
                targetFrameHeight = document.formatVersion >= 6 ? frame.targetFrameHeight : 0.1f,
                autoFovSmoothingTime = document.formatVersion >= 5 ? frame.autoFovSmoothingTime : 0.25f
            });
        }
        return path;
    }

    private static void SetLegacyMotionDefaults(CameraPath path)
    {
        foreach (var frame in path.keyframes)
        {
            if (frame == null)
                continue;
            frame.floppy = false;
            frame.speedMultiplier = 1f;
            frame.smoothness = 1f;
            frame.floppyDeceleration = 1f;
            frame.floppyKeepVelocity = false;
            frame.autoFieldOfView = false;
            frame.targetFrameHeight = 0.1f;
            frame.autoFovSmoothingTime = 0.25f;
            frame.followOrientation = true;
            frame.positionDamping = 0f;
            frame.rotationDamping = 0f;
            if (string.IsNullOrEmpty(frame.targetPath))
                frame.targetPath = path.targetPath ?? "";
        }
    }

    [DataContract]
    private sealed class PathDocument
    {
        [DataMember(Order = 0)] public int formatVersion;
        [DataMember(Order = 1)] public string name;
        [DataMember(Order = 2)] public string targetPath;
        [DataMember(Order = 3)] public float duration;
        [DataMember(Order = 4)] public List<KeyframeDocument> keyframes;
    }

    [DataContract]
    private sealed class KeyframeDocument
    {
        [DataMember(Order = 0)] public float time;
        [DataMember(Order = 1)] public float positionX;
        [DataMember(Order = 2)] public float positionY;
        [DataMember(Order = 3)] public float positionZ;
        [DataMember(Order = 4)] public float rotationX;
        [DataMember(Order = 5)] public float rotationY;
        [DataMember(Order = 6)] public float rotationZ;
        [DataMember(Order = 7)] public float rotationW;
        [DataMember(Order = 8)] public float tilt;
        [DataMember(Order = 9)] public float fieldOfView;
        [DataMember(Order = 10)] public bool followTarget;
        [DataMember(Order = 11)] public int interpolation;
        [DataMember(Order = 12)] public int easing;
        [DataMember(Order = 13)] public bool lookAtTarget;
        [DataMember(Order = 14)] public bool floppy;
        [DataMember(Order = 15)] public float speedMultiplier;
        [DataMember(Order = 16)] public float smoothness;
        [DataMember(Order = 17)] public float floppyDeceleration;
        [DataMember(Order = 18)] public string targetPath;
        [DataMember(Order = 19)] public bool autoFieldOfView;
        [DataMember(Order = 20)] public float targetFrameHeight;
        [DataMember(Order = 21)] public float autoFovSmoothingTime;
        [DataMember(Order = 22)] public bool floppyKeepVelocity;
        [DataMember(Order = 23)] public bool followOrientation;
        [DataMember(Order = 24)] public float positionDamping;
        [DataMember(Order = 25)] public float rotationDamping;
    }
}