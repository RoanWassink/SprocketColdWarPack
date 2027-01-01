using System.Globalization;
using System.Xml.Linq;
namespace SprocketExpandedBallistics;

internal static class CompositeImpactAuditTests
{
    // Synthetic crowded report. No personal blueprint or recorded hit is required.
    internal static ForensicModel Sample()
    {
        var events=new List<CombatReportEvent>();
        double remaining=760;
        void Hit(CombatLayerPart part,double after,bool era=false)
        {
            string id="part-"+part.Entity;
            events.Add(new("layerStart","","Reached layer",remaining,null,id,new(id,new[]{part},false)));
            if(era)
            {
                events.Add(new("heavyEra","","ERA",null,null,id,RelatedEntity:part.Entity));
                events.Add(new("eraReaction","","ERA",remaining,after+1,id,RelatedEntity:part.Entity));
            }
            events.Add(new(part.Armour?"plateResidual":"componentResidual","","",remaining,after,id));
            remaining=after;
        }
        for(int i=1;i<=3;i++)Hit(new(i,"ERA","reliktActive","ERA",12,55,true),remaining-30,true);
        Hit(new(4,"Plate #4","ebCassette_leopard2a4","Composite",480,30,true),222);
        int entity=5;
        foreach(string name in new[]{"Crew member Gunner","ammoRack","fuelTank","engine","transmission"})
            Hit(new(entity++,name,null,null,null,null,false),remaining-20);
        events.Add(new("interaction","","Crew member Gunner killed",RelatedEntity:5));
        events.Add(new("interaction","","ammoRack damaged",RelatedEntity:6));
        return CombatForensics.Build(new CombatReportShot(1,"Outgoing","APFSDS gen 4",1858,events,0,760,"Test vehicle"));
    }

