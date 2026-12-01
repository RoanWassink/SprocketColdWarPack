using System.Globalization;
using BepInEx.Configuration;
using Sprocket.Vehicles.PlateStructures.Design;
using SprocketUiKit;

namespace SprocketExpandedBallistics.Materials;

internal sealed record MaterialEditorCassetteRow(string Id, string Label, string Subtitle);

/// <summary>
/// Material editor on a Sprocket UI Kit panel: materials grouped on the left, checked fields in the
/// middle and live balance numbers, recipe and reaction summary on the right. The Cassettes tab lists
/// the composer's catalogue and opens the composer. Save uses the existing
/// <see cref="MaterialEditorSession"/> transaction. The JSON Editor session remains behind
/// <c>[Material editor] Use UI Kit = false</c>.
/// </summary>
internal static class MaterialEditorPanel
{
    private static ConfigEntry<bool>? useKit;
    internal static bool UseKit => useKit?.Value != false;
    internal static void Configure(ConfigFile config) => useKit = config.Bind("Material editor", "Use UI Kit", true,
        "Open the material editor as a UI Kit panel. false = the older JSON Editor session (kept as a fallback).");

    private static Panel? panel;
    private static MaterialEditorSession? session;
    private static MaterialEditorModel? model;
    private static PlateStructureEditor? editor;
    private static Action? refresh;
    private static int tab;
    private static string search = "";
    private static IReadOnlyList<MaterialEditorRow> filtered = Array.Empty<MaterialEditorRow>();
    private static readonly List<MaterialEditorCassetteRow> cassettes = new();
    private static string? selectedCassette;
    private static readonly UnityEngine.Color ArchivedTint = new(.435f, .408f, .341f, 1);

    internal static bool TryOpen(PlateStructureEditor source, Action refreshAction)
    {
        try
        {
            Ensure();
            var p = panel!;
            if (p.IsOpen && model != null)
            {
                editor = source;
                refresh = refreshAction;
                p.Open();
                p.SetStatus("Editing the open material draft. Save or close it first to reload from disk.", StatusKind.Info);
                return true;
            }
            Load(source, refreshAction);
            if (!p.Open()) return false;
            p.SetStatus($"{model!.ActiveCount} materials in {MaterialEditorView.GroupOrder.Length - 1} groups. Changes stay in the editor until you save.", StatusKind.Info);
            return true;
        }
        catch (Exception ex)
        {
            SprocketExpandedBallistics.Plugin.ModLog.LogWarning("[Material editor] UI Kit panel unavailable; using the JSON Editor session: " + ex);
            return false;
        }
    }

    /// <summary>"Edit materials" and any future entry point use exactly this route.</summary>
    internal static bool OpenOrFallback(PlateStructureEditor source, Action refreshAction)
    {
        if (MaterialEditorRoute.Choose(UseKit, true) == MaterialEditorTarget.UiKit && TryOpen(source, refreshAction))
            return true;
        SprocketJsonEditor.JsonEditor.Open(new MaterialEditorSession(refreshAction));
        return false;
    }

    private static void Load(PlateStructureEditor source, Action refreshAction)
    {
        editor = source;
        refresh = refreshAction;
        tab = 0;
        search = "";
        selectedCassette = null;
        session = new MaterialEditorSession(() =>
        {
            refreshAction();
            try { source.RequestRedraw(); } catch (Exception) { }
        });
        model = new MaterialEditorModel(session.Draft);
        ReadCassettes();
        UpdateFilter();
    }

    private static void ReadCassettes()
    {
        cassettes.Clear();
        try
        {
            var models = SprocketExpandedBallistics.RuntimeArmourResponses.Snapshot.Cassettes;
            if (models == null) return;
            foreach (var pair in models)
                cassettes.Add(new(pair.Key, pair.Value.Preset.Label,
                    $"{pair.Value.DepthMm:0.#} mm - {pair.Value.Preset.Layers.Count(l => l.Material != "air")} layers"));
            cassettes.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex)
        {
            SprocketExpandedBallistics.Plugin.ModLog.LogWarning("[Material editor] Cassette catalogue unavailable: " + ex.Message);
        }
    }

    private static void UpdateFilter()
    {
        if (model == null) { filtered = Array.Empty<MaterialEditorRow>(); return; }
        filtered = model.VisibleRows(search);
    }

