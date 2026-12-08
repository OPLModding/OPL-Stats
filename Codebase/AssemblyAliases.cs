extern alias PuckCore;
extern alias PuckUI;

global using CurrentUIChat = PuckUI::UIChat;
global using CurrentUIManager = PuckUI::UIManager;
global using CurrentUIScoreboard = PuckUI::UIScoreboard;
global using CurrentUIView = PuckUI::UIView;
global using CurrentUIInputCapture = PuckUI::UIInputCapture;
global using CurrentEventManager = PuckCore::EventManager;

internal static class CurrentMonoBehaviourSingleton<T> where T : UnityEngine.MonoBehaviour
{
    private static readonly System.Reflection.FieldInfo InstanceField = FindInstanceField();

    internal static T Instance => InstanceField?.GetValue(null) as T;

    private static System.Reflection.FieldInfo FindInstanceField()
    {
        for (System.Type type = typeof(T); type != null; type = type.BaseType)
        {
            System.Reflection.FieldInfo field = type.GetField("instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly);
            if (field != null)
            {
                return field;
            }
        }
        return null;
    }
}

internal static class CurrentNetworkBehaviourSingleton<T> where T : Unity.Netcode.NetworkBehaviour
{
    private static readonly System.Reflection.FieldInfo InstanceField = FindInstanceField();

    internal static T Instance => InstanceField?.GetValue(null) as T;

    private static System.Reflection.FieldInfo FindInstanceField()
    {
        for (System.Type type = typeof(T); type != null; type = type.BaseType)
        {
            System.Reflection.FieldInfo field = type.GetField("instance", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly);
            if (field != null)
            {
                return field;
            }
        }
        return null;
    }
}
