namespace SprocketExpandedBallistics;

internal static class DartPerformanceTests
{
    // Replay the decision from recorded plate intervals. No launch pose or
    // native fragment tree is present in last-session.json. A separate hidden
    // test verifies both the actual fragment tree and the forensic projection.
    internal static void ReplayBacking(string file)
    {
        using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
        var saved=System.Text.Json.JsonSerializer.Deserialize<CombatReportShot[]>(doc.RootElement.GetProperty("shots"))!;
        foreach(var shot in saved.Take(2))
        {
            var plate=shot.Events.Where(e=>e.Kind=="materialReaction"&&e.PaidIntervals?.Length==1).Take(2).ToArray();
            var core=plate[0];var rear=plate[1];var piece=rear.PaidIntervals!.Single();
            if(shot.Profile!="APFSDS gen 4"||core.PaidIntervals!.Single().Entity!=7165||piece.Entity!=35||
                !shot.Events.Any(e=>e.Kind=="plateResidual"&&e.HitId==core.HitId)||
                !shot.Events.Any(e=>e.Kind=="outcome"&&e.HitId==rear.HitId&&e.Text.StartsWith("Deflected"))||
                core.AfterMm!=rear.BeforeMm||!DartBacking.Exhausted(core.BeforeMm!.Value,rear.BeforeMm!.Value,24,piece.RhaMm,piece.Angle))
                throw new Exception($"Unexpected saved path on shot {shot.Number}");
            var events=shot.Events.TakeWhile(e=>e!=rear).ToList();
            events.Add(rear with{Kind="materialStop",AfterMm=0});
            events.Add(new("nativeStop",rear.Stage,DartBacking.Stop,rear.BeforeMm,0,rear.HitId));
            Console.WriteLine($"#{shot.Number}  {core.BeforeMm:F3} -> {rear.BeforeMm:F3} mm, plate requires {piece.RhaMm:F3} mm, deflections before {shot.Events.Count(e=>e.Kind=="outcome")}");
            Verify(shot with{Events=events});
        }
        if(saved.Length<2)throw new Exception("Missing second shot");
    }

    internal static void VerifyBacking(string file)
    {
        var shot=System.Text.Json.JsonSerializer.Deserialize<CombatReportShot[]>(File.ReadAllText(file))!.Single();
        Verify(shot);
    }

    private static void Verify(CombatReportShot shot)
    {
        var model=CombatForensics.Build(shot);
        var block=HitBlockBuilder.Build(shot);
        var paid=shot.Events.Where(e=>e.PaidIntervals is {Length:>0}).ToArray();
        Console.WriteLine($"{block.Result} / {model.Headline} / {paid.Length} plates");
        if(model.Headline!=DartBacking.Stop||block.Result!="STOPPED"||model.Outcome!="STOPPED"||paid.Length!=2||
           paid[0].PaidIntervals!.Single().Entity!=7165||paid[1].PaidIntervals!.Single().Entity!=35||
           paid[1].AfterMm!=0||shot.Events.Any(e=>e.Text.StartsWith("Deflected")))
            throw new Exception("Backing stop not correctly reported");
    }

