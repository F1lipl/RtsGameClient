using UnityEngine;

public static class RoomDebugBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
        if (RtsNetworkClient.Instance == null)
        {
            GameObject networkObject = new GameObject("RtsNetworkClient");
            networkObject.AddComponent<RtsNetworkClient>();
        }
    }
}
