using System.Globalization;
using System.Text.Json.Nodes;

namespace SprocketExpandedBallistics.Materials;

/// <summary>
/// Live state for the UI Kit material editor. The draft and its transaction stay authoritative;
/// this class holds the selected row, per-item uncommitted field text, archive visibility and
/// derived right-hand balance values.
/// </summary>
internal sealed class MaterialEditorModel
{
    internal static readonly string[] Fields = { "label", "date", "rhaFactor", "density", "spallFactor", "costMultiplier" };
    private readonly MaterialEditorDraft draft;
    private readonly Dictionary<(string Id, string Field), string> edits = new();
    private readonly Dictionary<(string Id, string Field), string?> errors = new();
    private readonly List<MaterialEditorRow> rows = new();
    private readonly Dictionary<string, string> baselineItems = new(StringComparer.Ordinal);
    private readonly HashSet<string> baselineArchived = new(StringComparer.Ordinal);
    private string? selectedId;
    private int selected = -1;

    internal MaterialEditorModel(MaterialEditorDraft draft)
    {
        this.draft = draft;
        CaptureBaseline();
        Rebuild();
    }

    internal IReadOnlyList<MaterialEditorRow> Rows => rows;
    internal int SelectedIndex => selected;
    internal string? SelectedId => selectedId;
    internal bool ShowArchived { get; set; }
    internal int ArchivedCount => rows.Count(r => r.Archived);
    internal int ActiveCount => rows.Count - ArchivedCount;
    internal bool HasErrors => errors.Values.Any(error => error != null);
    internal string? FirstError => errors.Values.FirstOrDefault(error => error != null);
    internal string? SelectedGroup => selected >= 0 && selected < rows.Count ? rows[selected].Group : null;
    internal string? SelectedLabel => selected >= 0 && selected < rows.Count ? rows[selected].Label : null;
    internal bool IsSelectedDraft => selected >= 0 && selected < rows.Count && rows[selected].Draft;
    internal bool IsSelectedArchived => selected >= 0 && selected < rows.Count && rows[selected].Archived;
    internal bool CanArchive(string id) => draft.CanArchive(id);
    internal bool CanArchiveSelected => selectedId != null && draft.CanArchive(selectedId);
    internal bool CanRestoreSelected => selectedId != null && draft.CanRestore(selectedId);
    internal bool CanDeleteSelectedDraft => selectedId != null && draft.CanDeleteDraft(selectedId);

    private JsonObject? Item => selected >= 0 && selected < rows.Count && rows[selected].Index >= 0 && rows[selected].Index < draft.Items.Count
        ? draft.Items[rows[selected].Index]!.AsObject() : null;

    private void CaptureBaseline()
    {
        baselineItems.Clear();
        foreach (var node in draft.Items)
        {
            var item = node!.AsObject();
            baselineItems[item["id"]!.GetValue<string>()] = item.ToJsonString();
        }
        baselineArchived.Clear();
        foreach (var id in draft.ArchivedIds) baselineArchived.Add(id);
    }

    internal void Select(string id)
    {
        selectedId = id;
        Rebuild();
    }

    internal void Reload()
    {
        edits.Clear();
        errors.Clear();
        CaptureBaseline();
        Rebuild();
    }

    private void Rebuild()
    {
        rows.Clear();
        for (var i = 0; i < draft.Items.Count; i++)
        {
            var item = draft.Items[i]!.AsObject();
            var id = item["id"]!.GetValue<string>();
            var label = item["label"]?.GetValue<string>() ?? id;
            var behavior = item["behavior"]?.GetValue<string>() ?? "passive";
            var isDraft = !draft.IsSaved(id);
            var isArchived = draft.IsArchived(id);
            rows.Add(new(id, label, MaterialEditorView.GroupOf(id, label, behavior), behavior, i, isDraft, isArchived));
        }
        var sorted = MaterialEditorView.Sorted(rows);
        rows.Clear();
        rows.AddRange(sorted);
        selected = rows.FindIndex(r => r.Id == selectedId);
        if (selected < 0)
        {
            var fallback = rows.FindIndex(r => ShowArchived || !r.Archived);
            selected = fallback >= 0 ? fallback : (rows.Count == 0 ? -1 : 0);
            selectedId = selected < 0 ? null : rows[selected].Id;
        }
    }

    internal IReadOnlyList<MaterialEditorRow> VisibleRows(string? search)
    {
        IEnumerable<MaterialEditorRow> list = ShowArchived ? rows : rows.Where(r => !r.Archived);
        if (!string.IsNullOrWhiteSpace(search))
            list = list.Where(r => r.Label.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                   r.Id.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                                   r.Group.Contains(search, StringComparison.OrdinalIgnoreCase));
        return list.ToArray();
    }

