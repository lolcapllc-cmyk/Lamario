/// <summary>Spruces and broadleaf trees in one go. Menu: Tools > Lamario > Plant All Trees.</summary>
public static class LamarioPlantAll { [UnityEditor.MenuItem("Tools/Lamario/Plant All Trees")] public static void Run() { LamarioConifers.Run(); LamarioBroadleaf.Run(); } }
