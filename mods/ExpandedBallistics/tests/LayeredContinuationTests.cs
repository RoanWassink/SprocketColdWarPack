namespace SprocketExpandedBallistics;

internal static class LayeredContinuationTests
{
    internal static void Run(Action<bool,string> check)
    {
        const int plate=342;
        static MaterialInterval Sheet(double start,double end,double factor=1,int id=plate)=>
            new(id,"cassette","Layered plate",start,end,factor,45,Plate:true);
        static bool Near(double a,double b)=>Math.Abs(a-b)<1e-6;
        var ledger=new MaterialIntervalLedger();
        var path=new LayeredContinuation();
        var stack=new List<MaterialInterval>{Sheet(0,.04),Sheet(.04,.08,.5),Sheet(.10,.15),Sheet(.13,.16,.75),Sheet(.22,.27)};
        var entry=ledger.Plan(0,.04,stack)!;ledger.Commit(entry);
        path.Remember(plate,.04,stack,0);
        check(path.Reached(ledger,.05,null)==null&&path.Reached(ledger,.05,12)==null,"no collapsed contact on this plate");
        check(path.Reached(ledger,.04,plate)==null,"point contact gives no resistance");
        check(path.Reached(ledger,double.NaN,plate)==null,"invalid distance ignored");
        var part=path.Reached(ledger,.06,null)!;
        check(Near(part.RhaMm,10),"only the portion already traversed, even inside a layer");
        var retry=path.Reached(ledger,.06,null)!;
        check(Near(retry.RhaMm,10),"failed writes can be retried");
        path.Commit(ledger,retry);
        check(path.Reached(ledger,.06,plate)==null&&path.Reached(ledger,.02,null)==null,"coincident and earlier contacts cannot pay twice");
        var next=path.Reached(ledger,.095,null)!;
        check(Near(next.RhaMm,10),"free space between sheets is excluded");
        path.Commit(ledger,next);
        var steel=ledger.Plan(.11,.12,new[]{Sheet(.11,.12,1,1)})!;
        ledger.Commit(steel);
        var rest=path.Reached(ledger,.40,null)!;
        check(Near(rest.RhaMm,40+7.5+50)&&Near(rest.PlateMm,rest.RhaMm),"prior steel and overlapping sheets are counted once");
        path.Commit(ledger,rest);
        check(path.Reached(ledger,.41,plate)==null&&ledger.Plan(0,.4,stack)!.RhaMm==0,"later hits cannot repeat the charge");
        var different=new LayeredContinuation();
        check(different.Reached(new(),.4,plate)==null,"a new ray cannot inherit old contacts");
        var two=new LayeredContinuation();var shared=new MaterialIntervalLedger();
        two.Remember(1,0,new(){Sheet(.02,.07,1,1)},0);
        two.Remember(2,0,new(){Sheet(.05,.1,.5,2)},0);
        var one=two.Reached(shared,.08,1)!;two.Commit(shared,one);
        var second=two.Reached(shared,.11,2)!;
        check(Near(one.RhaMm,50)&&Near(second.RhaMm,15),"a later collapsed plate keeps its own unpaid range");
        // Shot 2 saved the solid length and total span, but only the first
        // interval's exact factor. Use a constant factor to test length accounting.
        const double factor=.65408;
        var trace=new LayeredContinuation();var paid=new MaterialIntervalLedger();
        var pieces=new List<MaterialInterval>{Sheet(0,.042014,factor),Sheet(.263405,.623734,factor)};
        paid.Commit(paid.Plan(0,.042014,pieces)!);
        trace.Remember(plate,.042014,pieces,0);
        foreach(double pos in new[]{.042014,.18,.25})check(trace.Reached(paid,pos,plate)==null,"no charge across a gap");
        var due=trace.Reached(paid,.828007,null)!;
        check(Near(due.Pieces.Sum(p=>p.LengthMm),360.329)&&Near(due.RhaMm,360.329*factor),"shot 2 recovers only the missing solid length");
        trace.Commit(paid,due);
        check(trace.Reached(paid,1,null)==null,"shot 2 settles once before the internal object");
    }
}
