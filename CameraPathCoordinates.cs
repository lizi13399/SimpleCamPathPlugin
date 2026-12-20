using UnityEngine;

namespace SimpleCamPathPlugin;

internal static class CameraPathCoordinates
{
    public static Vector3 ToAbsolutePosition(Vector3 floatingOriginPosition)
    {
        return Assets.Scripts.Utility.ConvertFloatingOriginToAbsolutePosition(floatingOriginPosition);
    }

    public static Vector3 ToFloatingOriginPosition(Vector3 absolutePosition)
    {
        return Assets.Scripts.Utility.ConvertAbsoluteToFloatingOriginPosition(absolutePosition);
    }
}
