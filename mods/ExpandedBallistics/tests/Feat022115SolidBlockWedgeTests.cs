using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using F83=SprocketExpandedBallistics.Feat02283SolidOverlayTests;

namespace SprocketExpandedBallistics;

/// <summary>
/// 0.22.115: [Solid block] wedge Combat Report / Forensic path thickness and clean wedge layer bands in SolidBlockOverlay.
/// </summary>
internal static class Feat022115SolidBlockWedgeTests
{
    private static string SourceRoot()
    {
        for(var d=new DirectoryInfo(AppContext.BaseDirectory);d!=null;d=d.Parent)
            if(File.Exists(Path.Combine(d.FullName,"SprocketExpandedBallistics.csproj")))return d.FullName;
        throw new DirectoryNotFoundException("Could not find source root containing SprocketExpandedBallistics.csproj");
    }

    private static string F(double v,string fmt="0.###")=>v.ToString(fmt,CultureInfo.InvariantCulture);

    internal static void Run(Action<bool,string> sink)
    {
        int checks=0,failures=0;
        void Check(bool ok,string msg){checks++;if(!ok)failures++;sink(ok,"FEAT115: "+msg);}

        var root=SourceRoot();
        var presets=CassetteCatalogue.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory,CassetteCatalogue.FileName))).Presets.ToDictionary(p=>p.MaterialId,p=>p);
        CombatCompositeLayers.Configure(id=>id!=null&&presets.TryGetValue(id,out var found)?found:null);
        try
        {
            // ================= 1. Combat Report & Forensic on STRV-122 wedge native [Solid block] =================
            {
                const int entity=338;
                const string stage="",hitId="sim:0:0:1",mat="ebCassette_leopard2a7_wedge",label="Leopard 2A7 turret wedge (add-on)";
                var piece=new PaidMaterialPiece(entity,mat,label,1.0,1.68,0.665,68.5);
                var start=new CombatReportEvent("layerStart",stage,"Reached layer",700,null,hitId,
                    new CombatLayerInfo(hitId,new[]{new CombatLayerPart(entity,CompositePlate.SolidBlockName,mat,label,null,68.5,true)},false));
                var reaction=new CombatReportEvent("materialReaction",stage,
                    "Confirmed material intervals: Leopard 2A7 turret wedge (add-on) [ebCassette_leopard2a7_wedge, entity 338]: confirmed unpaid path 680 mm × 0.665 = 452.2 mm RHA-eq; ray [1.0, 1.68] m; incidence 68.5°",
                    700,247.8,hitId){PaidIntervals=new[]{piece}};
                var residual=new CombatReportEvent("plateResidual",stage,$"Traversed {CompositePlate.SolidBlockName}",700,247.8,hitId);
                var perforatedShot=new CombatReportShot(1,"Incoming","APFSDS gen 4",1650,new[]{start,reaction,residual},0,700,"STRV-122A",4,4);

                var stopEvent=new CombatReportEvent("nativeStop",stage,$"Native stop in {CompositePlate.SolidBlockName} [Material: {label}]; no outgoing original core recorded.",700,0,hitId);
                var stopReaction=reaction with{AfterMm=0};
                var stoppedShot=new CombatReportShot(2,"Incoming","APFSDS gen 4",1650,new[]{start,stopReaction,stopEvent},0,700,"STRV-122A",4,4);

                foreach(var (shot,tag) in new[]{(perforatedShot,"perforated"),(stoppedShot,"stopped")})
                {
                    var view=CombatReportView.Build(new[]{shot}).Single();
                    var row=view.Layers.Single();
                    Check(row.Thickness=="680 mm"&&!row.Thickness.Contains("249",StringComparison.Ordinal),
                        $"1 Wedge ({tag}): CombatReportView Thickness='{row.Thickness}' (expected '680 mm', not derived 249 mm)");
                    Check(row.Name=="Composite armour plate\n[Solid block]",
                        $"1 Wedge ({tag}): CombatReportView Name wraps cleanly ('{row.Name.Replace("\n"," / ")}')");

                    var hist=new CombatReportHistory();hist.Restore(new[]{shot},0);
                    var html=CombatReportHtml.Render(hist);
                    _ = XDocument.Parse(html);
                    Check(html.Contains(">680 mm<",StringComparison.Ordinal)&&!html.Contains(">249 mm<",StringComparison.Ordinal),
                        $"1 Wedge ({tag}): CombatReportHtml renders 680 mm and omits 249 mm");

                    var forensic=CombatForensics.Build(shot);
                    var fl=forensic.Layers.Single();
                    var detail=CombatForensicGeometry.Detail(fl);
                    Check(fl.Solid&&fl.NativeSolid&&fl.PathMm is {} pm&&Math.Abs(pm-680)<1e-6,
                        $"1 Wedge ({tag}): Forensic layer Solid={fl.Solid}, NativeSolid={fl.NativeSolid}, PathMm={F(fl.PathMm??0)}");
                    Check(detail.Contains("obliquity 68.5°",StringComparison.Ordinal)&&detail.Contains("680 mm along the shot line",StringComparison.Ordinal)&&!detail.Contains("249 mm",StringComparison.Ordinal),
                        $"1 Wedge ({tag}): Forensic Detail='{detail}'");
                    Check(forensic.Findings.Any(f=>f.Contains("solid composite, 680 mm along the shot line",StringComparison.Ordinal))
                        &&forensic.Findings.All(f=>!f.Contains("normal thickness of 249",StringComparison.Ordinal)&&!f.StartsWith("Obliquity:",StringComparison.Ordinal)),
                        $"1 Wedge ({tag}): Forensic Findings show 680 mm solid composite without fake flat-plate obliquity finding");
                    var json=JsonSerializer.Serialize(forensic);
                    Check(!json.Contains("\"Solid\"",StringComparison.Ordinal)&&!json.Contains("\"NativeSolid\"",StringComparison.Ordinal),
                        $"1 Wedge ({tag}): Forensic JSON keeps Solid and NativeSolid ignored");

                    var exempt=new[]{"STRV-122A","APFSDS gen 4",CompositePlate.SolidBlockName,label,CombatReportLanguage.Material(label,mat)}
                        .Concat(fl.Sublayers!.Select(s=>s.Label)).ToArray();
                    var texts=new[]{forensic.Outcome,forensic.Explanation,forensic.Context,detail}
                        .Concat(fl.Sublayers!.Select(s=>s.Label+" | "+CombatForensicGeometry.SubDetail(fl,s)))
                        .Concat(forensic.Findings).Concat(forensic.Advice);
                    Check(texts.All(t=>CombatReportLanguage.JargonIn(t,exempt).Count==0&&CombatReportLanguage.UncertaintyIn(t,exempt).Count==0),
                        $"1 Wedge ({tag}): 0 jargon and 0 uncertainty terms in Forensic texts");
                }

                // Ordinary flat composite plate still keeps normal thickness and Obliquity finding
                const int flatEntity=341;
                var flatPiece=new PaidMaterialPiece(flatEntity,mat,label,1.0,2.0,0.72,60.0);
                var flatStart=new CombatReportEvent("layerStart",stage,"Reached layer",700,null,hitId,
                    new CombatLayerInfo(hitId,new[]{new CombatLayerPart(flatEntity,"Composite armour plate",mat,label,500,60.0,true)},false));
                var flatReact=new CombatReportEvent("materialReaction",stage,"Confirmed",700,200,hitId){PaidIntervals=new[]{flatPiece}};
                var flatRes=new CombatReportEvent("plateResidual",stage,"Traversed Composite armour plate",700,200,hitId);
                var flatShot=new CombatReportShot(3,"Incoming","APFSDS gen 4",1650,new[]{flatStart,flatReact,flatRes},0,700,"STRV-122A",4,4);
                var flatRow=CombatReportView.Build(new[]{flatShot}).Single().Layers.Single();
                var flatForensic=CombatForensics.Build(flatShot);
                var flatLayer=flatForensic.Layers.Single();
                Check(flatRow.Thickness=="500 mm"&&!flatLayer.NativeSolid&&!flatLayer.Solid
                    &&flatForensic.Findings.Any(f=>f.StartsWith("Obliquity: layer 1 at 60°",StringComparison.Ordinal)),
                    $"1 Flat composite plate keeps normal Thickness='500 mm' and Obliquity finding");
            }

            // ================= 2. Legacy 0.22.81 SolidMarker shot keeps legacy Detail & reports path =================
            {
                const int box=288;
                const string stage="",hitId="sim:0:0:1",mat="ebCassette_t80u",label="T-80U cellular cast armour";
                double backEnd=1.0+0.5/Math.Cos(15.5*Math.PI/180);
                var frontSkin=new PaidMaterialPiece(box,"rha","RHA",1.000,1.005,1.0,15.5);
                var backSkin=new PaidMaterialPiece(box,"rha","RHA",1.500,backEnd,1.0,15.5);
                var start=new CombatReportEvent("layerStart",stage,"Reached layer",500,null,hitId,
                    new CombatLayerInfo(hitId,new[]{new CombatLayerPart(box,CompositePlate.SolidBlockName,mat,label,null,15.5,true)},false));
                var cavity=new CombatReportEvent("materialReaction",stage,$"{label}: solid block: front skin 5 mm, cavity 495 mm × 0.65 (long rod @15°) = 321.8 mm RHA-eq, back skin 5 mm",500,178.2,hitId);
                var skinsReact=new CombatReportEvent("materialReaction",stage,"Confirmed",178.2,170,hitId){PaidIntervals=new[]{frontSkin,backSkin}};
                var charge=new SolidCharge(new(new(1.0,1.005),new(1.500,backEnd)),1,1,0.65,15.5,new MaterialIntervalPlan(1.005,1.500,0.65,new[]{new PaidMaterialPiece(box,mat,label,1.005,1.500,0.65,15.5)},Array.Empty<MaterialInterval>(),false));
                var marker=new CombatReportEvent(LayeredPlateReport.SolidMarker,stage,SolidBlockMarker.Text(label,charge),HitId:hitId,RelatedEntity:box);
                var res=new CombatReportEvent("plateResidual",stage,$"Traversed {CompositePlate.SolidBlockName}",500,170,hitId);
                var legacyShot=new CombatReportShot(4,"Outgoing","APFSDS",1450,new[]{start,cavity,skinsReact,marker,res},0,500,"T-80U",3,3);
                var legacyRow=CombatReportView.Build(new[]{legacyShot}).Single().Layers.Single();
                var legacyForensic=CombatForensics.Build(legacyShot);
                var legacyLayer=legacyForensic.Layers.Single();
                var legacyDetail=CombatForensicGeometry.Detail(legacyLayer);
                Check(legacyRow.Thickness=="519 mm"&&legacyLayer.Solid&&!legacyLayer.NativeSolid&&legacyDetail.StartsWith("Composite armour plate [Solid block] · 500 mm at 15.5° · 518.9 mm along the shot line",StringComparison.Ordinal),
                    $"2 Legacy SolidMarker keeps 500 mm normal in Detail and 519 mm path in table (Thickness='{legacyRow.Thickness}', Detail='{legacyDetail}')");
            }

            // ================= 3. Hermetic STRV-122 front & side wedge layer bands =================
            {
                var wedgePreset=presets["ebCassette_leopard2a7_wedge"];
                const string frontWedgeJson="{\"majorVersion\":0,\"minorVersion\":3,\"vertices\":[-0.15,-0.074,-0.282,-0.227,-0.079,0.429,0.583,0.034,0.018,-0.751,0.704,-0.289,-0.828,0.697,0.374,0.149,0.65,0.018],\"edges\":[],\"edgeFlags\":[],\"faces\":[{\"v\":[4,3,0,1],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[4,5,3],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[3,5,2,0],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[5,4,1,2],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[2,1,0],\"t\":[5,5,5],\"tm\":0,\"te\":0}]}";
                var frontFw=Vector3.Normalize(new Vector3(0.9886f,0.1504f,-0.0032f));
                var frontCentre=new Vector3(-2.283367f,-0.680106f,1.512184f);
                var sf=F83.StandIn(frontWedgeJson);
                var df=CassetteNativeOverlay.Copy(sf.Front,sf.Back,sf.Sides,wedgePreset);
                var rf=new SolidBlockOverlay.Report();
                var resFront=SolidBlockOverlay.ApplyBands(df,frontWedgeJson,wedgePreset,frontFw,rf,frontCentre);

                var frontPts=F83.Read(frontWedgeJson).P;
                Check(rf.Bands&&rf.BandRefusal==null&&rf.BandWedgePieces==1,
                    $"3 Front wedge: Bands={rf.Bands}, BandWedgePieces={rf.BandWedgePieces}, Refusal={rf.BandRefusal}");
                Check(resFront.Uv.All(u=>u.X==.5f&&float.IsFinite(u.Y)&&u.Y>=0&&u.Y<=1),
                    $"3 Front wedge: all {resFront.Uv.Length} UVs valid in [0, 1]");
                double TipD(OverlayCopy oc,Vector3 target)=>oc.Vertices.Select((v,i)=>(Dist:Vector3.Distance(v,target),D:(double)oc.Uv[i].Y)).Where(x=>x.Dist<1e-4).Select(x=>x.D).Max();
                double BackMinD(OverlayCopy oc,Vector3 target)=>oc.Vertices.Select((v,i)=>(Dist:Vector3.Distance(v,target),D:(double)oc.Uv[i].Y)).Where(x=>x.Dist<1e-4).Select(x=>x.D).Min();
                double maxFrontTip=Math.Max(TipD(resFront,frontPts[2]),TipD(resFront,frontPts[5]));
                double minFrontBack=new[]{0,1,3,4}.Select(i=>BackMinD(resFront,frontPts[i])).Min();
                Check(maxFrontTip<=0.06&&minFrontBack>=0.99,
                    $"3 Front wedge: front edge vertices d <= 0.06 (max {F(maxFrontTip)}), all 4 back vertices d >= 0.99 (min {F(minFrontBack)})");

                // Also works without vehicleCentre for front-mounted wedge
                var rfNoCentre=new SolidBlockOverlay.Report();
                var resFrontNoCentre=SolidBlockOverlay.ApplyBands(df,frontWedgeJson,wedgePreset,frontFw,rfNoCentre);
                Check(rfNoCentre.Bands&&rfNoCentre.BandWedgePieces==1&&resFrontNoCentre.Uv.SequenceEqual(resFront.Uv),
                    "3 Front wedge produces identical clean bands without vehicleCentre");

                // Side wedge (OBJ 347 / mesh 28) with vehicleCentre
                const string sideWedgeJson="{\"majorVersion\":0,\"minorVersion\":3,\"vertices\":[-1.864,-0.08,-0.343,-0.355,-0.002,0.377,0.625,0,0.018,-0.264,-0.002,-0.283,-0.302,0.25,0,-1.872,-0.078,0.329,-1.615,0.138,0,-1.991,-0.102,0.045],\"edges\":[],\"edgeFlags\":[],\"faces\":[{\"v\":[2,3,4],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[2,4,1],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[3,1,5,0],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[6,4,3,0],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[4,6,5,1],\"t\":[5,5,5,5],\"tm\":0,\"te\":0},{\"v\":[6,7,5],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[7,6,0],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[3,2,1],\"t\":[5,5,5],\"tm\":0,\"te\":0},{\"v\":[5,7,0],\"t\":[5,5,5],\"tm\":0,\"te\":0}]}";
                var sideFw=Vector3.Normalize(new Vector3(0.9790f,0.2037f,-0.0067f));
                var sideCentre=new Vector3(-1.721021f,-1.436399f,1.536333f);
                var ss=F83.StandIn(sideWedgeJson);
                var ds=CassetteNativeOverlay.Copy(ss.Front,ss.Back,ss.Sides,wedgePreset);
                var rs=new SolidBlockOverlay.Report();
                var resSide=SolidBlockOverlay.ApplyBands(ds,sideWedgeJson,wedgePreset,sideFw,rs,sideCentre);
                var sidePts=F83.Read(sideWedgeJson).P;
                double maxSideOuter=Math.Max(TipD(resSide,sidePts[4]),TipD(resSide,sidePts[6]));
                double minSideInner=new[]{0,1,2,3,5,7}.Select(i=>BackMinD(resSide,sidePts[i])).Min();
                Check(rs.Bands&&rs.BandRefusal==null&&rs.BandWedgePieces==1&&resSide.Uv.All(u=>u.X==.5f&&float.IsFinite(u.Y)&&u.Y>=0&&u.Y<=1),
                    $"3 Side wedge: Bands={rs.Bands}, BandWedgePieces={rs.BandWedgePieces}, all {resSide.Uv.Length} UVs in [0, 1]");
                Check(maxSideOuter<=0.17&&minSideInner>=0.84,
                    $"3 Side wedge: outer ridge d <= 0.17 (max {F(maxSideOuter)}), inner wall d >= 0.84 (min {F(minSideInner)})");

                // Straight box stays on raycast path (BandWedgePieces == 0)
                using var challenger=JsonDocument.Parse(File.ReadAllText(Path.Combine(root,"tests/fixtures/solid-block/Solid block proof - Challenger 1 Mk3.blueprint")));
                var (boxJson,_)=F83.Mesh(challenger.RootElement,4);
                var sb=F83.StandIn(boxJson);
                var db=CassetteNativeOverlay.Copy(sb.Front,sb.Back,sb.Sides,presets["ebCassette_burlington"]);
                var rb=new SolidBlockOverlay.Report();
                _ = SolidBlockOverlay.ApplyBands(db,boxJson,presets["ebCassette_burlington"],Vector3.UnitZ,rb,new Vector3(0,0,-2));
                Check(rb.Bands&&rb.BandWedgePieces==0,$"3 Straight box keeps per-ray bands (BandWedgePieces={rb.BandWedgePieces})");

                // Displaced overlay (+10 m) still falls back to single colour
                var moved=df with{Vertices=df.Vertices.Select(v=>v+new Vector3(10,0,0)).ToArray()};
                var rm=new SolidBlockOverlay.Report();
                var gm=SolidBlockOverlay.ApplyBands(moved,frontWedgeJson,wedgePreset,frontFw,rm,frontCentre);
                Check(!rm.Bands&&rm.BandRefusal!.Contains("no point",StringComparison.Ordinal)&&gm.Uv.SequenceEqual(SolidBlockOverlay.Apply(moved,frontWedgeJson,wedgePreset).Uv),
                    $"3 Displaced wedge overlay (+10 m) falls back cleanly to single colour ('{rm.BandRefusal}')");
            }

            // ================= 4. Optional read-only check on live STRV-122A.blueprint =================
            {
                var livePath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    @"My Games\Sprocket\Factions\Nederland\Blueprints\Vehicles\STRV-122A.blueprint");
                if(File.Exists(livePath))
                {
                    using var doc=JsonDocument.Parse(File.ReadAllText(livePath));
                    var rootEl=doc.RootElement;
                    var objs=rootEl.GetProperty("objects").EnumerateArray().ToDictionary(o=>o.GetProperty("vuid").GetInt32(),o=>o);
                    var meshes=rootEl.GetProperty("meshes").EnumerateArray().ToDictionary(m=>m.GetProperty("vuid").GetInt32(),m=>m);
                    var bps=rootEl.GetProperty("blueprints").EnumerateArray().ToDictionary(b=>b.GetProperty("id").GetInt32(),b=>b);
                    foreach(var (vuid,expectWedge) in new[]{(337,1),(347,1),(277,0),(339,0)})
                    {
                        var obj=objs[vuid];
                        var bp=bps[obj.GetProperty("structureBlueprintVuid").GetInt32()].GetProperty("blueprint");
                        int meshVuid=bp.GetProperty("bodyMeshVuid").GetInt32();
                        var meshJson=meshes[meshVuid].GetProperty("meshData").GetProperty("mesh").GetRawText();
                        var (rot,pos)=F83.World(objs,obj);
                        var inv=new[]{rot[0],rot[3],rot[6],rot[1],rot[4],rot[7],rot[2],rot[5],rot[8]};
                        var fw=Vector3.Normalize(F83.Mul(inv,Vector3.UnitZ));
                        var centre=F83.Mul(inv,-pos);
                        var st=F83.StandIn(meshJson);
                        var data=CassetteNativeOverlay.Copy(st.Front,st.Back,st.Sides,presets["ebCassette_leopard2a7_wedge"]);
                        var rep=new SolidBlockOverlay.Report();
                        var res=SolidBlockOverlay.ApplyBands(data,meshJson,presets["ebCassette_leopard2a7_wedge"],fw,rep,centre);
                        Check(rep.Bands&&rep.BandWedgePieces==expectWedge&&res.Uv.All(u=>float.IsFinite(u.Y)&&u.Y>=0&&u.Y<=1),
                            $"4 Live STRV-122A OBJ #{vuid}: Bands={rep.Bands}, BandWedgePieces={rep.BandWedgePieces} (expected {expectWedge})");
                    }
                }
            }

            // ================= 5. Source invariant: original hooks plus sandbox range =================
            {
                var csFiles=Directory.EnumerateFiles(root,"*.cs").Concat(Directory.EnumerateFiles(Path.Combine(root,"Material"),"*.cs"));
                int patchCount=csFiles.Sum(f=>Regex.Matches(File.ReadAllText(f),@"\[HarmonyPatch\b").Count);
                Check(Feat02297SolidColliderTests.ExpectedHooks(root,patchCount),$"5 [HarmonyPatch count stays 48 plus three known sandbox hooks (got {patchCount})");
            }
        }
        finally{CombatCompositeLayers.Configure(null);}

        Console.WriteLine($"FEAT115 SUMMARY: {checks} checks, {failures} failures");
    }
}
