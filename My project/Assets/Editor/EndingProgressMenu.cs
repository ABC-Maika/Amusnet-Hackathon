using Amusnet.World;
using UnityEditor;

public static class EndingProgressMenu
{
    [MenuItem("Tools/Endings/Reset saved ending progress")]
    static void Reset() => EndingProgress.ResetAll();
}