    // ---------------- construction (once) ----------------
    private static void Ensure()
    {
        if (panel != null) return;
        var p = UiKit.CreatePanel(SprocketExpandedBallistics.BallisticsKeybindMetadata.Owner, "materials", "Material editor", "Expanded Ballistics", 1600, 900);
        panel = p;
        p.AllowedContexts = UiContexts.Designer;
        p.StayOpenWhilePaused = true;
        p.OnCloseRequest = ConfirmIfDirty;
        p.OnClose += () => { session = null; model = null; filtered = Array.Empty<MaterialEditorRow>(); cassettes.Clear(); selectedCassette = null; };
        p.AddShortcut("Ctrl+S", Save, "save");
        p.AddShortcut("Ctrl+N", AddSimpleMaterial, "new material");
        p.AddShortcut("Ctrl+D", DuplicateMaterial, "duplicate");
        p.AddShortcut("Delete", RemoveOrArchiveSelected, "delete / archive");
        p.AddKeyHint("Enter", "save");
        var cols = p.Columns(430, 0, 430);
        BuildList(cols[0]);
        BuildForm(cols[1]);
        BuildLive(cols[2]);
        SprocketExpandedBallistics.Plugin.ModLog.LogInfo("[Material editor] UI Kit panel created.");
    }

    private static void BuildList(Column c)
    {
        var head = c.Section("Materials", () => model == null ? ""
            : model.ArchivedCount > 0 ? $"{filtered.Count} of {model.ActiveCount} ({model.ArchivedCount} archived)"
            : $"{filtered.Count} of {model.ActiveCount}");
        head.Tabs(new[] { "Materials", "Cassettes" }, () => tab, i =>
        {
            tab = i;
            if (i == 0) panel?.SetStatus("Materials grouped as Steel, Ceramic, Composite and ERA.", StatusKind.Info);
            else panel?.SetStatus(cassettes.Count == 0 ? "The cassette catalogue is unavailable." : "Select a cassette or open the composer.", cassettes.Count == 0 ? StatusKind.Warning : StatusKind.Info);
        });
        head.TextField(() => search, v => { search = v ?? ""; UpdateFilter(); }, "Search material, ID or group")
            .OnChange(v => { search = v ?? ""; UpdateFilter(); }).MaxChars(40).VisibleWhen(() => tab == 0);
        var archiveRow = head.Row(8);
        archiveRow.VisibleWhen(() => tab == 0 && model != null && (model.ArchivedCount > 0 || model.ShowArchived));
        archiveRow.Label(() => $"Show archived ({model?.ArchivedCount ?? 0})", TextStyle.Small).Flex();
        archiveRow.Toggle(() => model?.ShowArchived == true, v => { if (model != null) { model.ShowArchived = v; UpdateFilter(); } })
            .Tooltip("Show archived materials in this list so you can inspect or restore them.");
        c.List<MaterialEditorRow>(() => filtered, (r, row) =>
            {
                row.Title = r.Label;
                row.Subtitle = r.Archived ? r.Group + " · Archived" : r.Draft ? r.Group + " · Draft" : r.Group;
                row.Tag = r.Archived ? "ARCHIVED" : r.Draft ? "DRAFT" : r.Group;
                row.TagChip = false;
                row.Value = r.Archived ? "ARCHIVED" : r.Draft ? "DRAFT" : null;
                row.ValueAccent = r.Draft && !r.Archived;
                if (r.Archived) row.AccentColor = ArchivedTint;
                row.Removable = r.Draft || (model?.CanArchive(r.Id) == true);
                row.Selected = model != null && r.Id == model.SelectedId;
            })
            .OnSelect(r => { model?.Select(r.Id); panel?.SetStatus($"{r.Label} - {r.Group}", StatusKind.Info); })
            .OnRemove(r => RemoveOrArchive(r.Id))
            .Empty("No material matches this search.").VisibleWhen(() => tab == 0).Fill();
        c.List<MaterialEditorCassetteRow>(() => cassettes, (r, row) =>
            {
                row.Title = r.Label;
                row.Subtitle = r.Subtitle;
                row.Tag = "preset";
                row.TagChip = true;
                row.Selected = r.Id == selectedCassette;
            })
            .OnSelect(r => { selectedCassette = r.Id; panel?.SetStatus($"{r.Label}: {r.Subtitle}", StatusKind.Info); })
            .Empty("No cassette catalogue loaded. The composer can still create one.").VisibleWhen(() => tab == 1).Fill();
        var foot = c.Footer("Actions");
        var first = foot.Row(8);
        first.VisibleWhen(() => tab == 0);
        first.Button("New material", AddSimpleMaterial, ButtonStyle.Primary).WithIcon(Icon.Plus)
            .Tooltip("Create a new simple passive material draft (Ctrl+N). Works immediately after Save.");
        first.Button("Duplicate", DuplicateMaterial)
            .EnabledWhen(() => model?.SelectedId != null)
            .Tooltip("Copy the selected material's passive stats into a new simple material draft (Ctrl+D).");
        var second = foot.Row(8);
        second.VisibleWhen(() => tab == 0);
        second.Button("Delete", RemoveOrArchiveSelected, ButtonStyle.Danger).Compact()
            .VisibleWhen(() => model?.IsSelectedDraft == true)
            .Tooltip("Delete this unsaved draft material (Del).");
        second.Button("Archive", RemoveOrArchiveSelected, ButtonStyle.Danger).Compact()
            .VisibleWhen(() => model != null && !model.IsSelectedDraft && !model.IsSelectedArchived)
            .EnabledWhen(() => model?.CanArchiveSelected == true)
            .Tooltip(() => model?.SelectedId == "rha"
                ? "RHA is the game's fallback material and cannot be archived."
                : "Archive this material (Del): hides it from pickers while keeping it so saved vehicles still load.");
        second.Button("Restore", RestoreSelected, ButtonStyle.Primary).Compact()
            .VisibleWhen(() => model?.IsSelectedArchived == true)
            .Tooltip("Restore this archived material back to the active material lists.");
        second.Spacer();
        second.Button("Reload", Reload, ButtonStyle.Quiet).Compact()
            .Tooltip("Re-read the Technology files and the cassette catalogue. Unsaved changes are discarded.");
        var third = foot.Row(8);
        third.Button("Open cassette composer", OpenComposer, ButtonStyle.Normal)
            .EnabledWhen(() => editor != null)
            .Tooltip("Open the cassette composer for the selected plate (or the last inspected plate).");
        third.Button("Reload materials", Reload, ButtonStyle.Quiet)
            .VisibleWhen(() => tab == 1)
            .Tooltip("Re-read the Technology files and the cassette catalogue.");
    }