    internal static void Run(Action<bool,string> check)
    {
        static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
        check(DartBacking.Exhausted(743.173,4.993,24,88.843,55.752)&&DartBacking.Exhausted(743.173,12.37,24,89.009,55.825),"Challenger backing catches both depleted cores");
        check(!DartBacking.Exhausted(743,40,24,90,55)&&!DartBacking.Exhausted(743,12,24,89,80)&&
            !DartBacking.Exhausted(743,12,24,15,55)&&!DartBacking.Exhausted(0,12,24,89,55)&&
            !DartBacking.Exhausted(743,double.NaN,24,89,55),"Healthy dart, graze, thin sheet, missing history or invalid budget stay native");
        check(Near(DartDrag.Speed(1720,2000,.026,5),1610),"reference round at 2 km");
        check(Math.Abs(DartDrag.Speed(1720,1000,.026,5)-1665)<2,"reference round at 1 km");
        check(Near(DartDrag.Speed(1821.6,0,.024,6.45),1821.6),"launch unchanged");
        check(DartDrag.Speed(1720,2000,.026,6)>1610&&DartDrag.Speed(1720,2000,.028,5)<1610,"flight dimensions affect drag");
        var adjusted=DartDrag.Calibrate(.001f,20,.024,6.45)!.Value;
        check(adjusted>.001f&&DartDrag.Calibrate(adjusted,20*adjusted/.001f,.024,6.45)==adjusted,"no double application");
        check(DartDrag.Calibrate(.01f,0,.026,5)==null&&DartDrag.Calibrate(.01f,20,float.NaN,5)==null,"invalid flight data rejected");
        var defaults=ReleaseProfiles.Defaults();
        var sources=new List<string>{defaults};
        if(Environment.GetEnvironmentVariable("EB_VERIFY_SHELLS") is {} path)sources.Add(File.ReadAllText(path));
        foreach(var json in sources)
        {
            var all=ShellProfiles.Parse(json);
            var saved=new ModularShellDraft(json).Compile().RuntimeJson!;
            check(ModularShellDraft.SameJson(json,saved),"a clean edit preserves every original shell field");
            foreach(var p in all.Where(x=>x.Behavior=="apfsds"&&x.Dart==null))
            foreach(int bore in new[]{90,105,120,125,155})
            {
                var legacy=LongRodPenetration.Bound(ShellBallistics.Calculate(bore,1000,1800,p.Settings),p.Settings.Density,
                    ShellBallistics.Calculate(bore,1000,1800,p.Settings).Velocity);
                check(legacy==ShellBalance.Calculate(bore,1000,1800,p),"standard ballistics "+p.Id);
            }
            Console.WriteLine($"Verified {all.Count} profiles, including {all.Count(x=>x.Behavior=="apfsds")} darts.");
        }
        var gun=new ShellPreviewCannon(120,1000,1800,500);
        var original=ShellProfiles.Parse(defaults).Single(x=>x.Id=="apfsds_gen4");
        var baseline=DartPerformance.Create(original,gun);
        var option=original with{Dart=new("balanced",0)};
        var detailed=DartPerformance.Create(option,gun);
        check(detailed.Body==baseline.Body&&detailed.Package==baseline.Package,"wear alone leaves launch and fit intact");
        var heavier=DartPerformance.Create(option with{Dart=new("balanced",25)},gun);
        check(heavier.Body.Velocity<detailed.Body.Velocity&&heavier.LaunchKg>heavier.Body.Mass&&
            heavier.Body.FlightMass==baseline.Body.FlightMass&&heavier.Package==baseline.Package,"sabot leaves at muzzle");
        check(heavier.At(1000).EnergyMj>heavier.At(2000).EnergyMj&&heavier.At(0).PenetrationMm<=heavier.LimitMm+.001,"range and envelope");
        check(Near(heavier.At(3000).Speed/heavier.Body.Velocity,detailed.At(3000).Speed/detailed.Body.Velocity),"discarded sabot does not add drag");
        check(Near(detailed.Package.ProjectileLengthMm,792)&&Near(detailed.Package.DiameterMm,120)&&Near(detailed.Package.CombinedLengthMm,1292),"full bore, actual length and charge");
        var draft=new ModularShellDraft(defaults);
        var model=new ShellEditorModel(defaults,null,draft,"",""){Cannon=gun};
        model.Select(original.Id);model.Refresh(true);
        check(model.Active("rodModel")&&!model.Active("rodResponse")&&model.LiveProfile?.Dart==null,"optional details initially hidden");
        model.SetChoice("rodModel","detailed");
        model.SetChoice("rodResponse","tough");
        model.SetNumber("sabotMassPercent",20);
        model.EditMillimetres("penetratorDiameterFactor","25,4");
        model.EditMillimetres("penetratorLengthInCalibres","817.3");
        model.Refresh(true);
        check(model.LiveProfile?.Dart==new DartOptions("tough",20)&&model.Active("rodResponse"),"detailed preview");
        var edited=model.LiveProfile!;
        var package=ShellStorageGeometry.Calculate(120,500,edited.Settings);
        check(Near(edited.Settings.DiameterRatio*120,25.4)&&Near(package.ProjectileLengthMm,817.3),"mm edits keep full precision");
        model.EditMillimetres("penetratorLengthInCalibres","NaN");
        check(model.FieldError("penetratorLengthInCalibres")!=null,"invalid size is rejected");
        model.EditMillimetres("penetratorLengthInCalibres","817.3");
        string runtime=draft.Compile().RuntimeJson!;
        var reopened=new ModularShellDraft(runtime,draft.SerializeAuthoring(runtime));
        check(ShellProfiles.Parse(reopened.Compile().RuntimeJson!).Single(x=>x.Id==original.Id).Dart==edited.Dart,"saved options round trip");
        model.SetChoice("rodModel","standard");model.Refresh(true);
        check(model.LiveProfile is {Dart:null}&&!model.Active("sabotMassPercent"),"standard strips advanced runtime settings");
        model.Select("aphe");
        check(!model.Active("rodModel"),"non-darts unaffected");
        var start=DartWear.Start(new("balanced",0),800,.8,.02);
        var straight=start.Cross(350,0,out double normal);
        check(normal==0&&straight.LengthMm<800&&straight.Yaw==0,"normal steel has no invented side load");
        var whole=start.Cross(600,510,out double wholeLoss);
        var split=start;double splitLoss=0;
        for(int i=0;i<30;i++){split=split.Cross(20,17,out double loss);splitLoss+=loss;}
        check(Near(splitLoss,wholeLoss)&&Near(whole.LengthMm,split.LengthMm)&&Near(whole.Yaw,split.Yaw),"split invariance");
        whole.Cross(40,0,out var carried);
        check(carried>0&&whole.Bend>0&&whole.Yaw>0&&wholeLoss>0,"tilt and deformation carry into the backing");
        var brittle=(start with{Response="brittle"}).Cross(600,510,out var brittleLoss);
        var tough=(start with{Response="tough"}).Cross(600,510,out var toughLoss);
        check(brittle.Broken&&!tough.Broken&&brittleLoss>toughLoss,"response choice changes fracture");
        var stopped=start.Travel(70,600,510,out _);
        check(stopped.LengthMm>whole.LengthMm&&start.LengthMm==800,"stop limits wear and isolates subsequent shots");
        var costs=new[]{new MaterialInterval(1,"rha","plate",0,.1,1,30,Plate:true),
            new MaterialInterval(2,"native:1","module",.1,.2,1,60)};
        var plan=new MaterialIntervalLedger().Plan(0,.2,costs,measureObliquity:true)!;
        check(Near(plan.PlateMm,100)&&Near(plan.ObliqueMm,50),"internal components cannot bend the dart");
        var root=AppContext.BaseDirectory;
        var materials=CassetteTechnology.ReadDirectory(Path.Combine(root,"NativeData"));
        var reactions=MaterialReactionCatalogue.Parse(File.ReadAllText(Path.Combine(root,MaterialReactionCatalogue.FileName)));
        var presets=CassetteCatalogue.Parse(File.ReadAllText(Path.Combine(root,CassetteCatalogue.FileName))).Presets;
        foreach(var preset in presets)
        {
            var table=ProtectionFactorTable.Build(new CassetteModel(preset,materials,reactions));
            foreach(int angle in new[]{0,30,65,85})
            {
                var result=detailed.Against(table,angle,500,true);
                var plain=baseline.Against(table,angle,500,true);
                check(result.Wear!=null&&result.RemainingMm>=0&&result.RemainingMm<=plain.RemainingMm+.00001,"preview "+preset.Id);
                if(angle==0)check(Near(result.RemainingMm,plain.RemainingMm),"normal preview parity");
                check(detailed.Against(table,angle,500,false)==baseline.Against(table,angle,500,false),"reference switch preserved");
            }
        }
        var round=new CombatReportShot(1,"Outgoing","APFSDS",1700,new[]{
            new CombatReportEvent("dartState","",whole.Summary,RelatedEntity:42)});
        check(CombatForensics.Build(round).Findings.Any(s=>s.Contains("Plate #42")&&s.Contains("tilt")),"dart condition visible in findings");
        LongRodTests.Run(check);
        ModularChecks.Run(check);
    }
}