    private static string RawText(JsonObject? item, string field)
    {
        if (item == null) return "";
        var node = item[field];
        if (node == null) return "";
        return field switch
        {
            "label" or "date" => node.GetValue<string>(),
            _ => node.GetValue<double>().ToString("0.########", CultureInfo.InvariantCulture)
        };
    }

    internal string Text(string field)
    {
        if (selectedId != null && edits.TryGetValue((selectedId, field), out var edited)) return edited;
        return RawText(Item, field);
    }

    internal string? Error(string field) => selectedId != null && errors.TryGetValue((selectedId, field), out var error) ? error : null;
    internal string ErrorText => FirstError ?? "";

    /// <summary>Keeps typed text stable, applies valid values to the draft immediately and marks invalid ones.</summary>
    internal void Edit(string field, string text)
    {
        var item = Item;
        if (item == null || selectedId == null) return;
        edits[(selectedId, field)] = text;
        var check = MaterialEditorView.CheckField(field, text);
        if (!check.Ok)
        {
            errors[(selectedId, field)] = check.Error;
            return;
        }
        errors.Remove((selectedId, field));
        if (field is "rhaFactor" or "density" or "spallFactor" or "costMultiplier")
            draft.Set(rows[selected].Index, field, check.Value.ToString(CultureInfo.InvariantCulture));
        else
            draft.Set(rows[selected].Index, field, text);
    }

    internal void Commit(string field)
    {
        if (selectedId == null || !edits.TryGetValue((selectedId, field), out var text)) return;
        Edit(field, text);
        if (errors.TryGetValue((selectedId, field), out var error) && error != null) return;
        edits.Remove((selectedId, field));
        if (field == "label")
        {
            selectedId = Item?["id"]?.GetValue<string>() ?? selectedId;
            Rebuild();
        }
    }

    internal string AddSimple()
    {
        var idx = draft.AddSimple();
        var id = draft.Items[idx]!["id"]!.GetValue<string>();
        selectedId = id;
        Rebuild();
        return id;
    }

    internal string? DuplicateSelected()
    {
        if (Item == null || selected < 0) return null;
        var idx = draft.DuplicateSimple(rows[selected].Index);
        var id = draft.Items[idx]!["id"]!.GetValue<string>();
        selectedId = id;
        Rebuild();
        return id;
    }

    internal bool RemoveOrArchive(string id, out bool wasDraft, out string? label)
    {
        wasDraft = false;
        label = rows.FirstOrDefault(r => r.Id == id)?.Label;
        var rowIndex = rows.FindIndex(r => r.Id == id);
        if (draft.CanDeleteDraft(id))
        {
            wasDraft = true;
            if (!draft.DeleteDraft(id)) return false;
            foreach (var key in edits.Keys.Where(k => k.Id == id).ToArray()) edits.Remove(key);
            foreach (var key in errors.Keys.Where(k => k.Id == id).ToArray()) errors.Remove(key);
            if (selectedId == id) selectedId = NextVisibleId(rowIndex, id);
            Rebuild();
            return true;
        }
        if (draft.CanArchive(id))
        {
            if (!draft.SetArchived(id, true)) return false;
            if (!ShowArchived && selectedId == id) selectedId = NextVisibleId(rowIndex, id);
            Rebuild();
            return true;
        }
        return false;
    }

    internal bool Restore(string id, out string? label)
    {
        label = rows.FirstOrDefault(r => r.Id == id)?.Label;
        if (!draft.SetArchived(id, false)) return false;
        selectedId = id;
        Rebuild();
        return true;
    }

    private string? NextVisibleId(int rowIndex, string excludingId)
    {
        for (int i = rowIndex + 1; i < rows.Count; i++)
            if (rows[i].Id != excludingId && (ShowArchived || !rows[i].Archived)) return rows[i].Id;
        for (int i = rowIndex - 1; i >= 0; i--)
            if (rows[i].Id != excludingId && (ShowArchived || !rows[i].Archived)) return rows[i].Id;
        return null;
    }

    internal bool Dirty => DirtyState().Dirty;
    internal string DirtySummary => DirtyState().Summary;

