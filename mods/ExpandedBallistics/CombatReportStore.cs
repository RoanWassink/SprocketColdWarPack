using System.Text.Json;
namespace SprocketExpandedBallistics;
internal static class CombatReportStore
{
    private sealed record Saved(int SchemaVersion,int OmittedShots,List<CombatReportShot> Shots);
    internal static void Load(CombatReportHistory history)
    {
        var path=Path.Combine(DirectoryPath,"last-session.json");if(!File.Exists(path))return;
        if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("Combat report exceeds supported size.");
        var saved=JsonSerializer.Deserialize<Saved>(File.ReadAllText(path),new JsonSerializerOptions{PropertyNameCaseInsensitive=true});
        if(saved?.SchemaVersion!=1||saved.Shots==null)throw new InvalidDataException("Unknown combat report format.");
        history.Restore(saved.Shots,saved.OmittedShots);
    }
    internal static string DirectoryPath=>Path.Combine(BepInEx.Paths.ConfigPath,"sprocket.expandedballistics.combat-report");
    internal static void Save(CombatReportHistory history)
    {
        SaveJson(DirectoryPath,"last-session.json",history.Shots,history.Omitted);
        File.WriteAllText(Path.Combine(DirectoryPath,"last-session.html"),Html(history));
    }
    // Preserve the last completed range impact even if the editor fails to render.
    // Leave the player's normal export untouched until Save or the end of Play.
    // Shot records are replaced, never edited in place. Copy the list on the
    // game thread, and keep at most one waiting snapshot during rapid fire.
    private static readonly object gate=new();
    private static (string Directory,CombatReportShot[] Shots,int Omitted)? pending;
    private static bool writing;
    internal static void SaveRange(CombatReportHistory history)
    {
        lock(gate)
        {
            pending=(DirectoryPath,history.Shots.ToArray(),history.Omitted);
            if(writing)return;
            writing=true;
            _=Task.Run(WriteRanges);
        }
    }
    private static void WriteRanges()
    {
        while(true)
        {
            (string Directory,CombatReportShot[] Shots,int Omitted) next;
            lock(gate)
            {
                if(!pending.HasValue){writing=false;return;}
                next=pending.Value;pending=null;
            }
            try{SaveJson(next.Directory,"last-range.json",next.Shots,next.Omitted,3);}
            catch(Exception ex){Plugin.ModLog.LogWarning("[Flat range] Could not save the shots. "+ex.Message);}
        }
    }
    private static void SaveJson(string directory,string file,IReadOnlyList<CombatReportShot> shots,int omittedShots,int retries=0)
    {
        Directory.CreateDirectory(directory);
        var payload=new {schemaVersion=1,omittedShots,shots};
        var path=Path.Combine(directory,file);
        using(var stream=File.Create(path+".tmp"))
            JsonSerializer.Serialize(stream,payload,new JsonSerializerOptions{WriteIndented=true});
        // A report viewer can briefly hold the previous file open on Windows.
        // Only the background range writer waits for a retry.
        for(int i=0;;i++)
        {
            try{File.Move(path+".tmp",path,true);return;}
            catch(Exception ex) when(i<retries&&ex is IOException or UnauthorizedAccessException)
            {Thread.Sleep(30*(i+1));}
        }
    }
    internal static string Html(CombatReportHistory history)=>CombatReportHtml.Render(history);
}
