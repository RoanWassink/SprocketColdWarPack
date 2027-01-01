using Mono.Cecil;
using Mono.Cecil.Cil;

namespace SprocketTacticalAI.Tests;

public static class AssemblyChecks
{
    private static readonly string[] ExpectedSoftDeps =
    {
        "sprocket.keybinds",
        "sprocket.aiorders",
        "sprocket.expedition",
        "sprocket.expandedballistics",
        "sprocket.carousel",
        "sprocket.smokelaunchers",
        "sprocket.wheeledvehicles",
        "sprocket.stabilization",
        "sprocket.hydropneumatic",
    };

    private static readonly string[] ExpectedBuildHashes =
    {
        "3E58082804D97CF32FFD400E7427E767EF9576D23DB71B2BE96FBB7F825FC17B",
        "77FC601748991DC2101435C6B72C7A5A4B3DC3C68429B349C2EFEE711F6D5388",
        "3715839904BBC520C11F1BEB9DCFEDF06CC50ADAA7F5D1D005C21855F462D0F3",
    };

    public static int Run()
    {
        int passed = 0;
        string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        string dllPath = Path.Combine(repoRoot, "build", "SprocketTacticalAI.dll");
        string gamerefDir = (string)AppContext.GetData("TacticalAI.GameDir")!;
        string interopDir = Path.Combine(gamerefDir, "BepInEx", "interop");
        string coreDir = Path.Combine(gamerefDir, "BepInEx", "core");

        Require(File.Exists(dllPath), "Built SprocketTacticalAI.dll exists", ref passed);
        Require(Directory.Exists(interopDir), "gameref BepInEx/interop exists", ref passed);

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(interopDir);
        resolver.AddSearchDirectory(coreDir);
        var readerParams = new ReaderParameters
        {
            AssemblyResolver = resolver,
            ReadingMode = ReadingMode.Deferred,
            ReadSymbols = false,
        };

        using var asm = AssemblyDefinition.ReadAssembly(dllPath, readerParams);
        var mod = asm.MainModule;

        Require(asm.Name.Version == new Version(0, 1, 6, 0), "Assembly version is 0.1.6.0", ref passed);

        var pluginType = mod.GetType("SprocketTacticalAI.Plugin");
        Require(pluginType != null, "Plugin type exists", ref passed);

        var pluginAttr = pluginType!.CustomAttributes.SingleOrDefault(a => a.AttributeType.Name == "BepInPlugin");
        Require(pluginAttr != null, "BepInPlugin attribute present", ref passed);
        Require((string)pluginAttr!.ConstructorArguments[0].Value == "sprocket.tacticalai", "Plugin GUID is sprocket.tacticalai", ref passed);
        Require((string)pluginAttr.ConstructorArguments[2].Value == "0.1.6", "Plugin version attribute is 0.1.6", ref passed);

        var depAttrs = pluginType.CustomAttributes.Where(a => a.AttributeType.Name == "BepInDependency").ToList();
        Require(depAttrs.Count == ExpectedSoftDeps.Length, $"Declares {ExpectedSoftDeps.Length} soft dependencies", ref passed);
        foreach (var guid in ExpectedSoftDeps)
        {
            bool found = depAttrs.Any(a =>
                a.ConstructorArguments.Count == 2 &&
                (string)a.ConstructorArguments[0].Value == guid &&
                Convert.ToInt32(a.ConstructorArguments[1].Value) == 2);
            Require(found, $"SoftDependency declared for {guid}", ref passed);
        }

        // Verify GameBuildGate contains all qualified GameAssembly hashes in IL ldstr operands.
        var allStrings = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in mod.GetTypes())
        {
            foreach (var m in t.Methods)
            {
                if (!m.HasBody) continue;
                foreach (var ins in m.Body.Instructions)
                {
                    if (ins.OpCode == OpCodes.Ldstr && ins.Operand is string s)
                        allStrings.Add(s);
                }
            }
        }
        foreach (var hash in ExpectedBuildHashes)
            Require(allStrings.Contains(hash), $"Built DLL embeds qualified GameAssembly hash {hash[..8]}", ref passed);

