using System.Numerics;
namespace SprocketExpandedBallistics;

internal static class ProjectileCompositeTests
{
    internal static void Run(Action<bool,string> check)
    {
        const ProtectionThreat ke=ProtectionThreat.LongRod;
        var root=AppContext.BaseDirectory;
        var materials=CassetteTechnology.ReadDirectory(Path.Combine(root,"NativeData"));
        var reactions=MaterialReactionCatalogue.Parse(File.ReadAllText(Path.Combine(root,MaterialReactionCatalogue.FileName)));
        var presets=CassetteCatalogue.Parse(File.ReadAllText(Path.Combine(root,CassetteCatalogue.FileName))).Presets;
        var profiles=ShellProfiles.Parse(File.ReadAllText(Path.Combine(Fix02228Tests.SourceRoot(),"default-shells.json")));
        var profile=profiles.Single(p=>p.Id=="apfsds_gen4");
        var dart=ShellBalance.Calculate(120,1000,1800,profile);
        double budget=LongRodPenetration.NativeBudgetMm(dart,dart.Velocity);
        var actual=RodImpact.Capture(dart.Mass,dart.Diameter,dart.Velocity,budget);
        var reference=RodImpact.Capture(17500*.6*Math.PI*.25*.02*.02,.02,1600,600);
        bool Close(double a,double b)=>Math.Abs(a-b)<1e-8;
        double Exit(double p,double total,double armour)=>CassetteImpactPath.NativePassive(p,CassetteImpactPath.NativeRodCharge(p,total,armour));
        foreach(double cost in new[]{.1,200,599.9,600,700})
        {
            double split=600;
            for(int i=0;i<20;i++)split=Exit(split,cost/20,cost/20);
            check(Close(split,Math.Max(0,600-cost))&&Close(split,Exit(600,cost,cost)),"split and whole plate give the same residual "+cost);
        }
        check(CassetteImpactPath.NativeRodCharge(600,800,800)==800,"stopping depth unchanged");
        check(CassetteImpactPath.NativeRodCharge(600,200,0)==200,"no correction to internal components");
        var mixed=new MaterialIntervalLedger();
        var claims=new[]{new MaterialInterval(1,"rha","plate",0,.25,1,0,Plate:true),new MaterialInterval(2,"native:1","module",.2,.35,.5,0)};
        var plan=mixed.Plan(0,.35,claims)!;
        check(Close(plan.PlateMm,250)&&Close(plan.RhaMm,300)&&Close(Exit(600,plan.RhaMm,plan.PlateMm),CassetteImpactPath.NativePassive(350,50)),"only winning plate paths in mixed blocks pay cumulative resistance");
        mixed.Commit(plan);
        check(mixed.Plan(0,.35,claims)!.PlateMm==0,"no additional charge on a repeated path");
        var faster=RodImpact.Capture(4,.02,2000,600);
        var slower=RodImpact.Capture(4,.02,1600,600);
        check(Close(faster.Resistance(120,500000,500000),slower.Resistance(120,500000,500000))&&
            faster.Resistance(120,500000,0)<slower.Resistance(120,500000,0),"erosion removes equal core mass, fixed work depends on speed");
        foreach(double invalid in new[]{double.NaN,double.NegativeInfinity,double.PositiveInfinity,-1,0})
            check(!RodImpact.Capture(invalid,.02,1600,600).Valid&&!RodImpact.Capture(4,invalid,1600,600).Valid&&
                !RodImpact.Capture(4,.02,invalid,600).Valid&&!RodImpact.Capture(4,.02,1600,invalid).Valid,"invalid inputs keep reference mode");
        check(actual.Valid&&Close(reference.EnergyAtReferenceAreaJ,ProtectionFactorTable.ReferenceEnergyJ),"reference area conversion");
        var rounds=profiles.Where(p=>p.Behavior=="apfsds").Select(p=>ShellBalance.Calculate(120,1000,1800,p)).ToArray();
        check(rounds.Length>=4,"four APFSDS generations");
        int saturated=0,checkedPresets=0;
        foreach(var preset in presets)
        {
            var model=new CassetteModel(preset,materials,reactions);
            var table=ProtectionFactorTable.Build(model);
            var golden=Golden02246ProtectionFactorTable.Build(model);
            foreach(double angle in ProtectionFactorTable.Angles)
            {
                foreach(var threat in ProtectionFactorTable.Threats)
                {
                    var baseline=table.Factor(threat,angle);
                    check(baseline==golden.Factor(threat,angle)&&table.ImpactFactor(threat,angle,default)==baseline,"legacy reference "+preset.Id);
                    if(threat!=ke)check(table.ImpactFactor(threat,angle,actual)==baseline,"non-dart unchanged "+preset.Id);
                }
                check(Close(table.ImpactFactor(ke,angle,reference),table.Factor(ke,angle)),"reference parity "+preset.Id);
                double rad=angle*Math.PI/180,path=model.DepthMm/Math.Cos(rad);
                double Direct(int sign,DartBallistics shot,double speed,double penetration)
                {
                    var ray=new Vector3(0,(float)Math.Sin(rad)*sign,(float)-Math.Cos(rad));
                    double energy=.5*shot.Mass*speed*speed;
                    var result=model.Evaluate(model.DepthMm,ray,Vector3.UnitZ,Vector3.UnitY,Vector3.UnitX,
                        "longRod",shot.Diameter,energy,true);
                    double work=result.UncappedRodWorkJ*(1+result.ErosionShare*(Math.Pow(speed/1600,2)-1));
                    if(work>.75*energy)saturated++;
                    return ProtectionFactorTable.Kinetic(path*table.PassiveRha,penetration,Math.Min(.75,work/energy),true)/path;
                }
                foreach(var shot in rounds)
                foreach(float speed in new[]{shot.Velocity,shot.Velocity*.45f})
                {
                    double penetration=LongRodPenetration.NativeBudgetMm(shot,speed);
                    var input=RodImpact.Capture(shot.Mass,shot.Diameter,speed,penetration);
                    var adaptive=table.ImpactFactor(ke,angle,input);
                    check(Close(adaptive,(Direct(1,shot,speed,penetration)+Direct(-1,shot,speed,penetration))*.5)&&adaptive+1e-9>=table.PassiveRha,
                        $"direct work matches cached {preset.Id} at {angle}, {speed} m/s");
                }
            }
            if(preset.Id is not ("leopard2a4" or "leopard2a7_wedge" or "leopard2a4_hull"))continue;
            checkedPresets++;
            double F(double angle,RodImpact impact)=>table.ImpactFactor(ke,angle,impact);
            var recipe=LayeredRecipe.Build(model,LayerLayout.Build(preset,LayerLayoutKind.PerLayer),id=>materials[id].RhaFactor);
            foreach(double angle in new[]{0d,30,42.5,65,80})
            {
                var chords=LayerHit.StraightStack(recipe,angle,model.DepthMm);
                var f=new double[chords.Length];var t=new double[chords.Length];
                LayerHit.UniformFactors(recipe,table,ke,chords,f,actual);
                double Total()=>chords.Select((c,i)=>(c.EndM-c.StartM)*1000*f[i]).Sum();
                double path=ProtectionFactorTable.PathMm(model.DepthMm,angle);
                check(Close(Total(),path*F(angle,actual)),"uniform solid and layered agree "+preset.Id);
                LayerHit.Factors(recipe,table,ke,chords,f,t,actual);
                check(f.All(x=>double.IsFinite(x)&&x>=0),"per-layer finite "+preset.Id);
                var before=Total();
                LayerHit.Factors(recipe,table,ke,chords,f,t);
                if(angle==0)check(!Close(before,Total()),"per-layer responds to projectile "+preset.Id);
            }
            double normal=F(0,actual);
            check(Close(F(42.5,actual),.5*(F(40,actual)+F(45,actual)))&&F(89,actual)==F(85,actual),"angle interpolation and clamp");
            check(!Close(normal,F(0,reference)),"actual shot differs from reference "+preset.Id);
            var split=new MaterialIntervalLedger();
            var chord=new MaterialInterval(2,preset.MaterialId,preset.Label,0,1,normal,0);
            var face=split.Plan(0,.35,new[]{chord})!;
            split.Commit(face);
            check(Close(face.RhaMm+split.Plan(0,1,new[]{chord})!.RhaMm,1000*normal),"the same impact split across child blocks pays once");
            long start=GC.GetAllocatedBytesForCurrentThread();
            double sum=0;
            for(int j=0;j<10000;j++)sum+=F(j%85+.5,actual);
            long allocated=GC.GetAllocatedBytesForCurrentThread()-start;
            check(sum>0&&allocated==0,$"10000 impact lookups allocated {allocated} bytes");
            check(Close(normal,F(0,RodImpact.Capture(dart.Mass*4,dart.Diameter*2,dart.Velocity,budget))),"energy per area invariant");
            check(F(0,RodImpact.Capture(dart.Mass*2,dart.Diameter,dart.Velocity,budget))<normal,"mass matters at equal budget");
            check(F(0,RodImpact.Capture(dart.Mass,dart.Diameter*.8,dart.Velocity,budget))<normal,"core diameter matters at equal budget");
            check(F(0,RodImpact.Capture(dart.Mass,dart.Diameter,dart.Velocity*1.1,budget))<normal,"speed matters at equal budget");
            var loose=ProtectionFactorTable.Build(model,composer:false);
            check(loose.ImpactFactor(ke,0,actual)==loose.Factor(ke,0),"loose material unaffected");
            var scale=GroupedProtection.CompositeProtectionScale;
            try{GroupedProtection.CompositeProtectionScale=1.2;check(Close(F(0,actual),normal*1.2),"composite scale once");}
            finally{GroupedProtection.CompositeProtectionScale=scale;}
            Console.WriteLine(FormattableString.Invariant($"{preset.Id} nominal normal mm RHA-eq, reference {F(0,reference)*model.DepthMm:F1}, synthetic Gen4 {normal*model.DepthMm:F1}"));
        }
        check(saturated>0&&checkedPresets==3,"energy cap and the three blueprint recipes covered");
        // Two measured wedge/cheek paths. Store only path lengths and angles,
        // with no dependency on a vehicle file or on the live combat export.
        ProtectionFactorTable Recipe(string id)=>ProtectionFactorTable.Build(new CassetteModel(presets.Single(p=>p.Id==id),materials,reactions));
        var wedge=Recipe("leopard2a7_wedge");var cheek=Recipe("leopard2a4");
        var plane=new SolidLayerPlane(Vector3.UnitZ,new(.4f,.1f,.5f));
        check(SolidLayerPlane.Read(plane.MeshName)==plane&&CompositePlate.IsSolidBlock(plane.MeshName)&&
            CompositePlate.ModeFromName(plane.MeshName)==ThicknessMode.SolidBlock&&CompositePlate.LayoutFromName(plane.MeshName)==null,
            "saved front survives the mesh name round trip without changing construction mode");
        check(LayerFaces.ReadFront(plane.MeshName,out var broken)==null&&!broken,"solid plane is not a damaged layer mesh");
        check(SolidLayerPlane.Read(CompositePlate.SolidBlockName)==null&&
            SolidLayerPlane.Read((plane with{Normal=Vector3.Zero}).MeshName)==null&&
            SolidLayerPlane.Read((plane with{Point=new(float.NaN,0,0)}).MeshName)==null,"legacy and invalid directions use the surface");
        var corners=new[]{new Vector3(0,0,1),new Vector3(0,1,1),new Vector3(1,1,1)};
        var frontFace=new SnapFace(new[]{0,1,2},corners,new ushort[]{5,5,5},new bool[3],Vector3.UnitZ,true,false);
        var net=new PlateMeshSnapshot(1,2,6,new[]{frontFace,frontFace with{Normal=Vector3.UnitX}},corners,"test");
        check(SolidLayerPlane.Select(net,new[]{false,true})?.Normal==Vector3.UnitX&&
            SolidLayerPlane.Select(net,new[]{true,true})==null&&SolidLayerPlane.Select(net,null)==null,
            "only one selected front sets a stack direction");
        var bands=plane.Bands(new[]{new Vector3(0,0,1),new Vector3(1,0,.5f),new Vector3(0,1,.5f),Vector3.Zero});
        check(bands!=null&&bands.SequenceEqual(new[]{0f,.5f,.5f,1f}),"wedge preview keeps parallel layers across the shape");
        var frontal=-Vector3.UnitZ;
        var steep=Vector3.Normalize(new Vector3(0,1,1));
        var across=Vector3.Normalize(new Vector3(1,0,1));
        double Cost(Vector3 n)=>cheek.DirectedRodFactor(45,actual,frontal,n,false);
        check(Math.Abs(Cost(steep)-Cost(across))>.001,"same angle across and along the tilt gives different protection");
        check(Close(Cost(steep),Cost(-steep)),"surface direction is independent of triangle winding");
        check(Close(Cost(Vector3.Zero),cheek.ImpactFactor(ke,45,actual)),"missing contact normal uses the table");
        check(Close(cheek.DirectedRodFactor(71,actual,frontal,Vector3.UnitZ,true),cheek.ImpactFactor(ke,0,actual)),
            "a selected front decouples the internal layers from the slope outside");
        check(Close(cheek.DirectedRodFactor(0,actual,frontal,Vector3.UnitX,true),cheek.PassiveRha),
            "a ray parallel to the layers gains no extra resistance for crossing them");
        foreach(var table in new[]{cheek,wedge})
        for(int i=0;i<360;i+=5)
        {
            double phi=i*Math.PI/180;
            var n=Vector3.Normalize(new Vector3((float)Math.Sin(phi),(float)Math.Cos(phi),.5f));
            double f=table.DirectedRodFactor(63.435,actual,frontal,n,false);
            check(double.IsFinite(f)&&f>=table.PassiveRha-1e-8,"directional response keeps the underlying plate "+i);
        }
        void Replay(double speed,double entry,double wedgeMm,double wedgeAngle,double cheekMm,double cheekAngle,double expected)
        {
            var input=RodImpact.Capture(dart.Mass,dart.Diameter,speed,entry);
            double a=wedgeMm*wedge.ImpactFactor(ke,wedgeAngle,input);
            double b=cheekMm*cheek.ImpactFactor(ke,cheekAngle,input);
            double exit=Exit(Exit(entry,a,a),b,b);
            check(Math.Abs(exit-expected)<.1&&Close(exit,entry-a-b),$"turret path at {speed} m/s, residual {exit:F2} mm");
        }
        Replay(1821.322,747.241,686.263,63.968,489.448,10.295,65.07);
        Replay(1820.627,746.834,632.300,65.572,530.976,26.891,104.89);
        Console.WriteLine($"Direct evaluation included {saturated} energy-capped sides.");
    }
}