    private static void BuildForm(Column c)
    {
        var form = c.Section("Fields", () => model?.SelectedLabel ?? "No material selected");
        form.SectionVisibleWhen(() => tab == 0);
        form.Label(() => model?.SelectedGroup ?? "", TextStyle.Small);
        form.Warning("Unsaved simple material draft. Save writes its Technology JSON and refreshes the game immediately.")
            .Severity(StatusKind.Info).VisibleWhen(() => model?.IsSelectedDraft == true);
        form.Warning("Archived: hidden from material pickers, kept so saved vehicles still load. Click Restore to show it again.")
            .Severity(StatusKind.Warning).VisibleWhen(() => model?.IsSelectedArchived == true);
        form.Label("Every value is checked before it reaches the existing save transaction.", TextStyle.Small).Wrap();
        Field(form, "label", "Name");
        Field(form, "date", "Date");
        Field(form, "rhaFactor", "RHA factor");
        Field(form, "density", "Density (kg/m3)");
        Field(form, "spallFactor", "Spall factor");
        Field(form, "costMultiplier", "Cost multiplier");
        form.Label("The MaterialBalance floor is shown live on the right; a lower requested cost is raised by the game.",
            TextStyle.Small).Wrap();

        var info = c.Section("Cassette", () => selectedCassette == null ? "Cassettes" : cassettes.FirstOrDefault(r => r.Id == selectedCassette)?.Label ?? "Cassette");
        info.SectionVisibleWhen(() => tab == 1);
        info.Label(() => selectedCassette == null
            ? "Pick a cassette on the left, or open the composer to build or edit one. Composition editing stays versioned in the composer."
            : cassettes.FirstOrDefault(r => r.Id == selectedCassette)?.Subtitle ?? "", TextStyle.Body).Wrap();
        info.Label("The composer saves a new immutable version; plates keep the version they use. New Technology may need a Sprocket restart.",
            TextStyle.Small).Wrap();
        info.Button("Open cassette composer", OpenComposer, ButtonStyle.Primary).EnabledWhen(() => editor != null);
    }

