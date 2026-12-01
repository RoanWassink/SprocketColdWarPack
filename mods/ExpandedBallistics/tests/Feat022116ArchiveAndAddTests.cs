using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SprocketExpandedBallistics.Materials;

namespace SprocketExpandedBallistics;

/// <summary>
/// 0.22.116: Add &amp; archive (soft-delete) for shells and simple materials, preserving saved-vehicle loading.
/// </summary>
internal static class Feat022116ArchiveAndAddTests
{
    private static string SourceRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "SprocketExpandedBallistics.csproj"))) return d.FullName;
        throw new DirectoryNotFoundException("Could not find source root containing SprocketExpandedBallistics.csproj");
    }

    internal static void Run(Action<bool, string> sink)
    {
        int checks = 0, failures = 0;
        void Check(bool ok, string msg) { checks++; if (!ok) failures++; sink(ok, "FEAT116: " + msg); }

        var srcRoot = SourceRoot();
        var scratch = Path.Combine(Fix02228Tests.FixtureRoot(), "eb-feat116-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            TestShellArchiving(Check, scratch);
            TestSimpleMaterials(Check, srcRoot, scratch);
            TestSourceGuards(Check, srcRoot);
        }
        finally
        {
            if (Directory.Exists(scratch))
            {
                foreach (var f in Directory.GetFiles(scratch, "*", SearchOption.AllDirectories))
                    File.SetAttributes(f, FileAttributes.Normal);
                Directory.Delete(scratch, true);
            }
        }
        Console.WriteLine($"FEAT022116 SUMMARY: {checks} checks, {failures} failures");
    }

    private static void TestShellArchiving(Action<bool, string> check, string scratch)
    {
        // 1. Parsing archived boolean strictly + default false
        var defaultsNode = JsonNode.Parse(ReleaseProfiles.Defaults())!.AsObject();
        var first = defaultsNode["profiles"]![0]!.AsObject();
        first["archived"] = true;
        var parsed = ShellProfiles.Parse(defaultsNode.ToJsonString());
        check(parsed[0].Archived && parsed.Skip(1).All(p => !p.Archived), "ShellProfiles.Parse reads archived=true and defaults others to false");

        var badNode = JsonNode.Parse(defaultsNode.ToJsonString())!.AsObject();
        badNode["profiles"]![0]!["archived"] = "yes";
        var rejected = false;
        try { ShellProfiles.Parse(badNode.ToJsonString()); } catch (FormatException) { rejected = true; }
        check(rejected, "ShellProfiles.Parse rejects non-boolean archived");

        // 2. Capacity > 32 (128 limit)
        check(ShellProfiles.MaximumProfiles == 128, "ShellProfiles.MaximumProfiles raised to 128");
        var seed = defaultsNode["profiles"]![1]!.ToJsonString();
        var capRoot = new JsonObject { ["schemaVersion"] = 1, ["profiles"] = new JsonArray() };
        for (int i = 1; i <= 45; i++)
        {
            var p = JsonNode.Parse(seed)!.AsObject();
            p["id"] = "cap_" + i;
            p["label"] = "Cap " + i;
            if (i <= 15) p["archived"] = true;
            capRoot["profiles"]!.AsArray().Add(p);
        }
        var capParsed = ShellProfiles.Parse(capRoot.ToJsonString());
        check(capParsed.Count == 45 && capParsed.Count(p => p.Archived) == 15, "catalogue accepts >32 profiles with archived mix");

        // 3. Availability, Selectable, Resolve, Text tags
        var context = new ShellEraContext(
            new ShellNativeDate(1990, 1, 1),
            new[] { "Early", "Coldwar1", "Coldwar2", "Coldwar3" },
            new[] { new ShellNativeDate(1900, 1, 1), new ShellNativeDate(1945, 9, 4), new ShellNativeDate(1960, 1, 1), new ShellNativeDate(1975, 1, 1) },
            3,
            new HashSet<string>(new[] { "ap", "aphe", "he", "heat", "hesh", "apfsds", "atgm", "atgm_gun" }, StringComparer.Ordinal),
            7.5,
            new HashSet<string>(new[] { "expandedBallistics_ap", "expandedBallistics_aphe", "expandedBallistics_he", "expandedBallistics_heat", "expandedBallistics_hesh", "expandedBallistics_apfsds", "expandedBallistics_atgm", "expandedBallistics_atgm_gun" }, StringComparer.Ordinal));

        var heProfile = parsed.Single(p => p.Id == "he") with { Archived = true };
        var avail = ShellEraSelection.Availability(heProfile, context, false);
        check(!avail.Selectable && avail.Reason == "Archived", "archived shell availability returns Selectable=false, Reason='Archived'");
        check(ShellEditorText.AvailabilityTag("Archived") == "ARCHIVED" && ShellEditorText.Dimmed(false, "Archived"),
            "Archived tag is ARCHIVED and dimmed");
        check(ShellEditorText.AvailabilityTag("Archive (retired 1960)") == "ARCHIVE" && !ShellEditorText.Dimmed(true, "Archive (retired 1960)"),
            "keepAfterRetirement Archive tag stays ARCHIVE and not dimmed");

        var listWithoutKeep = ShellEraSelection.Selectable(new[] { heProfile }, context, false, null);
        var listWithKeep = ShellEraSelection.Selectable(new[] { heProfile }, context, false, new HashSet<string>(new[] { heProfile.Id }));
        check(listWithoutKeep.Count == 0 && listWithKeep.Count == 1 && listWithKeep[0].Id == "he",
            "Selectable hides archived shell from pickers unless kept by a loaded vehicle");
        check(ShellEraPolicy.Allowed(heProfile, context) && ShellEraPolicy.Effective(heProfile, context) == heProfile,
            "ShellEraPolicy still allows and resolves archived shell for loaded vehicles");
        check(ShellProfiles.Resolve(heProfile.Id, false, new[] { heProfile }) == heProfile.Id,
            "ShellProfiles.Resolve keeps archived shell ID instead of falling back to vanilla");

        // 4. ShellEditorModel + ModularShellDraft archive/restore/duplicate/save + ReleaseProfiles.Upgrade
        var dir = Path.Combine(scratch, "shells");
        Directory.CreateDirectory(dir);
        var runtimePath = Path.Combine(dir, "shells.json");
        var authoringPath = Path.Combine(dir, "modules.json");
        var importPath = Path.Combine(dir, "modules.import.json");
        File.WriteAllText(runtimePath, ReleaseProfiles.Defaults());

        var m = ShellEditorModel.Open(runtimePath, authoringPath, importPath, false, null, () => 0);
        var initialCount = m.Count;
        var targetId = m.IdAt(0);
        check(!m.CanDelete(0) && m.CanArchive(0) && !m.CanRestore(0), "saved active shell cannot be deleted, can be archived");
        check(m.Archive(0), "Archive(0) succeeds");
        check(m.Dirty && m.DirtySummary.Contains("archived", StringComparison.OrdinalIgnoreCase), "DirtySummary mentions archived shell");
        check(m.ArchivedCount == 1 && m.ActiveCount == initialCount - 1, "ArchivedCount=1 and ActiveCount decremented");
        check(m.Filtered("").All(r => r.Id != targetId), "archived shell hidden from Filtered when ShowArchived=false");
        check(m.Selected >= 0 && m.SelectedId != targetId, "Archive moves selection to a remaining visible shell");

        m.ShowArchived = true;
        check(m.Filtered("").Any(r => r.Id == targetId && r.Archived && r.Tag == "ARCHIVED" && r.State == "ARCHIVED"),
            "ShowArchived=true reveals archived shell with ARCHIVED tag and state");

        // Duplicate an archived shell -> new draft is active
        var archIdx = m.IndexOf(targetId);
        var dupIdx = m.Duplicate(archIdx);
        check(dupIdx >= 0 && !m.IsArchived(dupIdx) && m.CanDelete(dupIdx), "duplicating an archived shell creates an active non-archived draft");
        var dupId = m.IdAt(dupIdx);

        var save1 = m.Save();
        check(save1.Ready && !m.Dirty, "Save succeeds cleanly after archiving + duplicating");
        var savedProfiles = ShellProfiles.Parse(File.ReadAllText(runtimePath));
        check(savedProfiles.Single(p => p.Id == targetId).Archived, "shells.json persists archived=true for archived shell");
        check(!savedProfiles.Single(p => p.Id == dupId).Archived, "shells.json keeps duplicated copy active");

        // ReleaseProfiles.Upgrade must not un-archive an archived stock profile
        check(!ReleaseProfiles.Upgrade(runtimePath) && ShellProfiles.Parse(File.ReadAllText(runtimePath)).Single(p => p.Id == targetId).Archived,
            "ReleaseProfiles.Upgrade preserves user-archived stock profile");

        // Reopen, restore, save -> archived property omitted cleanly
        var m2 = ShellEditorModel.Open(runtimePath, authoringPath, importPath, false, null, () => 0);
        m2.ShowArchived = true;
        var rIdx = m2.IndexOf(targetId);
        check(m2.IsArchived(rIdx) && m2.CanRestore(rIdx) && !m2.CanArchive(rIdx), "reopened model sees archived shell");
        check(m2.Restore(rIdx) && m2.Dirty && m2.DirtySummary.Contains("restored", StringComparison.OrdinalIgnoreCase), "Restore marks shell restored");
        var save2 = m2.Save();
        check(save2.Ready && !m2.Dirty, "second Save succeeds after restore");
        check(!ShellProfiles.Parse(File.ReadAllText(runtimePath)).Single(p => p.Id == targetId).Archived, "restored shell is active again");
        var rawTarget = JsonNode.Parse(File.ReadAllText(runtimePath))!["profiles"]!.AsArray().Single(p => p!["id"]!.GetValue<string>() == targetId)!.AsObject();
        check(!rawTarget.ContainsKey("archived"), "unarchived shell omits archived property from shells.json");
    }

    private static void TestSimpleMaterials(Action<bool, string> check, string srcRoot, string scratch)
    {
        var dir = Path.Combine(scratch, "materials");
        var techDir = Path.Combine(dir, "Technology");
        Directory.CreateDirectory(techDir);
        var rhaPath = Path.Combine(techDir, "RHA.json");
        var woodPath = Path.Combine(techDir, "ebWood.json");
        File.WriteAllText(rhaPath, "{\"v\":\"0.0\",\"id\":\"\",\"type\":\"rha\",\"date\":\"1900.01.01\",\"properties\":{\"rhaFactor\":1,\"density\":7850,\"spallFactor\":0.0005,\"costMultiplier\":1}}");
        File.Copy(Path.Combine(srcRoot, "native-data/Technology/ebWood.json"), woodPath);

        var respPath = Path.Combine(dir, "responses.json");
        var labelPath = Path.Combine(dir, "materials.editor.json");
        var reactPath = Path.Combine(dir, "reactions.json");
        var respFallback = File.ReadAllText(Path.Combine(srcRoot, "Material/defaults/sprocket.expandedballistics.responses.json"));
        var reactFallback = File.ReadAllText(Path.Combine(srcRoot, "Material/defaults/sprocket.expandedballistics.material.reactions.json"));

        var draft = new MaterialEditorDraft(techDir, respPath, labelPath,
            new[] { ("rha", "Rolled Homogeneous Armour", rhaPath), ("ebWood", "Wood", woodPath) },
            respFallback, reactPath, reactFallback);
        var model = new MaterialEditorModel(draft);

        // 1. RHA cannot be archived; wood can
        check(!draft.CanArchive("rha") && draft.CanArchive("ebWood"), "RHA protected from archiving; ebWood can be archived");
        check(!model.RemoveOrArchive("rha", out _, out _) && model.Rows.Count == 2, "RemoveOrArchive refuses RHA");

        // 2. Add new simple material + edit + multi-item pending error tracking
        var newId = model.AddSimple();
        check(newId == "sprocketCustomMaterial1" && model.SelectedId == newId && model.IsSelectedDraft,
            "AddSimple creates sprocketCustomMaterial1 draft and selects it");
        model.Edit("label", "Composite Wood-Steel");
        model.Commit("label");
        model.Edit("rhaFactor", "0.45");
        model.Commit("rhaFactor");
        model.Edit("density", "3200");
        model.Commit("density");
        model.Edit("spallFactor", "0.0002");
        model.Commit("spallFactor");
        model.Edit("costMultiplier", "1.4");
        model.Commit("costMultiplier");
        model.Edit("date", "1972.05.01");
        model.Commit("date");
        check(model.Dirty && model.DirtySummary.Contains("new material", StringComparison.Ordinal), "DirtySummary reports new material");

        // Duplicate simple material + test draft delete
        var dupId = model.DuplicateSelected();
        check(dupId == "sprocketCustomMaterial2" && model.SelectedId == dupId && model.IsSelectedDraft,
            "DuplicateSelected creates sprocketCustomMaterial2 draft");
        check(model.SelectedLabel == "Composite Wood-Steel (copy)", "DuplicateSelected names copy cleanly");

        // Switch selection with an invalid field on draft 2 -> error persists across selection switches
        model.Edit("rhaFactor", "-5");
        model.Select(newId);
        check(model.HasErrors && !model.CanSave(out _), "invalid field on another material blocks CanSave");
        model.Select(dupId!);
        check(model.Error("rhaFactor") != null, "error remains attached to dupId after switching away and back");

        // Delete draft 2 -> error clears and file not written
        check(model.RemoveOrArchive(dupId!, out var wasDraft, out _) && wasDraft, "RemoveOrArchive deletes unsaved draft");
        check(!model.HasErrors && model.CanSave(out _), "deleting draft drops its error and allows Save");

        // Archive ebWood before saving
        check(model.RemoveOrArchive("ebWood", out wasDraft, out _) && !wasDraft, "RemoveOrArchive archives saved ebWood");
        check(model.ArchivedCount == 1 && model.ActiveCount == 2, "ArchivedCount=1, ActiveCount=2");
        check(model.VisibleRows("").All(r => r.Id != "ebWood"), "archived material hidden when ShowArchived=false");
        model.ShowArchived = true;
        check(model.VisibleRows("").Any(r => r.Id == "ebWood" && r.Archived), "archived material visible when ShowArchived=true");

        model.ApplyPending();
        draft.Save();

        // Verify Technology JSON written for custom material and ebWood.json kept on disk
        var customFile = Path.Combine(techDir, "SprocketCustomMaterial1.json");
        check(File.Exists(customFile), "SprocketCustomMaterial1.json written to Technology directory");
        check(File.Exists(woodPath), "archived ebWood.json stays on disk so saved vehicles still load");
        using (var customDoc = JsonDocument.Parse(File.ReadAllText(customFile)))
        {
            var rootEl = customDoc.RootElement;
            check(rootEl.GetProperty("type").GetString() == "sprocketCustomMaterial1"
                && rootEl.GetProperty("date").GetString() == "1972.05.01"
                && Math.Abs(rootEl.GetProperty("properties").GetProperty("rhaFactor").GetDouble() - 0.45) < 1e-9
                && Math.Abs(rootEl.GetProperty("properties").GetProperty("density").GetDouble() - 3200) < 1e-9,
                "custom material Technology JSON has expected schema and values");
        }
        var editorText = File.ReadAllText(labelPath);
        check(MaterialEditorDraft.ReadLabels(editorText)["sprocketCustomMaterial1"]!.GetValue<string>() == "Composite Wood-Steel",
            "materials.editor.json stores custom material label");
        check(MaterialEditorDraft.ReadArchived(editorText).SetEquals(new[] { "ebWood" }),
            "materials.editor.json persists archived=[ebWood]");

        // 3. Visibility in MaterialMenuVisibility
        check(MaterialMenuVisibility.Visible("sprocketCustomMaterial1", false, false, archived: false),
            "new simple material is visible in MaterialMenuVisibility");
        check(!MaterialMenuVisibility.Visible("ebWood", false, false, archived: true),
            "archived material is hidden in MaterialMenuVisibility");
        check(MaterialMenuVisibility.CurrentPrompt("ebWood", "Wood", archived: true) == "Wood — Archived",
            "CurrentPrompt labels archived material when loaded on a plate");

        // 4. Reload session -> add another -> restore ebWood -> save again (no JsonFileTransaction conflict)
        var draft2 = new MaterialEditorDraft(techDir, respPath, labelPath,
            new[] { ("rha", "Rolled Homogeneous Armour", rhaPath), ("ebWood", "Wood", woodPath), ("sprocketCustomMaterial1", "Composite Wood-Steel", customFile) },
            respFallback, reactPath, reactFallback);
        var model2 = new MaterialEditorModel(draft2);
        check(model2.ArchivedCount == 1 && model2.VisibleRows("").Any(r => r.Id == "sprocketCustomMaterial1"),
            "reloaded draft retains archived ebWood and saved sprocketCustomMaterial1");
        var thirdId = model2.AddSimple();
        check(thirdId == "sprocketCustomMaterial2", "sequential ID skips existing SprocketCustomMaterial1.json");
        check(model2.Restore("ebWood", out _) && model2.ArchivedCount == 0, "Restore unarchives ebWood");
        model2.ApplyPending();
        draft2.Save();
        check(File.Exists(Path.Combine(techDir, "SprocketCustomMaterial2.json"))
            && MaterialEditorDraft.ReadArchived(File.ReadAllText(labelPath)).Count == 0,
            "second save writes SprocketCustomMaterial2.json and clears archived list");

        // 5. ReadArchived validation
        var badArch = false;
        try { MaterialEditorDraft.ReadArchived("{\"schemaVersion\":1,\"labels\":{},\"archived\":\"bad\"}"); } catch (FormatException) { badArch = true; }
        check(badArch, "ReadArchived rejects non-array archived field");
    }

    private static void TestSourceGuards(Action<bool, string> check, string srcRoot)
    {
        var csFiles = Directory.EnumerateFiles(srcRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Contains(Path.DirectorySeparatorChar + "tests" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                     && !p.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .ToArray();
        int patchCount = 0;
        foreach (var file in csFiles)
            patchCount += Regex.Matches(File.ReadAllText(file), @"\[HarmonyPatch\b").Count;
        check(patchCount == 48, $"exact [HarmonyPatch count remains 48 (actual {patchCount})");

        var liveShells = @"E:\SteamLibrary\steamapps\common\Sprocket\BepInEx\config\sprocket.expandedballistics.shells.json";
        if (File.Exists(liveShells))
        {
            var liveParsed = ShellProfiles.Parse(File.ReadAllText(liveShells));
            check(liveParsed.Count >= 1, $"live shells.json parses cleanly ({liveParsed.Count} profiles)");
        }
    }
}
