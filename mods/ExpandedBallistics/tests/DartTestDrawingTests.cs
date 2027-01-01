namespace SprocketExpandedBallistics;

internal static class DartTestDrawingTests
{
    internal static void Run(Action<bool,string> check)
    {
        var root=AppContext.BaseDirectory;
        var materials=CassetteTechnology.ReadDirectory(Path.Combine(root,"NativeData"));
        var reactions=MaterialReactionCatalogue.Parse(File.ReadAllText(Path.Combine(root,MaterialReactionCatalogue.FileName)));
        var presets=CassetteCatalogue.Parse(File.ReadAllText(Path.Combine(root,CassetteCatalogue.FileName))).Presets;
        var preset=presets.FirstOrDefault(x=>x.Label.Contains("Challenger 1"))??presets[0];
        var table=ProtectionFactorTable.Build(new CassetteModel(preset,materials,reactions));
        var profiles=ShellProfiles.Parse(ReleaseProfiles.Defaults());
        var gun=new ShellPreviewCannon(120,1000,1800,1200);
        var dart=DartPerformance.Create(profiles.Single(p=>p.Id=="apfsds_gen4"),gun);
        var rival=new DartReadout(DartPerformance.Create(profiles.First(p=>DartPerformance.Supported(p)&&p.Id!=dart.Profile.Id),gun),table,2500,30,true);
        var export=Environment.GetEnvironmentVariable("EB_DART_GALLERY");
        foreach(int width in new[]{900,1320,1572})
        foreach(int angle in new[]{0,30,85})
        {
            var data=new DartReadout(dart,table,2500,angle,true);
            check(data.Flight[data.Index]==dart.At(2500)&&data.Trials[data.Index]==dart.Against(table,angle,2500,true),"selected values match preview");
            void Render(int tab,int height)
            {
                var sink=new Fix0226BComposerTests.RasterSink(width,height,1){Labels=new()};
                DartTestDrawing.Draw(sink,width,height,tab,data,tab==2?rival:null,preset);
                check(sink.Labels.Count>18&&sink.Labels.All(l=>l.X>0&&l.X<width&&l.Y>0&&l.Y<height),"chart labels in bounds");
                check(sink.Labels.Any(l=>l.Text.Contains("2500")),"2500 m shown");
                if(tab==1)check(sink.Labels.Any(l=>l.Text==data.Values[13]),"selected outcome");
                if(width!=1320||angle!=30||string.IsNullOrEmpty(export))return;
                Directory.CreateDirectory(export);
                var path=Path.Combine(export,new[]{"Flight","Armour","Compare"}[tab]);
                File.WriteAllBytes(path+".rgba",System.Runtime.InteropServices.MemoryMarshal.AsBytes(sink.Pixels).ToArray());
                File.WriteAllLines(path+".txt",sink.Labels.Select(l=>FormattableString.Invariant($"{l.X}|{l.Y}|{l.Text}|{l.Colour}|{l.Anchor}")));
            }
            Render(0,DartTestDrawing.FlightHeight);Render(1,DartTestDrawing.ArmourHeight);Render(2,DartTestDrawing.CompareHeight);
        }
    }
}