    private static void Field(Stack body, string field, string label)
    {
        var row = body.Labeled(label);
        var fieldControl = row.TextField(() => model?.Text(field) ?? "", v =>
            {
                model?.Edit(field, v ?? "");
                model?.Commit(field);
            }, field == "date" ? "yyyy.MM.dd" : field == "label" ? "Material name" : "0")
            .MaxChars(field == "label" ? 80 : 16)
            .OnChange(v => model?.Edit(field, v ?? ""))
            .Error(() => model?.Error(field));
        if (field is not "label" and not "date") fieldControl.Numeric();
        fieldControl.Tooltip(field switch
            {
                "label" => "1-80 printable characters. The saved ID never changes.",
                "date" => "Native technology date (yyyy.MM.dd).",
                "rhaFactor" => "Effective RHA per unit thickness; above zero.",
                "density" => "kg/m3; above zero. Also drives the live weight efficiency.",
                "spallFactor" => "Passive spall factor; zero or above.",
                "costMultiplier" => "Requested price. The MaterialBalance floor may raise it.",
                _ => ""
            });
    }

    private static void BuildLive(Column c)
    {
        var live = c.Section("Live", () => model?.SelectedLabel ?? "");
        live.SectionVisibleWhen(() => tab == 0);
        Row(live, "Ts (thickness)", () => model == null ? "" : model.Balance.IsValid ? model.Balance.ThicknessEfficiency.ToString("0.###", CultureInfo.InvariantCulture) : "-");
        Row(live, "Em (weight)", () => model == null ? "" : model.Balance.IsValid ? model.Balance.WeightEfficiency.ToString("0.###", CultureInfo.InvariantCulture) : "-");
        Row(live, "Requested", () => model == null ? "" : model.Balance.IsValid ? model.Balance.RequestedCostMultiplier.ToString("0.###", CultureInfo.InvariantCulture) + "x" : "-");
        Row(live, "Floor", () => model == null ? "" : model.Balance.IsValid ? model.Balance.MinimumCostMultiplier.ToString("0.###", CultureInfo.InvariantCulture) + "x" : "-");
        Row(live, "Effective", () => model == null ? "" : model.Balance.IsValid ? model.Balance.EffectiveCostMultiplier.ToString("0.###", CultureInfo.InvariantCulture) + "x" : "-");
        Row(live, "Cost / m2", () => model == null ? "" : model.Balance.IsValid ? model.CostPerSquareMetre.ToString("0", CultureInfo.InvariantCulture) + " @100 mm" : "-");
        live.Warning(() => model?.Balance.WasAdjusted == true
                ? "Requested cost is below the MaterialBalance floor; the game uses the effective value."
                : "")
            .Severity(StatusKind.Warning).VisibleWhen(() => model?.Balance.WasAdjusted == true);
        live.Label("MODIFIER / REACTION", TextStyle.Section);
        Row(live, "Recipe", () => model?.RecipeLabel ?? "");
        live.Label(() => model?.ReactionSummary ?? "", TextStyle.Small).Wrap().VisibleWhen(() => model != null);
        live.Label("Cost / m2 is one square metre at 100 mm actual thickness, in game cost-per-kg units.", TextStyle.Small).Wrap();
        var foot = c.Footer("Save");
        foot.Label(() => model?.DirtySummary ?? "", TextStyle.Small);
        foot.Label(() => model?.ErrorText ?? "", TextStyle.Small).Wrap();
        var buttons = foot.Row(8);
        buttons.Button("Save", Save, ButtonStyle.Primary).EnabledWhen(() => tab == 0 && model != null && panel?.HasErrors != true)
            .Tooltip("Write Technology, responses, labels and reactions in one transaction with backup and rollback (Ctrl+S).");
        buttons.Button("Close", () => panel?.RequestClose(), ButtonStyle.Quiet).Tooltip("Close; asks first when there are unsaved changes (Esc).");
    }

    private static void Row(Stack body, string label, Func<string> value)
    {
        var row = body.Row(8);
        row.Label(label, TextStyle.Value).Colour("#b8ad94").Width(118);
        row.Label(value, TextStyle.Value).AlignRight().Flex();
    }

    // ---------------- actions ----------------
    private static bool Editing => panel != null && model != null && tab == 0 && panel.CurrentPage == null && !panel.ModalOpen;

    private static void AddSimpleMaterial()
    {
        if (!Editing) return;
        model!.AddSimple();
        UpdateFilter();
        panel!.SetStatus($"New simple material draft {model.SelectedLabel}. Save to add it to the game.", StatusKind.Success);
    }

    private static void DuplicateMaterial()
    {
        if (!Editing || model!.SelectedId == null) return;
        var source = model.SelectedLabel;
        if (model.DuplicateSelected() == null) return;
        UpdateFilter();
        panel!.SetStatus($"Duplicated {source} as {model.SelectedLabel}. Save to add it to the game.", StatusKind.Success);
    }

