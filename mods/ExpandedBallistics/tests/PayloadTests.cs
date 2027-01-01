namespace SprocketExpandedBallistics;

internal static class PayloadTests
{
    internal static void Run(Action<bool,string> check)
    {
        var profiles=ShellProfiles.Parse(ReleaseProfiles.Defaults());
        foreach(var p in profiles.Where(p=>p.Behavior is "aphe" or "heat" or "hesh"))
        {
            var sink=new Fix0226BComposerTests.RasterSink(360,134,1){Labels=new()};
            PayloadPreview.Draw(sink,360,p,ApheSettings.Default);
            check(sink.Labels.Count==2&&sink.Shapes>=24,"selector illustration "+p.Id);
            if(Environment.GetEnvironmentVariable("EB_PAYLOAD_GALLERY") is {} dir)
            {
                Directory.CreateDirectory(dir);
                var name=Path.Combine(dir,p.Id);
                File.WriteAllBytes(name+".rgba",System.Runtime.InteropServices.MemoryMarshal.AsBytes(sink.Pixels).ToArray());
                File.WriteAllLines(name+".txt",sink.Labels.Select(l=>FormattableString.Invariant($"{l.X}|{l.Y}|{l.Text}|{l.Colour}|{l.Anchor}")));
            }
        }
        foreach(double mm in new[]{30,57,75,90,100,120,125,155,203})
        {
            var plan=ApheRules.Plan(mm,1,ApheSettings.Default,3);
            check(plan.TotalMassKg<=3,"fragment mass capped at shell mass");
            for(int n=1;n<=plan.TotalCount;n++)
            {
                double sum=Enumerable.Range(0,n).Sum(i=>ApheRules.PieceMass(plan,i,n));
                check(Math.Abs(sum-plan.TotalMassKg*n/plan.TotalCount)<1e-8,"interrupted batch conserves mass");
            }
            var settings=HeshSettings.Default;
            var legacy=HeshRules.Scab(mm,1,settings);
            var thin=HeshRules.Scab(mm,1,settings,5);
            var thick=HeshRules.Scab(mm,1,settings,120);
            check(thin.MassKg<thick.MassKg&&thick.MassKg<=legacy.MassKg,"rear plate material limit");
            check(legacy==HeshRules.Scab(mm,1,settings,double.NaN),"unknown thickness retains configured scab");
            check(thin.VolumeM3<=Math.PI*mm*mm*5e-9+1e-12,"thin plate volume bounded");
        }
        check(ShellBalance.JetDebrisFraction(0)==1&&ShellBalance.JetDebrisFraction(1)==.5&&
            ShellBalance.JetDebrisFraction(2)==.25&&ShellBalance.JetDebrisFraction(3)==0,"HEAT debris tapers across exits");
        check(ShellBalance.HeatBurstTarget(32,3)==0,"no fourth jet burst");
    }
}