    private (bool Dirty, string Summary) DirtyState()
    {
        int edited = 0, added = 0;
        foreach (var node in draft.Items)
        {
            var item = node!.AsObject();
            var id = item["id"]!.GetValue<string>();
            if (!baselineItems.TryGetValue(id, out var prior)) added++;
            else if (prior != item.ToJsonString() || edits.Keys.Any(k => k.Id == id)) edited++;
        }
        int archived = draft.ArchivedIds.Count(id => !baselineArchived.Contains(id));
        int restored = baselineArchived.Count(id => !draft.ArchivedIds.Contains(id));
        int invalid = errors.Values.Count(v => v != null);
        var parts = new List<string>();
        static string Plural(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        if (edited > 0) parts.Add(Plural(edited, "material edited", "materials edited"));
        if (added > 0) parts.Add(Plural(added, "new material", "new materials"));
        if (archived > 0) parts.Add(Plural(archived, "material archived", "materials archived"));
        if (restored > 0) parts.Add(Plural(restored, "material restored", "materials restored"));
        if (invalid > 0) parts.Add(Plural(invalid, "invalid entry", "invalid entries"));
        return (parts.Count > 0, parts.Count > 0 ? string.Join(" · ", parts) : "No unsaved changes");
    }

    internal bool CanSave(out string? reason)
    {
        foreach (var pair in errors)
        {
            if (pair.Value == null) continue;
            var name = rows.FirstOrDefault(r => r.Id == pair.Key.Id)?.Label ?? pair.Key.Id;
            reason = $"{name}: {pair.Value}";
            return false;
        }
        for (var i = 0; i < draft.Items.Count; i++)
        {
            var item = draft.Items[i]!.AsObject();
            var id = item["id"]!.GetValue<string>();
            string Get(string field) => edits.TryGetValue((id, field), out var edited) ? edited : RawText(item, field);
            var err = MaterialEditorView.CheckMaterial(Get("label"), Get("date"), Get("rhaFactor"), Get("density"), Get("spallFactor"), Get("costMultiplier"));
            if (err != null)
            {
                if (id == selectedId)
                {
                    foreach (var f in Fields)
                    {
                        var check = MaterialEditorView.CheckField(f, Get(f));
                        if (!check.Ok) { errors[(id, f)] = check.Error; break; }
                    }
                }
                reason = err;
                return false;
            }
        }
        reason = null;
        return true;
    }

    /// <summary>Writes every valid typed value to the draft before the existing transaction runs.</summary>
    internal void ApplyPending()
    {
        foreach (var pair in errors)
            if (pair.Value != null) throw new FormatException(pair.Value);
        for (var i = 0; i < draft.Items.Count; i++)
        {
            var item = draft.Items[i]!.AsObject();
            var id = item["id"]!.GetValue<string>();
            foreach (var field in Fields)
            {
                var text = edits.TryGetValue((id, field), out var edited) ? edited : RawText(item, field);
                var check = MaterialEditorView.CheckField(field, text);
                if (!check.Ok) throw new FormatException(check.Error);
                draft.Set(i, field, field is "rhaFactor" or "density" or "spallFactor" or "costMultiplier"
                    ? check.Value.ToString(CultureInfo.InvariantCulture) : text);
            }
        }
        edits.Clear();
    }

    internal MaterialBalanceResult Balance
    {
        get
        {
            var rha = MaterialEditorView.CheckField("rhaFactor", Text("rhaFactor")).Value;
            var density = MaterialEditorView.CheckField("density", Text("density")).Value;
            var cost = MaterialEditorView.CheckField("costMultiplier", Text("costMultiplier")).Value;
            return MaterialBalance.Calculate((float)rha, (float)density, (float)cost);
        }
    }

    internal double CostPerSquareMetre => MaterialEditorView.CostPerSquareMetre(
        MaterialEditorView.CheckField("density", Text("density")).Value,
        MaterialEditorView.CheckField("costMultiplier", Text("costMultiplier")).Value);

    internal string RecipeLabel
    {
        get
        {
            var role = Item?["reactionRecipe"]?.GetValue<string>();
            if (string.IsNullOrEmpty(role) || role == "none") return "None";
            return draft.ReactionChoices.FirstOrDefault(choice => choice.Id == role).Label ?? role;
        }
    }

    internal string ReactionSummary
    {
        get
        {
            var item = Item;
            if (item == null) return "";
            var behavior = item["behavior"]?.GetValue<string>() ?? "passive";
            var response = item["response"] as JsonObject;
            if (response == null) return "Passive material: native RHA, density and spall only.";
            var id = response["responseId"]?.GetValue<string>() ?? "editor";
            var calibration = response["calibration"] as JsonObject;
            var heat = calibration?["heatRetention"]?.GetValue<double>();
            var loss = calibration?["lossPerReference"]?.GetValue<double>();
            var parts = new List<string> { behavior, id };
            if (heat is { } h) parts.Add($"HEAT x{h:0.###}");
            if (loss is { } l) parts.Add($"loss {l:0.###}");
            return string.Join(" · ", parts);
        }
    }

    internal string CostText => Balance.IsValid
        ? $"{Balance.EffectiveCostMultiplier:0.000}x effective · {CostPerSquareMetre:0} /m²"
        : "Invalid values";
}