    internal static void Run(Action<bool,string> check)
    {
        var contacts=new Dictionary<int,(int Index,double Distance)>();
        void Contact(int obj,int index,double distance)=>CombatReportMeasurement.RecordContact(contacts,7,10,11,obj,index,distance);
        Contact(1,4,10.008);Contact(1,7,10);Contact(1,3,10);
        Contact(2,1,10.8);Contact(2,2,10.2);Contact(2,0,9.7);Contact(3,9,12);
        check(contacts[1].Index==7&&contacts[2].Index==2&&contacts.Count==2,"unsorted block uses designated entry and nearest in-block member");
        var steel=new CombatLayerPart(1,"Plate #1","rha","RHA",250,57.66,true);
        var hit=new CombatReportShot(7,"Outgoing","APFSDS gen 4",1821,new CombatReportEvent[]{
            new("layerStart","","Reached layer",616,null,"plate",new("plate",new[]{steel},false)),
            new("materialReaction","","Confirmed material intervals",616,609,"plate"){PaidIntervals=new[]{new PaidMaterialPiece(1,"rha","rha",0,.008289,1,52.89)}},
            new("plateResidual","","",616,609,"plate"),
            new("layerStart","","Reached layer",609,null,"drive",new("drive",new[]{new CombatLayerPart(426,"layingDrive",null,null,null,null,false)},false)),
            new("componentResidual","","",609,580,"drive"),
            new("layerStart","","Reached layer",580,null,"back",new("back",new[]{steel with{Entity=2}},false)),
            new("outcome","","Deflected",580,null,"back")
        },0,616);
        var crossing=CombatForensics.Build(hit);
        var front=crossing.Layers[0];
        check(front.PathFromIntervals&&Math.Abs(front.PathMm!.Value-8.289)<1e-6&&front.Geometry==""&&steel.ThicknessMm==250,"short RHA path overrides conflicting old display without editing the source");
        check(CombatForensicGeometry.Build(crossing).Bands.First().Angle==52.89,"diagram follows the measured entry angle");
        check(crossing.Outcome=="RICOCHET"&&crossing.Explanation.StartsWith("Ricochet at layer")&&crossing.Findings.Any(t=>t.Contains("609 mm RHA-eq on entry")),"late deflection keeps the short headline and records prior entry");
        var materials=CassetteTechnology.ReadDirectory(Path.Combine(AppContext.BaseDirectory,"NativeData"));
        var reactions=MaterialReactionCatalogue.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,MaterialReactionCatalogue.FileName)));
        var presets=CassetteCatalogue.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,CassetteCatalogue.FileName))).Presets;
        var profile=ShellProfiles.Parse(File.ReadAllText(Path.Combine(Fix02228Tests.SourceRoot(),"default-shells.json"))).Single(p=>p.Id=="apfsds_gen4");
        var dart=ShellBalance.Calculate(120,1000,1800,profile);
        check(ProtectionFactorTable.ThreatOf(new MaterialThreatTags(profile.Behavior,""))==ProtectionThreat.LongRod,"APFSDS selects the long rod table");
        check(LongRodPenetration.NativeBudgetMm(dart,dart.Velocity)<=LongRodPenetration.EnvelopeMm(dart.Length,profile.Settings.Density,dart.Velocity),"Gen 4 remains within its launch envelope");
        foreach(var id in new[]{"leopard2a4","leopard2a7_wedge","leopard2a4_hull"})
        {
            var preset=presets.Single(p=>p.Id==id);
            var table=ProtectionFactorTable.Build(new CassetteModel(preset,materials,reactions));
            foreach(double angle in new[]{0d,30,45,65,75})
            {
                double length=ProtectionFactorTable.PathMm(table.DepthMm,angle)*.001;
                var part=new MaterialInterval(4,preset.MaterialId,preset.Label,0,length,table.Factor(ProtectionThreat.LongRod,angle),angle);
                var ledger=new MaterialIntervalLedger();
                var first=ledger.Plan(0,length*.4,new[]{part})!;
                ledger.Commit(first);
                var rest=ledger.Plan(0,length,new[]{part})!;
                check(Math.Abs(first.RhaMm+rest.RhaMm-table.ProtectionMm(ProtectionThreat.LongRod,angle))<1e-6,preset.Id+" pays its measured path once at "+angle);
            }
        }
        var face=new MaterialInterval(10,"wedge","Wedge",0,.3,.75,0);
        var cheek=new MaterialInterval(2,"cheek","Cheek",.2,.6,.5,0);
        var combined=new MaterialIntervalLedger();
        var overlap=combined.Plan(0,.6,new[]{cheek,face})!;
        check(overlap.Ambiguous&&Math.Abs(overlap.RhaMm-375)<1e-6,"shared composite volume receives the higher factor once");
        combined.Commit(overlap);
        check(combined.Plan(.2,.6,new[]{cheek})!.RhaMm==0,"a later cheek hit cannot claim the shared volume again");
        CombatCompositeLayers.Configure(id=>presets.FirstOrDefault(p=>p.MaterialId==id));
        try
        {
            var model=Sample();
            check(model.Protection.EntryMm==222&&model.Residual==122&&model.Advice[0].Contains("222 mm RHA-eq of additional protection"),"compartment entry differs from final residual");
            check(model.Layers.Any(l=>l.Sublayers?.Count>40),"dense composite recipe loaded");
            foreach(bool heat in new[]{false,true})
            {
                var svg=CombatForensicDrawing.Svg(model,heat);
                var xml=XDocument.Parse(svg);
                var labels=xml.Descendants().Where(x=>x.Name.LocalName=="text").ToList();
                check(Enumerable.Range(1,9).All(i=>labels.Count(l=>l.Value==i.ToString(CultureInfo.InvariantCulture))==1),"each layer marked once");
                check(labels.Count(l=>l.Value=="ERA initiated")==3&&labels.Any(l=>l.Value=="5 Gunner"),"ERA and crew results retained");
                check(heat!=xml.Descendants().Any(e=>e.Name.LocalName=="pattern"),"material view alone shows hatching");
                var boxes=new List<(double Left,double Right,double Y)>();
                foreach(var label in labels)
                {
                    double x=double.Parse(label.Attribute("x")!.Value,CultureInfo.InvariantCulture),y=double.Parse(label.Attribute("y")!.Value,CultureInfo.InvariantCulture);
                    double width=label.Value.Length*6.3;
                    double left=x-((string?)label.Attribute("text-anchor") switch{"middle"=>width/2,"end"=>width,_=>0});
                    check(left>=0&&left+width<=CombatForensicDrawing.Width&&y>=9&&y+9<CombatForensicDrawing.Height(model),"label in bounds "+label.Value);
                    check(!boxes.Any(b=>Math.Abs(b.Y-y)<18&&left<b.Right&&left+width>b.Left),"separate labels "+label.Value);
                    boxes.Add((left,left+width,y));
                }
                File.WriteAllText(Path.Combine(Fix02228Tests.OutputRoot(),heat?"crowded-absorption.svg":"crowded-material.svg"),svg);
            }
        }
        finally{CombatCompositeLayers.Configure(null);}
    }
}
