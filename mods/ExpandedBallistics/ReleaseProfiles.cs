using System.Text.Json;
using System.Text.Json.Nodes;
namespace SprocketExpandedBallistics;

internal static class ReleaseProfiles
{
    internal static string Defaults()
    {
        using var stream=typeof(ReleaseProfiles).Assembly.GetManifestResourceStream("ExpandedBallistics.Defaults")
            ?? throw new InvalidOperationException("Missing built-in shell profiles.");
        using var reader=new StreamReader(stream);
        return reader.ReadToEnd();
    }
    // Frozen 0.21.0 catalogue. Used only to decide whether a live entry is still
    // the shipped default and may be additively replaced by the 0.21.1 default.
    internal static string LegacyDefaults()=>LegacyShellDefaults.Json;
    internal static bool Upgrade(string path)
    {
        var original=File.ReadAllText(path);
        var parsed=ShellProfiles.Parse(original); // Never overwrite invalid custom JSON.
        var frozen=ShellProfiles.Parse(LegacyDefaults()).ToDictionary(p=>p.Id,StringComparer.Ordinal);
        var root=JsonNode.Parse(original)!;
        var entries=root["profiles"]!.AsArray();
        var changed=false;
        foreach(var old in entries.ToArray())
            if(old!["id"]!.GetValue<string>()=="apfsds" && old["label"]!.GetValue<string>() is "APFSDS (beta)" or "APFSDS standard" or "APFSDS")
            {entries.Remove(old);changed=true;}
        var presets=JsonNode.Parse(Defaults())!["profiles"]!.AsArray();
        // Additive replacement: only an entry that still equals the frozen 0.21.0
        // profile is replaced. User-edited labels, numbers and classes stay.
        foreach(var preset in presets)
        {
            var id=preset!["id"]!.GetValue<string>();
            var existing=entries.FirstOrDefault(p=>p!["id"]!.GetValue<string>()==id);
            if(existing==null)continue;
            var live=parsed.FirstOrDefault(p=>p.Id==id);
            if(live==null||!frozen.TryGetValue(id,out var old)||!ShellProfiles.SameProfile(live,old))continue;
            if(ModularShellDraft.SameJson(existing.ToJsonString(),preset.ToJsonString()))continue;
            var copy=JsonNode.Parse(preset!.ToJsonString())!;
            copy["label"]=UniqueLabel(entries,copy["label"]!.GetValue<string>(),existing);
            var index=entries.IndexOf(existing);
            entries[index]=copy;changed=true;
        }
        foreach(var preset in presets)
        {
            if(entries.Any(p=>p!["id"]!.GetValue<string>()==preset!["id"]!.GetValue<string>()) || entries.Count>=ShellProfiles.MaximumProfiles)continue;
            var copy=JsonNode.Parse(preset!.ToJsonString())!;
            copy["label"]=UniqueLabel(entries,copy["label"]!.GetValue<string>(),null);
            entries.Add(copy);changed=true;
        }
        // 0.22.2 -> retiredAfter fields: only a live entry that still exactly equals
        // the frozen 0.22.2 default receives the new default. User-edited entries
        // keep their values, including an explicit keepAfterRetirement.
        var frozen0222=ShellProfiles.Parse(LegacyShellDefaults0222.Json).ToDictionary(p=>p.Id,StringComparer.Ordinal);
        foreach(var entry in entries.ToArray())
        {
            var id=entry!["id"]!.GetValue<string>();
            if(!frozen0222.TryGetValue(id,out var old0222))continue;
            var live=parsed.FirstOrDefault(p=>p.Id==id);
            if(live==null||!ShellProfiles.SameProfile(live,old0222))continue;
            var preset=presets.FirstOrDefault(p=>p!["id"]!.GetValue<string>()==id);
            if(preset==null||ModularShellDraft.SameJson(entry.ToJsonString(),preset.ToJsonString()))continue;
            var copy=JsonNode.Parse(preset!.ToJsonString())!;
            copy["label"]=UniqueLabel(entries,copy["label"]!.GetValue<string>(),entry);
            entries[entries.IndexOf(entry)]=copy;changed=true;
        }
        // Expose new motor controls without changing established custom ATGM flight.
        foreach(var entry in entries)
        {
            var profile=parsed.FirstOrDefault(p=>p.Id==entry!["id"]!.GetValue<string>());
            if(profile==null || !ShellBalance.IsAtgm(profile.Behavior) || profile.Atgm is not {} flight)continue;
            foreach(var setting in new Dictionary<string,JsonNode?> {
                ["launchSpeed"]=JsonValue.Create(flight.LaunchSpeed ?? flight.FlightSpeed),
                ["launchSpeedMode"]=JsonValue.Create(flight.LaunchSpeedMode),
                ["launchSpeedMultiplier"]=JsonValue.Create(flight.LaunchSpeedMultiplier),
                ["acceleration"]=JsonValue.Create(flight.Acceleration), ["motorDelay"]=JsonValue.Create(flight.MotorDelay), ["motorBurnTime"]=JsonValue.Create(flight.MotorBurnTime),
                ["coastDeceleration"]=JsonValue.Create(flight.CoastDeceleration)})
                if(!entry!.AsObject().ContainsKey(setting.Key)){entry[setting.Key]=setting.Value;changed=true;}
        }
        // Guidance-only stock migration; independently customized warheads are retained.
        foreach(var entry in entries)if(entry is JsonObject obj&&TopAttackStockMigration.Apply(obj))changed=true;
        // Rename recognized stock experimental labels only; preserve custom names and settings.
        var labelUpdates=new Dictionary<string,(string Label,string[] Old)> {
            ["he"]=("HE",new[]{"HE (native blast experiment)"}),
            ["heat"]=("HEAT / HEAT-FS",new[]{"HEAT (jet proxy experiment)"}),
            ["hesh"]=("HESH",new[]{"HESH (spall proxy experiment)"}),
            ["aphe"]=("APHE",new[]{"APHE (enhanced spall)"}),
            ["atgm_konkurs_test"]=("SACLOS ATGM",new[]{"Konkurs-like ATGM","Konkurs-like ATGM (TEST)"}),
            ["atgm_mclos_test"]=("MCLOS ATGM",new[]{"MCLOS keyboard ATGM","MCLOS keyboard ATGM (TEST)"})
        };
        var renamedLabels=new Dictionary<string,(string Old,string New)>(StringComparer.Ordinal);
        foreach(var entry in entries)
        {
            var id=entry!["id"]!.GetValue<string>();
            var currentLabel=entry["label"]!.GetValue<string>();
            if(labelUpdates.TryGetValue(id,out var update) &&
                update.Old.Contains(currentLabel) &&
                !entries.Any(other=>other!=entry&&string.Equals(other!["label"]!.GetValue<string>(),update.Label,StringComparison.OrdinalIgnoreCase)))
            {entry["label"]=update.Label;renamedLabels[id]=(currentLabel,update.Label);changed=true;}
        }
        if(!changed)return false;
        var json=root.ToJsonString(new JsonSerializerOptions{WriteIndented=true});
        _=ShellProfiles.Parse(json);
        var backup=path+".pre-v094-backup";
        for(var suffix=2;File.Exists(backup);suffix++)backup=path+$".pre-v094-backup-{suffix}";
        File.Copy(path,backup,false);
        var temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try{File.WriteAllText(temp,json);File.Move(temp,path,true);}
        finally{if(File.Exists(temp))File.Delete(temp);}
        if(renamedLabels.Count>0)SyncAuthoringLabels(path,renamedLabels);
        return true;
    }
    private static void SyncAuthoringLabels(string runtimePath,Dictionary<string,(string Old,string New)> renamedLabels)
    {
        try
        {
            var dir=Path.GetDirectoryName(runtimePath);
            if(string.IsNullOrEmpty(dir)||!string.Equals(Path.GetFileName(runtimePath),"sprocket.expandedballistics.shells.json",StringComparison.OrdinalIgnoreCase))return;
            var authoringPath=Path.Combine(dir,"sprocket.expandedballistics.modules.json");
            if(!File.Exists(authoringPath))return;
            var doc=JsonNode.Parse(File.ReadAllText(authoringPath));
            if(doc is not JsonObject root)return;
            bool touched=false;
            void UpdateArray(JsonArray? arr)
            {
                if(arr==null)return;
                foreach(var node in arr)
                {
                    if(node is not JsonObject obj||obj["id"] is not JsonValue idVal||!idVal.TryGetValue<string>(out var id)||!renamedLabels.TryGetValue(id,out var pair))continue;
                    if(obj["label"] is JsonValue lv&&lv.TryGetValue<string>(out var lbl)&&lbl==pair.Old){obj["label"]=pair.New;touched=true;}
                    if(obj["legacyProfile"] is JsonObject lp&&lp["label"] is JsonValue lpv&&lpv.TryGetValue<string>(out var lplbl)&&lplbl==pair.Old){lp["label"]=pair.New;touched=true;}
                }
            }
            UpdateArray(root["profiles"] as JsonArray);
            UpdateArray((root["sourceEnvelope"] as JsonObject)?["profiles"] as JsonArray);
            if(!touched)return;
            var updated=root.ToJsonString(new JsonSerializerOptions{WriteIndented=true});
            var temp=authoringPath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{File.WriteAllText(temp,updated);File.Move(temp,authoringPath,true);}
            finally{if(File.Exists(temp))File.Delete(temp);}
        }
        catch{/* Best-effort sync; runtime shells.json upgrade already succeeded. */}
    }
    private static string UniqueLabel(JsonArray entries,string label,JsonNode? replacing)
    {
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var entry in entries)
            if(entry!=replacing&&entry is JsonObject)
                used.Add(entry["label"]!.GetValue<string>());
        if(!used.Contains(label))return label;
        for(var suffix=2;;suffix++)
        {
            var candidate=label+" "+suffix;
            if(!used.Contains(candidate))return candidate;
        }
    }
}
