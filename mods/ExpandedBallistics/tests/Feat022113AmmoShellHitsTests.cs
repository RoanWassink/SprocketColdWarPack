using System.Text.Json;
namespace SprocketExpandedBallistics;

internal static class Feat022113AmmoShellHitsTests
{
    private sealed record SavedDoc(List<CombatReportShot>? shots);

    internal static void Run(Action<bool,string> check)
    {
        static CombatLayerPart PlatePart(int entity,string name,string matId,string matLabel,double thick,double angle)=>
            new(entity,name,matId,matLabel,thick,angle,true);
        static CombatLayerPart ModPart(int entity,string name,double? angle=null)=>
            new(entity,name,null,null,null,angle,false);

        // 1. Ordinal grammar
        check(CombatLayerContinuity.Suffix(1)=="","ordinal 1 empty");
        check(CombatLayerContinuity.Suffix(2)==" (second crossing)","ordinal 2");
        check(CombatLayerContinuity.Suffix(10)==" (tenth crossing)","ordinal 10");
        check(CombatLayerContinuity.Suffix(11)==" (11th crossing)","ordinal 11");
        check(CombatLayerContinuity.Suffix(12)==" (12th crossing)","ordinal 12");
        check(CombatLayerContinuity.Suffix(13)==" (13th crossing)","ordinal 13");
        check(CombatLayerContinuity.Suffix(21)==" (21st crossing)","ordinal 21");
        check(CombatLayerContinuity.Suffix(22)==" (22nd crossing)","ordinal 22");
        check(CombatLayerContinuity.Suffix(23)==" (23rd crossing)","ordinal 23");

        // 2. Single basket crossing stays plain "basket"
        var singleShot=new CombatReportShot(1,"Outgoing","APFSDS",1500,new List<CombatReportEvent>
        {
            new("layerStart","","",100,null,"h0",new CombatLayerInfo("h0",new[]{PlatePart(1,"Plate #1","rha","Rolled Homogeneous Armour",20,0)},false)),
            new("plateResidual","","Traversed Plate #1",100,80,"h0"),
            new("layerStart","","",80,null,"h1",new CombatLayerInfo("h1",new[]{ModPart(396,"basket")},false,100)),
            new("layerStart","","",80,null,"h2",new CombatLayerInfo("h2",new[]{ModPart(396,"basket",30)},false)),
            new("componentResidual","","Traversed basket",80,75,"h2"),
        },0,100,"Test");
        var singleModel=CombatForensics.Build(singleShot);
        check(singleModel.Layers.Count==3,"single basket keeps 3 layers");
        check(singleModel.Layers[2].Name=="basket","single basket keeps plain name");

        // 3. Synthetic 13-shell carousel basket run + final plate stop
        var events=new List<CombatReportEvent>
        {
            new("layerStart","","",120,null,"p0",new CombatLayerInfo("p0",new[]{PlatePart(1,"Plate #1","aluminiumArmour","Aluminium Armour",10,40)},false)),
            new("plateResidual","","Traversed Plate #1",120,115,"p0"),
            new("layerStart","","",115,null,"g0",new CombatLayerInfo("g0",new[]{ModPart(1,"Plate #1"),ModPart(396,"basket")},false,500)),
        };
        double pen=115;
        for(int k=0;k<13;k++)
        {
            string hid=$"b{k}";
            double nextPen=pen-3;
            events.Add(new("layerStart","","",pen,null,hid,new CombatLayerInfo(hid,new[]{ModPart(396,"basket",35)},false)));
            events.Add(new("componentResidual","","Traversed basket",pen,nextPen,hid));
            pen=nextPen;
            if(k<12)
                events.Add(new("layerStart","","",pen,null,$"bg{k}",new CombatLayerInfo($"bg{k}",new[]{ModPart(396,"basket")},false,60)));
        }
        events.Add(new("layerStart","","",pen,null,"g1",new CombatLayerInfo("g1",new[]{ModPart(396,"basket"),ModPart(1,"Plate #1")},false,400)));
        events.Add(new("layerStart","","",pen,null,"p1",new CombatLayerInfo("p1",new[]{PlatePart(1,"Plate #1","aluminiumArmour","Aluminium Armour",10,75)},false)));
        events.Add(new("nativeStop","","Native stop in Plate #1",pen,0,"p1"));
        events.Add(new("interaction","","basket destroyed"));

        var carouselShot=new CombatReportShot(10,"Outgoing","APFSDS",2100,events,0,120,"2S38");
        var model=CombatForensics.Build(carouselShot);
        check(model.Layers.Count==5,$"13-shell carousel collapses to 5 layers (got {model.Layers.Count})");
        check(model.Layers[2].Number==3,"collapsed basket is layer 3");
        check(model.Layers[2].Name=="basket (hit 13 shells)",$"collapsed basket name: '{model.Layers[2].Name}'");
        check(CombatForensicGeometry.LayerName(model.Layers[2])=="Basket (hit 13 shells)","capitalized layer name");
        check(Math.Abs((model.Layers[2].Before??0)-115)<1e-6,"collapsed basket entry pen");
        check(Math.Abs((model.Layers[2].After??0)-76)<1e-6,"collapsed basket exit pen");
        check(Math.Abs((model.Layers[2].AbsorbedMm??0)-39)<1e-6,"collapsed basket absorbed pen");
        check(Math.Abs(model.UnattributedMm??99)<1e-6,$"no unattributed pen loss (got {model.UnattributedMm})");
        check(model.Layers[4].Number==5&&model.Explanation.Contains("layer 5",StringComparison.Ordinal),$"stop layer renumbered to layer 5 ({model.Explanation})");
        check(!model.Context.Contains("11th crossing",StringComparison.Ordinal),"no 11th crossing in context");
        check(model.Context.Contains("3 basket (hit 13 shells)",StringComparison.Ordinal),"context mentions hit 13 shells");
        var html=CombatForensicHtml.Render(model,"test-13");
        check(html.Contains("Basket (hit 13 shells)",StringComparison.Ordinal),"forensic HTML contains Basket (hit 13 shells)");
        check(!html.Contains("11th crossing",StringComparison.Ordinal),"forensic HTML has no 11th crossing");
        check(CombatReportLanguage.JargonIn(model.Context,new[]{"2S38","APFSDS","Plate #1"}).Count==0,"no jargon in context");

        // 4. CombatHitProjection + CombatReportView folding when basket sits between two crossings of the same plate
        var views=CombatHitProjection.Build(carouselShot);
        var basketRows=views.Where(v=>v.Layer?.Parts.Any(p=>p.Entity==396)==true&&v.Layer.AirGapMm==null).ToArray();
        check(basketRows.Length==1,$"projection folds 13 basket hits into 1 row (got {basketRows.Length})");
        check(basketRows[0].ShellHits==13,$"projection ShellHits == 13 (got {basketRows[0].ShellHits})");
        check(basketRows[0].Name.Contains("hit 13 shells",StringComparison.Ordinal),$"projection Name contains hit 13 shells ('{basketRows[0].Name}')");
        var impactViews=CombatReportView.Build(new[]{carouselShot});
        check(impactViews.Count==1&&impactViews[0].Layers.Any(r=>r.Name.Contains("(hit 13 shells)",StringComparison.Ordinal)),"report table cell shows (hit 13 shells)");

        // 5. ammoRack folding -> "ammunition stowage (hit 4 shells)"
        var rackEvents=new List<CombatReportEvent>();
        double rpen=90;
        for(int k=0;k<4;k++)
        {
            string hid=$"r{k}";
            rackEvents.Add(new("layerStart","","",rpen,null,hid,new CombatLayerInfo(hid,new[]{ModPart(77,"ammoRack",25)},false)));
            rackEvents.Add(new("componentResidual","","Traversed ammoRack",rpen,rpen-2,hid));
            rpen-=2;
            if(k<3)rackEvents.Add(new("layerStart","","",rpen,null,$"rg{k}",new CombatLayerInfo($"rg{k}",new[]{ModPart(77,"ammoRack")},false,40)));
        }
        var rackModel=CombatForensics.Build(new CombatReportShot(2,"Outgoing","AP",900,rackEvents,0,90,"Rack"));
        check(rackModel.Layers.Count==1,"4-shell ammoRack collapses to 1 layer");
        check(rackModel.Layers[0].Name=="ammunition stowage (hit 4 shells)",$"ammoRack name: '{rackModel.Layers[0].Name}'");

        // 6. Optional read-only check on live last-session.json if present
        const string livePath=@"E:\SteamLibrary\steamapps\common\Sprocket\BepInEx\config\sprocket.expandedballistics.combat-report\last-session.json";
        if(File.Exists(livePath))
        {
            var doc=JsonSerializer.Deserialize<SavedDoc>(File.ReadAllText(livePath));
            var shot10=doc?.shots?.FirstOrDefault(s=>s.Number==10&&string.Equals(s.Target,"2S38",StringComparison.Ordinal));
            if(shot10!=null)
            {
                var liveModel=CombatForensics.Build(shot10);
                check(liveModel.Layers.Count==13,$"live Shot #10 collapses from 37 to 13 layers (got {liveModel.Layers.Count})");
                check(liveModel.Layers.Any(l=>l.Name=="basket (hit 13 shells)"),"live Shot #10 has 'basket (hit 13 shells)'");
                check(!liveModel.Context.Contains("11th crossing",StringComparison.Ordinal),"live Shot #10 context has no 11th crossing");
                check(Math.Abs(liveModel.UnattributedMm??99)<0.05,$"live Shot #10 UnattributedMm near 0 (got {liveModel.UnattributedMm})");
            }
        }
    }
}