        int exactPatchAttrs = mod.GetTypes().Sum(t => t.CustomAttributes.Count(a => a.AttributeType.Name == "HarmonyPatch"));
        Require(exactPatchAttrs == 5, $"Compiled DLL has exactly 5 HarmonyPatch attributes (got {exactPatchAttrs})", ref passed);

        // Regression guard (0.1.4): IssueAttackOrder MUST construct AttackOrder with OrderCancellationType.Explicit (1),
        // NEVER OrderCancellationType.CancelOnNextOrder (2), and MUST NOT construct MoveToPositionOrder anywhere!
        var ctrlType = mod.GetType("SprocketTacticalAI.TacticalAiController");
        Require(ctrlType != null, "TacticalAiController type exists", ref passed);
        var issueAttackMethod = ctrlType!.Methods.SingleOrDefault(m => m.Name == "IssueAttackOrder");
        Require(issueAttackMethod != null && issueAttackMethod.HasBody, "IssueAttackOrder body exists", ref passed);
        var attackCtorIns = issueAttackMethod!.Body.Instructions.SingleOrDefault(i =>
            i.OpCode == OpCodes.Newobj && i.Operand is MethodReference mr && mr.DeclaringType.Name == "AttackOrder");
        Require(attackCtorIns != null, "IssueAttackOrder constructs AttackOrder", ref passed);
        Require(attackCtorIns!.Previous.OpCode == OpCodes.Ldc_I4_1,
            "AttackOrder uses OrderCancellationType.Explicit (1), never CancelOnNextOrder (2)", ref passed);

