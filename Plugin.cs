using BepInEx;
using BepInEx.Logging;
using UnityEngine;

namespace SimpleCamPathPlugin;

[BepInPlugin(MyPluginInfo.PLUGIN_GUID, MyPluginInfo.PLUGIN_NAME, MyPluginInfo.PLUGIN_VERSION)]
public class Plugin : BaseUnityPlugin
{
    internal static new ManualLogSource Logger;
    private GameObject host;
        
    private void Awake()
    {
        Logger = base.Logger;
        CameraPathInputInterceptor.Initialize();
        host = new GameObject("SimpleCamPathPlugin");
        DontDestroyOnLoad(host);
        host.AddComponent<CameraPathController>();
        host.AddComponent<CameraPathWindow>();
        Logger.LogInfo($"Plugin {MyPluginInfo.PLUGIN_GUID} is loaded!");
    }

    private void OnDestroy()
    {
        if (host != null)
        {
            var controller = host.GetComponent<CameraPathController>();
            if (controller != null)
                controller.DisableCamera();
            Destroy(host);
            host = null;
        }
        CameraPathInputInterceptor.Shutdown();
    }
}
