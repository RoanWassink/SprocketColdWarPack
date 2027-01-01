namespace SprocketExpandedBallistics;

internal static class SandboxRangeTests
{
    internal static void Run(Action<bool,string> check)
    {
        check(!SandboxRange.Layout(SandboxRange.Off,0,0).Any(),"Off preserves stock spawns");
        check(!SandboxRange.Layout("invalid",0,0).Any(),"unknown option preserves stock spawns");
        foreach(double x in new[]{-5d,0,5})
        foreach(double z in new[]{-350d,-344,-338})
        {
            var trials=SandboxRange.Layout(SandboxRange.Trials,x,z).ToArray();
            check(trials.Select(t=>t.Vehicle).SequenceEqual(new[]{0,0,0,1,1,2}),"carousel, steel and composite targets");
            check(trials.Select(t=>t.Quarters).SequenceEqual(new[]{0,2,4,-1,-1,-1}),"stock changes only for the three carousel copies");
            check(trials.Select(t=>t.Metres).SequenceEqual(new[]{100,115,130,145,160,175}),"test report stations");
            for(int i=0;i<trials.Length;i++)
            {
                var t=trials[i];
                double dx=t.X-x,dz=t.Z-z,a=Math.Atan2(dx,dz);
                check(Math.Abs(Math.Sqrt(dx*dx+dz*dz)-t.Metres)<1e-6,"test range");
                check(Math.Abs(t.Yaw-a*180/Math.PI-(i<4?90:180))<1e-6,"correct impact face");
                check(Math.Abs(dx)>12&&dz>0&&t.Z< -110,"clear of stock lane and obstacles");
                check(SandboxRange.Match(trials,t.X+3,t.Z-3)==t.Metres,"identify offset vehicle");
                foreach(var other in trials.Take(i))
                    check((other.Z-z)*Math.Sin(a)-(other.X-x)*Math.Cos(a)>12,"clear line of sight");
            }
            var line=SandboxRange.Layout(SandboxRange.All,x,z).ToArray();
            check(line.Select(t=>t.Metres).SequenceEqual(new[]{100,500,1000,1500,2000,2500,3000}),"all distances");
            check(line.Length+1<=16,"within native spawn limit");
            check(SandboxRange.Match(line,x+30,z)==null,"no distance invented for stock spawn");
            foreach(var t in line)
            {
                var dx=t.X-x;var dz=t.Z-z;
                check(SandboxRange.Match(line,t.X+1,t.Z-2)==t.Metres,"station independent of sight setting");
                check(Math.Abs(Math.Sqrt(dx*dx+dz*dz)-t.Metres)<1e-6,"horizontal range "+t.Metres);
                check(Math.Abs(Math.Atan2(dx,dz)*180/Math.PI+180-t.Yaw)<1e-6,"front faces shooter");
                check(Math.Abs(t.X)<365&&t.Z<1250+SandboxRange.ExtraLength-10,"on extended map");
                check(dz>0&&t.Metres<SandboxRange.ViewDistance-100,"within sight");
                check(t.Z< -110||x+(-99-z)*dx/dz<30,"clear of the stock obstacles");
                foreach(var nearer in line.Where(n=>n.Metres<t.Metres))
                    check(x+(nearer.Z-z)*dx/dz-nearer.X>6,"clear left-to-right sight lines");
                var single=SandboxRange.Layout(t.Metres+" m",x,z).Single();
                check(single.X==x&&single.Z==z+t.Metres&&single.Yaw==180,"single distance straight ahead");
            }
        }
        foreach(int mm in new[]{9,10,50,60})
            check(ApheRules.IsFuseArmed(mm,ApheSettings.Default)==(mm>=50),"PZ4 single plate at normal incidence "+mm);
        var shot=new CombatReportShot(1,"Outgoing","APFSDS",1800,Array.Empty<CombatReportEvent>()){TargetStationMetres=2000};
        var json=System.Text.Json.JsonSerializer.Serialize(shot);
        var copy=System.Text.Json.JsonSerializer.Deserialize<CombatReportShot>(json)!;
        check(CombatReportTruth.Normalize(copy).TargetStationMetres==2000,"report station survives export and reload");
        check(CombatForensics.Build(copy).Context.Contains("2000 m target"),"station shown in report");
    }
}
