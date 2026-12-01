namespace SprocketTacticalAI.Tests;

public static class Program
{
    public static int Main()
    {
        int total = 0;

        int classifier = ArchetypeClassifierTests.Run();
        Console.WriteLine($"[PASS] ArchetypeClassifierTests: {classifier} assertions");
        total += classifier;

        int terrain = TerrainMathTests.Run();
        Console.WriteLine($"[PASS] TerrainMathTests: {terrain} assertions");
        total += terrain;

        int doctrine = DoctrineEngineTests.Run();
        Console.WriteLine($"[PASS] DoctrineEngineTests: {doctrine} assertions");
        total += doctrine;

        int bridges = ModBridgeTests.Run();
        Console.WriteLine($"[PASS] ModBridgeTests: {bridges} assertions");
        total += bridges;

        int hooks = HookAuditTests.Run();
        Console.WriteLine($"[PASS] HookAuditTests (ICF=1 vs 26757044): {hooks} assertions");
        total += hooks;

        int assembly = AssemblyChecks.Run();
        Console.WriteLine($"[PASS] AssemblyChecks (metadata + interop callability): {assembly} assertions");
        total += assembly;

        Console.WriteLine($"ALL TESTS PASSED ({total} total assertions).");
        return 0;
    }
}