    private static void RemoveOrArchiveSelected()
    {
        if (!Editing || model!.SelectedId == null) return;
        RemoveOrArchive(model.SelectedId);
    }

    private static void RemoveOrArchive(string id)
    {
        if (model == null) return;
        if (id == "rha")
        {
            panel?.SetStatus("RHA is the game's fallback material and cannot be archived.", StatusKind.Warning);
            return;
        }
        if (!model.RemoveOrArchive(id, out var wasDraft, out var label))
        {
            panel?.SetStatus("This material is already archived. Use Restore to show it again.", StatusKind.Info);
            return;
        }
        UpdateFilter();
        panel?.SetStatus(wasDraft
            ? $"Deleted the draft {label}."
            : $"Archived {label}. Hidden from pickers; saved vehicles still load. Save to apply.",
            StatusKind.Info);
    }

    private static void RestoreSelected()
    {
        if (!Editing || model!.SelectedId == null || !model.CanRestoreSelected) return;
        if (!model.Restore(model.SelectedId, out var label)) return;
        UpdateFilter();
        panel?.SetStatus($"Restored {label}. Save to apply.", StatusKind.Success);
    }

    private static bool ConfirmIfDirty()
    {
        if (panel == null || model == null || !model.Dirty) return true;
        panel.Confirm("Discard changes?", model.DirtySummary + ". Close without saving?", "Discard", () => panel.Close(), ButtonStyle.Danger, "Back");
        return false;
    }

    private static void Save()
    {
        if (panel == null || model == null || session == null || tab != 0) return;
        if (!model.CanSave(out var reason))
        {
            panel.SetStatus(reason ?? "Correct the marked fields before saving.", StatusKind.Error);
            return;
        }
        try
        {
            var savedId = model.SelectedId;
            var savedLabel = model.SelectedLabel ?? "the material";
            var savedTab = tab;
            var savedSearch = search;
            var savedShowArchived = model.ShowArchived;
            model.ApplyPending();
            session.Save();
            if (editor != null && refresh != null)
            {
                Load(editor, refresh);
                tab = savedTab;
                search = savedSearch;
                if (model != null)
                {
                    model.ShowArchived = savedShowArchived;
                    if (savedId != null && model.Rows.Any(r => r.Id == savedId)) model.Select(savedId);
                }
                UpdateFilter();
            }
            else
            {
                model.Reload();
                UpdateFilter();
            }
            panel.SetStatus($"Saved {savedLabel}. The live catalogue was refreshed.", StatusKind.Success);
            SprocketExpandedBallistics.Plugin.ModLog.LogInfo("[Material editor] Saved through the existing MaterialEditorDraft transaction.");
        }
        catch (Exception ex)
        {
            panel.SetStatus("Not saved: " + ex.Message, StatusKind.Error);
            SprocketExpandedBallistics.Plugin.ModLog.LogWarning("[Material editor] Save failed; files unchanged or rolled back: " + ex.Message);
        }
    }

    private static void Reload()
    {
        if (editor == null || refresh == null || panel == null) return;
        if (model?.HasErrors == true) { panel.SetStatus("Fix or clear the marked fields first.", StatusKind.Warning); return; }
        try
        {
            Load(editor, refresh);
            panel.SetStatus($"{model!.Rows.Count} materials reloaded from disk.", StatusKind.Success);
        }
        catch (Exception ex)
        {
            panel.SetStatus("Reload failed: " + ex.Message, StatusKind.Error);
            SprocketExpandedBallistics.Plugin.ModLog.LogWarning("[Material editor] Reload failed: " + ex);
        }
    }

    private static void OpenComposer()
    {
        if (editor == null) { panel?.SetStatus("Inspect a composite plate first, then open the composer.", StatusKind.Warning); return; }
        try { SprocketExpandedBallistics.CassetteComposerPanel.Open(editor); panel?.SetStatus("Cassette composer opened.", StatusKind.Info); }
        catch (Exception ex) { panel?.SetStatus("Composer unavailable: " + ex.Message, StatusKind.Error); }
    }

    internal static void Clear()
    {
        try { if (panel != null) UiKit.DestroyPanel(panel); } catch (Exception) { }
        panel = null; session = null; model = null; editor = null; refresh = null;
        filtered = Array.Empty<MaterialEditorRow>(); cassettes.Clear(); selectedCassette = null;
    }
}