        bool anyMoveOrderConstructed = ctrlType.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions).Any(i =>
            i.OpCode == OpCodes.Newobj && i.Operand is MethodReference mr && mr.DeclaringType.Name == "MoveToPositionOrder");
        Require(!anyMoveOrderConstructed, "TacticalAiController drives via MoveToPositionTask without MoveToPositionOrder cancellation conflict", ref passed);

        // Regression guard (0.1.6): CommanderAI.FireMode is ignored by FireWhenAimedGunnerAITask, so
        // ApplyGunnerTriggerGate MUST physically clear/park GunnerAI.currentTask via GunnerAI.ClearTask()!
        var gateMethod = ctrlType.Methods.SingleOrDefault(m => m.Name == "ApplyGunnerTriggerGate");
        Require(gateMethod != null && gateMethod.HasBody, "ApplyGunnerTriggerGate body exists", ref passed);
        bool callsGunnerClearTask = gateMethod!.Body.Instructions.Any(i =>
            (i.OpCode == OpCodes.Call || i.OpCode == OpCodes.Callvirt)
            && i.Operand is MethodReference mr
            && mr.DeclaringType.Name == "GunnerAI"
            && mr.Name == "ClearTask");
        Require(callsGunnerClearTask, "ApplyGunnerTriggerGate invokes GunnerAI.ClearTask() to block obstructed shots", ref passed);

        // Static Interop Callability Check:
        // - span (GetPinnableReference)
        // - missing (unresolvable interop member)
        // - stripped ("Method unstripping failed")
        // - alias (duplicate or multi-write NativeMethodInfoPtr field)
        // - byref-valuetype (out/ref Il2CppSystem.ValueType stack-smashing wrapper bug, e.g. LongtermTargetBuffer.TryGet)
        // - refarray-valuetype (Il2CppReferenceArray<T> where T is Il2CppSystem.ValueType)
        var interopNames = new HashSet<string>(
            Directory.GetFiles(interopDir, "*.dll").Select(f => Path.GetFileNameWithoutExtension(f)),
            StringComparer.OrdinalIgnoreCase);
        var followNames = new HashSet<string>(interopNames, StringComparer.OrdinalIgnoreCase)
        {
            "Il2CppInterop.Runtime",
            "Il2CppInterop.Common",
        };
        var checkedNames = new HashSet<string>(followNames, StringComparer.OrdinalIgnoreCase);
        foreach (var f in Directory.GetFiles(coreDir, "*.dll"))
            checkedNames.Add(Path.GetFileNameWithoutExtension(f));

        // Negative control: prove our scanner catches LongtermTargetBuffer.TryGet(EntityID, out LongTargetInfo)!
        using (var vAiAsm = AssemblyDefinition.ReadAssembly(Path.Combine(interopDir, "Sprocket.Vehicles.AI.dll"), readerParams))
        {
            var ltbType = vAiAsm.MainModule.GetType("Sprocket.ArtificialIntelligence.LongtermTargetBuffer");
            var tryGetMethod = ltbType?.Methods.FirstOrDefault(m => m.Name == "TryGet");
            Require(tryGetMethod != null, "Located LongtermTargetBuffer.TryGet for negative control", ref passed);
            var negProblem = ScanInteropRoot(mod.ImportReference(tryGetMethod!), interopNames, followNames, checkedNames);
            Require(negProblem != null && negProblem.StartsWith("[byref-valuetype]", StringComparison.Ordinal),
                "Negative control catches LongtermTargetBuffer.TryGet [byref-valuetype] stack-smash hazard", ref passed);
        }

        var roots = new SortedDictionary<string, MethodReference>(StringComparer.Ordinal);
        foreach (var type in mod.GetTypes())
        {
            foreach (var method in type.Methods)
            {
                if (!method.HasBody) continue;
                foreach (var ins in method.Body.Instructions)
                {
                    if (ins.Operand is MethodReference mr && followNames.Contains(ScopeName(mr.DeclaringType)))
                    {
                        string sig = Sig(mr);
                        if (!roots.ContainsKey(sig))
                            roots[sig] = mr;
                    }
                }
            }
        }

        Require(roots.Count > 0, $"Discovered {roots.Count} interop call roots", ref passed);

        foreach (var (sig, root) in roots)
        {
            string? problem = ScanInteropRoot(root, interopNames, followNames, checkedNames);
            if (problem != null)
                throw new Exception($"Interop hazard in {sig}: {problem}");
            passed++;
        }

        return passed;
    }

    private static string? ScanInteropRoot(
        MethodReference root,
        HashSet<string> interopNames,
        HashSet<string> followNames,
        HashSet<string> checkedNames)
    {
        // Check root signature directly for Il2CppSystem.ValueType byref or Il2CppReferenceArray<ValueType> hazards!
        string? sigHazard = CheckValueTypeMarshallingHazard(root);
        if (sigHazard != null)
            return sigHazard;

        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(MethodReference Method, string Path, int Depth)>();
        queue.Enqueue((root, Sig(root), 0));

        while (queue.Count > 0)
        {
            var (mref, path, depth) = queue.Dequeue();
            string key = Sig(mref) + "@" + ScopeName(mref.DeclaringType);
            if (!visited.Add(key)) continue;

            if (mref.Name == "GetPinnableReference" &&
                (mref.DeclaringType?.Name.StartsWith("ReadOnlySpan", StringComparison.Ordinal) == true ||
                 mref.DeclaringType?.Name.StartsWith("Span", StringComparison.Ordinal) == true))
            {
                return $"[span] {mref.FullName} via {path}";
            }

            MethodDefinition? md = null;
            try
            {
                md = mref.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                if (checkedNames.Contains(ScopeName(mref.DeclaringType)))
                    return $"[missing-asm] {mref.FullName} via {path}";
                continue;
            }

            if (md == null)
            {
                if (checkedNames.Contains(ScopeName(mref.DeclaringType)))
                    return $"[missing] {mref.FullName} via {path}";
                continue;
            }

            if (interopNames.Contains(md.Module.Assembly.Name.Name) && md.HasBody)
            {
                if (md.Body.Instructions.Any(x => x.OpCode == OpCodes.Ldstr && x.Operand as string == "Method unstripping failed"))
                    return $"[stripped] {md.FullName} throws 'Method unstripping failed' via {path}";

                var ptrField = md.Body.Instructions
                    .Where(x => x.OpCode == OpCodes.Ldsfld && x.Operand is FieldReference f && f.Name.StartsWith("NativeMethodInfoPtr_", StringComparison.Ordinal))
                    .Select(x => ((FieldReference)x.Operand).Resolve())
                    .FirstOrDefault(f => f != null);

                if (ptrField != null)
                {
                    int duplicateNamedFields = ptrField.DeclaringType.Fields.Count(f => f.Name == ptrField.Name);
                    if (duplicateNamedFields > 1)
                        return $"[alias] duplicate NativeMethodInfoPtr field {ptrField.FullName} ({duplicateNamedFields}x) via {path}";

                    int writesInCctor = CountFieldWritesInCctor(ptrField);
                    if (writesInCctor > 1)
                        return $"[alias] NativeMethodInfoPtr field {ptrField.FullName} written {writesInCctor}x in .cctor via {path}";
                }
            }

            if (!followNames.Contains(md.Module.Assembly.Name.Name) || !md.HasBody || depth >= 8)
                continue;

            foreach (var ins in md.Body.Instructions)
            {
                if (ins.Operand is MethodReference callee)
                    queue.Enqueue((callee, path + " -> " + Sig(callee), depth + 1));
            }
        }

        return null;
    }

    private static string? CheckValueTypeMarshallingHazard(MethodReference mref)
    {
        if (mref.ReturnType is ByReferenceType byRefRet && IsIl2CppValueTypeClass(byRefRet.ElementType))
            return $"[byref-valuetype] ref return {byRefRet.ElementType.FullName} in {Sig(mref)}";

        foreach (var p in mref.Parameters)
        {
            if (p.ParameterType is ByReferenceType byRefParam && IsIl2CppValueTypeClass(byRefParam.ElementType))
                return $"[byref-valuetype] out/ref {byRefParam.ElementType.FullName} parameter '{p.Name}' in {Sig(mref)}";
        }

        return null;
    }

    private static bool IsIl2CppValueTypeClass(TypeReference? tr)
    {
        if (tr == null || tr.IsValueType || tr is GenericParameter) return false;
        try
        {
            var cur = tr.Resolve();
            while (cur != null)
            {
                if (cur.FullName == "Il2CppSystem.ValueType")
                    return true;
                cur = cur.BaseType?.Resolve();
            }
        }
        catch { }
        return false;
    }

    private static int CountFieldWritesInCctor(FieldDefinition field)
    {
        var cctor = field.DeclaringType.Methods.FirstOrDefault(m => m.Name == ".cctor" && m.HasBody);
        if (cctor == null) return 0;
        int writes = 0;
        foreach (var ins in cctor.Body.Instructions)
        {
            if (ins.OpCode == OpCodes.Stsfld && ins.Operand is FieldReference fr && fr.Resolve() == field)
                writes++;
        }
        return writes;
    }

    private static string ScopeName(TypeReference? t)
    {
        if (t == null) return "?";
        while (t.IsNested && t.DeclaringType != null) t = t.DeclaringType;
        if (t is TypeSpecification ts) return ScopeName(ts.ElementType);
        return t.Scope switch
        {
            AssemblyNameReference a => a.Name,
            ModuleDefinition m => m.Assembly.Name.Name,
            ModuleReference r => r.Name,
            _ => t.Scope?.Name ?? "?"
        };
    }

    private static string Sig(MethodReference m) =>
        $"{m.DeclaringType.FullName}::{m.Name}{(m.HasGenericParameters ? "<" + string.Join(",", m.GenericParameters.Select(g => g.Name)) + ">" : "")}({string.Join(",", m.Parameters.Select(p => p.ParameterType.FullName))})";

    private static void Require(bool condition, string message, ref int passed)
    {
        if (!condition) throw new Exception("Assembly check failed: " + message);
        passed++;
    }
}
