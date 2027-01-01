using PlateDestructionP0;
int fail=0,pass=0;
void Check(bool ok,string name){if(ok)pass++;else{fail++;Console.WriteLine("FAIL "+name);}}

// LogBudget: 200 lines, then summary every 50 shots
var b=new LogBudget(200,50);
int written=0;for(int i=0;i<500;i++)if(b.TryLine())written++;
Check(written==200,"200 lines max");Check(b.Suppressed==300,"suppressed counted");Check(b.Exhausted,"exhausted");
int summaries=0;for(int s=0;s<200;s++)if(b.Shot())summaries++;
Check(summaries==4,"summary every 50 shots after limit (4 in 200)");
var b2=new LogBudget(200,50);int early=0;for(int s=0;s<120;s++)if(b2.Shot())early++;
Check(early==0,"no summary before the limit is reached");
for(int i=0;i<200;i++)b2.TryLine();
Check(!b2.Shot()||true,"shot after limit does not throw");
b2.Reset();Check(b2.Lines==0&&b2.Shots==0&&b2.Suppressed==0&&!b2.Exhausted,"budget reset");
Check(b2.TryLine(),"line allowed after reset");

// PlateState
var st=new PlateState();
Check(!st.IsExcluded(1,10),"empty not excluded");
Check(st.ToggleExcluded(1,10),"toggle on");Check(st.IsExcluded(1,10),"excluded after toggle");Check(!st.IsExcluded(2,10),"other root unaffected");
st.Pick(1,10);Check(st.Picked==(1L,10),"picked");
Check(!st.ToggleExcluded(1,10),"toggle off");Check(!st.IsExcluded(1,10),"restored");Check(st.Picked==null,"pick cleared when idle");
st.ToggleExcluded(1,10);st.ToggleHidden(1,11);st.ToggleHidden(2,12);st.Pick(1,10);
st.ClearRoot(1);Check(!st.IsExcluded(1,10)&&!st.IsHidden(1,11)&&st.IsHidden(2,12)&&st.Picked==null,"vehicle release clears only that root");
st.ClearAll();Check(st.ExcludedCount==0&&st.HiddenCount==0&&st.Picked==null,"clear all");

// SessionTracker
var t=new SessionTracker();
Check(t.Update(false,1)==null,"menu: nothing");
Check(t.Update(true,5)==null,"enter play: no reset");
Check(t.Update(true,5)==null,"steady play");
Check(t.Update(true,6)=="new battle","scene handle change while playing = new battle");
Check(t.Update(false,6)=="edit","play to edit");
Check(t.Update(false,6)==null,"steady edit");
Check(t.Update(true,6)==null,"edit to play same scene: nothing to reset");
Check(t.Update(false,6)=="edit","edit again");
Check(t.Update(true,9)==null,"play in a new scene after edit: already reset by the edit transition");
Check(t.Update(true,10)=="new battle","next battle while playing");

// HitTally
var h=new HitTally();h.Add(5);h.Add(5);h.Add(7);
Check(h.Total==3&&h.Top(1)=="vuid 5=2","tally top");h.Clear();Check(h.Total==0&&h.Top()=="","tally clear");

// TargetChooser: path 370 (skirt), 27, 27 (hull), 168 (gearbox, not eligible)
var path=new List<bool>{true,true,true,false};
Check(TargetChooser.Choose(path,TargetMode.FirstPlate)==0,"first plate = entry skirt (index 0)");
Check(TargetChooser.Choose(path,TargetMode.LastPlate)==2,"last plate = last hull hit (index 2)");
Check(TargetChooser.Choose(new List<bool>{false,true,true},TargetMode.FirstPlate)==1,"first skips ineligible entry");
Check(TargetChooser.Choose(new List<bool>{false,false},TargetMode.FirstPlate)==-1&&TargetChooser.Choose(new List<bool>(),TargetMode.LastPlate)==-1,"none eligible = -1");


// DestructibleFlag: token in the description
Check(!DestructibleFlag.Has(null)&&!DestructibleFlag.Has("")&&!DestructibleFlag.Has("skirt"),"flag: absent");
Check(DestructibleFlag.Has("a [destructible] b")&&DestructibleFlag.Has("[DESTRUCTIBLE]"),"flag: present, case-insensitive");
Check(DestructibleFlag.Set(null,true)=="[destructible]","tick on null");
Check(DestructibleFlag.Set("",true)=="[destructible]","tick on empty");
Check(DestructibleFlag.Set("  ",true)=="[destructible]","tick on blank");
Check(DestructibleFlag.Set("Side skirt",true)=="Side skirt [destructible]","tick keeps text");
Check(DestructibleFlag.Set("Side skirt [destructible]",true)=="Side skirt [destructible]","tick twice = once");
Check(DestructibleFlag.Set(null,false)==null,"untick null stays null");
Check(DestructibleFlag.Set("",false)=="","untick empty stays empty");
Check(DestructibleFlag.Set("Side skirt",false)=="Side skirt","untick without token changes nothing");
Check(DestructibleFlag.Set("[destructible]",false)==null,"untick only token gives null");
Check(DestructibleFlag.Set("Side skirt [destructible]",false)=="Side skirt","untick removes only the token (end)");
Check(DestructibleFlag.Set("[destructible] Side skirt",false)=="Side skirt","untick removes only the token (start)");
Check(DestructibleFlag.Set("a [destructible] b",false)=="a b","untick removes only the token (middle)");
Check(DestructibleFlag.Set(DestructibleFlag.Set("note",true),false)=="note","tick then untick round trip");
Check(DestructibleFlag.Set(DestructibleFlag.Set(null,true),false)==null,"tick then untick from null");

// Damage formula
Check(Math.Abs(DamageFormula.KineticMJ(5.224,1500)-5.877)<0.01,"kinetic MJ of 5.224 kg at 1500 m/s");
Check(Math.Abs(DamageFormula.Kinetic(5.224,1500)-58.77)<0.1,"D_kin = 10 x MJ");
Check(DamageFormula.KineticMJ(0,1500)==0&&DamageFormula.KineticMJ(5,-1)==0,"kinetic: no mass or speed gives 0");
Check(Math.Abs(DamageFormula.Blast(100,1.0)-100)<1e-9,"blast 100 mm weight 1 = 100");
Check(Math.Abs(DamageFormula.Blast(155,1.0)-372.4)<0.1,"blast 155 mm HE = 372");
Check(DamageFormula.Blast(155,0)==0&&DamageFormula.Blast(0,1)==0,"blast: weight 0 or no calibre = 0");
Check(Math.Abs(DamageFormula.Blast(120,1.2)-207.4)<0.1,"blast 120 mm HESH = 207");
Check(DamageFormula.AreaFactor(0.01)==1&&Math.Abs(DamageFormula.AreaFactor(1.0)-16)<1e-9,"area factor: minimum 1, 1 m2 = 16");
Check(Math.Abs(DamageFormula.Strength(0.45,20,1.0,150)-144)<1e-9,"strength 20 mm skirt of 1 m2 = 144");
Check(DamageFormula.Strength(0.45,0,1.0,150)==150&&DamageFormula.Strength(0.45,double.NaN,1.0,150)==150,"strength: unknown thickness uses the default");
Check(Math.Abs(DamageFormula.Strength(0.45,20,double.NaN,150)-9)<1e-9,"strength: unknown area counts as factor 1");
double kin=DamageFormula.Kinetic(5.224,1500);
Check(kin*2<144&&kin*3>=144,"defaults: 3 APFSDS hits break a 20 mm skirt (not 2)");
var gm=DamageFormula.FromMesh(0.02,0.02);Check(gm is {} g1&&Math.Abs(g1.ThicknessMm-20)<1e-9&&Math.Abs(g1.AreaM2-1.0)<1e-9,"mesh: metres");
var gmm=DamageFormula.FromMesh(20,0.02);Check(gmm is {} g2&&Math.Abs(g2.ThicknessMm-20)<1e-9,"mesh: values above 1 are millimetres");
Check(DamageFormula.FromMesh(0,0.02)==null&&DamageFormula.FromMesh(0.02,0)==null&&DamageFormula.FromMesh(double.NaN,1)==null,"mesh: unusable gives null");

// DamageLedger
var led=new DamageLedger();
Check(!led.Add(1,370,58.8,144,out var lh,out var lt)&&lh==1&&Math.Abs(lt-58.8)<1e-9,"hit 1 does not break");
Check(!led.Add(1,370,58.8,144,out lh,out _)&&lh==2,"hit 2 does not break");
Check(led.Add(1,370,58.8,144,out lh,out lt)&&lh==3&&led.IsBroken(1,370),"hit 3 breaks");
Check(!led.Add(1,370,58.8,144,out lh,out _)&&lh==3,"hit after break is ignored");
Check(!led.IsBroken(1,27)&&!led.IsBroken(2,370),"other plate / other vehicle unaffected");
Check(led.Add(1,5,500,144,out lh,out _)&&lh==1,"one hit above the strength breaks at once");
Check(led.ForceBreak(1,9)&&!led.ForceBreak(1,9),"force break once");
led.ClearRoot(1);Check(!led.IsBroken(1,370)&&led.Hits(1,370)==0&&led.BrokenCount==0,"clear root resets counters");
led.Add(2,1,1,100,out _,out _);led.Clear();Check(led.Hits(2,1)==0,"clear all");

// PlateState set/idempotence
var ps=new PlateState();
Check(ps.SetExcluded(3,7,true)&&!ps.SetExcluded(3,7,true)&&ps.IsExcluded(3,7),"set excluded is idempotent");
Check(ps.SetHidden(3,7,true)&&ps.IsHidden(3,7),"set hidden");
Check(ps.SetExcluded(3,7,false)&&!ps.IsExcluded(3,7),"restore excluded");

// Break order: decals, plate, explosion, damage model, log
var order=new List<BreakStep>();
var failed0=BreakPipeline.Run(s=>order.Add(s));
Check(failed0.Count==0&&order.SequenceEqual(new[]{BreakStep.HideDecals,BreakStep.HidePlate,BreakStep.HideAttached,BreakStep.PlayExplosion,BreakStep.RemoveFromModel,BreakStep.Log}),"break order: decals, plate, attached parts, explosion, route A, log");
var order2=new List<BreakStep>();
var failed1=BreakPipeline.Run(s=>{order2.Add(s);if(s==BreakStep.PlayExplosion)throw new InvalidOperationException("boom");});
Check(failed1.Count==1&&failed1[0].Step==BreakStep.PlayExplosion&&order2.Count==6,"a failing step does not skip the later steps");
Check(BreakPipeline.Order.Count==6&&BreakPipeline.Order[0]==BreakStep.HideDecals&&BreakPipeline.Order[2]==BreakStep.HideAttached&&BreakPipeline.Order[4]==BreakStep.RemoveFromModel,"order constant");

// ---- 0.2.0: mirrored pairs, per-side break ----
// Skirt pair: original half at x in [1.0,1.2], mirror plane x=0 -> mirrored half at x in [-1.2,-1.0].
var mirror=Mat4.Reflection(1,0,0,0,0,0);
Check(mirror.Det3()<0&&Mat4.Identity().Det3()>0&&Mat4.Sign(mirror.Det3())==-1&&Mat4.Sign(Mat4.Identity().Det3())==1,"mirror matrix has a negative determinant");
var mp=mirror.Point(new V3(1.1f,0.3f,2f));Check(Math.Abs(mp.X+1.1f)<1e-6&&Math.Abs(mp.Y-0.3f)<1e-6&&Math.Abs(mp.Z-2f)<1e-6,"reflection moves x to -x");
var geo=new SideGeometry(mirror,new V3(1.0f,0,0),new V3(1.2f,0.5f,3f));
Check(Math.Abs(geo.MirrMin.X+1.2f)<1e-6&&Math.Abs(geo.MirrMax.X+1.0f)<1e-6&&Math.Abs(geo.MirrMax.Z-3f)<1e-6,"mirror bounds = bounds times the matrix");

// side choice by bounds
Check(geo.Choose(new V3(1.1f,0.2f,1f))==PlateSide.Original,"side: point inside the original half");
Check(geo.Choose(new V3(-1.1f,0.2f,1f))==PlateSide.Mirror,"side: point inside the mirrored half");
Check(geo.Choose(new V3(1.6f,0.2f,1f))==PlateSide.Original,"side: point outside, nearer the original half");
Check(geo.Choose(new V3(-0.6f,0.2f,1f))==PlateSide.Mirror,"side: point outside, nearer the mirrored half");
Check(geo.Choose(new V3(0.05f,0.2f,1f))==PlateSide.Original&&geo.Choose(new V3(-0.05f,0.2f,1f))==PlateSide.Mirror,"side: between the halves, the nearer one wins");
Check(geo.Choose(new V3(0f,0.2f,1f))==PlateSide.Original,"side: exact tie is Original");
var overlap=new SideGeometry(mirror,new V3(-0.5f,0,0),new V3(0.7f,1,1)); // halves overlap: centre distance decides
Check(overlap.Choose(new V3(0.5f,0.5f,0.5f))==PlateSide.Original&&overlap.Choose(new V3(-0.4f,0.5f,0.5f))==PlateSide.Mirror,"side: overlapping bounds are decided by the centres");
Check(geo.Covers(new V3(-1.2f,0,0),new V3(1.2f,0.5f,3f),0.01f)&&!geo.Covers(new V3(5,0,0),new V3(6,1,1),0.01f)&&geo.Covers(new V3(-1.205f,0,0),new V3(1.2f,0.5f,3f),0.01f),"vertex space check (covers) accepts matching space and rejects a far box");

// triangle filter by centroid side: a combined mesh = quad on the original half (tris 0,1) + quad on the mirrored half (tris 2,3)
var cv=new[]{new V3(1.0f,0,0),new V3(1.2f,0,0),new V3(1.2f,0.5f,0),new V3(1.0f,0.5f,0),new V3(-1.0f,0,0),new V3(-1.2f,0,0),new V3(-1.2f,0.5f,0),new V3(-1.0f,0.5f,0)};
var ct=new[]{0,1,2, 0,2,3, 4,6,5, 4,7,6};
var cnt=SideTriangles.Count(cv,ct,geo);Check(cnt.Original==2&&cnt.Mirror==2,"triangle count by side: 2 + 2");
var keepO=SideTriangles.Keep(cv,ct,geo,PlateSide.Original);Check(keepO.SequenceEqual(new[]{0,1,2,0,2,3}),"filter keeps the original half's triangles in order");
var keepM=SideTriangles.Keep(cv,ct,geo,PlateSide.Mirror);Check(keepM.SequenceEqual(new[]{4,6,5,4,7,6}),"filter keeps the mirrored half's triangles in order");
Check(ct.Length==12&&cv.Length==8,"filter does not touch the input arrays");
Check(SideTriangles.Keep(cv,new[]{0,1,2,0,1,99,-1,2,3},geo,PlateSide.Original).SequenceEqual(new[]{0,1,2}),"filter drops triangles with invalid indices");
Check(SideTriangles.Keep(cv,ct,geo,PlateSide.Original).Length+SideTriangles.Keep(cv,ct,geo,PlateSide.Mirror).Length==ct.Length,"the two halves add up to the whole index list");
Check(SideTriangles.Count(cv,new[]{0,1,2},geo)==(1,0)&&SideTriangles.Count(cv,new[]{4,6,5},geo)==(0,1),"a call with one half only is counted as that half");

// winding flip + managed mirror copy
var flipped=SideTriangles.FlipWinding(new[]{0,1,2, 3,4,5});Check(flipped.SequenceEqual(new[]{0,2,1,3,5,4}),"winding flip swaps the 2nd and 3rd index");
Check(SideTriangles.FlipWinding(flipped).SequenceEqual(new[]{0,1,2,3,4,5}),"flipping twice gives the original");
Check(SideTriangles.FlipWinding(new[]{0,1,2,3}).SequenceEqual(new[]{0,2,1,3}),"flip leaves an incomplete last triangle alone");
var src=new[]{new V3(1.0f,0,0),new V3(1.2f,0,0),new V3(1.2f,0.5f,0)};var srcTri=new[]{0,1,2};
var half=SideTriangles.Transform(src,mirror);var halfTri=SideTriangles.FlipWinding(srcTri);
Check(Math.Abs(half[0].X+1.0f)<1e-6&&Math.Abs(half[1].X+1.2f)<1e-6&&half[2].Y==0.5f,"mirror copy: vertices reflected");
float Nz(V3[] v,int[] t){var a=v[t[0]];var b=v[t[1]];var c=v[t[2]];return (b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);}
Check(Nz(src,srcTri)>0&&Nz(half,halfTri)>0&&Nz(half,srcTri)<0,"mirror copy + flipped winding keeps the face normal pointing the same way (unflipped would invert it)");
var nrm=SideTriangles.TransformDirs(new[]{new V3(1,0,0),new V3(0,0,1)},mirror);Check(Math.Abs(nrm[0].X+1)<1e-6&&Math.Abs(nrm[1].Z-1)<1e-6,"mirror copy: normals reflected (no translation)");
Check(half.All(p=>geo.Choose(p)==PlateSide.Mirror),"mirror copy lies on the mirrored half");

// armour decision per AddMesh call
Check(ArmourRule.Decide(false,100,100,false,false).Action==ArmourAction.Pass,"armour: nothing broken passes");
Check(ArmourRule.Decide(false,100,100,true,true).Action==ArmourAction.Skip,"armour: both broken skips");
var d1=ArmourRule.Decide(false,100,100,true,false);Check(d1.Action==ArmourAction.Filter&&d1.Keep==PlateSide.Mirror,"armour: combined call, original broken -> keep the mirrored triangles");
var d2=ArmourRule.Decide(false,100,100,false,true);Check(d2.Action==ArmourAction.Filter&&d2.Keep==PlateSide.Original,"armour: combined call, mirror broken -> keep the original triangles");
Check(ArmourRule.Decide(true,100,0,false,true).Action==ArmourAction.Skip,"armour: separate mirror-handed call, mirror broken -> skip the call");
Check(ArmourRule.Decide(true,100,0,true,false).Action==ArmourAction.Pass,"armour: separate mirror-handed call, only the original broken -> pass");
Check(ArmourRule.Decide(false,100,0,true,false).Action==ArmourAction.Skip,"armour: separate original call, original broken -> skip the call");
Check(ArmourRule.Decide(false,100,0,false,true).Action==ArmourAction.Pass,"armour: separate original call, mirror broken -> pass");
Check(ArmourRule.Decide(false,0,0,true,false).Action==ArmourAction.Pass,"armour: empty call passes");

// per-side counters
var sl=new DamageLedger();
Check(!sl.Add(1,2201,PlateSide.Original,58.8,144,out var sh,out _)&&sh==1,"side counter: original hit 1");
Check(!sl.Add(1,2201,PlateSide.Mirror,58.8,144,out sh,out _)&&sh==1,"side counter: the mirror side has its own count");
Check(!sl.Add(1,2201,PlateSide.Original,58.8,144,out sh,out _)&&sh==2,"side counter: original hit 2");
Check(sl.Add(1,2201,PlateSide.Original,58.8,144,out sh,out _)&&sh==3&&sl.IsBroken(1,2201,PlateSide.Original),"side counter: 3 hits break only the original half");
Check(!sl.IsBroken(1,2201,PlateSide.Mirror)&&!sl.IsBroken(1,2201)&&!sl.IsGone(1,2201),"side counter: the mirror half and the whole are still intact");
Check(!sl.Add(1,2201,PlateSide.Original,58.8,144,out sh,out _)&&sh==3,"side counter: a hit on a broken half is ignored");
Check(sl.Hits(1,2201,PlateSide.Mirror)==1&&sl.Hits(1,2201,PlateSide.Original)==3,"side counter: hit counts per side");
Check(!sl.Add(1,2201,PlateSide.Mirror,58.8,144,out sh,out _)&&sl.Add(1,2201,PlateSide.Mirror,58.8,144,out sh,out _)&&sh==3,"side counter: the mirror half breaks on its own 3rd hit");
Check(sl.IsGone(1,2201),"side counter: both halves broken = plate gone");
Check(!sl.IsGone(2,2201)&&!sl.IsGone(1,5),"side counter: other vehicle / plate unaffected");
sl.ClearRoot(1);Check(!sl.IsGone(1,2201)&&sl.Hits(1,2201,PlateSide.Original)==0&&sl.BrokenCount==0,"side counter: clear root resets both sides");
Check(sl.ForceBreak(1,7,PlateSide.Mirror)&&!sl.ForceBreak(1,7,PlateSide.Mirror)&&sl.IsBroken(1,7,PlateSide.Mirror)&&!sl.IsBroken(1,7,PlateSide.Original),"side counter: force break per side");

// both sides broken -> whole-plate route A
Check(SideBreak.Resolve(true,PlateSide.Original,false)==PlateSide.Original&&SideBreak.Resolve(true,PlateSide.Mirror,false)==PlateSide.Mirror,"first side breaks only that side");
Check(SideBreak.Resolve(true,PlateSide.Mirror,true)==PlateSide.Whole&&SideBreak.Resolve(true,PlateSide.Original,true)==PlateSide.Whole,"second side leads to the whole-plate route A");
Check(SideBreak.Resolve(false,PlateSide.Original,false)==PlateSide.Whole&&SideBreak.Resolve(true,PlateSide.Whole,false)==PlateSide.Whole,"unmirrored plate or per-side unavailable = whole plate as in 0.1.1");
Check(SideBreak.Other(PlateSide.Original)==PlateSide.Mirror&&SideBreak.Other(PlateSide.Mirror)==PlateSide.Original&&SideBreak.Other(PlateSide.Whole)==PlateSide.Whole,"other side");
var sps=new PlateState();
Check(sps.SetSideBroken(1,2201,PlateSide.Original,true)&&!sps.SetSideBroken(1,2201,PlateSide.Original,true)&&sps.IsSideBroken(1,2201,PlateSide.Original)&&!sps.IsSideBroken(1,2201,PlateSide.Mirror)&&sps.AnySideBroken(1,2201),"state: side flag set once");
Check(sps.SetSideBroken(1,2201,PlateSide.Mirror,true)&&sps.IsSideBroken(1,2201,PlateSide.Mirror)&&!sps.SetSideBroken(1,2201,PlateSide.Whole,true),"state: second side flag; Whole is not a side");
Check(sps.SetSideBroken(1,2201,PlateSide.Original,false)&&!sps.IsSideBroken(1,2201,PlateSide.Original)&&sps.IsSideBroken(1,2201,PlateSide.Mirror),"state: restore one side");
sps.SetSideBroken(2,5,PlateSide.Mirror,true);sps.ClearRoot(1);Check(!sps.AnySideBroken(1,2201)&&sps.AnySideBroken(2,5),"state: vehicle release clears only that root's sides");
sps.ClearAll();Check(sps.SideCount==0&&!sps.AnySideBroken(2,5),"state: clear all clears sides");
var sord=new List<BreakStep>();var sfailed=BreakPipeline.Run(s=>sord.Add(s),BreakPipeline.SideOrder);
Check(sfailed.Count==0&&sord.SequenceEqual(new[]{BreakStep.HideSideDecals,BreakStep.HideSideMesh,BreakStep.HideAttached,BreakStep.PlayExplosion,BreakStep.RaiseSide,BreakStep.Log}),"side break order: side decals, side mesh, attached parts, explosion, rebuild, log");
var sord2=new List<BreakStep>();var sf2=BreakPipeline.Run(s=>{sord2.Add(s);if(s==BreakStep.HideSideMesh)throw new InvalidOperationException("x");},BreakPipeline.SideOrder);
Check(sf2.Count==1&&sf2[0].Step==BreakStep.HideSideMesh&&sord2.Count==6,"side break: a failing step does not skip the later ones");
// full scenario: 3 hits left, then 3 hits right
var scen=new DamageLedger();var scenState=new PlateState();bool wholeRouteA=false;
foreach(var side in new[]{PlateSide.Original,PlateSide.Original,PlateSide.Original,PlateSide.Mirror,PlateSide.Mirror,PlateSide.Mirror})
{
    if(scen.Add(9,2201,side,58.8,144,out _,out _))
    {
        var r=SideBreak.Resolve(true,side,scen.IsBroken(9,2201,SideBreak.Other(side)));
        if(r==PlateSide.Whole)wholeRouteA=true;else scenState.SetSideBroken(9,2201,r,true);
        if(side==PlateSide.Original)Check(!wholeRouteA&&scenState.IsSideBroken(9,2201,PlateSide.Original)&&!scenState.IsSideBroken(9,2201,PlateSide.Mirror),"scenario: after 3 left hits only the left is broken");
    }
}
Check(wholeRouteA&&scen.IsGone(9,2201),"scenario: after 3 more on the right both are gone and route A takes over");


// ---- 0.3.0: blasts tear off, kinetic hits do not; AddMesh/9 markers; attached parts ----
const double Base=100,R100=0.5,PerMm=5,MinCal=20;
// falloff
Check(Math.Abs(BlastMath.Falloff(0,0.5)-1)<1e-12&&Math.Abs(BlastMath.Falloff(0.5,0.5)-0.5)<1e-12&&Math.Abs(BlastMath.Falloff(1.0,0.5)-0.2)<1e-12,"falloff: 1 at d=0, 1/2 at d=r, 1/5 at d=2r");
Check(BlastMath.Falloff(0.3,0)==0&&BlastMath.Falloff(double.NaN,1)==0&&BlastMath.Falloff(-1,0.5)==1,"falloff: invalid radius or NaN = 0, negative distance counts as 0");
Check(Math.Abs(BlastMath.Radius(R100,155)-0.775)<1e-9&&Math.Abs(BlastMath.Radius(R100,57)-0.285)<1e-9,"radius scales with the calibre");
// damage and strength
Check(Math.Abs(BlastMath.Damage(Base,100,0,R100,MinCal)-100)<1e-9,"blast: 100 mm at d=0 = BlastBase");
Check(Math.Abs(BlastMath.Damage(Base,155,0,R100,MinCal)-372.3875)<1e-3,"blast: 155 mm at d=0 = 372");
Check(Math.Abs(BlastMath.Damage(Base,100,0.5,R100,MinCal)-50)<1e-9,"blast: 100 mm at d=r = half");
Check(BlastMath.Damage(Base,15,0,R100,MinCal)==0&&BlastMath.Damage(Base,19.9,0,R100,MinCal)==0&&BlastMath.Damage(Base,20,0,R100,MinCal)>0,"blast: below MinCalibreMm = 0");
Check(BlastMath.Damage(Base,100,2.01,R100,MinCal)==0&&BlastMath.Damage(Base,100,1.99,R100,MinCal)>0,"blast: nothing beyond 4 radii");
Check(BlastMath.Damage(Base,100,double.NaN,R100,MinCal)==0&&BlastMath.Damage(Base,100,0,0,MinCal)==0,"blast: invalid input = 0");
Check(Math.Abs(BlastMath.Strength(PerMm,3.2,150)-16)<1e-9&&Math.Abs(BlastMath.Strength(PerMm,20,150)-100)<1e-9,"strength: 5/mm x thickness (3.2 mm = 16, 20 mm = 100), no area factor");
Check(BlastMath.Strength(PerMm,0,150)==150&&BlastMath.Strength(PerMm,double.NaN,150)==150&&BlastMath.Strength(0,3.2,150)==150,"strength: unknown thickness = default");
Check(Math.Abs(BlastMath.ThicknessMm(0.0032)-3.2)<1e-9&&Math.Abs(BlastMath.ThicknessMm(3.2)-3.2)<1e-9&&BlastMath.ThicknessMm(0)==0&&BlastMath.ThicknessMm(double.NaN)==0,"thickness: metres or millimetres to mm");
// calibration targets with the default BlastBase 190 (director decision 2026-11-15; the formula is unchanged, BlastBase 100 would not reach the 57 mm target)
const double DefBase=190;
double Dm(double cal,double d)=>BlastMath.Damage(DefBase,cal,d,R100,MinCal);
Check(Dm(57,0.3)>=16&&Math.Abs(Dm(57,0.3)-16.69)<0.05,"calibration: 57 mm HE breaks a 3.2 mm skirt (16) at d = 0.3 m (16.7)");
Check(Dm(30,0)<16&&Dm(30,0.1)<16&&Dm(20,0)<16,"calibration: 20-30 mm HE never breaks a 3.2 mm skirt, even touching it");
Check(Dm(155,1.0)>=100&&Math.Abs(Dm(155,1.0)-265.5)<0.5,"calibration: 155 mm HE breaks a 20 mm plate (100) at 1 m (265.5)");
Check(Dm(105,0.5)>=100&&Math.Abs(Dm(105,0.5)-115.3)<0.5&&Dm(105,0.7)<100,"calibration: 105 mm HE breaks a 20 mm plate at about 0.5 m (115; not beyond 0.7 m)");
Check(Dm(57,0)<100&&Dm(75,0)<100,"calibration: a 20 mm plate needs 105 mm or larger");
// accumulation on the ledger (same calls as the Runtime)
var bl=new DamageLedger();double dd=Dm(57,0.3);
Check(!bl.Add(1,2201,PlateSide.Original,dd,30,out _,out _)&&bl.Add(1,2201,PlateSide.Original,dd,30,out var bh,out _)&&bh==2&&bl.IsBroken(1,2201,PlateSide.Original),"accumulate: damage adds up per side (two 57 mm shells at 0.3 m = 33 break strength 30, one does not)");
// kinetic adds nothing
var kl=new DamageLedger();bool kbreak=false;double ke=0;
for(int i=0;i<1000;i++){ke=KineticPolicy.Apply(kl,1,2201,PlateSide.Original,5.224,1500,out var kb);kbreak|=kb;}
Check(!kbreak&&!kl.IsBroken(1,2201,PlateSide.Original)&&kl.Hits(1,2201,PlateSide.Original)==0&&kl.BrokenCount==0,"kinetic: 1000 APFSDS hits add nothing and break nothing");
Check(Math.Abs(ke-5.877)<0.01&&KineticPolicy.BreakDamage(5.224,1500)==0&&KineticPolicy.BreakDamage(1e6,1e6)==0,"kinetic: energy is reported for the log, break damage is always 0");
Check(Math.Abs(DamageFormula.Kinetic(5.224,1500)-58.77)<0.1,"the old kinetic formula is kept in Logic (for dents)");
// side choice for blasts: each half uses its own distance
var bg=new SideGeometry(Mat4.Reflection(1,0,0,0,0,0),new V3(1.0f,0,0),new V3(1.2f,0.5f,3f)); // original x 1.0..1.2, mirror x -1.2..-1.0
var h1=BlastMath.Halves(bg,new V3(1.3f,0.2f,1f),Base,155,R100,MinCal);
Check(Math.Abs(h1.DistOriginal-0.1)<1e-5&&Math.Abs(h1.DistMirror-2.3)<1e-5,"blast side choice: distances to each half's bounds");
Check(h1.Original>200&&h1.Mirror>0&&h1.Mirror<h1.Original/5,"blast side choice: 155 mm next to the original half hurts that half most, the far half much less");
PlateSide Hurt(SideGeometry g,V3 p){var r=BlastMath.Halves(g,p,Base,155,R100,MinCal);return r.Original>r.Mirror?PlateSide.Original:PlateSide.Mirror;}
Check(Hurt(bg,new V3(1.3f,0.2f,1f))==PlateSide.Original&&Hurt(bg,new V3(-1.3f,0.2f,1f))==PlateSide.Mirror,"blast side choice: the nearer half takes the larger damage");
var mid=BlastMath.Halves(bg,new V3(0f,0.2f,1f),Base,155,R100,MinCal);
Check(Math.Abs(mid.Original-mid.Mirror)<1e-6&&mid.Original>0,"blast side choice: a blast on the mirror plane hurts both halves equally");
var far=BlastMath.Halves(bg,new V3(1.2f,0.2f,10f),Base,57,R100,MinCal);
Check(far.Original==0&&far.Mirror==0,"blast side choice: a blast far away (beyond 4 radii) hurts nothing");
var near20=BlastMath.Halves(bg,new V3(1.1f,0.2f,1f),Base,155,R100,MinCal);
Check(near20.DistOriginal==0&&Math.Abs(near20.Original-372.3875)<1e-3&&near20.Mirror>0&&near20.Mirror<near20.Original,"blast side choice: inside the bounds the distance is 0 (full damage), the other half gets the falloff");
Check(Math.Abs(bg.Closest(new V3(1.5f,0.2f,1f),PlateSide.Original).X-1.2f)<1e-6&&Math.Abs(bg.Closest(new V3(1.5f,0.2f,1f),PlateSide.Mirror).X+1.0f)<1e-6&&bg.Closest(new V3(1.1f,0.2f,1f),PlateSide.Original).X==1.1f,"closest point of a half's bounds");
// full scenario: a blast at one side tears off that side only, a blast at the other side then the rest (whole plate)
var sc=new DamageLedger();var scState=new PlateState();bool whole=false;
void BlastAt(V3 pos,double cal)
{
    var r=BlastMath.Halves(bg,pos,Base,cal,R100,MinCal);
    foreach(var (side,dmg) in new[]{(PlateSide.Original,r.Original),(PlateSide.Mirror,r.Mirror)})
    {
        if(dmg<=0||sc.IsGone(5,2201)||sc.IsBroken(5,2201,side))continue;
        if(sc.Add(5,2201,side,dmg,16,out _,out _))
        {
            var res=SideBreak.Resolve(true,side,sc.IsBroken(5,2201,SideBreak.Other(side)));
            if(res==PlateSide.Whole){sc.ForceBreak(5,2201,PlateSide.Whole);whole=true;}else scState.SetSideBroken(5,2201,res,true);
        }
    }
}
BlastAt(new V3(1.25f,0.2f,1f),100);
Check(scState.IsSideBroken(5,2201,PlateSide.Original)&&!scState.IsSideBroken(5,2201,PlateSide.Mirror)&&!whole,"scenario: a 100 mm blast at the original side tears off only that side");
BlastAt(new V3(-1.25f,0.2f,1f),100);
Check(whole&&sc.IsGone(5,2201),"scenario: a blast at the other side tears off the second half: the whole plate is gone");
// dedup of the same explosion seen twice in one frame
var dd2=new BlastDedup();
Check(!dd2.IsDuplicate(10,new V3(1,2,3),155)&&dd2.IsDuplicate(10,new V3(1,2,3.01f),155)&&!dd2.IsDuplicate(10,new V3(1,2,3),57)&&!dd2.IsDuplicate(11,new V3(1,2,3),155),"blast dedup: same frame/place/calibre once; other calibre or frame counts");

// marker layout and filtering (AddMesh/9)
Check(MarkerFilter.Classify(0,0,8,12)==MarkerLayout.None,"markers: absent");
Check(MarkerFilter.Classify(4,4,8,12)==MarkerLayout.PerTriangle,"markers: one per triangle (12 indices = 4 triangles)");
Check(MarkerFilter.Classify(8,8,8,12)==MarkerLayout.PerVertex,"markers: one per vertex");
Check(MarkerFilter.Classify(4,0,8,12)==MarkerLayout.PerTriangle&&MarkerFilter.Classify(0,4,8,12)==MarkerLayout.PerTriangle,"markers: only one of the two arrays present");
Check(MarkerFilter.Classify(5,4,8,12)==MarkerLayout.Unknown&&MarkerFilter.Classify(8,4,8,12)==MarkerLayout.Unknown&&MarkerFilter.Classify(4,3,8,12)==MarkerLayout.Unknown,"markers: an inconsistent mixture (one array per triangle/vertex, the other not) is Unknown: not filtered");
Check(MarkerFilter.Classify(4,4,4,12)==MarkerLayout.PerTriangle,"markers: triangles count wins when both match");
var mkv=new[]{new V3(1.0f,0,0),new V3(1.2f,0,0),new V3(1.2f,0.5f,0),new V3(1.0f,0.5f,0),new V3(-1.0f,0,0),new V3(-1.2f,0,0),new V3(-1.2f,0.5f,0),new V3(-1.0f,0.5f,0)};
var mkt=new[]{0,1,2, 0,2,3, 4,6,5, 4,7,6};
uint[] mm=new uint[]{10,11,12,13};byte[] mtp=new byte[]{1,2,3,4};
var kidx=SideSides(mkv,mkt,bg,PlateSide.Mirror);
Check(kidx.SequenceEqual(new[]{2,3}),"marker filter: kept triangle numbers of the mirrored half");
Check(SideTriangles.Gather(mkt,kidx).SequenceEqual(new[]{4,6,5,4,7,6})&&MarkerFilter.Pick(mm,kidx).SequenceEqual(new uint[]{12,13})&&MarkerFilter.Pick(mtp,kidx).SequenceEqual(new byte[]{3,4}),"marker filter: triangles, markers and types are cut consistently");
var kidx2=SideSides(mkv,mkt,bg,PlateSide.Original);
Check(MarkerFilter.Pick(mm,kidx2).SequenceEqual(new uint[]{10,11})&&SideTriangles.Gather(mkt,kidx2).Length/3==MarkerFilter.Pick(mtp,kidx2).Length,"marker filter: the original half keeps markers 10,11 and as many types as triangles");
Check(SideSides(mkv,new[]{0,1,2,0,1,99,4,6,5},bg,PlateSide.Mirror).SequenceEqual(new[]{2}),"marker filter: invalid triangles are dropped and the numbers still refer to the original triangle list");
Check(SideTriangles.Keep(mkv,mkt,bg,PlateSide.Mirror).SequenceEqual(SideTriangles.Gather(mkt,kidx)),"Keep = Gather(KeepIndices)");
List<int> SideSides(V3[] v,int[] t,SideGeometry g,PlateSide s)=>SideTriangles.KeepIndices(v,t,g,s);

// attached parts: the side of a part is decided by its position like a hit (ERA on the left skirt goes with the left side)
Check(bg.Choose(new V3(1.1f,0.55f,1.5f))==PlateSide.Original&&bg.Choose(new V3(-1.1f,0.55f,1.5f))==PlateSide.Mirror,"attached: a part sitting on a half belongs to that half");
var so=BreakPipeline.SideOrder.ToList();var wo=BreakPipeline.Order.ToList();
Check(so.IndexOf(BreakStep.HideAttached)>=0&&so.IndexOf(BreakStep.HideAttached)<so.IndexOf(BreakStep.RaiseSide)&&wo.IndexOf(BreakStep.HideAttached)>=0&&wo.IndexOf(BreakStep.HideAttached)<wo.IndexOf(BreakStep.RemoveFromModel),"attached: hidden/excluded before the damage model rebuild in both break paths");


// ---- 0.3.1 ----
// 1. independent marker list (seen in the game: vertices 3648, triangles 1804 = 601 tris, markers 6, markerTypes 6)
Check(MarkerFilter.Classify(6,6,3648,5412)==MarkerLayout.Independent,"markers 0.3.1: 6 markers + 6 types on 3648 vertices / 5412 indices (1804 triangles) = Independent");
Check(MarkerFilter.Classify(6,0,3648,5412)==MarkerLayout.Independent&&MarkerFilter.Classify(0,6,3648,5412)==MarkerLayout.Independent,"markers 0.3.1: only one independent array present");
Check(MarkerFilter.Classify(1804,1804,3648,5412)==MarkerLayout.PerTriangle&&MarkerFilter.Classify(3648,3648,3648,5412)==MarkerLayout.PerVertex,"markers 0.3.1: per-triangle and per-vertex still recognised");
Check(MarkerFilter.Classify(1804,6,3648,5412)==MarkerLayout.Unknown,"markers 0.3.1: per-triangle markers with an independent types array stay refused");
// independent markers: the triangles are filtered, the marker arrays are not touched (what the prefix does for Independent)
var imk=new uint[]{1,2,3,4,5,6};var ikeep=SideTriangles.KeepIndices(mkv,mkt,bg,PlateSide.Mirror);
Check(SideTriangles.Gather(mkt,ikeep).Length==6&&imk.Length==6&&imk.SequenceEqual(new uint[]{1,2,3,4,5,6}),"markers 0.3.1: independent markers stay unchanged while the triangles are filtered");
// 4. torn-side check
Check(SegmentBox.Intersects(new V3(2,0.2f,1),new V3(0.5f,0.2f,1),new V3(1.0f,0,0),new V3(1.2f,0.5f,3f)),"segment: a shot across the original half's bounds intersects");
Check(!SegmentBox.Intersects(new V3(2,0.2f,1),new V3(1.5f,0.2f,1),new V3(1.0f,0,0),new V3(1.2f,0.5f,3f)),"segment: a segment that ends before the box does not");
Check(!SegmentBox.Intersects(new V3(2,0.2f,5),new V3(-2,0.2f,5),new V3(1.0f,0,0),new V3(1.2f,0.5f,3f)),"segment: passing beside the box (z=5) does not");
Check(SegmentBox.Intersects(new V3(1.1f,0.2f,1),new V3(1.1f,0.2f,1.0f),new V3(1.0f,0,0),new V3(1.2f,0.5f,3f)),"segment: a degenerate segment inside the box intersects");
Check(SegmentBox.Intersects(new V3(0,0.2f,1),new V3(-2,0.2f,1),bg.Bounds(PlateSide.Mirror).Min,bg.Bounds(PlateSide.Mirror).Max)&&!SegmentBox.Intersects(new V3(0,0.2f,1),new V3(-2,0.2f,1),bg.Bounds(PlateSide.Original).Min,bg.Bounds(PlateSide.Original).Max),"segment: bounds of each half from SideGeometry.Bounds");
var tc0=TornCheck.Evaluate(new List<PlateSide>(),PlateSide.Mirror);
Check(tc0.Hits==0&&tc0.Pass,"torn check: no hit on the plate = PASS");
var tc1=TornCheck.Evaluate(new[]{PlateSide.Original,PlateSide.Original},PlateSide.Mirror);
Check(tc1.Hits==0&&tc1.Pass,"torn check: hits only on the other (intact) side do not count");
var tc2=TornCheck.Evaluate(new[]{PlateSide.Original,PlateSide.Mirror},PlateSide.Mirror);
Check(tc2.Hits==1&&!tc2.Pass,"torn check: a hit on the torn side = FAIL (1)");
// hit side from the hit position, as the runtime does it
Check(TornCheck.Evaluate(new[]{bg.Choose(new V3(-1.1f,0.2f,1f)),bg.Choose(new V3(1.1f,0.2f,1f))},PlateSide.Mirror).Hits==1,"torn check: the hit position decides the side");

// ---- 0.4.0: dents ----
Check(DentMath.Falloff(0,0.12)==1.0&&DentMath.Falloff(0.12,0.12)==0&&DentMath.Falloff(0.2,0.12)==0&&Math.Abs(DentMath.Falloff(0.06,0.12)-0.5625)<1e-9,"dent falloff: 1 in the centre, (1-(d/R)^2)^2 inside, 0 at R and beyond");
Check(DentMath.Falloff(-1,0.12)==1.0&&DentMath.Falloff(0.05,0)==0&&DentMath.Falloff(double.NaN,0.1)==0,"dent falloff: odd input is harmless");
V3[] DGrid(float y,float half,float step){var l=new List<V3>();for(float x=-half;x<=half+1e-4f;x+=step)for(float z=-half;z<=half+1e-4f;z+=step)l.Add(new V3(x,y,z));return l.ToArray();}
var dg=DGrid(0,0.5f,0.02f);var df=new DentField(dg,null,0.15);
int dmoved=df.Apply(new V3(0,0,0),new V3(0,1,0),0.015,0.12,PlateSide.Whole);
int dcentre=Array.FindIndex(dg,p=>Math.Abs(p.X)<1e-5&&Math.Abs(p.Z)<1e-5);
Check(dmoved>50&&dmoved<150,"dent: vertices moved are those within R only ("+dmoved+")");
Check(Math.Abs(df.Disp[dcentre].Y-0.015)<1e-6&&Math.Abs(df.Disp[dcentre].X)<1e-9,"dent: centre vertex moves by exactly the depth along the normal");
bool dOutside=true,dAlong=true;for(int i=0;i<dg.Length;i++){double d=Math.Sqrt((double)dg[i].X*dg[i].X+(double)dg[i].Z*dg[i].Z);if(d>=0.12&&VM.Len(df.Disp[i])!=0)dOutside=false;if(Math.Abs(df.Disp[i].X)>1e-9||Math.Abs(df.Disp[i].Z)>1e-9)dAlong=false;}
Check(dOutside,"dent: no vertex at or beyond R moves");Check(dAlong,"dent: every displacement is along the normal");
// cap per vertex
var dcap=new DentField(DGrid(0,0.3f,0.02f),null,0.15);for(int i=0;i<30;i++)dcap.Apply(new V3(0,0,0),new V3(0,1,0),0.02,0.12,PlateSide.Whole);
Check(Math.Abs(dcap.MaxDisplacement()-0.15)<1e-6,"dent cap: 30 x 20 mm at one spot ends at exactly 150 mm");
var dcap2=new DentField(DGrid(0,0.3f,0.02f),null,0.15);for(int i=0;i<5;i++)dcap2.Apply(new V3(0,0,0),new V3(0,1,0),0.02,0.12,PlateSide.Whole);
Check(Math.Abs(dcap2.MaxDisplacement()-0.10)<1e-6,"dent cap: below the cap the dents add up (5 x 20 mm = 100 mm)");
var dcap3=new DentField(DGrid(0,0.3f,0.02f),null,0.15);dcap3.Apply(new V3(0,0,0),new V3(0,1,0),0.4,0.12,PlateSide.Whole);
Check(Math.Abs(dcap3.MaxDisplacement()-0.15)<1e-6,"dent cap: a single deep dent is capped too");
// both shells move by the same vector: the thickness stays
var shellA=DGrid(0,0.4f,0.02f);var shellB=DGrid(-0.02f,0.4f,0.02f);
var both=new DentField(shellA.Concat(shellB).ToArray(),null,0.15);
both.Apply(new V3(0.05f,-0.01f,0.02f),new V3(0,1,0),0.06,0.2,PlateSide.Whole);both.Apply(new V3(-0.1f,0,0.1f),new V3(0,1,0),0.04,0.15,PlateSide.Whole);
bool thick=true;for(int i=0;i<shellA.Length;i++){var pa=both.Position(i);var pb=both.Position(shellA.Length+i);if(Math.Abs((pa.Y-pb.Y)-0.02)>1e-6||Math.Abs(pa.X-pb.X)>1e-6||Math.Abs(pa.Z-pb.Z)>1e-6)thick=false;}
Check(thick,"dent: both shells move by the same vector (thickness 20 mm stays)");
var tilt=VM.Norm(new V3(0.3f,1,0.1f),new V3(0,1,0));
var shellT=shellA.Select(q=>new V3((float)(q.X-0.02*tilt.X),(float)(q.Y-0.02*tilt.Y),(float)(q.Z-0.02*tilt.Z))).ToArray();var both2=new DentField(shellA.Concat(shellT).ToArray(),null,0.15);both2.Apply(new V3(0,0,0),tilt,0.05,0.25,PlateSide.Whole);
bool same=true;for(int i=0;i<shellA.Length;i++){var da=both2.Disp[i];var db=both2.Disp[shellA.Length+i];if(Math.Abs(da.X-db.X)>1e-6||Math.Abs(da.Y-db.Y)>1e-6||Math.Abs(da.Z-db.Z)>1e-6)same=false;}
Check(same,"dent: the displacement vector of both shells is equal for a tilted normal too (shells offset along that normal)");
// side filter: original half at x=+1.2.., mirror half at x=-1.2..; a dent with a side moves only that side's vertices; Whole + normal reach never reaches the other half
var sv=new List<V3>();var ss=new List<byte>();
for(float z=-0.3f;z<=0.3f;z+=0.05f){sv.Add(new V3(1.2f,0,z));ss.Add((byte)PlateSide.Original);sv.Add(new V3(-1.2f,0,z));ss.Add((byte)PlateSide.Mirror);}
var sf=new DentField(sv.ToArray(),ss.ToArray(),0.15);
int mo=sf.Apply(new V3(1.2f,0,0),new V3(1,0,0),0.03,0.2,PlateSide.Original);
bool onlyOrig=true;for(int i=0;i<sv.Count;i++)if(ss[i]==(byte)PlateSide.Mirror&&VM.Len(sf.Disp[i])!=0)onlyOrig=false;
Check(mo>0&&onlyOrig,"dent side filter: an event on the original half moves no vertex of the mirrored half");
var dsf2=new DentField(sv.ToArray(),ss.ToArray(),0.15);dsf2.Apply(new V3(1.2f,0,0),new V3(1,0,0),0.03,0.2,PlateSide.Mirror);
Check(dsf2.MaxDisplacement()==0,"dent side filter: an event on the mirrored half at the original's place moves nothing");
var dsf3=new DentField(sv.ToArray(),null,0.15);dsf3.Apply(new V3(1.2f,0,0),new V3(1,0,0),0.03,0.2,PlateSide.Whole);
bool farOk=true;for(int i=0;i<sv.Count;i++)if(ss[i]==(byte)PlateSide.Mirror&&VM.Len(dsf3.Disp[i])!=0)farOk=false;
Check(farOk,"dent normal reach: without side information the half 2.4 m away along the normal stays still");
// depth and radius from q
Check(DentMath.BlastRatio(50,100)==0.5&&DentMath.BlastRatio(250,100)==1.0&&DentMath.BlastRatio(-3,100)==0&&DentMath.BlastRatio(10,0)==0&&DentMath.BlastRatio(10,double.PositiveInfinity)==0,"dent q = D/strength, clamped to 0..1, 0 for no strength");
Check(Math.Abs(DentMath.BlastDepthMm(0.5,120)-60)<1e-9&&DentMath.BlastDepthMm(1.7,120)==120&&DentMath.BlastDepthMm(0,120)==0,"dent depth = 120 mm x q");
Check(Math.Abs(DentMath.BlastRadiusM(0.6,0.6)-0.36)<1e-9&&DentMath.BlastRadiusM(0.05,0.6)==0.10&&DentMath.BlastRadiusM(5,0.6)==1.0,"dent radius = clamp(0.6 x r_blast, 0.10, 1.0) m");
Check(Math.Abs(BlastMath.Radius(0.5,57)*0.6-0.171)<1e-9,"dent radius: 57 mm blast (r 0.285 m) -> 0.171 m");
Check(Math.Abs(DentMath.BlastDepthMm(0.5,120)/1000-0.060)<1e-9&&DentMath.NormalReach(0.05)==0.25&&DentMath.NormalReach(0.8)==0.8,"dent: test key q 0.5 = 60 mm; normal reach");
// mesh queries (ray entry and closest point on a quad of two triangles at y=0)
var qv0=new[]{new V3(-1,0,-1),new V3(1,0,-1),new V3(1,0,1),new V3(-1,0,1)};var qt0=new[]{0,2,1,0,3,2};
bool rh=MeshQuery.RayFirst(qv0,qt0,new V3(0.2f,1,0.3f),new V3(0,-1,0),5,null,out double rd,out V3 rn,out int rtri);
Check(rh&&Math.Abs(rd-1)<1e-9&&Math.Abs(Math.Abs(rn.Y)-1)<1e-6,"mesh ray: hits the quad at distance 1 with a normal along Y");
Check(!MeshQuery.RayFirst(qv0,qt0,new V3(3,1,0),new V3(0,-1,0),5,null,out _,out _,out _),"mesh ray: a ray beside the quad misses");
Check(!MeshQuery.RayFirst(qv0,qt0,new V3(0.2f,1,0.3f),new V3(0,-1,0),0.5,null,out _,out _,out _),"mesh ray: limited by the maximum distance");
Check(!MeshQuery.RayFirst(qv0,qt0,new V3(0.2f,1,0.3f),new V3(0,-1,0),5,i=>false,out _,out _,out _),"mesh ray: the triangle filter is honoured");
bool ch=MeshQuery.Closest(qv0,qt0,new V3(0.5f,2,0.5f),null,out V3 cpnt,out _);
Check(ch&&Math.Abs(cpnt.X-0.5)<1e-6&&Math.Abs(cpnt.Y)<1e-6&&Math.Abs(cpnt.Z-0.5)<1e-6,"mesh closest: the point above the quad projects straight down");
MeshQuery.Closest(qv0,qt0,new V3(5,0,0),null,out V3 cpe,out _);
Check(Math.Abs(cpe.X-1)<1e-6&&Math.Abs(cpe.Z)<1e-6,"mesh closest: a point beside the quad lands on its edge");
Check(DentMath.Orient(new V3(0,1,0),new V3(0,-1,0)).Y==-1&&DentMath.Orient(new V3(0,1,0),new V3(0,1,0)).Y==1,"dent normal is oriented away from the attacker");

// ---- 0.4.0: debris ----

{
    var body=new DebrisBody(new V3(0,10,0),new V3(3,5,0));var ground=new FlatGround{Y=0};
    int steps=0;while(body.State==DebrisState.Flying&&steps++<2000)body.Step(1.0/60.0,ground);
    double analytic=(5+Math.Sqrt(25+2*9.81*10))/9.81;
    Check(body.State==DebrisState.Landed,"debris: lands on flat ground");
    Check(Math.Abs(body.LandedAt-analytic)<0.01,$"debris: time of flight {body.LandedAt:0.0000} s matches the analytic {analytic:0.0000} s");
    Check(Math.Abs(body.Pos.X-3*analytic)<0.05&&Math.Abs(body.Pos.Y)<1e-4,"debris: lands where vx x t says, on the ground");
    var before=body.Pos;body.Step(1.0/60.0,ground);Check(body.Pos.X==before.X&&body.Pos.Y==before.Y&&body.State==DebrisState.Landed,"debris: lies still after landing");
    var fast=new DebrisBody(new V3(0,2,0),new V3(0,0,0));int n2=0;while(fast.State==DebrisState.Flying&&n2++<2000)fast.Step(1.0/30.0,ground);
    Check(Math.Abs(fast.LandedAt-Math.Sqrt(2*2/9.81))<0.01,"debris: drop from 2 m with a coarser step still matches sqrt(2h/g)");
    var dearly=new DebrisBody(new V3(0,0.1f,0),new V3(0,-1,0));var slab=new FlatGround{Y=0,Slab=true};int n3=0;while(dearly.State==DebrisState.Flying&&n3++<2000)dearly.Step(1.0/60.0,slab);
    Check(dearly.State==DebrisState.Landed&&dearly.LandedAt>=0.15-1.0/60.0,"debris: a ground hit in the first 0.15 s is ignored");
    var lost=new DebrisBody(new V3(0,0,0),new V3(1,0,0));int n4=0;while(lost.State==DebrisState.Flying&&n4++<5000)lost.Step(1.0/60.0,null);
    Check(lost.State==DebrisState.Lost&&lost.Pos.Y<-50&&lost.Pos.Y>-60,"debris: removed below the start height minus 50 m (no ground)");
}
Check(Ballistics.Speed(3,25,8,0)==3&&Ballistics.Speed(3,25,8,1)==11&&Ballistics.Speed(3,25,8,5)==25&&Ballistics.Speed(3,25,8,-2)==3&&Ballistics.Speed(3,25,8,double.NaN)==3,"debris speed = clamp(3 + 8 x D/strength, 3, 25)");
{
    var dir=Ballistics.Direction(new V3(0,0,0),new V3(1,0,0));
    Check(Math.Abs(VM.Len(dir)-1)<1e-6&&Math.Abs(dir.X-0.9578)<1e-3&&Math.Abs(dir.Y-0.2873)<1e-3,"debris direction: away from the blast plus an upward share of 0.3");
    var dirUp=Ballistics.Direction(new V3(1,1,1),new V3(1,1,1));
    Check(dirUp.Y==1&&dirUp.X==0,"debris direction: blast at the centroid gives straight up");
    var s1=Ballistics.Spin(42);var s2=Ballistics.Spin(42);var s3=Ballistics.Spin(43);
    Check(s1.DegPerS==s2.DegPerS&&s1.Axis.X==s2.Axis.X&&s1.DegPerS!=s3.DegPerS&&s1.DegPerS>=0&&s1.DegPerS<=360&&Math.Abs(VM.Len(s1.Axis)-1)<1e-5,"debris spin: seeded, repeatable, up to 360 deg/s, unit axis");
}
{
    var book=new DebrisBook<string>(16,120);var removed=new List<string>();
    for(int i=0;i<20;i++)removed.AddRange(book.Add("d"+i,i));
    Check(book.Count==16&&removed.Count==4&&removed[0]=="d0"&&removed[3]=="d3","debris cap: 20 added to a book of 16 removes the 4 oldest, in order");
    Check(!book.Items.Contains("d3")&&book.Items.Contains("d4"),"debris cap: the survivors are the newest 16");
    var gone=book.Expire(130);
    Check(gone.Count==7&&book.Count==9&&gone[0]=="d4"&&gone[6]=="d10","debris age-out: at t=130 s everything born up to t=10 s is gone ("+gone.Count+")");
    Check(book.Expire(130).Count==0,"debris age-out: nothing twice");
    var gone2=book.Expire(130.9);Check(gone2.Count==0&&book.Count==9,"debris age-out: just below the lifetime nothing goes");
    Check(book.Expire(131).Count==1&&book.Count==8,"debris age-out: at exactly the lifetime the object goes");
    var all=book.Clear();Check(all.Count==8&&book.Count==0,"debris: Clear returns and empties");
    var b1=new DebrisBook<string>(0,10);b1.Add("a",0);var rm=b1.Add("b",1);Check(b1.Count==1&&rm.Count==1,"debris cap: a maximum below 1 still keeps one object");
}

// ---- 0.4.1: cells ----
{
    // T-72A skirt as measured in the 0.4.0 log: original half x -0.41..0.664, y -0.495..0.12, z -4.1..2.533; mirror x -> -x + 2.824
    var mir=new Mat4(new float[]{-1,0,0,2.824f, 0,1,0,0, 0,0,1,0, 0,0,0,1});
    var g=new SideGeometry(mir,new V3(-0.41f,-0.495f,-4.1f),new V3(0.664f,0.12f,2.533f));
    // a tessellated shell: a grid of quads (two triangles each) over both halves, in structure space
    (V3[],int[]) Grid(float step,float yy,bool flip,float jitterV=0f)
    {
        var vs=new List<V3>();var ts=new List<int>();
        void Quad(float xa,float xb,float za,float zb)
        {
            int b0=vs.Count;vs.Add(new V3(xa,yy,za));vs.Add(new V3(xb,yy,za));vs.Add(new V3(xb,yy,zb));vs.Add(new V3(xa,yy,zb));
            if(!flip){ts.AddRange(new[]{b0,b0+1,b0+2,b0,b0+2,b0+3});}else{ts.AddRange(new[]{b0+2,b0+1,b0,b0+3,b0+2,b0});}
        }
        for(float x=-0.41f;x<0.664f-step/2;x+=step)for(float z=-4.1f;z<2.533f-step/2;z+=step){Quad(x,x+step,z,z+step);Quad(2.824f-x-step,2.824f-x,z,z+step);}
        return (vs.ToArray(),ts.ToArray());
    }
    var (hv,ht)=Grid(0.05f,0.0f,false);
    var plan=CellPlan.Build(hv,ht,g,0.5f,0.08,12345u);
    var fo=plan.Frames[(int)PlateSide.Original]!;var fm=plan.Frames[(int)PlateSide.Mirror]!;
    Check(plan.Frames[0]==null&&plan.Frames[1]!=null&&plan.Frames[2]!=null,"cells: a mirrored plate with a split has a frame per half and none for Whole");
    Check(fo.AxisU==2&&fo.AxisV==0,"cells: the two largest extents of the skirt half are z (6.63 m) and x (1.07 m)");
    Check(fo.Nu==13&&fo.Nv==2&&fo.SizeU>0.49f&&fo.SizeU<0.53f&&fo.SizeV>0.5f&&fo.SizeV<0.56f,"cells: 0.5 m cells divide the half evenly (13 x 2, about 0.51 x 0.54 m; got "+fo.Nu+"x"+fo.Nv+" "+fo.SizeU+" x "+fo.SizeV+")");
    Check(fm.Nu==fo.Nu&&fm.Nv==fo.Nv,"cells: the mirror half gets the same grid");
    // deterministic
    var a1=plan.Assign(hv,ht);var plan2=CellPlan.Build(hv,ht,g,0.5f,0.08,12345u);var a2=plan2.Assign(hv,ht);
    Check(a1.SequenceEqual(a2),"cells: assignment is deterministic (same seed, same mesh)");
    var plan3=CellPlan.Build(hv,ht,g,0.5f,0.08,999u);var a3=plan3.Assign(hv,ht);
    int differs=0;for(int i=0;i<a1.Length;i++)if(a1[i]!=a3[i])differs++;
    Check(differs>0,"cells: another seed gives another ragged edge ("+differs+" triangles differ)");
    var planFlat=CellPlan.Build(hv,ht,g,0.5f,0.0,12345u);var af=planFlat.Assign(hv,ht);
    int rag=0,farc=0;for(int i=0;i<a1.Length;i++)if(a1[i]!=af[i]){rag++;
        var fr=plan.Frames[(int)CellPlan.SideOf(a1[i])]!;int di1=CellPlan.IndexOf(a1[i]),d0=CellPlan.IndexOf(af[i]);
        if(Math.Abs(di1%fr.Nu-d0%fr.Nu)>1||Math.Abs(di1/fr.Nu-d0/fr.Nu)>1)farc++;}
    Check(rag>20&&farc==0,"cells: the jitter makes the edge ragged ("+rag+" of "+a1.Length+" triangles moved) but never by more than one cell");
    Check(a1.All(c=>c>=0)&&a1.Select(CellPlan.SideOf).Distinct().Count()==2,"cells: every triangle has a cell, on exactly the two halves");
    // roughly 0.5 m cells, a ragged edge keeps about that area
    var counts=a1.GroupBy(c=>c).Select(x=>x.Count()).ToList();
    Check(counts.Count==2*13*2&&counts.Min()>0,"cells: 52 non-empty cells over both halves ("+counts.Count+")");
    // same structure-space triangle -> same cell in the render meshes and the armour (other vertex order, other winding, other position in the arrays, other tessellation point set)
    var tri=new V3[]{new V3(0.1f,0.0f,-1.02f),new V3(0.35f,0.0f,-0.88f),new V3(0.2f,0.0f,-0.6f)};
    var meshA=new List<V3>{new V3(9,9,9)};meshA.AddRange(tri);var triA=new[]{1,2,3};                    // 'render' mesh: padded, in order
    var meshB=new List<V3>(tri.Reverse());meshB.Add(new V3(-3,0,5));var triB=new[]{1,0,2};                // 'armour' mesh: reversed order, other winding
    Check(plan.CellOfTriangle(meshA.ToArray(),triA,0)==plan.CellOfTriangle(meshB.ToArray(),triB,0),"cells: the same structure-space triangle gets the same cell in the render mesh and the armour (vertex order does not matter)");
    var mtri=tri.Select(q=>mir.Point(q)).ToArray();
    Check(CellPlan.SideOf(plan.CellOfTriangle(mtri,new[]{0,1,2},0))==PlateSide.Mirror&&plan.CellOfTriangle(mtri,new[]{0,1,2},0)!=plan.CellOfTriangle(tri,new[]{0,1,2},0),"cells: the mirrored triangle sits in a mirror-half cell");
    Check(plan.CellOfTriangle(tri,new[]{0,1,7},0)==-1,"cells: a triangle with an invalid index has no cell");
    Check(CellPlan.IndexOf(plan.CellOfPoint(new V3(0.2f,0,-500f),PlateSide.Original))<fo.Nu*fo.Nv&&CellPlan.IndexOf(plan.CellOfPoint(new V3(90f,0,500f),PlateSide.Original))<fo.Nu*fo.Nv,"cells: a point far outside lands on an edge cell");

    // an unmirrored plate: one frame (Whole)
    var wholePlan=CellPlan.Build(hv.Take(0).ToArray(),ht.Take(0).ToArray(),null,0.5f,0.08,1u);
    Check(wholePlan.Sides.Count()==0,"cells: no triangle, no frame");
    var (wv,wt)=Grid(0.1f,0.0f,false);var wplan=CellPlan.Build(wv,wt,null,0.5f,0.08,7u);
    Check(wplan.Sides.SequenceEqual(new[]{PlateSide.Whole})&&wplan.Frames[0]!=null&&wplan.SideOfPoint(new V3(0,0,0))==PlateSide.Whole,"cells: an unsplit plate has a single Whole frame");
    // the grid size is capped
    var big=new CellFrame(PlateSide.Whole,new V3(0,0,0),new V3(100,100,0.1f),0.1f);
    Check(big.Count<=CellFrame.MaxCells,"cells: the cell count is capped ("+big.Count+")");

    // ---- cell damage and break ----
    var cellsInfo=new Dictionary<int,CellInfo>();
    for(int i=0;i<a1.Length;i++){int c=a1[i];if(!cellsInfo.TryGetValue(c,out var ci)){ci=new CellInfo{Min=new V3(float.MaxValue,float.MaxValue,float.MaxValue),Max=new V3(float.MinValue,float.MinValue,float.MinValue)};cellsInfo[c]=ci;}
        for(int k=0;k<3;k++){var q=hv[ht[i*3+k]];ci.Min=new V3(Math.Min(ci.Min.X,q.X),Math.Min(ci.Min.Y,q.Y),Math.Min(ci.Min.Z,q.Z));ci.Max=new V3(Math.Max(ci.Max.X,q.X),Math.Max(ci.Max.Y,q.Y),Math.Max(ci.Max.Z,q.Z));}ci.Tris++;}
    var pc=new PlateCells(plan,cellsInfo,16.2);
    Check(pc.Total==52&&pc.BrokenCount==0&&pc.CountIn(PlateSide.Original)==26&&pc.CountIn(PlateSide.Mirror)==26,"cell state: 52 cells, none broken");
    // 112 mm HE 0.3 m beside the original half, at z=-3.5
    var blast=new V3(-0.7f,0,-3.5f);
    var o1=pc.Blast(blast,112,190,0.5,20,true);
    Check(o1.Reached>0&&o1.NewBroken.Count>0&&o1.NewBroken.Count<26,"cell blast: 112 mm HE breaks some cells of the near half, not all ("+o1.NewBroken.Count+" of 26)");
    Check(o1.NewBroken.All(c=>CellPlan.SideOf(c)==PlateSide.Original),"cell blast: the far (mirror) half is out of reach");
    Check(pc.BrokenCount==o1.NewBroken.Count&&o1.NewBroken.All(c=>pc.IsBroken(c)&&pc.Damage(c)>=16.2),"cell blast: broken cells are marked and had damage >= strength");
    // per cell distance: the cell under the blast takes more than a cell 2 m away
    var near=o1.Dmg.Where(kv=>BoxMath.Distance(blast,cellsInfo[kv.Key].Min,cellsInfo[kv.Key].Max)<0.4).Select(kv=>kv.Value).Max();
    var farD=o1.Dmg.Where(kv=>BoxMath.Distance(blast,cellsInfo[kv.Key].Min,cellsInfo[kv.Key].Max)>1.5).Select(kv=>kv.Value).DefaultIfEmpty(0).Max();
    Check(near>farD&&farD>0,"cell blast: the damage falls off per cell with the distance to the cell's triangle bounds ("+near.ToString("0")+" near, "+farD.ToString("0.0")+" far)");
    double expect=BlastMath.Damage(190,112,BoxMath.Distance(blast,cellsInfo[o1.Dmg.Keys.First()].Min,cellsInfo[o1.Dmg.Keys.First()].Max),0.5,20);
    Check(Math.Abs(o1.Dmg[o1.Dmg.Keys.First()]-expect)<1e-9,"cell blast: D_cell = BlastBase x (cal/100)^3 x falloff(d_cell)");
    // damage accumulates per cell over blasts; a second equal blast breaks nothing that already broke and does not touch broken cells
    var before=pc.BrokenCount;var o2=pc.Blast(blast,112,190,0.5,20,true);
    Check(o2.NewBroken.All(c=>!o1.NewBroken.Contains(c))&&pc.BrokenCount==before+o2.NewBroken.Count,"cell blast: a broken cell takes no further damage and breaks no second time");
    // accumulation below the strength: weak blast (20 mm) twice
    var pcw=new PlateCells(plan,cellsInfo,500);
    var w1=pcw.Blast(blast,57,190,0.5,20,true);Check(w1.NewBroken.Count==0&&w1.Reached>0,"cell damage: a small blast below the strength breaks nothing but is counted ("+w1.Reached+" cells)");
    int c0=w1.Dmg.OrderByDescending(kv=>kv.Value).First().Key;double d1c=pcw.Damage(c0);
    pcw.Blast(blast,57,190,0.5,20,true);Check(Math.Abs(pcw.Damage(c0)-2*d1c)<1e-9,"cell damage: damage adds up per cell over blasts");
    int n=0;while(pcw.BrokenCount==0&&n++<200)pcw.Blast(blast,57,190,0.5,20,true);
    Check(pcw.BrokenCount>0&&n>1,"cell damage: repeated small blasts finally break the nearest cell ("+n+" blasts)");
    Check(new PlateCells(plan,cellsInfo,16.2).Blast(blast,112,190,0.5,20,false).NewBroken.Count==0,"cell blast: BreakEnabled=false breaks nothing");
    Check(new PlateCells(plan,cellsInfo,16.2).Blast(blast,15,190,0.5,20,true).Reached==0,"cell blast: below MinCalibreMm nothing happens");
    // all cells of a side
    var pca=new PlateCells(plan,cellsInfo,16.2);var rest=pca.BreakAll(PlateSide.Original);
    Check(rest.Count==26&&pca.AllBroken(PlateSide.Original)&&!pca.AllBroken(PlateSide.Mirror)&&pca.BrokenIn(PlateSide.Original)==26&&pca.Unbroken(PlateSide.Original).Count==0&&pca.BreakAll(PlateSide.Original).Count==0,"cell state: BreakAll takes every unbroken cell of one side once");

    // ---- dent q only from unbroken cells ----
    var pcd=new PlateCells(plan,cellsInfo,100);
    var od=pcd.Blast(new V3(-0.7f,0,-3.5f),112,190,0.5,20,true);
    Check(od.NewBroken.Count>0&&od.DentQ.TryGetValue(PlateSide.Original,out var qd)&&qd<1&&qd>0,"dent q: cells in reach that did not break give q in 0..1 ("+(od.DentQ.TryGetValue(PlateSide.Original,out var q0)?q0.ToString("0.00"):"none")+")");
    double maxBroken=od.BrokenRatio[PlateSide.Original];
    double maxUnbroken=od.Dmg.Where(kv=>!od.NewBroken.Contains(kv.Key)).Select(kv=>kv.Value/100.0).Max();
    Check(Math.Abs(od.DentQ[PlateSide.Original]-Math.Min(1,maxUnbroken))<1e-9&&maxBroken>=1.0,"dent q: = max D_cell/strength over the unbroken cells only (the broken cells' ratio "+maxBroken.ToString("0.00")+" is not used)");
    var pce=new PlateCells(plan,cellsInfo,1e9);var oe=pce.Blast(blast,112,190,0.5,20,true);
    Check(oe.NewBroken.Count==0&&oe.BrokenRatio.Count==0&&oe.DentQ[PlateSide.Original]>0&&oe.DentQ[PlateSide.Original]<1e-6,"dent q: with nothing breaking, q is the largest D/strength (tiny for a huge strength)");
    var pcf=new PlateCells(plan,cellsInfo,1e9);pcf.BreakAll(PlateSide.Original);
    Check(pcf.Blast(blast,112,190,0.5,20,true).DentQ.ContainsKey(PlateSide.Original)==false,"dent q: a side whose cells are all broken gets no dent");
    // alive vertices and dents
    var qv=new[]{new V3(0,0,0),new V3(1,0,0),new V3(1,0,1),new V3(0,0,1),new V3(5,0,5)};var qt=new[]{0,1,2,0,2,3};
    var alive=CellMask.AliveVertices(5,qt,new[]{10,20},c=>c==10);
    Check(alive[2]&&alive[3]&&alive[0]&&!alive[1]&&!alive[4],"cell mask: a vertex lives while one of its triangles is in an unbroken cell");
    var dfa=new DentField(qv,null,0.15);dfa.Alive=new[]{true,false,true,true,false};
    int dm=dfa.Apply(new V3(0.5f,0,0.5f),new V3(0,1,0),0.03,2.0,PlateSide.Whole);
    Check(dm==3&&VM.Len(dfa.Disp[1])==0&&VM.Len(dfa.Disp[0])>0,"dent: vertices of broken cells (not alive) do not move");
    Check(CellMask.KeepUnbroken(new[]{10,20,-1,10},c=>c==10).SequenceEqual(new[]{1}),"cell mask: the unbroken triangles are those of unbroken cells (cell -1 is dropped)");

    // ---- armour filter drops the triangles of broken cells ----
    var armour=ArmourCells.Keep(hv,ht,plan,pc.Broken,null);
    var allCells=plan.Assign(hv,ht);
    Check(armour.Count==allCells.Count(c=>!pc.IsBroken(c))&&armour.All(i=>!pc.IsBroken(allCells[i])),"armour filter: keeps exactly the triangles of unbroken cells");
    Check(armour.Count<allCells.Length&&armour.Count>allCells.Length/2,"armour filter: it drops some triangles ("+armour.Count+" of "+allCells.Length+" stay)");
    var cand=Enumerable.Range(0,allCells.Length).Where(i=>i%2==0).ToList();
    var armour2=ArmourCells.Keep(hv,ht,plan,pc.Broken,cand);
    Check(armour2.All(i=>i%2==0&&!pc.IsBroken(allCells[i]))&&armour2.Count>0,"armour filter: applied after the side rule it only removes from that candidate list (intersection)");
    var gathered=SideTriangles.Gather(ht,armour);
    Check(gathered.Length==armour.Count*3&&ArmourCells.Keep(hv,gathered,plan,pc.Broken,null).Count==armour.Count,"armour filter: the filtered index list holds no broken-cell triangle any more");
    Check(ArmourCells.Keep(hv,ht,plan,new HashSet<int>(),null).Count==allCells.Length,"armour filter: nothing broken, nothing dropped");
    // render and armour use the same rule: the kept render triangles and the kept armour triangles are the same set
    var renderKeep=CellMask.KeepUnbroken(allCells,pc.IsBroken);
    Check(renderKeep.SequenceEqual(armour),"render and armour: both drop exactly the same triangles");
    // a triangle that sits at a ragged edge is in the same cell for both
    Check(plan.CellOfPoint(new V3(0.12f,0,-1.0f))==plan.CellOfPoint(new V3(0.12f,0,-1.0f)),"cells: CellOfPoint is stable");
    // box cull (path b: the triangles of a part inside a merged mesh)
    var mv=new[]{new V3(0,0,0),new V3(0.1f,0,0),new V3(0,0.1f,0),new V3(5,5,5),new V3(5.1f,5,5),new V3(5,5.1f,5)};var mtt=new[]{0,1,2,3,4,5};
    var inside=BoxCull.Inside(mv,mtt,p=>new V3(p.X+1,p.Y,p.Z),new V3(0.9f,-0.1f,-0.1f),new V3(1.3f,0.3f,0.1f),0.005f);
    Check(inside.SequenceEqual(new[]{0}),"box cull: only the triangle whose centroid is inside the part box goes");
    Check(BoxCull.Inside(mv,mtt,p=>p,new V3(-9,-9,-9),new V3(9,9,9),0).Count==2&&BoxCull.Inside(mv,new[]{0,1,99},p=>p,new V3(-9,-9,-9),new V3(9,9,9),0).Count==0,"box cull: invalid triangles are skipped");
    // new debris defaults: clamp(3 + 4 x D/strength, 3, 12)
    Check(Ballistics.Speed(3,12,4,0)==3&&Ballistics.Speed(3,12,4,1)==7&&Ballistics.Speed(3,12,4,2.25)==12&&Ballistics.Speed(3,12,4,9)==12&&Ballistics.Speed(3,12,4,-1)==3,"debris speed 0.4.1 = clamp(3 + 4 x D/strength, 3, 12)");
    // noise: bounded and continuous
    double nmax=0,step=0;for(int i=0;i<2000;i++){double u=i*0.013,v=i*0.007;var (du,dv)=CellNoise.Offset(5u,u,v,0.08);nmax=Math.Max(nmax,Math.Max(Math.Abs(du),Math.Abs(dv)));var (du2,dv2)=CellNoise.Offset(5u,u+0.001,v,0.08);step=Math.Max(step,Math.Abs(du2-du));}
    Check(nmax<=0.08+1e-12&&nmax>0.02&&step<0.005,"cell noise: offsets stay within the jitter, reach most of it, and change smoothly ("+nmax.ToString("0.000")+", step "+step.ToString("0.0000")+")");
    // BreakPipeline: the cell order
    Check(BreakPipeline.CellOrder.SequenceEqual(new[]{BreakStep.HideCellDecals,BreakStep.HideCellMesh,BreakStep.HideAttached,BreakStep.PlayExplosion,BreakStep.RaiseCells,BreakStep.Log}),"break pipeline: cells = decals, mesh, attached parts, explosion, rebuild, log");
}

// ---- 0.5.0: local adaptive subdivision, smart normals, rich dent profiles, tear curl, debris warp, TriAccel, InPlaceArmour, Coalescer, AttachedFilter ----
{
    (V3[],int[]) MakeGrid(float step,float yy)
    {
        var vs=new List<V3>();var ts=new List<int>();
        for(float x=-0.4f;x<0.6f-step/2;x+=step)for(float z=-1.5f;z<0.0f-step/2;z+=step)
        {
            int b0=vs.Count;vs.Add(new V3(x,yy,z));vs.Add(new V3(x+step,yy,z));vs.Add(new V3(x+step,yy,z+step));vs.Add(new V3(x,yy,z+step));
            ts.AddRange(new[]{b0,b0+2,b0+1,b0,b0+3,b0+2});
        }
        return (vs.ToArray(),ts.ToArray());
    }
    // 1. Coarse 2-triangle 1m x 1m plate gets subdivided locally around impact so small kinetic dent hits many vertices (fixes verts=0!)
    var cv0=new[]{new V3(0,0,0),new V3(1,0,0),new V3(1,0,1),new V3(0,0,1)};
    var cn=new[]{new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),new V3(0,1,0)};
    var ct0=new[]{new[]{0,2,1,0,3,2}};
    var ccells=new[]{new[]{10,20}};
    var csides=new[]{new[]{(byte)PlateSide.Original,(byte)PlateSide.Original}};
    var csm=new SubdivMesh(cv0,cn,null,null,null,null,ct0,null,ccells,csides,0.15);
    int added=LocalSubdiv.Refine(csm,new V3(0.5f,0,0.5f),0.20,new V3(0,1,0),0.25,0.065,4,16000,PlateSide.Whole,null);
    Check(added>15&&csm.Basis.Count>19&&csm.FlatTris.Length/3==csm.FlatTriCell!.Length&&csm.FlatTris.Length/3==csm.FlatTriSide!.Length,"subdiv: coarse 2-tri plate subdivides locally and preserves TriCell/TriSide alignment (added="+added+")");
    var richMoved=new List<int>();
    var kev=new DentEvent(new V3(0.5f,0,0.5f),new V3(0,-1,0),0.03,0.20,PlateSide.Whole,DentStyle.Kinetic,new V3(0,-1,0),0.01,0.28,0,123u);
    int kn=DentField.ApplyRich(kev,csm,richMoved);
    Check(kn>8&&richMoved.Count==kn,"subdiv+dent: coarse plate receives kinetic crater on >8 vertices instead of 0 (moved="+kn+")");

    // 2. Crack-free split-vertex seam across two quads with distinct vertex indices & distinct UV islands
    var sv0=new[]{
        new V3(0,0,0),new V3(0.5f,0,0),new V3(0.5f,0,1),new V3(0,0,1),       // Quad A (0..3)
        new V3(0.5f,0,0),new V3(1,0,0),new V3(1,0,1),new V3(0.5f,0,1)        // Quad B (4..7)
    };
    var sn0=Enumerable.Repeat(new V3(0,1,0),8).ToArray();
    var suv0=new[]{
        new V2(0,0),new V2(1,0),new V2(1,1),new V2(0,1),
        new V2(2,0),new V2(3,0),new V2(3,1),new V2(2,1)
    };
    var st0=new[]{new[]{0,2,1,0,3,2, 4,6,5,4,7,6}};
    var ssm=new SubdivMesh(sv0,sn0,null,suv0,null,null,st0,null,null,null,0.15);
    int sadd=LocalSubdiv.Refine(ssm,new V3(0.5f,0,0.5f),0.25,new V3(0,1,0),0.25,0.12,3,16000,PlateSide.Whole,null);
    Check(sadd>0,"subdiv seam: split-vertex quads refine around shared seam");
    var seamA=ssm.Basis.Select((p,idx)=>(p,idx)).Where(x=>Math.Abs(x.p.X-0.5f)<1e-4f&&ssm.UV[x.idx].X<=1.01f).Select(x=>SpatialPosKey.Quantize(x.p)).OrderBy(k=>k.Z).ToList();
    var seamB=ssm.Basis.Select((p,idx)=>(p,idx)).Where(x=>Math.Abs(x.p.X-0.5f)<1e-4f&&ssm.UV[x.idx].X>=1.99f).Select(x=>SpatialPosKey.Quantize(x.p)).OrderBy(k=>k.Z).ToList();
    Check(seamA.Count>2&&seamA.SequenceEqual(seamB),"subdiv seam: both sides of split UV seam match 1:1 with zero T-junctions or UV bleed");

    // 3. Tiny rivet triangles & maxVertices cap
    var rv=new[]{new V3(0,0,0),new V3(0.02f,0,0),new V3(0,0,0.02f)};
    var rsm=new SubdivMesh(rv,new[]{new V3(0,1,0),new V3(0,1,0),new V3(0,1,0)},null,null,null,null,new[]{new[]{0,1,2}},null,null,null,0.1);
    Check(LocalSubdiv.Refine(rsm,new V3(0,0,0),0.2,new V3(0,1,0),0.25,0.065,4,1000,PlateSide.Whole,null)==0,"subdiv: tiny rivet triangle below targetEdgeM is skipped");
    var capSm=new SubdivMesh(cv0,cn,null,null,null,null,ct0,null,null,null,0.15);
    LocalSubdiv.Refine(capSm,new V3(0.5f,0,0.5f),0.6,new V3(0,1,0),0.25,0.05,4,20,PlateSide.Whole,null);
    Check(capSm.Basis.Count<100,"subdiv: maxVertices cap bounds subdivision");

    // 4. SmartNormals: smooth across bent split-vertex seam (<50 deg), sharp on 90 deg corner & 3mm thin front/back shells
    var bv=new[]{
        // Front face left quad (tilted slightly) & right quad (bent by ~14 deg), separate vertex indices at x=0!
        new V3(-1,0,0),new V3(0,0.12f,0),new V3(0,0.12f,1),new V3(-1,0,1),
        new V3(0,0.12f,0),new V3(1,0,0),new V3(1,0,1),new V3(0,0.12f,1),
        // Back face 3mm below (indices 8..11)
        new V3(-1,-0.003f,0),new V3(0,0.117f,0),new V3(0,0.117f,1),new V3(-1,-0.003f,1),
        // 90 deg side wall at x=-1 going down (indices 12..15)
        new V3(-1,0,0),new V3(-1,0,1),new V3(-1,-1,1),new V3(-1,-1,0)
    };
    var bn=Enumerable.Repeat(new V3(0,1,0),16).ToArray();
    var btan=Enumerable.Repeat(new V4(1,0,0,1),16).ToArray();
    var bt=new[]{new[]{
        0,2,1, 0,3,2,
        4,7,5, 5,7,6,
        8,9,10, 8,10,11,
        12,14,13, 12,15,14
    }};
    var nsm=new SubdivMesh(bv,bn,btan,null,null,null,bt,null,null,null,0.1);
    SmartNormals.Compute(nsm,null,50.0,null);
    // Seam vertices 1 and 4 sit at (0,0.12,0) with ~14 deg bend: normals must match and point straight +Y
    Check(Math.Abs(nsm.Normals[1].X-nsm.Normals[4].X)<1e-4&&Math.Abs(nsm.Normals[1].Y-1.0)<1e-4,"smart normals: bent split-vertex seam smooths smoothly across UV split");
    // 3mm back face vertex 9 must still point -Y (not blended with front face!)
    Check(nsm.Normals[9].Y<-0.9,"smart normals: 3mm back face keeps opposite normal without bleeding from front face");
    // 90 deg corner: vertex 0 (top) keeps +Y-ish normal, vertex 12 (side wall) keeps -X normal
    Check(nsm.Normals[0].Y>0.9&&nsm.Normals[12].X<-0.95,"smart normals: 90 deg corner stays crisp");
    // Tangents orthogonal & preserve W
    bool tanOk=true;for(int i=0;i<nsm.Normals.Count;i++){var t3=new V3(nsm.Tangents[i].X,nsm.Tangents[i].Y,nsm.Tangents[i].Z);if(Math.Abs(VM.Dot(t3,nsm.Normals[i]))>1e-4||nsm.Tangents[i].W!=1f)tanOk=false;}
    Check(tanOk,"smart normals: tangents re-orthogonalized against new normals and keep W");
    // Incremental update matches full recompute on dirty region
    var nsm2=new SubdivMesh(bv,bn,btan,null,null,null,bt,null,null,null,0.1);
    SmartNormals.Compute(nsm2,new[]{1},50.0,null);
    Check(Math.Abs(nsm2.Normals[1].Y-nsm.Normals[1].Y)<1e-5&&Math.Abs(nsm2.Normals[4].Y-nsm.Normals[4].Y)<1e-5,"smart normals: incremental dirty update matches full pass on seam group");

    // 5. Kinetic crater profile, oblique elongation, back-face attenuation, blast buckling, tear curl, debris warp
    Check(DentMath.CraterProfile(0,0.28)==1.0&&DentMath.CraterProfile(0.72,0.28)<0&&DentMath.CraterProfile(1.0,0.28)==0,"dent math: kinetic crater has deep inward core (1.0), outward raised lip (<0), 0 at rim");
    Check(DentMath.KineticDepthMm(30,24,20)>DentMath.KineticDepthMm(30,6,20)&&DentMath.KineticDepthMm(30,6,80)<DentMath.KineticDepthMm(30,6,10),"dent math: kinetic depth scales up with energy and down with thickness");
    double bfThin=DentMath.BackFaceAttenuation(0.012,0.010,out bool thinLip);
    double bfThick=DentMath.BackFaceAttenuation(0.080,0.080,out bool thickLip);
    Check(bfThin==1.0&&thinLip&&bfThick<0.6&&!thickLip,"dent math: thin plate bends uniformly with lip, thick back face attenuates without lip");

    // Oblique kinetic hit test on dense flat grid
    var (gv,gt)=MakeGrid(0.04f,0);
    var gsm=new SubdivMesh(gv,Enumerable.Repeat(new V3(0,1,0),gv.Length).ToArray(),null,null,null,null,new[]{gt},null,null,null,0.2);
    var obliqueDir=VM.Norm(new V3(0.707f,-0.707f,0),new V3(0,-1,0));
    var okEv=new DentEvent(new V3(0.1f,0,-0.8f),new V3(0,-1,0),0.04,0.18,PlateSide.Whole,DentStyle.Kinetic,obliqueDir,0.01,0.3,0,77u);
    DentField.ApplyRich(okEv,gsm);
    int coreIdx=-1;double bestD=double.MaxValue;
    for(int i=0;i<gsm.Basis.Count;i++){var q=gsm.Basis[i];double d=Math.Abs(q.X-0.1)+Math.Abs(q.Z+0.8);if(d<bestD){bestD=d;coreIdx=i;}}
    bool hasLip=gsm.Disp.Any(d=>d.Y>0.001f);
    bool hasDeep=coreIdx>=0&&gsm.Disp[coreIdx].Y<-0.02f;
    bool hasDownstreamElongation=gsm.Basis.Where((q,i)=>Math.Abs(q.Z+0.8)<0.05&&q.X-0.1>0.19&&q.X-0.1<0.28&&Math.Abs(gsm.Disp[i].Y)>1e-5).Any();
    Check(hasDeep&&hasLip&&hasDownstreamElongation,"dent rich kinetic: deep inward core, raised outward lip, and oblique downstream furrow beyond R");

    // Blast buckling & radial pull
    var bsm=new SubdivMesh(gv,Enumerable.Repeat(new V3(0,1,0),gv.Length).ToArray(),null,null,null,null,new[]{gt},null,null,null,0.2);
    var bev=new DentEvent(new V3(0.1f,0,-0.8f),new V3(0,-1,0),0.08,0.35,PlateSide.Whole,DentStyle.Blast,new V3(0,-1,0),0.004,0,0.45,555u);
    DentField.ApplyRich(bev,bsm);
    bool hasRadial=bsm.Disp.Any(d=>Math.Abs(d.X)>1e-4f||Math.Abs(d.Z)>1e-4f);
    Check(bsm.MaxDisplacement()>0.03&&hasRadial,"dent rich blast: deep buckled displacement with in-plane radial tension pull");

    // TearCurl + Boundary refinement (including 1.0 m long edge whose midpoints sit > 0.22 m from corners)
    var tv=new[]{new V3(0,0,0),new V3(0.5f,0,0),new V3(0.5f,0,1.0f),new V3(0,0,1.0f), new V3(0.5f,0,0),new V3(1.0f,0,0),new V3(1.0f,0,1.0f),new V3(0.5f,0,1.0f)};
    var tn=Enumerable.Repeat(new V3(0,1,0),8).ToArray();
    var ttris=new[]{new[]{0,2,1,0,3,2, 4,6,5,4,7,6}};
    var tcells=new[]{new[]{1,1, 2,2}}; // cell 1 broken, cell 2 survives
    var tsm=new SubdivMesh(tv,tn,null,null,null,null,ttris,null,tcells,null,0.2);
    var brk=new HashSet<int>{1};
    int bAdded=LocalSubdiv.RefineBoundary(tsm,brk,c=>brk.Contains(c),0.22,0.08,3,5000);
    tsm.Alive=new List<bool>(CellMask.AliveVertices(tsm.FlatBasis.Length,tsm.FlatTris,tsm.FlatTriCell!,c=>brk.Contains(c)));
    int curled=TearCurl.Apply(tsm,brk,c=>brk.Contains(c),new V3(0.25f,0.1f,0.5f),0.09,0.22,0.005,0.2,99u);
    Check(bAdded>0&&curled>0,"tear curl: refines and curls surviving border next to broken cell (added="+bAdded+", curled="+curled+")");
    bool midCurled=false;for(int i=0;i<tsm.Basis.Count;i++)if(Math.Abs(tsm.Basis[i].X-0.5f)<1e-4&&tsm.Basis[i].Z>0.3f&&tsm.Basis[i].Z<0.7f&&VM.Len(tsm.Disp[i])>0.02){midCurled=true;break;}
    Check(midCurled,"tear curl: midpoints along 1m border edge curl smoothly via segment distance");
    bool farStill=true;for(int i=0;i<tsm.Basis.Count;i++)if(tsm.Basis[i].X>0.95f&&VM.Len(tsm.Disp[i])>1e-6)farStill=false;
    Check(farStill,"tear curl: far edge beyond TearCurlWidthM remains uncurled");

    // Thick plate back-face attenuation + side isolation in LocalSubdiv + ComputeSimple
    var thV=new[]{new V3(0,0,0),new V3(1,0,0),new V3(1,0,1),new V3(0,0,1), new V3(0,-0.08f,0),new V3(1,-0.08f,0),new V3(1,-0.08f,1),new V3(0,-0.08f,1)};
    var thN=new[]{new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),new V3(0,1,0), new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0)};
    var thT=new[]{new[]{0,2,1,0,3,2, 4,5,6,4,6,7}};
    var thSm=new SubdivMesh(thV,thN,null,null,null,null,thT,new byte[]{1,1,1,1,2,2,2,2},null,new[]{new byte[]{1,1,2,2}},0.2);
    int sideAdded=LocalSubdiv.Refine(thSm,new V3(0.5f,0,0.5f),0.25,new V3(0,-1,0),0.25,0.1,2,1000,PlateSide.Original,null);
    bool mirrorUntouched=true;for(int ti=0;ti<thSm.SubTriSide![0].Count;ti++)if(thSm.SubTriSide[0][ti]==(byte)PlateSide.Mirror){int a=thSm.SubTris[0][ti*3];if(a>=8)mirrorUntouched=false;}
    Check(sideAdded>0&&mirrorUntouched,"subdiv side isolation: Original-only refinement never splits Mirror triangles");
    var thSm2=new SubdivMesh(thV,thN,null,null,null,null,thT,null,null,null,0.2);
    LocalSubdiv.Refine(thSm2,new V3(0.5f,0,0.5f),0.25,new V3(0,-1,0),0.25,0.08,3,5000,PlateSide.Whole,null);
    DentField.ApplyRich(new DentEvent(new V3(0.5f,0,0.5f),new V3(0,-1,0),0.04,0.2,PlateSide.Whole,DentStyle.Kinetic,new V3(0,-1,0),0.08,0.3,0,5u),thSm2);
    double frontMax=0,backMax=0;for(int i=0;i<thSm2.Basis.Count;i++){if(thSm2.Basis[i].Y>-0.01f)frontMax=Math.Max(frontMax,-thSm2.Disp[i].Y);else backMax=Math.Max(backMax,-thSm2.Disp[i].Y);}
    Check(frontMax>0.02&&backMax>0&&backMax<frontMax*0.7,"dent rich thick plate: back face bulges gently at <70% of front crater depth");

    // DebrisWarp + ComputeSimple
    var dv0=new[]{new V3(0,0,0),new V3(0.5f,0,0),new V3(0.5f,0,0.5f),new V3(0,0,0.5f)};
    int warped=DebrisWarp.Apply(dv0,new V3(0.25f,0.2f,0.25f),0.07,42u);
    var snSimple=SmartNormals.ComputeSimple(dv0,new[]{0,2,1,0,3,2},50.0);
    Check(warped==4&&dv0.Any(p=>Math.Abs(p.Y)>0.01f)&&snSimple.Length==4&&snSimple.All(n=>Math.Abs(VM.Len(n)-1.0)<1e-4),"debris warp + ComputeSimple: bends vertices and outputs unit normals");

    // 6. TriAccel matches MeshQuery
    var accel=new TriAccel();
    bool ar=accel.RayFirst(gv,gt,1,new V3(0.1f,2,-0.8f),new V3(0,-1,0),5,null,out double ad,out V3 an,out int atri);
    bool mr=MeshQuery.RayFirst(gv,gt,new V3(0.1f,2,-0.8f),new V3(0,-1,0),5,null,out double md,out V3 mn,out int mtri);
    Check(ar==mr&&Math.Abs(ad-md)<1e-6&&atri==mtri,"TriAccel.RayFirst: matches MeshQuery exactly");
    bool ac=accel.Closest(gv,gt,1,new V3(0.2f,1.5f,-0.5f),null,out V3 ap,out _);
    bool mc=MeshQuery.Closest(gv,gt,new V3(0.2f,1.5f,-0.5f),null,out V3 mp2,out _);
    Check(ac==mc&&VM.Len(VM.Sub(ap,mp2))<1e-6,"TriAccel.Closest: matches MeshQuery exactly");

    // 7. InPlaceArmour, RebuildCoalescer, AttachedFilter, PartKeyRule
    var armTris=new[]{0,1,2, 3,4,5};
    Check(InPlaceArmour.TryDegenerate(armTris,3,0,out var bk)&&InPlaceArmour.IsDegenerate(armTris[3],armTris[4],armTris[5]),"InPlaceArmour: degenerates triangle 1 -> (3,3,3)");
    Check(!InPlaceArmour.TryDegenerate(armTris,3,0,out _),"InPlaceArmour: idempotent on already degenerated triangle");
    Check(InPlaceArmour.Restore(armTris,new[]{bk},0)==1&&armTris[4]==4&&armTris[5]==5,"InPlaceArmour: restores original indices cleanly");

    var coal=new RebuildCoalescer();
    coal.Request(100,1.00,0.20);coal.Request(100,1.05,0.20);coal.Request(100,1.15,0.20);
    Check(coal.TakeReady(1.19,null).Count==0&&coal.TakeReady(1.21,new HashSet<long>{100}).Count==0,"coalescer: keeps earliest deadline and respects busyRoots");
    Check(coal.TakeReady(1.21,null).SequenceEqual(new[]{100L})&&coal.Count==0,"coalescer: releases batched root once window expires");

    Check(AttachedFilter.IsCoreStructuralPart("TurretRing")&&AttachedFilter.IsCoreStructuralPart("WheelMount")&&AttachedFilter.IsCoreStructuralPart("TrackAssembly")&&AttachedFilter.IsCoreStructuralPart("PlateStructure")&&!AttachedFilter.IsCoreStructuralPart("VehicleObjectModel"),"AttachedFilter: excludes core chassis/turret/wheel and independent child PlateStructures while keeping attached model parts");
    Check(PartKeyRule.Make(691,0,10,"LOD0")!=PartKeyRule.Make(692,0,10,"LOD0"),"PartKeyRule: distinct attached ERA vuids under the same parent never collide");
}

// ---- 0.6.0: Photo Mode session stability, Ricochet/Embedded/ExitBlowout profiles, calibrated kinetic scaling, graded RefineGraded ----
{
    // 1. SessionTracker Photo Mode suite
    var sess=new SessionTracker();
    Check(sess.Update(true,false,false,false,100,out bool s1,out bool p1)==null&&s1&&!p1,"session: Play activates session, photomode=false");
    Check(sess.Update(false,false,false,true,100,out bool s2,out bool p2)==null&&s2&&p2,"session: entering Photo Mode keeps session alive without reset");
    Check(sess.Update(false,false,false,false,100,out bool s3,out bool p3)==null&&s3&&p3,"session: async UI transition gap without ControlUI keeps session alive");
    Check(sess.Update(true,false,false,false,100,out bool s4,out bool p4)==null&&s4&&!p4,"session: returning from Photo Mode to Play clears photomode without reset");
    Check(sess.Update(false,true,false,false,100,out bool s5,out bool p5)=="edit"&&!s5,"session: entering Designer triggers 'edit' reset");
    sess=new SessionTracker();
    sess.Update(true,false,false,false,100,out _,out _);
    Check(sess.Update(false,false,true,false,100,out bool s6,out _)=="menu"&&!s6,"session: returning to MainMenu triggers 'menu' reset");
    sess=new SessionTracker();
    sess.Update(true,false,false,false,100,out _,out _);
    Check(sess.Update(true,false,false,false,200,out bool s7,out _)=="new battle"&&s7,"session: active scene handle change triggers 'new battle' reset");
    sess=new SessionTracker();
    Check(sess.Update(false,true,false,true,100,out bool s8,out bool p8)==null&&!s8&&!p8,"session: Photo Mode inside Designer never activates a combat session");

    // 2. Calibrated kinetic radius & depth scaling
    double rBig=DentMath.KineticRadiusM(0.15,120,12,DentStyle.Ricochet);
    double rSmall=DentMath.KineticRadiusM(0.15,25,1.5,DentStyle.Kinetic);
    Check(rBig>rSmall&&rBig<=0.40&&rSmall>=0.06,"dent math: calibre/energy/style scales kinetic radius cleanly within [0.06, 0.40]");
    double dEmb=DentMath.KineticDepthMm(30,8,50,DentStyle.Embedded,1.45);
    double dKin=DentMath.KineticDepthMm(30,8,50,DentStyle.Kinetic,1.0);
    double dRic=DentMath.KineticDepthMm(30,8,50,DentStyle.Ricochet,1.45);
    double dExit=DentMath.KineticDepthMm(30,8,50,DentStyle.ExitBlowout,1.45);
    Check(dEmb>dExit&&dExit>dRic&&dEmb>dKin,"dent math: Embedded > ExitBlowout > Ricochet and HullTurretDentScale boosts thick plate visibility");

    // 3. LocalSubdiv.RefineGraded: finer inside core (<0.88R) than outer band
    var cv2=new[]{new V3(-1,0,-1),new V3(1,0,-1),new V3(1,0,1),new V3(-1,0,1)};
    var cn2=Enumerable.Repeat(new V3(0,1,0),4).ToArray();
    var ct2=new[]{new[]{0,2,1,0,3,2}};
    var gsm2=new SubdivMesh(cv2,cn2,null,null,null,null,ct2,null,null,null,0.2);
    int gadd=LocalSubdiv.RefineGraded(gsm2,new V3(0,0,0),0.35,new V3(0,1,0),0.25,0.14,0.032,6,20000,PlateSide.Whole,null);
    double minCoreEdge=double.MaxValue;int coreTris=0;
    for(int ti=0;ti<gsm2.FlatTris.Length/3;ti++)
    {
        int ia=gsm2.FlatTris[ti*3],ib=gsm2.FlatTris[ti*3+1],ic=gsm2.FlatTris[ti*3+2];
        V3 va=gsm2.Basis[ia],vb=gsm2.Basis[ib],vc=gsm2.Basis[ic];
        var cen=new V3((va.X+vb.X+vc.X)/3f,(va.Y+vb.Y+vc.Y)/3f,(va.Z+vb.Z+vc.Z)/3f);
        if(VM.Len(cen)<0.22){coreTris++;minCoreEdge=Math.Min(minCoreEdge,VM.Len(VM.Sub(vb,va)));}
    }
    Check(gadd>60&&coreTris>12&&minCoreEdge<=0.045,"RefineGraded: refines crater core finely (<=4.5cm edges) on a 2m coarse plate (added="+gadd+")");

    // 4. Ricochet gouge + stretched capsule subdivision on split-seam coarse quads (crack-free)
    var rqv=new[]{
        new V3(-1,0,-1),new V3(0,0,-1),new V3(0,0,1),new V3(-1,0,1),
        new V3(0,0,-1),new V3(1,0,-1),new V3(1,0,1),new V3(0,0,1)
    };
    var rqn=Enumerable.Repeat(new V3(0,1,0),8).ToArray();
    var rquv=new[]{
        new V2(0,0),new V2(1,0),new V2(1,1),new V2(0,1),
        new V2(2,0),new V2(3,0),new V2(3,1),new V2(2,1)
    };
    var rqt=new[]{new[]{0,2,1,0,3,2, 4,7,5,5,7,6}};
    var rqsm=new SubdivMesh(rqv,rqn,null,rquv,null,null,rqt,null,null,null,0.2);
    var grazeDir=VM.Norm(new V3(0.92f,-0.39f,0),new V3(1,-0.3f,0));
    int radd=LocalSubdiv.RefineGraded(rqsm,new V3(0,0,0),0.18,new V3(0,-1,0),0.25,0.065,0.032,6,20000,PlateSide.Whole,null,new V3(1,0,0),0.18*1.65);
    var rEv=new DentEvent(new V3(0,0,0),new V3(0,-1,0),0.045,0.18,PlateSide.Whole,DentStyle.Ricochet,grazeDir,0.08,0.28,0,321u);
    int rmoved=DentField.ApplyRich(rEv,rqsm);
    bool rScoop=false,rExitLip=false,rForwardPush=false,rShoulder=false;
    for(int i=0;i<rqsm.Basis.Count;i++)
    {
        var rpos=rqsm.Basis[i];var rdisp=rqsm.Disp[i];
        if(rpos.X>-0.10&&rpos.X<0.12&&Math.Abs(rpos.Z)<0.05&&rdisp.Y<-0.015f)rScoop=true;
        if(rpos.X>0.18&&rpos.X<0.36&&Math.Abs(rpos.Z)<0.07&&rdisp.Y>0.005f)rExitLip=true;
        if(rpos.X>0.18&&rpos.X<0.36&&rdisp.X>0.0005f)rForwardPush=true;
        if(rpos.X>-0.08&&rpos.X<0.15&&Math.Abs(rpos.Z)>0.08&&Math.Abs(rpos.Z)<0.17&&rdisp.Y>0.001f)rShoulder=true;
    }
    var rSeamL=rqsm.Basis.Select((q,idx)=>(q,idx)).Where(x=>Math.Abs(x.q.X)<1e-4f&&rqsm.UV[x.idx].X<=1.01f).Select(x=>SpatialPosKey.Quantize(x.q)).OrderBy(k=>k.Z).ToList();
    var rSeamR=rqsm.Basis.Select((q,idx)=>(q,idx)).Where(x=>Math.Abs(x.q.X)<1e-4f&&rqsm.UV[x.idx].X>=1.99f).Select(x=>SpatialPosKey.Quantize(x.q)).OrderBy(k=>k.Z).ToList();
    Check(radd>40&&rmoved>20&&rScoop&&rExitLip&&rForwardPush&&rShoulder&&rSeamL.SequenceEqual(rSeamR),"dent Ricochet: scooped groove, plowed exit bow-wave lip, forward push, sheared side shoulders, crack-free seam (added="+radd+", moved="+rmoved+")");
    Check(DentMath.RicochetProfile(0.15,0,0.28)>0.8&&DentMath.RicochetProfile(0.825,0,0.28)<-0.3,"dent math RicochetProfile: inward groove (+u) and outward plowed bow-wave (-u) have expected signs");

    // 5. Embedded crater (deeper core + higher rolled lip + radial push than Kinetic)
    var emV=new List<V3>();var emT=new List<int>();
    float stp=0.04f;
    for(float x=-0.5f;x<0.5f-stp/2;x+=stp)for(float z=-0.5f;z<0.5f-stp/2;z+=stp)
    {
        int b0=emV.Count;emV.Add(new V3(x,0,z));emV.Add(new V3(x+stp,0,z));emV.Add(new V3(x+stp,0,z+stp));emV.Add(new V3(x,0,z+stp));
        emT.Add(b0);emT.Add(b0+2);emT.Add(b0+1);emT.Add(b0);emT.Add(b0+3);emT.Add(b0+2);
    }
    var emN=Enumerable.Repeat(new V3(0,1,0),emV.Count).ToArray();
    var emSm=new SubdivMesh(emV.ToArray(),emN,null,null,null,null,new[]{emT.ToArray()},null,null,null,0.2);
    var emEv=new DentEvent(new V3(0,0,0),new V3(0,-1,0),0.05,0.20,PlateSide.Whole,DentStyle.Embedded,new V3(0,-1,0),0.08,0.28,0,654u);
    int emMoved=DentField.ApplyRich(emEv,emSm);
    bool emDeep=emSm.Disp.Any(d=>d.Y<-0.035f);
    bool emLip=emSm.Disp.Any(d=>d.Y>0.008f&&(Math.Abs(d.X)>0.0005f||Math.Abs(d.Z)>0.0005f));
    Check(emMoved>20&&emDeep&&emLip&&Math.Abs(DentMath.EmbeddedProfile(0.70,0.28))>Math.Abs(DentMath.CraterProfile(0.725,0.28)),"dent Embedded: deeper bowl, bolder outward rolled-steel lip, and radial mushrooming");

    // 6. ExitBlowout profile: outward volcano/petal displacement in +n direction + radial splay + BackFaceAttenuationAbs
    var exV=new List<V3>();var exT=new List<int>();
    for(int i=0;i<emV.Count;i++){var q=emV[i];exV.Add(new V3(q.X,-0.08f,q.Z));} // outer exit face at y=-0.08
    for(int i=0;i<emT.Count;i++)exT.Add(emT[i]);
    int backStart=exV.Count;
    for(int i=0;i<emV.Count;i++){var q=emV[i];exV.Add(new V3(q.X,0.0f,q.Z));}    // interior/entry face 80mm behind at y=0
    for(int i=0;i<emT.Count;i++)exT.Add(emT[i]+backStart);
    var exN=Enumerable.Repeat(new V3(0,-1,0),exV.Count).ToArray();
    var exSm=new SubdivMesh(exV.ToArray(),exN,null,null,null,null,new[]{exT.ToArray()},null,null,null,0.2);
    var exEv=new DentEvent(new V3(0,-0.08f,0),new V3(0,-1,0),0.05,0.18,PlateSide.Whole,DentStyle.ExitBlowout,new V3(0,-1,0),0.08,0.28,0,987u);
    int exMoved=DentField.ApplyRich(exEv,exSm);
    double exitOut=0,entryOut=0;
    for(int i=0;i<backStart;i++)exitOut=Math.Max(exitOut,-exSm.Disp[i].Y);
    for(int i=backStart;i<exSm.Basis.Count;i++)entryOut=Math.Max(entryOut,-exSm.Disp[i].Y);
    bool exitRadial=exSm.Disp.Take(backStart).Any(d=>Math.Abs(d.X)>0.001f||Math.Abs(d.Z)>0.001f);
    Check(exMoved>20&&exitOut>0.03&&exitRadial&&entryOut<exitOut*0.65,"dent ExitBlowout: outward petaled blowout on exit face (-Y), radial petal splay, attenuated back face");
}

// 0.7.0 BlastSnap + HoleMath + HolePunch tests
{
    // 1. BlastSnap.TrySnap (exact Shot 2 coords from user log + rejection bounds)
    var snPos=new V3(8.50f,2.40f,142.18f);
    var snBlast=new V3(8.44f,2.41f,138.36f);
    var snDir=VM.Norm(VM.Sub(snPos,snBlast),new V3(0,0,1));
    var snMarks=new List<SimHitMark>{new(1000,snPos,snDir,137,293L,384)};
    bool snOk=BlastSnap.TrySnap(snMarks,1001,snBlast,136,out var snMatched,out double snShift);
    Check(snOk&&snMatched.Vuid==384&&Math.Abs(snShift-3.8205)<0.05,"BlastSnap: snaps 3.82m upstream HE effect onto recent Shot 2 vuid=384 hit");

    bool snPerpReject=BlastSnap.TrySnap(snMarks,1001,new V3(9.20f,2.41f,138.36f),136,out _,out _);
    bool snFrameOk=BlastSnap.TrySnap(snMarks,1003,snBlast,136,out _,out _);
    bool snFrameReject=BlastSnap.TrySnap(snMarks,1004,snBlast,136,out _,out _);
    bool snCalReject=BlastSnap.TrySnap(snMarks,1001,snBlast,75,out _,out _);
    bool snNearReject=BlastSnap.TrySnap(snMarks,1001,new V3(8.50f,2.40f,142.00f),136,out _,out _);
    Check(!snPerpReject&&snFrameOk&&!snFrameReject&&!snCalReject&&!snNearReject,"BlastSnap: rejects perp>0.60m, frameDiff>3, calibre mismatch, and near-hit <=0.25m while allowing frameDiff==3");

    // 2. HoleMath.HoleRadiusM & RaggedRadius
    double hrZero=HoleMath.HoleRadiusM(0.99,0.68);
    double hrSample=HoleMath.HoleRadiusM(4.78,0.68);
    double rMin=double.MaxValue,rMax=double.MinValue;
    for(int ai=0;ai<64;ai++)
    {
        double ang=ai*(Math.PI*2.0/64.0);
        double rr=HoleMath.RaggedRadius(hrSample,ang,777u);
        if(rr<rMin)rMin=rr;if(rr>rMax)rMax=rr;
    }
    Check(hrZero==0.0&&Math.Abs(hrSample-0.2647)<0.01&&rMin>=hrSample*0.65-1e-6&&rMax<=hrSample*1.38+1e-6&&rMax>rMin*1.15,
        $"HoleMath: zero below strength, ~0.265m at dmgRatio=4.78/blastR=0.68 ({hrSample:F3}m), ragged bounds [{rMin/hrSample:F2}R, {rMax/hrSample:F2}R]");

    // 3. HolePunch end-to-end on a 12-triangle 1.4m x 1.0m x 5mm double-sided box plate
    var bxV=new[]
    {
        new V3(-0.7f,+0.0025f,-0.5f),new V3(+0.7f,+0.0025f,-0.5f),new V3(+0.7f,+0.0025f,+0.5f),new V3(-0.7f,+0.0025f,+0.5f),
        new V3(-0.7f,-0.0025f,-0.5f),new V3(+0.7f,-0.0025f,-0.5f),new V3(+0.7f,-0.0025f,+0.5f),new V3(-0.7f,-0.0025f,+0.5f)
    };
    var bxN=new[]
    {
        new V3(0,+1,0),new V3(0,+1,0),new V3(0,+1,0),new V3(0,+1,0),
        new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0)
    };
    var bxT=new[]
    {
        new[]
        {
            0,2,1, 0,3,2, // +Y front (y=+0.0025)
            4,5,6, 4,6,7, // -Y back (y=-0.0025)
            0,1,5, 0,5,4, // -Z edge
            1,2,6, 1,6,5, // +X edge
            2,3,7, 2,7,6, // +Z edge
            3,0,4, 3,4,7  // -X edge (12 tris total)
        }
    };
    var bxSm=new SubdivMesh(bxV,bxN,null,null,null,null,bxT,null,null,null,0.2);
    var bxBroken=new HashSet<int>();
    var hole1Pos=new V3(-0.15f,+0.0025f,0f);
    double hole1R=0.18;
    int holeId1=HoleMath.HoleIdBase+1;
    LocalSubdiv.RefineGraded(bxSm,hole1Pos,hole1R*1.5,new V3(0,1,0),hole1R*0.85,0.12,0.032,4,20000,PlateSide.Whole,null);
    int punched1=HolePunch.Punch(bxSm,hole1Pos,new V3(0,1,0),hole1R,PlateSide.Whole,holeId1,bxBroken,101u,out int bxRem1,out int bxTot1);
    bxBroken.Add(holeId1);
    bool punchFront=false,punchBack=false;
    for(int ti=0;ti<bxSm.SubTris[0].Count/3;ti++)
    {
        if(bxSm.SubTriCell![0][ti]!=holeId1)continue;
        float cy=(bxSm.Basis[bxSm.SubTris[0][ti*3]].Y+bxSm.Basis[bxSm.SubTris[0][ti*3+1]].Y+bxSm.Basis[bxSm.SubTris[0][ti*3+2]].Y)/3f;
        if(cy>0.002f)punchFront=true;if(cy<-0.002f)punchBack=true;
    }
    var bxMovedList=new List<int>();
    int bxCurl=TearCurl.Apply(bxSm,new HashSet<int>{holeId1},cid=>bxBroken.Contains(cid),hole1Pos,0.035,0.12,0.005,0.28,101u,bxMovedList);
    SmartNormals.Compute(bxSm,null,35.0,cid=>bxBroken.Contains(cid));
    bool unitNormals=true;
    foreach(var bxNrm in bxSm.Normals){double nl=VM.Len(bxNrm);if(double.IsNaN(nl)||Math.Abs(nl-1.0)>1e-3){unitNormals=false;break;}}
    int hole1CountBefore=bxSm.SubTriCell![0].Count(c=>c==holeId1);

    // Second hole 0.45 m away preserves hole 1 and punches distinct holeId2
    var hole2Pos=new V3(+0.30f,+0.0025f,0f);
    int holeId2=HoleMath.HoleIdBase+2;
    LocalSubdiv.RefineGraded(bxSm,hole2Pos,hole1R*1.5,new V3(0,1,0),hole1R*0.85,0.12,0.032,4,20000,PlateSide.Whole,null);
    int punched2=HolePunch.Punch(bxSm,hole2Pos,new V3(0,1,0),hole1R,PlateSide.Whole,holeId2,bxBroken,202u,out int bxRem2,out int bxTot2);
    bxBroken.Add(holeId2);
    int hole1CountAfter=bxSm.SubTriCell[0].Count(c=>c==holeId1);
    int hole2CountAfter=bxSm.SubTriCell[0].Count(c=>c==holeId2);
    double remFrac1=(double)bxRem1/bxTot1,remFrac2=(double)bxRem2/bxTot2;
    Check(punched1>8&&punchFront&&punchBack&&bxRem1>0&&bxTot1==punched1+bxRem1&&bxCurl>0&&unitNormals&&punched2>8&&hole1CountAfter>=hole1CountBefore&&hole2CountAfter==punched2&&remFrac2<remFrac1&&bxTot2==bxRem2+hole1CountAfter+hole2CountAfter,
        $"HolePunch: 12-tri 5mm box punches both faces (p1={punched1}, p2={punched2}, remFrac {remFrac1:F2}->{remFrac2:F2}, curl={bxCurl}, h1After={hole1CountAfter}>={hole1CountBefore})");
}

// 0.7.1 Blast direction fix on exit-face snap + SurfaceSnap for floating impact flames
{
    // 1. 1.0m x 1.0m x 20mm box plate (front z=0 facing shooter at -Z, exit/back face z=+0.020)
    var p20V=new[]
    {
        new V3(-0.5f,-0.5f,0f),new V3(+0.5f,-0.5f,0f),new V3(+0.5f,+0.5f,0f),new V3(-0.5f,+0.5f,0f),
        new V3(-0.5f,-0.5f,0.02f),new V3(+0.5f,-0.5f,0.02f),new V3(+0.5f,+0.5f,0.02f),new V3(-0.5f,+0.5f,0.02f)
    };
    var p20N=new[]
    {
        new V3(0,0,-1),new V3(0,0,-1),new V3(0,0,-1),new V3(0,0,-1),
        new V3(0,0,+1),new V3(0,0,+1),new V3(0,0,+1),new V3(0,0,+1)
    };
    var p20T=new[]
    {
        new[]
        {
            0,1,2, 0,2,3, // -Z front face
            4,6,5, 4,7,6, // +Z exit/back face
            0,4,5, 0,5,1, // -Y
            1,5,6, 1,6,2, // +X
            2,6,7, 2,7,3, // +Y
            3,7,4, 3,4,0  // -X
        }
    };
    var p20Sm=new SubdivMesh(p20V,p20N,null,null,null,null,p20T,null,null,null,0.2);
    var p20Acc=new TriAccel();
    var snapExitHit=new V3(0f,0f,0.020f);
    var shotDirZ=new V3(0f,0f,+1f);
    var rayOrigZ=VM.Sub(snapExitHit,VM.Mul(shotDirZ,0.20));
    bool rayOk=p20Acc.RayFirst(p20Sm.FlatBasis,p20Sm.FlatTris,p20Sm.TopologyVersion,rayOrigZ,shotDirZ,0.65,null,out double rayDist,out V3 rayNorm,out _);
    var rayCenter=VM.Add(rayOrigZ,VM.Mul(shotDirZ,rayDist));
    var orientedNorm=DentMath.Orient(rayNorm,shotDirZ);
    int subAdded=LocalSubdiv.RefineGraded(p20Sm,rayCenter,0.32,orientedNorm,DentMath.NormalReach(0.32),0.065,0.032,5,20000,PlateSide.Whole,null);
    p20Acc.Invalidate();
    var blEv1=new DentEvent(rayCenter,orientedNorm,0.08,0.25,PlateSide.Whole,DentStyle.Blast,shotDirZ,0.020,0.28,0.45,71u);
    int blMoved1=DentField.ApplyRich(blEv1,p20Sm);
    double frontCoreZ=0,backCoreZ=0,minAnyZ=double.MaxValue;
    int coreFrontN=0,coreBackN=0;
    for(int i=0;i<p20Sm.Basis.Count;i++)
    {
        var bp=p20Sm.Basis[i];var dp=p20Sm.Disp[i];
        minAnyZ=Math.Min(minAnyZ,dp.Z);
        if(bp.X*bp.X+bp.Y*bp.Y<0.12f*0.12f)
        {
            if(Math.Abs(bp.Z)<0.002f){coreFrontN++;frontCoreZ+=dp.Z;}
            else if(Math.Abs(bp.Z-0.02f)<0.002f){coreBackN++;backCoreZ+=dp.Z;}
        }
    }
    double avgFrontZ=coreFrontN>0?frontCoreZ/coreFrontN:0;
    double avgBackZ=coreBackN>0?backCoreZ/coreBackN:0;
    Check(rayOk&&Math.Abs(rayCenter.Z)<1e-4&&orientedNorm.Z>0.99&&subAdded>20&&blMoved1>20&&avgFrontZ>0.035&&avgBackZ>0.025&&minAnyZ>-0.035,
        $"0.7.1 BlastDir: exit-hit ray hits front z={rayCenter.Z:F3}, normZ={orientedNorm.Z:F2}, frontCore={avgFrontZ:F3}m, backCore={avgBackZ:F3}m, minZ={minAnyZ:F3}m");

    // 2. SurfaceSnap.DeformedPoint (floating impact flame snap)
    var qMark=new V3(0f,0f,-0.002f);
    bool snOk1=SurfaceSnap.DeformedPoint(p20Sm,p20Acc,qMark,0.12,null,out var snPt1,out var snDp1);
    Check(snOk1&&snDp1.Z>0.05&&Math.Abs((snPt1.Z-snDp1.Z)-(-0.002))<1e-4,
        $"SurfaceSnap: snaps pre-dent flame mark onto deformed mesh (dispZ={snDp1.Z:F4}m, snappedZ={snPt1.Z:F4}m)");

    var blEv2=new DentEvent(rayCenter,orientedNorm,0.05,0.25,PlateSide.Whole,DentStyle.Blast,shotDirZ,0.020,0.28,0.45,72u);
    DentField.ApplyRich(blEv2,p20Sm);
    bool snOk2=SurfaceSnap.DeformedPoint(p20Sm,p20Acc,qMark,0.12,null,out var snPt2,out var snDp2);
    bool snFar=SurfaceSnap.DeformedPoint(p20Sm,p20Acc,new V3(0f,0f,-0.50f),0.12,null,out _,out _);
    var flatSm=new SubdivMesh(p20V,p20N,null,null,null,null,p20T,null,null,null,0.2);
    var flatAcc=new TriAccel();
    bool snFlat=SurfaceSnap.DeformedPoint(flatSm,flatAcc,qMark,0.12,null,out _,out _);
    Check(snOk2&&snPt2.Z>snPt1.Z+0.01&&Math.Abs((snPt2.Z-snDp2.Z)-(-0.002))<1e-4&&!snFar&&!snFlat,
        $"SurfaceSnap: cumulative re-evaluation stays exact ({snPt1.Z:F4}->{snPt2.Z:F4}m), far={snFar}, undented={snFlat}");
}

// 0.8.0 Per-cell local thickness + RimCapBuilder solid torn cross-section walls
{
    // 1. Per-cell local thickness: 5mm fender vs 80mm glacis
    int cFend=CellPlan.Encode(PlateSide.Whole,0),cGlacis=CellPlan.Encode(PlateSide.Whole,1);
    var pcPlan=new CellPlan(new[]{new CellFrame(PlateSide.Whole,new V3(-0.2f,-0.08f,-0.2f),new V3(0.2f,0.005f,0.2f),0.5f),null,null},null,1u,0.0);
    var pcInfo=new Dictionary<int,CellInfo>
    {
        [cFend]=new CellInfo{Min=new V3(-0.2f,0f,-0.2f),Max=new V3(0.2f,0.005f,0.2f),Tris=2,ThicknessMm=5,Strength=100},
        [cGlacis]=new CellInfo{Min=new V3(-0.2f,-0.08f,-0.2f),Max=new V3(0.2f,0f,0.2f),Tris=2,ThicknessMm=80,Strength=1600}
    };
    var pc80=new PlateCells(pcPlan,pcInfo,423.0);
    bool strOk=pc80.MinStrength==100&&pc80.MaxStrength==1600&&pc80.StrengthOf(cFend)==100&&pc80.StrengthOf(cGlacis)==1600;
    var pcB1=pc80.Blast(new V3(0,0,0),136,190,0.5,20,true);
    var pcB2=pc80.Blast(new V3(0,0,0),136,190,0.5,20,true);
    var pcB3=pc80.Blast(new V3(0,0,0),136,190,0.5,20,true);
    var pcB4=pc80.Blast(new V3(0,0,0),136,190,0.5,20,true);
    bool haveB1q=pcB1.DentQ.TryGetValue(PlateSide.Whole,out double pcB1q);
    Check(strOk&&pcB1.NewBroken.Count==1&&pcB1.NewBroken[0]==cFend&&haveB1q&&pcB1q>0&&pcB2.NewBroken.Count==0&&pcB3.NewBroken.Count==0&&pcB4.NewBroken.Count==1&&pcB4.NewBroken[0]==cGlacis,
        $"0.8.0 PerCellThickness: 152mm HE tears 5mm cell on shot 1 (qGlacis={pcB1q:F2}) and needs 4 direct hits for 80mm glacis");

    // 2. RimCapBuilder with ThickVec (80mm hull plate)
    var r80V=new[]
    {
        new V3(-0.5f,0f,-0.5f),new V3(0.5f,0f,-0.5f),new V3(0.5f,0f,0.5f),new V3(-0.5f,0f,0.5f),
        new V3(-0.5f,-0.08f,-0.5f),new V3(0.5f,-0.08f,-0.5f),new V3(0.5f,-0.08f,0.5f),new V3(-0.5f,-0.08f,0.5f)
    };
    var r80N=new[]
    {
        new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),
        new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0)
    };
    var r80Tv=new[]
    {
        new V3(0,-0.08f,0),new V3(0,-0.08f,0),new V3(0,-0.08f,0),new V3(0,-0.08f,0),
        default,default,default,default
    };
    var r80T=new[]
    {
        new[]
        {
            0,2,1, 0,3,2,
            4,5,6, 4,6,7,
            0,1,5, 0,5,4,
            1,2,6, 1,6,5,
            2,3,7, 2,7,6,
            3,0,4, 3,4,7
        }
    };
    static bool InspectRimQuads(RimCapData? rim,float midY,bool checkNoDups,out double spanY,out double meanDot,out double minDot)
    {
        spanY=0;meanDot=0;minDot=double.MaxValue;
        if(rim==null||rim.Tris.Count<12||rim.Verts.Count!=(rim.Tris.Count/6)*4||rim.Normals.Count!=rim.Verts.Count)return false;
        double minY=double.MaxValue,maxY=double.MinValue,dotSum=0;
        int nQuads=rim.Tris.Count/6;
        var cens=checkNoDups?new List<V3>(nQuads):null;
        for(int i=0;i<rim.Verts.Count;i++){minY=Math.Min(minY,rim.Verts[i].Y);maxY=Math.Max(maxY,rim.Verts[i].Y);}
        spanY=maxY-minY;
        for(int q=0;q<nQuads;q++)
        {
            var vn=rim.Normals[q*4];
            if(Math.Abs(VM.Len(vn)-1.0)>1e-3)return false;
            int i0=rim.Tris[q*6],i1=rim.Tris[q*6+1],i2=rim.Tris[q*6+2];
            int j0=rim.Tris[q*6+3],j1=rim.Tris[q*6+4],j2=rim.Tris[q*6+5];
            var tn1=VM.Norm(VM.Cross(VM.Sub(rim.Verts[i1],rim.Verts[i0]),VM.Sub(rim.Verts[i2],rim.Verts[i0])),default);
            var tn2=VM.Norm(VM.Cross(VM.Sub(rim.Verts[j1],rim.Verts[j0]),VM.Sub(rim.Verts[j2],rim.Verts[j0])),default);
            if(VM.Dot(tn1,vn)<=0.99||VM.Dot(tn2,vn)<=0.99)return false;
            var qc=new V3((rim.Verts[q*4].X+rim.Verts[q*4+1].X+rim.Verts[q*4+2].X+rim.Verts[q*4+3].X)/4f,(rim.Verts[q*4].Y+rim.Verts[q*4+1].Y+rim.Verts[q*4+2].Y+rim.Verts[q*4+3].Y)/4f,(rim.Verts[q*4].Z+rim.Verts[q*4+1].Z+rim.Verts[q*4+2].Z+rim.Verts[q*4+3].Z)/4f);
            var toC=VM.Norm(new V3(-qc.X,midY-qc.Y,-qc.Z),vn);
            double d=VM.Dot(vn,toC);
            dotSum+=d;if(d<minDot)minDot=d;
            if(cens!=null)
            {
                foreach(var prev in cens)if(VM.Len(VM.Sub(qc,prev))<=1e-3)return false;
                cens.Add(qc);
            }
        }
        meanDot=dotSum/nQuads;
        return true;
    }

    // 2a. Convex 3x3 double-sided 80mm grid: center cell torn -> 100% strict inward normals on all 4 walls
    var grV=new List<V3>(32);var grN=new List<V3>(32);var grTv=new List<V3>(32);
    for(int f=0;f<2;f++)
    {
        float y=f==0?0f:-0.08f;
        var nrmY=new V3(0,f==0?1f:-1f,0);
        var tvY=f==0?new V3(0,-0.08f,0):default;
        for(int iz=0;iz<4;iz++)for(int ix=0;ix<4;ix++)
        {
            grV.Add(new V3(-0.45f+ix*0.30f,y,-0.45f+iz*0.30f));
            grN.Add(nrmY);grTv.Add(tvY);
        }
    }
    var grT=new List<int>();var grCells=new List<int>();
    for(int iz=0;iz<3;iz++)for(int ix=0;ix<3;ix++)
    {
        int cid=(ix==1&&iz==1)?5:0;
        int t0=iz*4+ix,t1=t0+1,t2=t0+5,t3=t0+4;
        grT.AddRange(new[]{t0,t2,t1, t0,t3,t2});grCells.Add(cid);grCells.Add(cid);
        int gb0=16+t0,gb1=16+t1,gb2=16+t2,gb3=16+t3;
        grT.AddRange(new[]{gb0,gb1,gb2, gb0,gb2,gb3});grCells.Add(cid);grCells.Add(cid);
    }
    var grSm=new SubdivMesh(grV.ToArray(),grN.ToArray(),null,null,null,null,new[]{grT.ToArray()},null,new[]{grCells.ToArray()},null,0.2,grTv.ToArray());
    var grRim=RimCapBuilder.Build(grSm,cid=>cid==5,0.08);
    bool grOk=InspectRimQuads(grRim,-0.04f,true,out double grSpanY,out _,out double grMinDot)&&grRim!.Tris.Count==24&&grMinDot>0.95&&grSpanY>=0.079;
    Check(grOk,$"0.8.0 RimCapBuilder convex 3x3 cell tear: 4 strict inward 80mm walls (tris={grRim?.Tris.Count}, minDot={grMinDot:F3}, spanY={grSpanY:F3}m)");

    // 2b. RimCapBuilder with ThickVec (80mm hull plate, ragged hole + TearCurl)
    var r80Sm=new SubdivMesh(r80V,r80N,null,null,null,null,r80T,null,null,null,0.2,r80Tv);
    var r80Brk=new HashSet<int>();
    int rh1=HoleMath.HoleIdBase+1,rh2=HoleMath.HoleIdBase+2;
    LocalSubdiv.RefineGraded(r80Sm,new V3(0,0,0),0.27,new V3(0,1,0),0.20,0.10,0.036,4,20000,PlateSide.Whole,null);
    HolePunch.Punch(r80Sm,new V3(0,0,0),new V3(0,1,0),0.18,PlateSide.Whole,rh1,r80Brk,51u,out _,out _);
    r80Brk.Add(rh1);
    TearCurl.Apply(r80Sm,new HashSet<int>{rh1},cid=>r80Brk.Contains(cid),new V3(0,0.05f,0),0.025,0.10,0.08,0.20,51u);
    SmartNormals.Compute(r80Sm,null,35.0,cid=>r80Brk.Contains(cid));

    var rim1=RimCapBuilder.Build(r80Sm,cid=>r80Brk.Contains(cid),0.08);
    bool r1Ok=InspectRimQuads(rim1,-0.04f,true,out double r1SpanY,out double r1MeanDot,out _)&&r1SpanY>=0.065&&r1MeanDot>0.50;
    Check(r1Ok,$"0.8.0 RimCapBuilder (ThickVec 80mm): solid outward walls (tris={rim1?.Tris.Count}, spanY={r1SpanY:F3}m, meanDot={r1MeanDot:F2})");

    // Overlapping second hole expands perimeter cleanly with zero orphan interior walls
    LocalSubdiv.RefineGraded(r80Sm,new V3(0.12f,0,0),0.27,new V3(0,1,0),0.20,0.10,0.036,4,20000,PlateSide.Whole,cid=>r80Brk.Contains(cid));
    HolePunch.Punch(r80Sm,new V3(0.12f,0,0),new V3(0,1,0),0.18,PlateSide.Whole,rh2,r80Brk,52u,out _,out _);
    r80Brk.Add(rh2);
    var rim2=RimCapBuilder.Build(r80Sm,cid=>r80Brk.Contains(cid),0.08);
    bool r2Clean=rim2!=null&&rim2.Tris.Count>=12;
    if(rim2!=null)
    {
        for(int q=0;q<rim2.Tris.Count/6;q++)
        {
            double cx=(rim2.Verts[q*4].X+rim2.Verts[q*4+1].X+rim2.Verts[q*4+2].X+rim2.Verts[q*4+3].X)*0.25;
            double cz=(rim2.Verts[q*4].Z+rim2.Verts[q*4+1].Z+rim2.Verts[q*4+2].Z+rim2.Verts[q*4+3].Z)*0.25;
            if((cx-0.06)*(cx-0.06)+cz*cz<0.04*0.04){r2Clean=false;break;}
        }
    }
    Check(r2Clean,$"0.8.0 RimCapBuilder overlapping hole: clean expanded perimeter with zero orphan interior walls (tris={rim2?.Tris.Count})");

    // 3. RimCapBuilder fallback without ThickVec (20mm LowDetail path)
    var r20V=new[]
    {
        new V3(-0.5f,0f,-0.5f),new V3(0.5f,0f,-0.5f),new V3(0.5f,0f,0.5f),new V3(-0.5f,0f,0.5f),
        new V3(-0.5f,-0.02f,-0.5f),new V3(0.5f,-0.02f,-0.5f),new V3(0.5f,-0.02f,0.5f),new V3(-0.5f,-0.02f,0.5f)
    };
    var r20Sm=new SubdivMesh(r20V,r80N,null,null,null,null,r80T,null,null,null,0.2,null);
    var r20Brk=new HashSet<int>();
    LocalSubdiv.RefineGraded(r20Sm,new V3(0,0,0),0.27,new V3(0,1,0),0.20,0.10,0.036,4,20000,PlateSide.Whole,null);
    HolePunch.Punch(r20Sm,new V3(0,0,0),new V3(0,1,0),0.18,PlateSide.Whole,rh1,r20Brk,61u,out _,out _);
    r20Brk.Add(rh1);
    var lowRim=RimCapBuilder.Build(r20Sm,cid=>r20Brk.Contains(cid),0.020);
    bool lowOk=InspectRimQuads(lowRim,-0.01f,true,out double lSpanY,out double lMeanDot,out _)&&lSpanY>=0.015&&lMeanDot>0.50;
    Check(lowOk,$"0.8.0 RimCapBuilder fallback (no ThickVec 20mm): unique non-inverted walls (tris={lowRim?.Tris.Count}, spanY={lSpanY:F3}m, meanDot={lMeanDot:F2})");
}

// 0.8.1 Surface contact blast matching (HESH/HEAT/ERA) + surface-band inward orientation
{
    // 1. BlastSnap.TryMatchContact: HESH exact shot coordinates (dist=0.00m, cal 112->125mm), HEAT jet (6->125mm), ERA (6->35mm), APHE rejection
    var hPos=new V3(63.22f,1.28f,241.63f);
    var hDir=VM.Norm(new V3(0.15f,-0.45f,0.88f),new V3(0,0,1));
    var hMarks=new List<SimHitMark>{new(2000,hPos,hDir,112,5900L,59)};
    bool heshOk=BlastSnap.TryMatchContact(hMarks,2000,hPos,125,out var mHesh,out double dHesh,out double aHesh);
    Check(heshOk&&mHesh.Vuid==59&&dHesh<1e-4&&Math.Abs(aHesh)<1e-4,
        $"0.8.1 ContactMatch HESH: matches exact log hit vuid=59 at dist={dHesh:F4}m, along={aHesh:F4}m");

    var heatMarks=new List<SimHitMark>{new(2010,hPos,hDir,6,5900L,59)};
    var heatBlast=VM.Sub(hPos,VM.Mul(hDir,0.08));
    var eraBlast=VM.Sub(hPos,VM.Mul(hDir,0.06));
    bool heatOk=BlastSnap.TryMatchContact(heatMarks,2011,heatBlast,125,out var mHeat,out double dHeat,out _);
    bool eraOk=BlastSnap.TryMatchContact(heatMarks,2011,eraBlast,35,out var mEra,out double dEra,out _);
    Check(heatOk&&mHeat.Vuid==59&&Math.Abs(dHeat-0.08)<1e-3&&eraOk&&mEra.Vuid==59&&Math.Abs(dEra-0.06)<1e-3,
        $"0.8.1 ContactMatch HEAT/ERA: matches 6mm->125mm (d={dHeat:F2}m) and 6mm->35mm (d={dEra:F2}m)");

    var aphePos=VM.Add(hPos,VM.Mul(hDir,0.60));
    bool apheSnap=BlastSnap.TrySnap(hMarks,2000,aphePos,125,out _,out _);
    bool apheContact=BlastSnap.TryMatchContact(hMarks,2000,aphePos,125,out _,out _,out _);
    bool farReject=BlastSnap.TryMatchContact(hMarks,2000,VM.Sub(hPos,VM.Mul(hDir,0.80)),125,out _,out _,out _);
    bool staleReject=BlastSnap.TryMatchContact(hMarks,2004,hPos,125,out _,out _,out _);
    Check(!apheSnap&&!apheContact&&!farReject&&!staleReject,
        "0.8.1 ContactMatch guards: rejects internal APHE (along=+0.60m), distant (0.80m), and stale (fdiff=4)");

    // 2. FaceOutwardNormal + ResolveBlastAway on double-sided 58mm plate (outer y=0 +Y, inner y=-0.058 -Y)
    var p58V=new[]
    {
        new V3(-0.6f,0f,-0.6f),new V3(0.6f,0f,-0.6f),new V3(0.6f,0f,0.6f),new V3(-0.6f,0f,0.6f),
        new V3(-0.6f,-0.058f,-0.6f),new V3(0.6f,-0.058f,-0.6f),new V3(0.6f,-0.058f,0.6f),new V3(-0.6f,-0.058f,0.6f)
    };
    var p58N=new[]
    {
        new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),new V3(0,1,0),
        new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0),new V3(0,-1,0)
    };
    var p58T=new[]{new[]{0,2,1,0,3,2, 4,5,6,4,6,7}};
    var p58Sm=new SubdivMesh(p58V,p58N,null,null,null,null,p58T,null,null,null,0.2);
    var p58Acc=new TriAccel();
    LocalSubdiv.RefineGraded(p58Sm,new V3(0,0,0),0.45,new V3(0,-1,0),0.25,0.08,0.04,4,20000,PlateSide.Whole,null);
    p58Acc.Invalidate();

    var flippedCheck=DentMath.FaceOutwardNormal(p58Sm,0,new V3(0,-1,0));
    bool gotTop=p58Acc.Closest(p58Sm.FlatBasis,p58Sm.FlatTris,p58Sm.TopologyVersion,new V3(0,-0.005f,0),null,out var cTop,out var nTop,out int tTop);
    var outTop=DentMath.FaceOutwardNormal(p58Sm,tTop,nTop);
    var badFb=new V3(0,1,0);
    var rInside5=DentMath.ResolveBlastAway(new V3(0,-0.005f,0),cTop,outTop,badFb);
    var rOnSkin=DentMath.ResolveBlastAway(new V3(0,0f,0),cTop,outTop,badFb);
    var rOut5=DentMath.ResolveBlastAway(new V3(0,0.005f,0),cTop,outTop,badFb);
    var rOut30=DentMath.ResolveBlastAway(new V3(0,0.30f,0),cTop,outTop,badFb);

    bool gotBot=p58Acc.Closest(p58Sm.FlatBasis,p58Sm.FlatTris,p58Sm.TopologyVersion,new V3(0,-0.358f,0),null,out var cBot,out var nBot,out int tBot);
    var outBot=DentMath.FaceOutwardNormal(p58Sm,tBot,nBot);
    var rAphe=DentMath.ResolveBlastAway(new V3(0,-0.358f,0),cBot,outBot,badFb);

    Check(gotTop&&flippedCheck.Y>0.99&&outTop.Y>0.99&&rInside5.Y<-0.99&&rOnSkin.Y<-0.99&&rOut5.Y<-0.99&&rOut30.Y<-0.99&&gotBot&&outBot.Y<-0.99&&rAphe.Y>0.99,
        $"0.8.1 ResolveBlastAway: flipped->+{flippedCheck.Y:F1}, in5mm={rInside5.Y:F2}, on={rOnSkin.Y:F2}, out5mm={rOut5.Y:F2}, out30cm={rOut30.Y:F2}, internalAPHE={rAphe.Y:F2}");

    // 3. End-to-end 58mm dent pushed strictly inward even from a -5mm inside blastLocal
    var dentNorm=DentMath.Orient(nTop,rInside5);
    var ev58=new DentEvent(cTop,dentNorm,0.0729,0.375,PlateSide.Whole,DentStyle.Blast,rInside5,0.058,0.28,0.45,81u);
    int mv58=DentField.ApplyRich(ev58,p58Sm);
    double outerY=0,innerY=0,maxOutY=-1;
    int oCnt=0,iCnt=0;
    for(int i=0;i<p58Sm.Basis.Count;i++)
    {
        var bp=p58Sm.Basis[i];var dp=p58Sm.Disp[i];
        maxOutY=Math.Max(maxOutY,dp.Y);
        if(bp.X*bp.X+bp.Z*bp.Z<0.12f*0.12f)
        {
            if(Math.Abs(bp.Y)<0.002f){oCnt++;outerY+=dp.Y;}
            else if(Math.Abs(bp.Y+0.058f)<0.002f){iCnt++;innerY+=dp.Y;}
        }
    }
    outerY=oCnt>0?outerY/oCnt:0;innerY=iCnt>0?innerY/iCnt:0;
    Check(mv58>20&&outerY<-0.04&&innerY<-0.01&&maxOutY<=1e-6,
        $"0.8.1 End-to-end HESH 58mm dent: inward outer={outerY:F3}m, inner={innerY:F3}m, maxOutY={maxOutY:F5}m");
}

// ---- 0.8.2: HEAT/ERA blast effect filtering & per-frame dent queue budget ----
{
    var dEra=BlastEffectFilter.Classify("era",true,0.35,3);
    var dAphe=BlastEffectFilter.Classify("aphe",true,0.35,3);
    var dHeat=BlastEffectFilter.Classify("heat",true,0.35,3);
    var dHeatOff=BlastEffectFilter.Classify("heat",true,0.0,3);
    var dHesh=BlastEffectFilter.Classify("hesh",false,0.35,3);
    var dHe=BlastEffectFilter.Classify("",false,0.35,3);
    var dOtherVisual=BlastEffectFilter.Classify("spark",true,0.35,3);
    Check(dEra.SkipBlast&&dOtherVisual.SkipBlast,
        "0.8.2 BlastEffectFilter skips ERA and other non-HE visual effects");
    Check(!dAphe.SkipBlast&&dAphe.DamageScale>=0.55&&dAphe.MaxNonDestructibleDents==2,
        "1.1.5 BlastEffectFilter allows APHE internal blast dents/breaches (scaled, cap 2)");
    Check(!dHeat.SkipBlast&&Math.Abs(dHeat.DamageScale-0.35)<1e-9&&dHeat.MaxNonDestructibleDents==1,
        "0.8.2 BlastEffectFilter scales HEAT to 0.35 and caps to 1 non-destructible dent");
    Check(!dHeatOff.SkipBlast&&dHeatOff.DamageScale==0.0&&dHeatOff.MaxNonDestructibleDents==0,
        "0.8.2 BlastEffectFilter with heatScale=0 produces zero blast dents");
    Check(!dHesh.SkipBlast&&dHesh.DamageScale==1.0&&dHesh.MaxNonDestructibleDents==3
        &&!dHe.SkipBlast&&dHe.DamageScale==1.0&&dHe.MaxNonDestructibleDents==3,
        "0.8.2 BlastEffectFilter retains full 1.0 scale & cap 3 for native HE and HESH");

    Check(!DentQueuePolicy.StartDents(false,12.4,4)&&DentQueuePolicy.StartDents(false,1.7,4),
        "a new buckle waits if impact processing already used the frame budget");
    Check(DentQueuePolicy.StartDents(true,132.9,4)&&!DentQueuePolicy.StartDents(false,4,double.NaN),
        "queued dents progress even under sustained impacts and invalid budgets default to 4 ms");
    Check(DentQueuePolicy.ShouldContinueFrame(0,2,99.0,0.5),
        "0.8.2 DentQueuePolicy always processes at least 1 dent per frame even when budget is exceeded");
    Check(DentQueuePolicy.ShouldContinueFrame(1,2,1.5,4.0),
        "0.8.2 DentQueuePolicy continues when below maxPerFrame and within ms budget");
    Check(!DentQueuePolicy.ShouldContinueFrame(2,2,0.5,4.0),
        "0.8.2 DentQueuePolicy stops at MaxDentsPerFrame");
    Check(!DentQueuePolicy.ShouldContinueFrame(1,4,4.0,4.0),
        "0.8.2 DentQueuePolicy stops when frame budget ms reached");
}

// ---- 0.8.2: T-72B indirect blast orientation, occlusion & edge-on rim scaling ----
{
    // T-72B vuid=460 geometry: 20mm sloped (21.7 deg) 1.57m applique glacis box with top face triangles ordered BEFORE rear rim.
    double rad=21.7*Math.PI/180.0;
    float sinA=(float)Math.Sin(rad),cosA=(float)Math.Cos(rad);
    var tDir=new V3(0,-sinA,cosA);   // along slope toward front
    var nTop=new V3(0,cosA,sinA);    // outward top normal (+0.929 Y, +0.370 Z)
    var nBot=VM.Mul(nTop,-1.0);
    var nRear=VM.Mul(tDir,-1.0);     // outward rear rim normal (+0.370 Y, -0.929 Z)
    var nFront=tDir;
    float plateLen=1.57f,th=0.020f;
    V3 rLt=new(-1.03f,1.040f,1.421f),rRt=new(1.03f,1.040f,1.421f);
    V3 fLt=VM.Add(rLt,VM.Mul(tDir,plateLen)),fRt=VM.Add(rRt,VM.Mul(tDir,plateLen));
    V3 rLb=VM.Add(rLt,VM.Mul(nBot,th)),rRb=VM.Add(rRt,VM.Mul(nBot,th));
    V3 fLb=VM.Add(fLt,VM.Mul(nBot,th)),fRb=VM.Add(fRt,VM.Mul(nBot,th));

    var boxVerts=new V3[]{
        rLt,fLt,fRt,rRt,   // 0..3 top face
        rLb,rRb,fRb,fLb,   // 4..7 bottom face
        rLt,rRt,rRb,rLb,   // 8..11 rear rim
        fLt,fLb,fRb,fRt    // 12..15 front rim
    };
    var boxNorms=new V3[]{
        nTop,nTop,nTop,nTop,
        nBot,nBot,nBot,nBot,
        nRear,nRear,nRear,nRear,
        nFront,nFront,nFront,nFront
    };
    int[] topFirstTris={
        0,1,2, 0,2,3,       // top face FIRST (reproduces TriAccel.Closest tie bug)
        4,5,6, 4,6,7,       // bottom
        8,9,10, 8,10,11,    // rear rim
        12,13,14, 12,14,15  // front rim
    };
    var acc1=new TriAccel();
    var blast4=new V3(0.37f,1.105f,0.915f); // T-72B Shot 4 turret blast above hull roof, behind vuid=460 top plane
    bool ok1=acc1.ClosestBlast(boxVerts,topFirstTris,0,boxNorms,blast4,null,out var c1,out var outN1,out _,out double fc1,0.005);
    var away1=DentMath.ResolveBlastAway(blast4,c1,outN1,new V3(0,-1,0));
    var inN1=DentMath.Orient(outN1,away1);
    double dist1=VM.Len(VM.Sub(c1,blast4));
    Check(ok1&&dist1>0.04&&fc1>0.9&&outN1.Z<-0.9&&inN1.Y<-0.3&&inN1.Z>0.9,
        $"0.8.2 ClosestBlast picks front-facing rear rim (fc={fc1:F3}, inN=({inN1.X:F2},{inN1.Y:F2},{inN1.Z:F2}))");

    bool hitFront=acc1.RayFirst(boxVerts,topFirstTris,0,VM.Add(c1,VM.Mul(inN1,0.002)),inN1,6.0,null,out double spanDist,out _,out _);
    double spanMm=(spanDist+0.002)*1000.0;
    Check(hitFront&&spanMm>1000.0&&DentMath.IsEdgeOnRim(spanMm,20.0),
        $"0.8.2 Long edge-on probe span={spanMm:F0}mm flagged by IsEdgeOnRim");
    Check(!DentMath.IsEdgeOnRim(20.0,20.0)&&!DentMath.IsEdgeOnRim(260.0,100.0)&&!DentMath.IsEdgeOnRim(double.NaN,20.0),
        "0.8.2 IsEdgeOnRim leaves broadside 20mm and thick 100mm plates unscaled");

    // Reversed triangle order must produce identical selection
    int[] rimFirstTris={
        12,13,14, 12,14,15,
        8,9,10, 8,10,11,
        4,5,6, 4,6,7,
        0,1,2, 0,2,3
    };
    var acc2=new TriAccel();
    bool ok2=acc2.ClosestBlast(boxVerts,rimFirstTris,0,boxNorms,blast4,null,out var c2,out var outN2,out _,out double fc2,0.005);
    Check(ok2&&fc2>0.9&&Math.Abs(outN2.Z-outN1.Z)<1e-3&&VM.Len(VM.Sub(c2,c1))<1e-3,
        "0.8.2 ClosestBlast is triangle-order independent");

    // Single-sided open sloped skin with blast behind its plane -> frontCos <= 0, rejected when dist > 0.04
    V3[] openVerts={rLt,fLt,fRt,rRt};
    V3[] openNorms={nTop,nTop,nTop,nTop};
    int[] openTris={0,1,2, 0,2,3};
    var accOpen=new TriAccel();
    bool okOpen=accOpen.ClosestBlast(openVerts,openTris,0,openNorms,blast4,null,out var cOpen,out _,out _,out double fcOpen,0.005);
    double dOpen=VM.Len(VM.Sub(cOpen,blast4));
    Check(okOpen&&dOpen>0.04&&fcOpen<-0.1,
        $"0.8.2 Open single-sided back-facing blast gives negative frontCos={fcOpen:F3} at d={dOpen:F2}m");

    // Inter-plate occlusion (belly blast occluded by hull floor/roof, hole unblocks underlying composite)
    V3[] barrierV={new(-1.5f,0.45f,0f),new(1.5f,0.45f,0f),new(1.5f,0.45f,3f),new(-1.5f,0.45f,3f)};
    int[] barrierT={0,2,1, 0,3,2}; // tri 0 & tri 1 represent intact cells
    var bAcc=new TriAccel();
    Check(BlastOcclusion.SegmentBlocked(bAcc,barrierV,barrierT,0,new V3(0,0.0f,1.5f),new V3(0,0.70f,2.0f),0.015,0.025),
        "0.8.2 BlastOcclusion blocks ground/belly blast behind intact hull barrier");
    Check(!BlastOcclusion.SegmentBlocked(bAcc,barrierV,barrierT,0,new V3(0,1.11f,0.9f),new V3(0,0.50f,0.9f),0.015,0.025),
        "0.8.2 BlastOcclusion does not block open-air blast above intact hull barrier");
    Check(!BlastOcclusion.SegmentBlocked(bAcc,barrierV,barrierT,0,new V3(0,0.80f,1.5f),new V3(0,0.10f,1.5f),0.015,0.025,ti=>false),
        "0.8.2 BlastOcclusion stops blocking when all barrier triangles along ray belong to broken cells");
}

// ---- 0.9.0: Destructible loose exterior parts & cannon/core hierarchy guards ----
{
    // Core / cannon / mantlet / drivetrain components must ALWAYS be protected
    Check(PartFilter.IsCoreComponent("Cannon")&&PartFilter.IsCoreComponent("Mantlet")
        &&PartFilter.IsCoreComponent("CannonBehaviour")&&PartFilter.IsCoreComponent("VehicleObjectModel","cannonBarrelSegment")
        &&PartFilter.IsCoreComponent("VehicleObjectModel","motorModel")&&PartFilter.IsCoreComponent("VehicleObjectModel","sprocketHingeBaseModel"),
        "0.9.0 PartFilter protects cannons, mantlets, barrel segments, motors, and hinges");

    // Loose exterior parts: smoke launchers & decorative VehicleObjectModel accepted by default
    Check(PartFilter.IsLoosePartCandidate("VehicleObjectModel","smokeLauncherBankModel","SmokeLauncher",false,false)
        &&PartFilter.IsLoosePartCandidate("VehicleObjectModel","model","Headlight",false,false)
        &&PartFilter.IsLoosePartCandidate("VehicleObjectModel","model","GeneratorBox",false,false),
        "0.9.0 PartFilter accepts smoke launchers, headlights, and stowage (no false 'era' match on GeneratorBox)");

    // Cannon/mantlet/barrel/wheel models rejected as loose parts
    Check(!PartFilter.IsLoosePartCandidate("VehicleObjectModel","cannonBarrelSegment","Barrel",false,false)
        &&!PartFilter.IsLoosePartCandidate("VehicleObjectModel","mantletModel","Mantlet",false,false)
        &&!PartFilter.IsLoosePartCandidate("VehicleObjectModel","axleModel","Axle",false,false),
        "0.9.0 PartFilter rejects cannon/mantlet/axle models as loose parts");

    // Optics & ERA excluded by default, allowed when opted in
    Check(!PartFilter.IsLoosePartCandidate("VehicleObjectModel","t72StyleSight","T72Sight",false,false)
        &&PartFilter.IsLoosePartCandidate("VehicleObjectModel","t72StyleSight","T72Sight",true,false),
        "0.9.0 PartFilter excludes optics by default and includes them when includeOptics=true");
    Check(!PartFilter.IsLoosePartCandidate("VehicleObjectModel","kontakt1Housing","Kontakt1",false,false)
        &&!PartFilter.IsLoosePartCandidate("VehicleObjectModel","model","ERA_Block_01",false,false)
        &&PartFilter.IsLoosePartCandidate("VehicleObjectModel","kontakt1Housing","Kontakt1",false,true),
        "0.9.0 PartFilter excludes ERA by default and includes it when includeEra=true");

    // LoosePartMath: durability scales with size, kinetic hits break light parts, SegmentDistSq works
    double sSmall=LoosePartMath.Strength(35.0,0.15);
    double sMed=LoosePartMath.Strength(35.0,0.35);
    double sLarge=LoosePartMath.Strength(35.0,0.90);
    Check(sSmall>=10.0&&sSmall<sMed&&sMed<sLarge&&sLarge<=250.0,
        $"0.9.0 LoosePartMath.Strength scales with size ({sSmall:F1} < {sMed:F1} < {sLarge:F1})");
    Check(LoosePartMath.KineticDamage(0.05,25)>=35.0&&LoosePartMath.KineticDamage(6.0,120)>=200.0,
        "0.9.0 LoosePartMath.KineticDamage breaks loose parts on direct 25mm+ / APFSDS hits");
    Check(Math.Abs(LoosePartMath.SegmentDistSq(new V3(0,1,0),new V3(0,0,0),new V3(2,0,0))-1.0)<1e-6
        &&Math.Abs(LoosePartMath.SegmentDistSq(new V3(3,0,0),new V3(0,0,0),new V3(2,0,0))-1.0)<1e-6,
        "0.9.0 LoosePartMath.SegmentDistSq exact for perpendicular and clamped endpoint queries");
}

// ---- 1.0.0: Whole-tank toggle, EB-integrated blast breach math, and inward breach crew/module damage ----
{
    // 1. TankDestructionFlag roundtrip & case-insensitivity
    Check(!TankDestructionFlag.IsDisabled(null)&&!TankDestructionFlag.IsDisabled("")&&!TankDestructionFlag.IsDisabled("Main hull"),
        "1.0.0 TankDestructionFlag: enabled by default when [no-destruction] is absent");
    string? td1=TankDestructionFlag.SetEnabled("Main hull",false);
    Check(TankDestructionFlag.IsDisabled(td1)&&td1=="Main hull [no-destruction]",
        "1.0.0 TankDestructionFlag: SetEnabled(false) appends [no-destruction]");
    Check(TankDestructionFlag.SetEnabled(td1,false)==td1,"1.0.0 TankDestructionFlag: idempotent disable");
    Check(TankDestructionFlag.SetEnabled(td1,true)=="Main hull","1.0.0 TankDestructionFlag: SetEnabled(true) restores original description");
    Check(TankDestructionFlag.SetEnabled("[NO-DESTRUCTION]",true)==null,"1.0.0 TankDestructionFlag: removes case-insensitive token cleanly to null");

    // 2. BlastBreachMath: EB override, fallback HE/HESH/HEAT/ERA, steep distance falloff, accumulation guard, bounded hole radius, 0.4 m zones
    Check(Math.Abs(BlastBreachMath.EffectiveCalibreMm(100,true,152.0)-152.0)<1e-6
        &&Math.Abs(BlastBreachMath.EffectiveCalibreMm(125,false,152.0)-125.0)<1e-6,
        "1.0.0 BlastBreachMath.EffectiveCalibreMm prefers EB telemetry when present");
    double he100=BlastBreachMath.EffectiveBreachMm("he",100,false,0,20);
    double he152=BlastBreachMath.EffectiveBreachMm("he",152,false,0,20);
    double hesh152=BlastBreachMath.EffectiveBreachMm("hesh",152,false,0,20);
    double heat125=BlastBreachMath.EffectiveBreachMm("heat",125,false,0,20);
    double ebOverride=BlastBreachMath.EffectiveBreachMm("he",152,true,55.0,20);
    Check(Math.Abs(he100-20.0)<1e-6&&he152>45.0&&he152<47.0&&hesh152>24.0&&hesh152<28.0&&heat125==0.0&&Math.Abs(ebOverride-55.0)<1e-6,
        $"1.0.0 BlastBreachMath.EffectiveBreachMm: HE100={he100:F1}mm, HE152={he152:F1}mm, HESH152={hesh152:F1}mm, HEAT={heat125:F1}mm, EB={ebOverride:F1}mm");

    // Steep breach distance falloff: 152 mm HE (46.2 mm contact) drops sharply with distance so 1.76 m away cannot breach a 20 mm roof or 5 mm turret
    double cap0=BlastBreachMath.BreachCapacityAtDistanceMm(he152,152,0.0);
    double capHalf=BlastBreachMath.BreachCapacityAtDistanceMm(he152,152,0.4256);
    double capFar=BlastBreachMath.BreachCapacityAtDistanceMm(he152,152,1.76);
    Check(Math.Abs(cap0-he152)<1e-6&&Math.Abs(capHalf-he152*0.5)<0.5&&capFar<1.0,
        $"1.0.0 BlastBreachMath distance falloff: 0m={cap0:F1}mm, rCore={capHalf:F1}mm, 1.76m={capFar:F2}mm (<1mm)");

    // Accumulation guard: 152mm HE (46mm) can chip away at an 80mm plate (<=101mm), NOT a 200mm turret cheek (>101mm)
    Check(BlastBreachMath.CanAccumulateBreach(80.0,he152)&&!BlastBreachMath.CanAccumulateBreach(200.0,he152)&&!BlastBreachMath.CanAccumulateBreach(10.0,0.0),
        "1.0.0 BlastBreachMath.CanAccumulateBreach allows <=2.2x contact breach and blocks tiny shells chipping 200mm armor");

    // Localized hole radius stays realistic (0.09..0.38 m)
    double rSmall=BlastBreachMath.BreachHoleRadiusM(22.0,20.0,100.0,0.38);
    double rBig=BlastBreachMath.BreachHoleRadiusM(46.2,10.0,152.0,0.38);
    Check(rSmall>=0.09&&rSmall<0.16&&rBig>rSmall&&rBig<=0.38,
        $"1.0.0 BlastBreachMath.BreachHoleRadiusM: bounded localized radii (small={rSmall:F3}m, big={rBig:F3}m <= 0.38m)");

    // 0.4 m zone buckets group nearby hits and separate opposite ends of the hull
    var z1=BlastBreachMath.ZoneKey(new V3(0.10f,0.10f,0.10f));
    var z2=BlastBreachMath.ZoneKey(new V3(0.35f,0.20f,0.15f));
    var z3=BlastBreachMath.ZoneKey(new V3(1.50f,0.10f,0.10f));
    Check(z1==z2&&z1!=z3,"1.0.0 BlastBreachMath.ZoneKey groups same-spot hits and isolates distant hits");

    // 3. BreachDamageMath: excess, cone radius, behind-hole cone check, crew vs module damage falloff
    double ex152=BreachDamageMath.ExcessMm(46.2,15.0);
    double exThin=BreachDamageMath.ExcessMm(20.0,20.0);
    double cone152=BreachDamageMath.ConeRadiusM(152.0,46.2,15.0);
    double cone100=BreachDamageMath.ConeRadiusM(100.0,20.0,20.0);
    Check(ex152>35.0&&exThin>6.0&&cone152>cone100&&cone152<=3.00&&cone100>=0.85,
        $"1.0.0/1.0.2 BreachDamageMath cone: 152mm={cone152:F2}m (excess={ex152:F1}mm) > 100mm={cone100:F2}m (excess={exThin:F1}mm)");
    Check(BreachDamageMath.IsBehindHole(new V3(0,0,0),new V3(0,0,1),new V3(0.1f,0,0.8f))
        &&!BreachDamageMath.IsBehindHole(new V3(0,0,0),new V3(0,0,1),new V3(0,0,-0.8f))
        &&BreachDamageMath.IsBehindHole(new V3(0,0,0),new V3(0,0,1),new V3(0,0,-0.20f),0.35),
        "1.0.0 BreachDamageMath.IsBehindHole accepts inward hemisphere and close-contact modules, rejects exterior behind-blast points");
    double crewNear=BreachDamageMath.ModuleDamageFraction(0.30,cone152,152.0,ex152,46.2,true);
    double crewFar=BreachDamageMath.ModuleDamageFraction(1.60,cone152,152.0,ex152,46.2,true);
    double modFar=BreachDamageMath.ModuleDamageFraction(1.60,cone152,152.0,ex152,46.2,false);
    double outOfCone=BreachDamageMath.ModuleDamageFraction(cone152+0.1,cone152,152.0,ex152,46.2,true);
    Check(crewNear>=0.95&&crewFar>modFar&&modFar>0&&crewFar<crewNear&&outOfCone==0.0,
        $"1.0.0/1.0.2 BreachDamageMath.ModuleDamageFraction: crewNear={crewNear:P0}, crewFar={crewFar:P0} > modFar={modFar:P0}, out={outOfCone:P0}");

    // 5. 1.0.2 Shot 3 turret-roof breach lethality (152mm HE on 28.7mm roof -> crew at 1.10m takes >=75% lethal overpressure, 75mm HE is gentler) + ERA stripping helpers
    double exRoof=BreachDamageMath.ExcessMm(46.2,28.7);
    double coneRoof=BreachDamageMath.ConeRadiusM(152.0,46.2,28.7);
    double crewRoof110=BreachDamageMath.ModuleDamageFraction(1.10,coneRoof,152.0,exRoof,46.2,true);
    double ex75=BreachDamageMath.ExcessMm(11.25,10.0);
    double cone75=BreachDamageMath.ConeRadiusM(75.0,11.25,10.0);
    double crew75_110=BreachDamageMath.ModuleDamageFraction(1.10,cone75,75.0,ex75,11.25,true);
    Check(coneRoof>2.3&&crewRoof110>=0.75&&crew75_110>0.05&&crew75_110<0.40,
        $"1.0.2 Enclosed-compartment breach: 152mm roof breach cone={coneRoof:F2}m crew@1.10m={crewRoof110:P0} (>=75%), 75mm crew@1.10m={crew75_110:P0}");
    Check(Math.Abs(BlastBreachMath.EraStripRadiusM(152.0,0.45)-0.684)<1e-3&&BlastBreachMath.EraStripRadiusM(30.0,0.45)==0.0
        &&PartFilter.IsEraComponent("VehicleObjectModel","kontakt5WtTurretSHousing","")
        &&PartFilter.IsEraComponent("VehicleObjectModel","nizhPanel","")
        &&PartFilter.IsEraActiveCell("kontakt5Stage1Cell1","")&&!PartFilter.IsEraActiveCell("kontakt5WtTurretSHousing",""),
        "1.0.2 ERA blast strip radius (152mm->0.684m, 30mm->0m) and ERA housing vs active cell classification");

    // 4. 1.0.1 [Solid block] recognition, RayFarthest full-block depth vs 4mm visual shell, and thick-armor blast dent cap
    Check(BlastBreachMath.IsSolidBlockName("Composite armour [Solid block]")&&!BlastBreachMath.IsSolidBlockName("Composite armour [Layers]")&&!BlastBreachMath.IsSolidBlockName(null),
        "1.0.1 IsSolidBlockName detects EB [Solid block] marker accurately");

    // Hollow 300mm solid-block cheek with 4mm front/back skins: RayFirst sees 4mm skin, RayFarthest sees full 300mm block!
    V3[] sbV={
        new(-0.5f,-0.5f,0.000f),new(0.5f,-0.5f,0.000f),new(0.5f,0.5f,0.000f),new(-0.5f,0.5f,0.000f), // front outer z=0
        new(-0.5f,-0.5f,0.004f),new(0.5f,-0.5f,0.004f),new(0.5f,0.5f,0.004f),new(-0.5f,0.5f,0.004f), // front inner z=4mm
        new(-0.5f,-0.5f,0.296f),new(0.5f,-0.5f,0.296f),new(0.5f,0.5f,0.296f),new(-0.5f,0.5f,0.296f), // back inner z=296mm
        new(-0.5f,-0.5f,0.300f),new(0.5f,-0.5f,0.300f),new(0.5f,0.5f,0.300f),new(-0.5f,0.5f,0.300f)  // back outer z=300mm
    };
    int[] sbT={
        0,1,2, 0,2,3,
        4,6,5, 4,7,6,
        8,9,10, 8,10,11,
        12,14,13, 12,15,14
    };
    var sbAcc=new TriAccel();
    bool rfOk=sbAcc.RayFirst(sbV,sbT,0,new V3(0,0,0.002f),new V3(0,0,1),1.5,null,out double rfD,out _,out _);
    bool rlOk=sbAcc.RayFarthest(sbV,sbT,0,new V3(0,0,0.002f),new V3(0,0,1),1.5,null,out double rlD,out _);
    double firstMm=(rfD+0.002)*1000.0,farMm=(rlD+0.002)*1000.0;
    Check(rfOk&&rlOk&&Math.Abs(firstMm-4.0)<0.2&&Math.Abs(farMm-300.0)<0.2,
        $"1.0.1 RayFarthest measures full [Solid block] depth={farMm:F1}mm instead of hollow visual skin={firstMm:F1}mm");

    double dmg152=BlastMath.Damage(190.0,152.0,0.0,0.5,20.0);
    double dThin=BlastBreachMath.RealisticBlastDentDepthMm(dmg152,20.0,20.0,150.0,1.8,120.0,out _);
    double d130=BlastBreachMath.RealisticBlastDentDepthMm(dmg152,130.0,20.0,150.0,1.8,120.0,out _);
    double d350=BlastBreachMath.RealisticBlastDentDepthMm(dmg152,350.0,20.0,150.0,1.8,120.0,out _);
    Check(dThin>80.0&&d130>=12.0&&d130<=50.0&&d350>=5.0&&d350<=25.0&&d130>d350,
        $"1.0.1 RealisticBlastDentDepthMm: 20mm={dThin:F1}mm, 130mm={d130:F1}mm (<=50mm), 350mm={d350:F1}mm (<=25mm)");
}

// ---- 1.0.3: Kinetic & HEAT see-through penetration holes + cannon barrel channel holes ----
{
    // 1. PenetrationHoleMath: gate + energy/calibre scaling + exit widening + barrel wall clamp
    Check(PenetrationHoleMath.ShouldPunchKineticHole(true,false,false,26,8.0)
        &&PenetrationHoleMath.ShouldPunchKineticHole(true,false,false,5,0.2)
        &&PenetrationHoleMath.ShouldPunchKineticHole(true,true,false,225,12.0)
        &&!PenetrationHoleMath.ShouldPunchKineticHole(true,false,false,225,0.0)
        &&!PenetrationHoleMath.ShouldPunchKineticHole(false,true,false,120,8.0)
        &&!PenetrationHoleMath.ShouldPunchKineticHole(false,false,true,120,8.0),
        "1.1.5 ShouldPunchKineticHole accepts penetrated hits (including glancing penetrations) and rejects zero-energy HE rays/ricochets/embedded");

    double rHeat=PenetrationHoleMath.ComputeHoleRadiusM(6,0.4,80.0,false);
    double rAuto=PenetrationHoleMath.ComputeHoleRadiusM(30,0.25,20.0,false);
    double rApfsds=PenetrationHoleMath.ComputeHoleRadiusM(26,9.0,120.0,false);
    double rAp120=PenetrationHoleMath.ComputeHoleRadiusM(120,10.0,100.0,false);
    double rApfsdsExitThin=PenetrationHoleMath.ComputeHoleRadiusM(26,9.0,30.0,true);
    double rApfsdsScaled=PenetrationHoleMath.ComputeHoleRadiusM(26,9.0,120.0,false,1.5);
    Check(rHeat>=0.018&&rHeat<=0.032&&rAuto>=0.016&&rAuto<rApfsds&&rApfsds>=0.025&&rApfsds<=0.055&&rAp120>rApfsds&&rAp120<=0.14
        &&rApfsdsExitThin>rApfsds&&rApfsdsScaled>rApfsds,
        $"1.0.3 PenetrationHoleMath radii: HEAT={rHeat*1000:F1}mm, 30mm={rAuto*1000:F1}mm, APFSDS={rApfsds*1000:F1}mm (exit={rApfsdsExitThin*1000:F1}mm), 120mmAP={rAp120*1000:F1}mm");

    Check(PenetrationHoleMath.ComputeSubdivCoreEdgeM(0.025,0.032)<=0.014&&PenetrationHoleMath.ComputeSubdivCoreEdgeM(0.025,0.032)>=0.008
        &&Math.Abs(PenetrationHoleMath.BarrelWallThicknessMm(30,20)-25.0)<1e-6&&PenetrationHoleMath.BarrelWallThicknessMm(0,0,25.0)==25.0,
        "1.0.3 ComputeSubdivCoreEdgeM resolves small holes cleanly and BarrelWallThicknessMm clamps safely");

    // 2. HolePunch.PunchChannel on 60-deg oblique dual-skin armor + far wall 1.8m away: punches both skins aligned along shot ray, leaves far wall untouched
    var obVerts=new List<V3>();
    var obTris=new List<int>();
    void AddPlane(float z,bool flip)
    {
        int b=obVerts.Count;
        obVerts.Add(new V3(-0.6f,-0.6f,z));obVerts.Add(new V3(0.6f,-0.6f,z));
        obVerts.Add(new V3(0.6f,0.6f,z));obVerts.Add(new V3(-0.6f,0.6f,z));
        if(!flip){obTris.Add(b);obTris.Add(b+1);obTris.Add(b+2);obTris.Add(b);obTris.Add(b+2);obTris.Add(b+3);}
        else{obTris.Add(b);obTris.Add(b+2);obTris.Add(b+1);obTris.Add(b);obTris.Add(b+3);obTris.Add(b+2);}
    }
    AddPlane(0.00f,false); // front outer skin
    AddPlane(0.10f,true);  // front inner skin (100mm thick)
    AddPlane(1.80f,false); // far rear wall (must NOT be touched by front entry punch)
    var obMesh=new SubdivMesh(obVerts.ToArray(),null,null,null,null,null,new[]{obTris.ToArray()},null,null,null,0.15);
    // 60-degree oblique shot in X-Z plane: dir = (sin 60, 0, cos 60) = (0.866, 0, 0.5)
    var obDir=VM.Norm(new V3(0.8660254f,0f,0.5f),new V3(0,0,1));
    var obEntry=new V3(0f,0f,0f);
    double rCh=0.04;
    var obMid=VM.Add(obEntry,VM.Mul(obDir,(0.26-0.05)*0.5));
    int obAdded=LocalSubdiv.RefineGraded(obMesh,obMid,rCh*1.85,obDir,(0.26+0.05)*0.5+0.03,0.04,0.016,6,20000,PlateSide.Whole,null);
    var obBroken=new HashSet<int>();
    int obId=HoleMath.HoleIdBase+1;
    int obPunched=HolePunch.PunchChannel(obMesh,obEntry,obDir,rCh,0.05,0.26,0.10,PlateSide.Whole,obId,obBroken,12345u,out _,out _);
    obBroken.Add(obId);
    int frontPunched=0,innerPunched=0,farPunched=0;
    var st0=obMesh.SubTris[0];var sc0=obMesh.SubTriCell![0];
    for(int ti=0;ti<st0.Count/3;ti++)
    {
        if(sc0[ti]!=obId)continue;
        float zc=(obMesh.Basis[st0[ti*3]].Z+obMesh.Basis[st0[ti*3+1]].Z+obMesh.Basis[st0[ti*3+2]].Z)/3f;
        if(zc<0.05f)frontPunched++;
        else if(zc<0.5f)innerPunched++;
        else farPunched++;
    }
    var obRim=RimCapBuilder.Build(obMesh,c=>obBroken.Contains(c),0.10);
    Check(obAdded>0&&obPunched>0&&frontPunched>0&&innerPunched>0&&farPunched==0&&obRim!=null&&obRim.Tris.Count>0,
        $"1.0.3 PunchChannel 60-deg oblique plate: front={frontPunched} inner={innerPunched} far={farPunched} rimTris={obRim?.Tris.Count ?? 0}");

    // 3. HolePunch.PunchChannel through a hollow cylinder barrel mesh (outer R=0.08m, inner bore R=0.06m): pierces BOTH walls of cylinder!
    var barVerts=new List<V3>();
    var barTris=new List<int>();
    const int Segs=24,Rings=12;
    void AddTube(float rad,bool inward)
    {
        int baseV=barVerts.Count;
        for(int ri=0;ri<=Rings;ri++)
        {
            float z=-0.6f+1.2f*ri/Rings;
            for(int si=0;si<Segs;si++)
            {
                double ang=2.0*Math.PI*si/Segs;
                barVerts.Add(new V3((float)(rad*Math.Cos(ang)),(float)(rad*Math.Sin(ang)),z));
            }
        }
        for(int ri=0;ri<Rings;ri++)
            for(int si=0;si<Segs;si++)
            {
                int sNext=(si+1)%Segs;
                int v00=baseV+ri*Segs+si,v01=baseV+ri*Segs+sNext;
                int v10=baseV+(ri+1)*Segs+si,v11=baseV+(ri+1)*Segs+sNext;
                if(!inward){barTris.Add(v00);barTris.Add(v10);barTris.Add(v11);barTris.Add(v00);barTris.Add(v11);barTris.Add(v01);}
                else{barTris.Add(v00);barTris.Add(v11);barTris.Add(v10);barTris.Add(v00);barTris.Add(v01);barTris.Add(v11);}
            }
    }
    AddTube(0.08f,false);
    AddTube(0.06f,true);
    var barMesh=new SubdivMesh(barVerts.ToArray(),null,null,null,null,null,new[]{barTris.ToArray()},null,null,null,0.08);
    var barDir=new V3(1,0,0); // perpendicular shot across barrel along +X from x=-0.08 to x=+0.08
    var barEntry=new V3(-0.08f,0f,0f);
    double barR=0.032;
    LocalSubdiv.RefineGraded(barMesh,new V3(0,0,0),barR*1.85,barDir,0.16,0.03,0.012,5,20000,PlateSide.Whole,null);
    var barBroken=new HashSet<int>();
    int barId=HoleMath.HoleIdBase+2;
    int barPunched=HolePunch.PunchChannel(barMesh,barEntry,barDir,barR,0.05,0.22,0.12,PlateSide.Whole,barId,barBroken,54321u,out int barRem,out int barTot);
    barBroken.Add(barId);
    int leftWall=0,rightWall=0;
    var bst=barMesh.SubTris[0];var bsc=barMesh.SubTriCell![0];
    for(int ti=0;ti<bst.Count/3;ti++)
    {
        if(bsc[ti]!=barId)continue;
        float xc=(barMesh.Basis[bst[ti*3]].X+barMesh.Basis[bst[ti*3+1]].X+barMesh.Basis[bst[ti*3+2]].X)/3f;
        if(xc<0f)leftWall++;else rightWall++;
    }
    var barRim=RimCapBuilder.Build(barMesh,c=>barBroken.Contains(c),0.02);
    Check(barPunched>0&&leftWall>0&&rightWall>0&&barRem>barTot/2&&barRim!=null&&barRim.Tris.Count>0,
        $"1.0.3 Hollow barrel PunchChannel: leftWall={leftWall} rightWall={rightWall} rem={barRem}/{barTot} rimTris={barRim?.Tris.Count ?? 0}");

    // A one-sided barrel skin like the rendered gun, with no supplied inner tube.
    int tubeCount=(Rings+1)*Segs;
    var tube=barVerts.Take(tubeCount).ToArray();
    var normals=tube.Select(v=>VM.Norm(new V3(v.X,v.Y,0),default)).ToArray();
    var barrel=new SubdivMesh(tube,normals,null,null,null,null,new[]{barTris.Take(Rings*Segs*6).ToArray()},null,null,null,0.08);
    barrel.ThickVec=normals.Select(n=>VM.Mul(n,-0.02)).ToList();
    double depth=CannonMountMath.GashDepth(0.08,0.02);
    double gash=CannonMountMath.GashRadius(0.08,0.03);
    LocalSubdiv.RefineGraded(barrel,barEntry,0.1,barDir,depth,0.04,0.014,5,20000,PlateSide.Whole,null);
    int cut=HolePunch.PunchChannel(barrel,barEntry,barDir,gash,depth,depth,0.1,PlateSide.Whole,barId,new HashSet<int>(),777u,out int remaining,out int total);
    Check(cut>0&&cut+remaining==total&&Enumerable.Range(0,total).Where(i=>barrel.FlatTriCell![i]==barId)
        .All(i=>barrel.Basis[barrel.FlatTris[3*i]].X<0),"HE cuts only the near barrel wall");
    var shell=RimCapBuilder.Build(barrel,c=>c==barId,0.02,barrelShell:true);
    int walls=(shell!.Tris.Count-3*remaining)/6;
    Check(walls>4&&Enumerable.Range(0,walls).All(i=>Math.Abs(VM.Len(VM.Sub(shell.Verts[4*i],shell.Verts[4*i+3]))-0.02)<0.001),
        "each edge of the actual cut joins the 20 mm inside surface");
    Check(shell.Normals.Count==shell.Verts.Count&&shell.Tris.All(i=>i>=0&&i<shell.Verts.Count)
        &&shell.Verts.Skip(4*walls).Any(v=>v.X>0.058f),"back of bore has indexed inner faces");
    Check(CannonMountMath.GashRadius(0.08,0.30)<gash&&CannonMountMath.GashDepth(0.08,0.07)<0.08,
        "distant blast cuts a smaller hole and cannot tunnel through the opposite side");

    // 4. 1.0.4 SnapBoundaryToCircle + ChannelTunnelBuilder flush ends + coarse 2.8m Solid block punch with 10 passes
    var sb2Verts=new V3[]{
        new(-1.4f,-0.4f,0.00f),new(1.4f,-0.4f,0.00f),new(1.4f,0.4f,0.00f),new(-1.4f,0.4f,0.00f), // giant 2.8m front skin
        new(-1.4f,-0.4f,0.45f),new(1.4f,-0.4f,0.45f),new(1.4f,0.4f,0.45f),new(-1.4f,0.4f,0.45f)  // 450mm thick Solid block back skin
    };
    var sb2Tris=new int[]{0,1,2, 0,2,3, 4,6,5, 4,7,6};
    var sb2Mesh=new SubdivMesh(sb2Verts,null,null,null,null,null,new[]{sb2Tris},null,null,null,0.15);
    var sb2Dir=new V3(0,0,1);
    double sb2R=0.028;
    int sb2Added=LocalSubdiv.RefineGraded(sb2Mesh,new V3(0,0,0.23f),sb2R*1.90,sb2Dir,0.32,0.04,0.012,10,20000,PlateSide.Whole,null);
    var sb2Broken=new HashSet<int>();
    int sb2Id=HoleMath.HoleIdBase+10;
    int sb2Punched=HolePunch.PunchChannel(sb2Mesh,new V3(0,0,0),sb2Dir,sb2R,0.05,0.52,0.0,PlateSide.Whole,sb2Id,sb2Broken,777u,out _,out _);
    sb2Broken.Add(sb2Id);
    var sb2Moved=new List<int>();
    int sb2Snapped=HolePunch.SnapBoundaryToCircle(sb2Mesh,new V3(0,0,0),sb2Dir,sb2R,0.0,sb2Id,sb2Broken,777u,0.025,sb2Moved);
    // Check that snapped boundary vertices sit flush on z=0 or z=0.45 AND near radius 0.028m
    double maxZErr=0,maxRErr=0;
    foreach(int vi in sb2Moved)
    {
        var pos=sb2Mesh.Position(vi);
        double ze=Math.Min(Math.Abs(pos.Z-0.0),Math.Abs(pos.Z-0.45));
        double re=Math.Abs(Math.Sqrt(pos.X*pos.X+pos.Y*pos.Y)-sb2R);
        if(ze>maxZErr)maxZErr=ze;
        if(re>maxRErr)maxRErr=re;
    }
    var tunSpec=new ChannelTunnelSpec(new V3(0,0,0),new V3(0,0,0.45f),sb2Dir,new V3(0,0,1),new V3(0,0,1),sb2R,0.0,777u);
    var tunData=ChannelTunnelBuilder.Build(new[]{tunSpec},sb2Mesh,24);
    double tunMinZ=double.MaxValue,tunMaxZ=double.MinValue;
    if(tunData!=null)foreach(var v in tunData.Verts){if(v.Z<tunMinZ)tunMinZ=v.Z;if(v.Z>tunMaxZ)tunMaxZ=v.Z;}
    Check(sb2Added>0&&sb2Punched>10&&sb2Snapped>10&&maxZErr<1e-4&&maxRErr<0.002&&tunData!=null&&tunData.Tris.Count==432&&Math.Abs(tunMinZ)<1e-4&&Math.Abs(tunMaxZ-0.45)<1e-4,
        $"1.0.4 Coarse 2.8m Solid block round punch + flush tunnel: punched={sb2Punched} snapped={sb2Snapped} maxZErr={maxZErr:F5}m maxRErr={maxRErr:F4}m tunTris={tunData?.Tris.Count/3 ?? 0} z=[{tunMinZ:F3},{tunMaxZ:F3}]");
}

// ---- 1.0.5: Splash crowns, 3-band rough tunnels, open 3D molten-glow & scorch rings, cooling curve ----
{
    // 1. Classification, ragged amps, crown sizing, and 2*pi periodicity
    var kHeat=PenetrationHoleMath.ClassifyHole(8,1.2,false);
    var kSmall=PenetrationHoleMath.ClassifyHole(25,0.45,false);
    var kApfsds=PenetrationHoleMath.ClassifyHole(28,8.5,false);
    var kHeavy=PenetrationHoleMath.ClassifyHole(120,9.5,false);
    var kExit=PenetrationHoleMath.ClassifyHole(28,8.5,true);
    double aHeat=PenetrationHoleMath.ComputeRaggedAmp(kHeat);
    double aSmall=PenetrationHoleMath.ComputeRaggedAmp(kSmall);
    double aApfsds=PenetrationHoleMath.ComputeRaggedAmp(kApfsds);
    double aHeavy=PenetrationHoleMath.ComputeRaggedAmp(kHeavy);
    double aExit=PenetrationHoleMath.ComputeRaggedAmp(kExit);
    var crHeat=PenetrationHoleMath.ComputeSplashCrown(kHeat,1.2,0.025,80.0,101u);
    var crSmall=PenetrationHoleMath.ComputeSplashCrown(kSmall,0.45,0.020,20.0,102u);
    var crApfsds=PenetrationHoleMath.ComputeSplashCrown(kApfsds,8.5,0.036,300.0,103u);
    var crExit=PenetrationHoleMath.ComputeSplashCrown(kExit,8.5,0.044,300.0,104u);
    Check(kHeat==PenetrationHoleKind.HeatJet&&kSmall==PenetrationHoleKind.SmallKinetic&&kApfsds==PenetrationHoleKind.LargeApfsds
        &&kHeavy==PenetrationHoleKind.HeavyAp&&kExit==PenetrationHoleKind.ExitBlowout
        &&Math.Abs(aSmall-0.06)<1e-9&&Math.Abs(aHeat-0.09)<1e-9&&Math.Abs(aApfsds-0.11)<1e-9&&Math.Abs(aHeavy-0.14)<1e-9&&Math.Abs(aExit-0.20)<1e-9
        &&crSmall.CrownHeightM>=0.003&&crSmall.CrownHeightM<=0.006
        &&crHeat.CrownHeightM>=0.008&&crHeat.CrownHeightM<=0.015&&crHeat.ScorchDipM>0.002
        &&crApfsds.CrownHeightM>=0.014&&crApfsds.CrownHeightM<=0.028&&crApfsds.Lobes>=5&&crApfsds.Lobes<=8
        &&crExit.CrownHeightM>=0.018&&crExit.CrownHeightM<=0.038,
        $"1.0.5 Hole classification & crowns: small={crSmall.CrownHeightM*1000:F1}mm HEAT={crHeat.CrownHeightM*1000:F1}mm APFSDS={crApfsds.CrownHeightM*1000:F1}mm exit={crExit.CrownHeightM*1000:F1}mm");

    double r0=PenetrationHoleMath.RaggedChannelRadius(0.036,0.11,0.0,777u);
    double r2pi=PenetrationHoleMath.RaggedChannelRadius(0.036,0.11,2.0*Math.PI,777u);
    double rMin=double.MaxValue,rMax=double.MinValue;
    for(int ai=0;ai<64;ai++){double rv=PenetrationHoleMath.RaggedChannelRadius(0.036,0.11,2.0*Math.PI*ai/64.0,777u);rMin=Math.Min(rMin,rv);rMax=Math.Max(rMax,rv);}
    Check(Math.Abs(r0-r2pi)<1e-9&&rMax>rMin*1.08&&rMin>=0.036*0.70-1e-9&&rMax<=0.036*1.38+1e-9,
        $"1.0.5 RaggedChannelRadius 2*pi periodic seam={Math.Abs(r0-r2pi):E2}m span=[{rMin*1000:F1},{rMax*1000:F1}]mm");

    // 2. Splash crown deformation on 450mm Solid block (normal entry + exit crown) & 60-deg oblique entry asymmetry
    var crV=new V3[]{
        new(-0.8f,-0.8f,0.00f),new(0.8f,-0.8f,0.00f),new(0.8f,0.8f,0.00f),new(-0.8f,0.8f,0.00f),
        new(-0.8f,-0.8f,0.45f),new(0.8f,-0.8f,0.45f),new(0.8f,0.8f,0.45f),new(-0.8f,0.8f,0.45f)
    };
    var crT=new int[]{0,1,2, 0,2,3, 4,6,5, 4,7,6};
    var crMesh=new SubdivMesh(crV,null,null,null,null,null,new[]{crT},null,null,null,0.20);
    var crDir=new V3(0,0,1);
    double crR=0.036;
    LocalSubdiv.RefineGraded(crMesh,new V3(0,0,0.225f),crR*2.55,crDir,0.32,0.04,0.013,10,20000,PlateSide.Whole,null);
    var crBroken=new HashSet<int>();
    int crId=HoleMath.HoleIdBase+50;
    int crPunched=HolePunch.PunchChannel(crMesh,new V3(0,0,0),crDir,crR,0.05,0.52,aApfsds,PlateSide.Whole,crId,crBroken,crApfsds.Seed,out _,out _);
    crBroken.Add(crId);
    var crMoved=new List<int>();
    HolePunch.SnapBoundaryToCircle(crMesh,new V3(0,0,0),crDir,crR,aApfsds,crId,crBroken,crApfsds.Seed,0.025,crMoved);
    int crEntryMoved=HolePunch.ApplySplashCrown(crMesh,new V3(0,0,0),crDir,new V3(0,0,-1),crR,aApfsds,crApfsds,0.045,PlateSide.Whole,crBroken,crMoved);
    int crExitMoved=HolePunch.ApplySplashCrown(crMesh,new V3(0,0,0.45f),crDir,new V3(0,0,1),crR,aApfsds,crExit,0.045,PlateSide.Whole,crBroken,crMoved);
    double maxEntryLift=0,maxExitLift=0;
    for(int i=0;i<crMesh.Basis.Count;i++)
    {
        if(Math.Abs(crMesh.Basis[i].Z)<0.01f)maxEntryLift=Math.Max(maxEntryLift,-crMesh.Disp[i].Z);
        if(Math.Abs(crMesh.Basis[i].Z-0.45f)<0.01f)maxExitLift=Math.Max(maxExitLift,crMesh.Disp[i].Z);
    }
    Check(crPunched>10&&crEntryMoved>15&&crExitMoved>15&&maxEntryLift>0.010&&maxExitLift>0.014,
        $"1.0.5 SplashCrown entry & exit petals on 450mm block: entryMoved={crEntryMoved} (lift={maxEntryLift*1000:F1}mm), exitMoved={crExitMoved} (lift={maxExitLift*1000:F1}mm)");

    // 3. 3-band rough tunnel seamlessly joined to entry & exit crowns (gap < 1.0mm)
    var tun5Spec=new ChannelTunnelSpec(new V3(0,0,0),new V3(0,0,0.45f),crDir,new V3(0,0,1),new V3(0,0,1),crR,aApfsds,crApfsds.Seed,crApfsds,crExit,aApfsds*0.55);
    var tun5Data=ChannelTunnelBuilder.Build(new[]{tun5Spec},crMesh,24);
    double minMidR=double.MaxValue,maxMidR=0,maxJoinErr=0;
    if(tun5Data!=null)
    {
        for(int vi=0;vi<tun5Data.Verts.Count;vi++)
        {
            var pv=tun5Data.Verts[vi];
            double pr=Math.Sqrt(pv.X*pv.X+pv.Y*pv.Y);
            if(pv.Z>0.05&&pv.Z<0.40){minMidR=Math.Min(minMidR,pr);maxMidR=Math.Max(maxMidR,pr);}
        }
        // Check entry ring (band 0 top edge vertices: indices 0, 4, 8, ... = every 4th vert in first 24 quads) against expected crown lift
        for(int si=0;si<24;si++)
        {
            var pv=tun5Data.Verts[si*4];
            double ang=Math.Atan2(pv.Y,pv.X);
            double rEff=PenetrationHoleMath.RaggedChannelRadius(crR,aApfsds,ang,crApfsds.Seed);
            double expLift=PenetrationHoleMath.EvalSplashCrown(crApfsds,1.0,ang,0.0,0.0,out double expFlare);
            double rExp=rEff+expFlare;
            double zExp=-expLift*0.78-expLift*0.22; // liftDir = (-0.78 - 0.22) in -Z? Wait: Norm((0,0,-0.78)+(0,0,-0.22))=(0,0,-1)
            double err=Math.Sqrt(Math.Pow(Math.Sqrt(pv.X*pv.X+pv.Y*pv.Y)-rExp,2)+Math.Pow(pv.Z-zExp,2));
            if(err>maxJoinErr)maxJoinErr=err;
        }
    }
    Check(tun5Data!=null&&tun5Data.Tris.Count==432&&maxMidR>minMidR*1.03&&maxJoinErr<0.001,
        $"1.0.5 3-band rough tunnel: tris={tun5Data?.Tris.Count/3 ?? 0}, midR=[{minMidR*1000:F1},{maxMidR*1000:F1}]mm, crownJoinErr={maxJoinErr*1000:F3}mm");

    // 4. Oblique 60-deg impact crown asymmetry (downrange +X higher than uprange -X)
    var ob5Mesh=new SubdivMesh(crV,null,null,null,null,null,new[]{crT},null,null,null,0.20);
    var ob5Dir=VM.Norm(new V3(0.8660254f,0f,0.5f),crDir);
    LocalSubdiv.RefineGraded(ob5Mesh,new V3(0,0,0),crR*2.8,ob5Dir,0.30,0.04,0.013,8,20000,PlateSide.Whole,null);
    var ob5Brk=new HashSet<int>();
    int ob5Id=HoleMath.HoleIdBase+51;
    HolePunch.PunchChannel(ob5Mesh,new V3(0,0,0),ob5Dir,crR,0.05,0.25,aApfsds,PlateSide.Whole,ob5Id,ob5Brk,103u,out _,out _);
    ob5Brk.Add(ob5Id);
    HolePunch.SnapBoundaryToCircle(ob5Mesh,new V3(0,0,0),ob5Dir,crR,aApfsds,ob5Id,ob5Brk,103u,0.025);
    HolePunch.ApplySplashCrown(ob5Mesh,new V3(0,0,0),ob5Dir,new V3(0,0,-1),crR,aApfsds,crApfsds,0.045,PlateSide.Whole,ob5Brk);
    double downMaxLift=0,upMaxLift=0;
    for(int i=0;i<ob5Mesh.Basis.Count;i++)
    {
        if(Math.Abs(ob5Mesh.Basis[i].Z)>0.01f)continue;
        double lift=-ob5Mesh.Disp[i].Z;
        if(ob5Mesh.Basis[i].X>0.015f)downMaxLift=Math.Max(downMaxLift,lift);
        else if(ob5Mesh.Basis[i].X<-0.015f)upMaxLift=Math.Max(upMaxLift,lift);
    }
    Check(downMaxLift>upMaxLift*1.12,
        $"1.0.5 Oblique 60-deg splash crown: downrange lift={downMaxLift*1000:F1}mm > uprange={upMaxLift*1000:F1}mm");

    // 5. Open 3D glow & scorch rings (never block center, sit proud of splash crown) + cooling curve
    var gMesh=GlowRingMeshBuilder.BuildGlowRing(new V3(0,0,0),crDir,new V3(0,0,-1),crR,aHeat,crHeat,PenetrationGlowMath.GlowOuterMult(kHeat),0.0028);
    var sMesh=GlowRingMeshBuilder.BuildScorchRing(new V3(0,0,0),crDir,new V3(0,0,-1),crR,aHeat,crHeat,PenetrationGlowMath.ScorchOuterMult(kHeat),0.0028);
    {
        var thinBore=ChannelTunnelBuilder.BuildDarkBoreMesh(new ChannelTunnelSpec(default,new V3(0,0,0.02f),crDir,new V3(0,0,-1),crDir,0.025,aHeat,601u),28);
        var first=new DentEvent(default,crDir,0.0345,0.36,PlateSide.Original,DentStyle.Blast,crDir,0.020,0,0.3,1);
        var second=new DentEvent(new V3(0,0.10f,0),crDir,0.0345,0.36,PlateSide.Original,DentStyle.Blast,crDir,0.020,0,0.3,2);
        foreach(var detail in new[]{gMesh,sMesh,thinBore!})
        {
            var live=DentField.ForDetail(detail.Verts,PlateSide.Original,0.12,new());
            live.ApplyRich(first);
            Check(live.MaxDisplacement()>0.02,"20 mm plate carries the penetration detail into the first HEAT dent");
            live.ApplyRich(second);
            var replay=DentField.ForDetail(detail.Verts,PlateSide.Original,0.12,new(){first,second});
            var otherSide=DentField.ForDetail(detail.Verts,PlateSide.Mirror,0.12,new(){first,second});
            Check(live.MaxDisplacement()>0.04&&live.Disp.SequenceEqual(replay.Disp)&&otherSide.MaxDisplacement()==0,
                "nearby HEAT dents move old and new details consistently on the struck side only");
        }
    }
    double minGlowRatio=double.MaxValue,minScorchRatio=double.MaxValue;
    bool glowAboveCrown=true,scorchAboveCrown=true;
    for(int i=0;i<gMesh.Verts.Length;i++)
    {
        var pv=gMesh.Verts[i];
        double ang=Math.Atan2(pv.Y,pv.X);
        double rEff=PenetrationHoleMath.RaggedChannelRadius(crR,aHeat,ang,crHeat.Seed);
        double perp=Math.Sqrt(pv.X*pv.X+pv.Y*pv.Y);
        minGlowRatio=Math.Min(minGlowRatio,perp/rEff);
        if(gMesh.UV[i].Y!=0.12f)
        {
            double expLift=PenetrationHoleMath.EvalSplashCrown(crHeat,Math.Max(1.0,perp/rEff),ang,0.0,0.0,out _);
            if(-pv.Z<expLift+0.001)glowAboveCrown=false;
        }
    }
    for(int i=0;i<sMesh.Verts.Length;i++)
    {
        var pv=sMesh.Verts[i];
        double ang=Math.Atan2(pv.Y,pv.X);
        double rEff=PenetrationHoleMath.RaggedChannelRadius(crR,aHeat,ang,crHeat.Seed);
        double perp=Math.Sqrt(pv.X*pv.X+pv.Y*pv.Y);
        minScorchRatio=Math.Min(minScorchRatio,perp/rEff);
        double expLift=PenetrationHoleMath.EvalSplashCrown(crHeat,Math.Max(1.0,perp/rEff),ang,0.0,0.0,out _);
        if(-pv.Z<expLift+0.0005)scorchAboveCrown=false;
    }
    double h0=PenetrationGlowMath.CoolingHeat(0.0,38.0);
    double hMid=PenetrationGlowMath.CoolingHeat(19.0,38.0);
    double hEnd=PenetrationGlowMath.CoolingHeat(38.0,38.0);
    var cHot=PenetrationGlowMath.EvalGlowColor(h0,1.25);
    var cMid=PenetrationGlowMath.EvalGlowColor(hMid,1.25);
    var cCold=PenetrationGlowMath.EvalGlowColor(hEnd,1.25);
    Check(minGlowRatio>=0.96&&minScorchRatio>=1.02&&glowAboveCrown&&scorchAboveCrown
        &&Math.Abs(h0-1.0)<1e-6&&hMid>0.2&&hMid<0.4&&hEnd==0.0
        &&cHot.R>2.0&&cHot.R>cHot.G&&cHot.G>cHot.B&&cMid.R<cHot.R&&cCold.R<0.1&&cCold.A>0.3,
        $"1.0.5 Open glow/scorch rings & cooling: minGlowU={minGlowRatio:F2} minScorchU={minScorchRatio:F2} hotR={cHot.R:F1}->midR={cMid.R:F1}->coldR={cCold.R:F2}");
}

// ---- 1.0.6: 78-deg steep-oblique 450mm [Solid block] dual-face punch, oblique snap, BuildDarkBoreMesh & flush glow ring ----
{
    double cos20=Math.Cos(20.0*Math.PI/180.0),cos78=Math.Cos(78.0*Math.PI/180.0);
    double amp20=PenetrationHoleMath.ObliqueRaggedAmp(0.11,cos20);
    double amp78=PenetrationHoleMath.ObliqueRaggedAmp(0.11,cos78);
    double slack78=PenetrationHoleMath.ObliqueChannelSlackM(0.028,cos78);
    double crownSc20=PenetrationHoleMath.ObliqueCrownScale(cos20);
    double crownSc78=PenetrationHoleMath.ObliqueCrownScale(cos78);
    Check(Math.Abs(amp20-0.11)<1e-9&&amp78<0.045&&amp78>=0.025&&slack78>=0.18&&Math.Abs(crownSc20-1.0)<1e-9&&crownSc78>=0.45&&crownSc78<0.80,
        $"1.0.6 Oblique scaling: amp20={amp20:F3} amp78={amp78:F3} slack78={slack78:F3}m crownSc78={crownSc78:F2}");

    // 4-skin 450mm [Solid block] (front 0/4mm, back 446/450mm) hit at 78 deg slope
    var sb6V=new V3[]{
        new(-1.4f,-0.6f,0.000f),new(2.8f,-0.6f,0.000f),new(2.8f,0.6f,0.000f),new(-1.4f,0.6f,0.000f),
        new(-1.4f,-0.6f,0.004f),new(2.8f,-0.6f,0.004f),new(2.8f,0.6f,0.004f),new(-1.4f,0.6f,0.004f),
        new(-1.4f,-0.6f,0.446f),new(2.8f,-0.6f,0.446f),new(2.8f,0.6f,0.446f),new(-1.4f,0.6f,0.446f),
        new(-1.4f,-0.6f,0.450f),new(2.8f,-0.6f,0.450f),new(2.8f,0.6f,0.450f),new(-1.4f,0.6f,0.450f)
    };
    var sb6T=new int[]{
        0,1,2, 0,2,3,
        4,6,5, 4,7,6,
        8,9,10, 8,10,11,
        12,14,13, 12,15,14
    };
    var sb6Mesh=new SubdivMesh(sb6V,null,null,null,null,null,new[]{sb6T},null,null,null,0.20);
    double sin78=Math.Sin(78.0*Math.PI/180.0);
    var dir78=VM.Norm(new V3((float)sin78,0f,(float)cos78),new V3(0,0,1));
    double r78=0.028;
    double span78=0.450/cos78;
    var entry78=new V3(0f,0f,0f);
    var exit78=VM.Add(entry78,VM.Mul(dir78,span78));
    var cr78Out=PenetrationHoleMath.ComputeSplashCrown(PenetrationHoleKind.LargeApfsds,10.0,r78,450.0,601u).Scaled(crownSc78);
    var cr78In=PenetrationHoleMath.ComputeSplashCrown(PenetrationHoleKind.ExitBlowout,7.5,r78,450.0,602u).Scaled(crownSc78);
    double stLen=Math.Min(r78*(sin78/cos78)*1.15,r78*5.5);
    var stDir=new V3(1,0,0);
    LocalSubdiv.RefineGraded(sb6Mesh,entry78,r78*2.55,new V3(0,0,1),0.045,0.045,0.012,10,20000,PlateSide.Whole,null,stDir,stLen);
    LocalSubdiv.RefineGraded(sb6Mesh,exit78,r78*2.55,new V3(0,0,1),0.045,0.045,0.012,10,20000,PlateSide.Whole,null,stDir,stLen);

    var brk6=new HashSet<int>();
    int id6=HoleMath.HoleIdBase+60;
    int punched6=HolePunch.PunchChannel(sb6Mesh,entry78,dir78,r78,slack78,span78+slack78,amp78,PlateSide.Whole,id6,brk6,601u,out _,out _);
    brk6.Add(id6);
    int sFrontOut=0,sFrontIn=0,sBackIn=0,sBackOut=0;
    bool hasUprange=false,hasDownrange=false;
    var st6=sb6Mesh.SubTris[0];var sc6=sb6Mesh.SubTriCell![0];
    for(int ti=0;ti<st6.Count/3;ti++)
    {
        if(sc6[ti]!=id6)continue;
        var c=(sb6Mesh.Basis[st6[ti*3]].Z+sb6Mesh.Basis[st6[ti*3+1]].Z+sb6Mesh.Basis[st6[ti*3+2]].Z)/3f;
        var cx=(sb6Mesh.Basis[st6[ti*3]].X+sb6Mesh.Basis[st6[ti*3+1]].X+sb6Mesh.Basis[st6[ti*3+2]].X)/3f;
        if(c<0.002f){sFrontOut++;if(cx<-0.05f)hasUprange=true;if(cx>0.05f)hasDownrange=true;}
        else if(c<0.02f)sFrontIn++;
        else if(c<0.448f)sBackIn++;
        else sBackOut++;
    }
    var mv6=new List<int>();
    int snap6=HolePunch.SnapBoundaryToCircle(sb6Mesh,entry78,dir78,r78,amp78,id6,brk6,601u,r78*0.85/Math.Max(0.22,cos78),mv6);
    double maxPlaneDrift6=0;
    foreach(int vi in mv6)
    {
        double z=sb6Mesh.Position(vi).Z;
        double dz=Math.Min(Math.Min(Math.Abs(z-0.0),Math.Abs(z-0.004)),Math.Min(Math.Abs(z-0.446),Math.Abs(z-0.450)));
        if(dz>maxPlaneDrift6)maxPlaneDrift6=dz;
    }
    HolePunch.ApplySplashCrown(sb6Mesh,entry78,dir78,new V3(0,0,-1),r78,amp78,cr78Out,0.045,PlateSide.Whole,brk6,mv6);
    HolePunch.ApplySplashCrown(sb6Mesh,exit78,dir78,new V3(0,0,1),r78,amp78,cr78In,0.045,PlateSide.Whole,brk6,mv6);

    var boreSpec=new ChannelTunnelSpec(entry78,exit78,dir78,new V3(0,0,1),new V3(0,0,1),r78,amp78,601u,cr78Out,cr78In,0.025);
    var boreMesh=ChannelTunnelBuilder.BuildDarkBoreMesh(boreSpec,28);
    double boreMinZ=double.MaxValue,boreMaxZ=double.MinValue,boreMinV=double.MaxValue,boreMaxV=double.MinValue;
    if(boreMesh!=null)
    {
        for(int i=0;i<boreMesh.Verts.Length;i++)
        {
            boreMinZ=Math.Min(boreMinZ,boreMesh.Verts[i].Z);
            boreMaxZ=Math.Max(boreMaxZ,boreMesh.Verts[i].Z);
            boreMinV=Math.Min(boreMinV,boreMesh.UV[i].Y);
            boreMaxV=Math.Max(boreMaxV,boreMesh.UV[i].Y);
        }
    }
    var g78=GlowRingMeshBuilder.BuildGlowRing(entry78,dir78,new V3(0,0,-1),r78,amp78,cr78Out,1.45,0.0028,28);
    double maxGlowZ78=0;
    for(int i=0;i<g78.Verts.Length;i++)maxGlowZ78=Math.Max(maxGlowZ78,Math.Abs(g78.Verts[i].Z));

    Check(punched6>20&&sFrontOut>0&&sFrontIn>0&&sBackIn>0&&sBackOut>0&&hasUprange&&hasDownrange
        &&snap6>10&&maxPlaneDrift6<1e-4
        &&boreMesh!=null&&boreMesh.Tris.Length==3*28*6&&boreMinZ<0.01&&boreMaxZ>0.44&&Math.Abs(boreMinV)<1e-6&&Math.Abs(boreMaxV-1.0)<1e-6
        &&maxGlowZ78<0.035,
        $"1.0.6 78-deg 450mm Solid block: skins=[{sFrontOut},{sFrontIn},{sBackIn},{sBackOut}] snap={snap6} drift={maxPlaneDrift6:F5}m boreZ=[{boreMinZ:F3},{boreMaxZ:F3}] glowMaxZ={maxGlowZ78:F4}m");
}

// ---- 1.0.7: RunningGearMath (roadwheels, sprockets, idlers, rollers, arms, track snap) ----
{
    double sRl=RunningGearMath.WheelStrength(80.0,RunningGearRole.Roller,0.18);
    double sRw=RunningGearMath.WheelStrength(80.0,RunningGearRole.Roadwheel,0.33);
    double sId=RunningGearMath.WheelStrength(80.0,RunningGearRole.Idler,0.33);
    double sSp=RunningGearMath.WheelStrength(80.0,RunningGearRole.Sprocket,0.33);
    double sArm=RunningGearMath.ArmShearStrength(sRw);
    Check(sRl<sRw&&sRw<sId&&sId<sSp&&sArm>sRw,
        $"1.0.7 RunningGear strength order: roller={sRl:F1} < roadwheel={sRw:F1} < idler={sId:F1} < sprocket={sSp:F1} < arm={sArm:F1}");

    double sSmall=RunningGearMath.WheelStrength(80.0,RunningGearRole.Roadwheel,0.20);
    double sBig=RunningGearMath.WheelStrength(80.0,RunningGearRole.Roadwheel,0.50);
    Check(sSmall>=55.0&&sSmall<sRw&&sRw<sBig&&sBig<=110.0,
        $"1.0.7 RunningGear size scaling: r0.20={sSmall:F1} < r0.33={sRw:F1} < r0.50={sBig:F1}");

    // Blast scenarios across 6 T-80 roadwheels spaced 0.70m apart, hitting wheel index 2 (x = 1.40m)
    double[] wx=new[]{0.0,0.70,1.40,2.10,2.80,3.50};
    (int broken, int arms) SimBlast(double calMm,double heatScale=1.0)
    {
        int b=0,a=0;
        double effBase=190.0*heatScale;
        for(int i=0;i<wx.Length;i++)
        {
            double effD=RunningGearMath.EffectiveBlastDistance(Math.Abs(wx[i]-1.40),0.33);
            double dmg=RunningGearMath.WheelBlastDamage(effBase,calMm,effD,0.50,20.0);
            if(dmg>=sRw)b++;
            if(dmg>=sArm)a++;
        }
        return (b,a);
    }
    var r30=SimBlast(30.0);
    var r75=SimBlast(75.0);
    var r120=SimBlast(120.0);
    var r152=SimBlast(152.0);
    var r120Heat=SimBlast(120.0,0.35);
    Check(r30.broken==0&&r75.broken==1&&r120.broken>=2&&r120.broken<=3&&r120.arms>=1
        &&r152.broken>=3&&r152.broken<=5&&r152.arms>=3&&r120Heat.broken==1,
        $"1.0.7 RunningGear blast: 30mm={r30.broken}, 75mm={r75.broken}, 120mm={r120.broken}(arms={r120.arms}), 152mm={r152.broken}(arms={r152.arms}), 120HEAT={r120Heat.broken}");

    double k20=RunningGearMath.KineticWheelDamage(0.08,20);
    double k105=RunningGearMath.KineticWheelDamage(6.0,105);
    double k120=RunningGearMath.KineticWheelDamage(10.0,120);
    Check(k20<sRw&&k105>=sRw&&k120>=sSp,
        $"1.0.7 RunningGear kinetic: 20mm={k20:F1} < rw={sRw:F1}, 105mm={k105:F1} >= rw, 120mm={k120:F1} >= sp={sSp:F1}");

    Check(!RunningGearMath.ShouldBreakTrack(false,false,0)
        &&!RunningGearMath.ShouldBreakTrack(false,false,1)
        &&RunningGearMath.ShouldBreakTrack(false,false,2)
        &&RunningGearMath.ShouldBreakTrack(true,false,0)
        &&RunningGearMath.ShouldBreakTrack(false,true,0),
        "1.0.7 ShouldBreakTrack thresholds verified");
}

// ---- 1.0.8: TrackStrength, direct track blast break & ShiftBeltRestHeight ----
{
    double tStr=RunningGearMath.TrackStrength(80.0);
    double tMin=RunningGearMath.TrackStrength(10.0);
    double tMax=RunningGearMath.TrackStrength(500.0);
    double d75=RunningGearMath.WheelBlastDamage(190.0,75.0,0.0,0.50,20.0);
    double d120=RunningGearMath.WheelBlastDamage(190.0,120.0,0.0,0.50,20.0);
    Check(Math.Abs(tStr-132.0)<1e-6&&tMin==30.0&&tMax==700.0
        &&!RunningGearMath.ShouldBreakTrack(false,false,0,d75,tStr)
        &&RunningGearMath.ShouldBreakTrack(false,false,0,d120,tStr),
        $"1.0.8 TrackStrength & direct blast snap: tStr={tStr:F1}, 75mm={d75:F1} (<tStr), 120mm={d120:F1} (>=tStr)");

    float negA=RunningGearMath.ShiftBeltRestHeight(-0.75f,-0.80f,0.28f);
    float negClamp=RunningGearMath.ShiftBeltRestHeight(-0.10f,-0.30f,0.28f);
    float posA=RunningGearMath.ShiftBeltRestHeight(0.75f,-0.80f,0.28f);
    float posClamp=RunningGearMath.ShiftBeltRestHeight(0.10f,-0.30f,0.28f);
    Check(Math.Abs(negA-(-0.47f))<1e-4f&&Math.Abs(negClamp-(-0.02f))<1e-4f
        &&Math.Abs(posA-0.47f)<1e-4f&&Math.Abs(posClamp-0.02f)<1e-4f,
        $"1.0.8 ShiftBeltRestHeight: neg={negA:F2} negClamp={negClamp:F2} pos={posA:F2} posClamp={posClamp:F2}");
}

// ---- 1.0.9: Progressive TNT-scaled DestructionFactor slider, mega-HE hole sizing & through-breach residual ----
{
    double tnt50=BlastBreachMath.TntEquivalent(50.0,true,6.0);
    double tnt100=BlastBreachMath.TntEquivalent(100.0,true,40.0);
    double tnt155=BlastBreachMath.TntEquivalent(155.0,true,149.0);
    double tnt250=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    double tntFallback=BlastBreachMath.TntEquivalent(250.0,false,0.0);
    Check(tnt50<tnt100&&Math.Abs(tnt100-1.0)<1e-6&&tnt155>3.5&&Math.Abs(tnt250-12.5)<1e-6&&tntFallback>10.0,
        $"1.0.9 TntEquivalent: 50={tnt50:F2} 100={tnt100:F2} 155={tnt155:F2} 250={tnt250:F2} fb={tntFallback:F2}");

    double id155=BlastBreachMath.DestructionScale(1.0,tnt155);
    double s50=BlastBreachMath.DestructionScale(2.0,tnt50);
    double s155=BlastBreachMath.DestructionScale(2.0,tnt155);
    double s250=BlastBreachMath.DestructionScale(2.0,tnt250);
    double rDown=BlastBreachMath.DestructionScale(0.5,tnt250);
    Check(Math.Abs(id155-1.0)<1e-9&&s50<1.12&&s155>1.8&&s250>s155&&s250>2.8&&rDown<0.6,
        $"1.0.9 DestructionScale: id={id155:F2} s50@2={s50:F2} s155@2={s155:F2} s250@2={s250:F2} down250@0.5={rDown:F2}");

    double rSmall75=BlastBreachMath.BreachHoleRadiusM(25.0,10.0,75.0,0.38,BlastBreachMath.TntEquivalent(75.0,false,0.0),1.35);
    double rBig250=BlastBreachMath.BreachHoleRadiusM(125.0*BlastBreachMath.BreachThicknessScale(1.35,tnt250),30.0,250.0,0.38,tnt250,1.35);
    double rMax250=BlastBreachMath.BreachHoleRadiusM(125.0*BlastBreachMath.BreachThicknessScale(3.0,tnt250),30.0,250.0,0.38,tnt250,3.0);
    Check(rSmall75<0.25&&rBig250>=0.34&&rMax250>rBig250&&rMax250<=1.45,
        $"1.0.9/1.1.3 BreachHoleRadiusM: 75mm={rSmall75:F2}m 250mm@1.35={rBig250:F2}m 250mm@3.0={rMax250:F2}m");

    double capOld=BlastBreachMath.BreachCapacityAtDistanceMm(125.0,250.0,0.90);
    double capNew=BlastBreachMath.BreachCapacityAtDistanceMm(125.0*BlastBreachMath.BreachThicknessScale(1.35,tnt250),250.0,0.90,tnt250,1.35);
    double res=BlastBreachMath.ResidualBreachMm(200.0,30.0);
    double resZero=BlastBreachMath.ResidualBreachMm(40.0,60.0);
    Check(capNew>capOld*1.5&&Math.Abs(res-168.5)<1e-6&&resZero==0.0,
        $"1.0.9/1.1.3 Reach & Residual: capOld={capOld:F1}mm -> capNew={capNew:F1}mm, residual(200 on 30mm)={res:F1}mm");
}

// ---- 1.0.10: CannonMountMath (mount strength, blast calibration, collar support loss, fallback & kinematics) ----
{
    double s75=CannonMountMath.MountStrength(180.0,75.0);
    double s120=CannonMountMath.MountStrength(180.0,120.0);
    double s250=CannonMountMath.MountStrength(180.0,250.0);
    double sNan=CannonMountMath.MountStrength(double.NaN,-5.0);
    Check(s75<s120&&s120<s250&&s75>115.0&&s250<340.0&&Math.Abs(sNan-CannonMountMath.MountStrength(180.0,75.0))<1e-6,
        $"1.0.10 MountStrength: 75mm={s75:F1} 120mm={s120:F1} 250mm={s250:F1}");

    double tnt75=BlastBreachMath.TntEquivalent(75.0,false,0.0);
    double tnt152=BlastBreachMath.TntEquivalent(152.0,false,0.0);
    double tnt250=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    double ds75=BlastBreachMath.DestructionScale(1.35,tnt75);
    double ds152=BlastBreachMath.DestructionScale(1.35,tnt152);
    double ds250=BlastBreachMath.DestructionScale(1.35,tnt250);
    double effD=CannonMountMath.EffectiveBlastDistance(0.25,0.22);
    double dmg75=CannonMountMath.CannonBlastDamage(190.0,75.0,effD,0.50,20.0,ds75);
    double dmg152=CannonMountMath.CannonBlastDamage(190.0,152.0,effD,0.50,20.0,ds152);
    double dmg250=CannonMountMath.CannonBlastDamage(190.0,250.0,effD,0.50,20.0,ds250);
    Check(effD<0.25&&dmg75<s120*0.5&&dmg152>s120&&dmg250>s250,
        $"1.0.10 CannonBlastDamage: effD={effD:F3}m, 75mm={dmg75:F1}, 152mm={dmg152:F1} (>s120={s120:F1}), 250mm={dmg250:F1} (>s250={s250:F1})");

    double cRadSmall=CannonMountMath.CollarRadiusM(0.05);
    double cRadBig=CannonMountMath.CollarRadiusM(0.60);
    Check(Math.Abs(cRadSmall-0.22)<1e-6&&Math.Abs(cRadBig-0.48)<1e-6,
        $"1.0.10 CollarRadiusM bounds: small={cRadSmall:F2} big={cRadBig:F2}");

    double[] intact=new[]{0.02,0.03,0.04,0.02,0.05,0.03,0.04,0.03,0.95}; // 8/9 supported initially
    double[] partial=new[]{0.02,0.55,0.55,0.55,0.55,0.03,0.04,0.03,0.95}; // 4/8 = 50% still intact -> kept
    double[] blown=new[]{0.80,0.75,0.70,0.05,0.65,0.60,0.06,0.55,0.95}; // 2/8 = 25% < 40% -> lost!
    double[] sparseInit=new[]{0.02,0.90,0.90,0.90,0.90,0.90,0.90,0.90,0.90}; // <2 probes supported initially
    double[] sparseGone=new[]{0.95,0.95,0.95,0.95,0.95,0.95,0.95,0.95,0.95};
    bool l1=CannonMountMath.IsSupportLost(intact,partial,out int si1,out int sn1);
    bool l2=CannonMountMath.IsSupportLost(intact,blown,out int si2,out int sn2);
    bool l3=CannonMountMath.IsSupportLost(sparseInit,sparseGone,out int si3,out int sn3);
    Check(!l1&&si1==8&&sn1==4&&l2&&si2==8&&sn2==2&&!l3&&si3==1&&sn3==0,
        $"1.0.10 IsSupportLost: partial=({sn1}/{si1} {l1}) blown=({sn2}/{si2} {l2}) sparse=({sn3}/{si3} {l3})");

    double s125=CannonMountMath.MountStrength(180,125);
    Check(CannonMountMath.SeversBarrel(0.085,0.0925,0.07,221,s125)
        &&!CannonMountMath.SeversBarrel(0.085,0.0925,0.07,180,s125),
        "a severe near-contact gash can snap a 125 mm barrel above the configured strength");
    Check(!CannonMountMath.SeversBarrel(0,0.0925,0,355,s125)
        &&!CannonMountMath.SeversBarrel(0.035,0.0925,0.02,355,s125)
        &&!CannonMountMath.SeversBarrel(0.085,0.0925,0.35,355,s125),
        "no severing on a missed punch, small hole or distant blast");

    var kDrop=CannonMountMath.ComputeDetachKinematics(CannonDetachCause.MountLost,new V3(0,2,0),new V3(0,2,2),true,new V3(0,0,1),1.5,42);
    var kDropNoBlast=CannonMountMath.ComputeDetachKinematics(CannonDetachCause.MountLost,new V3(0,2,0),new V3(0,0,0),false,new V3(0,0,1),1.0,42);
    var kBlast=CannonMountMath.ComputeDetachKinematics(CannonDetachCause.DirectBlast,new V3(0,2,0),new V3(0,2,2),true,new V3(0,0,1),2.0,42);
    double spdDrop=VM.Len(kDrop.Vel),spdDropNB=VM.Len(kDropNoBlast.Vel),spdBlast=VM.Len(kBlast.Vel);
    Check(spdDrop>=0.8&&spdDrop<=2.4&&kDrop.Vel.Y<0f&&kDropNoBlast.Vel.Y<0f&&Math.Abs(spdDropNB-1.1)<0.05&&kDrop.IgnoreFirstS<0.10
        &&spdBlast>=2.2&&spdBlast<=6.5&&spdBlast>spdDrop&&kBlast.SpinDegPerS>kDrop.SpinDegPerS&&kBlast.IgnoreFirstS>=0.12,
        $"1.0.10 Kinematics: drop={spdDrop:F2}m/s (y={kDrop.Vel.Y:F2}) blast={spdBlast:F2}m/s (y={kBlast.Vel.Y:F2})");
}

// ---- 1.1.0: ModuleDestructionMath (classification, strength, blast calibration, turret/module support & kinematics) ----
{
    Check(ModuleDestructionMath.ClassifyComponent("CombustionEngine","","Engine",true)==ModuleCategory.Powertrain
        &&ModuleDestructionMath.ClassifyComponent("TransmissionBlock","","Trans",true)==ModuleCategory.Powertrain
        &&ModuleDestructionMath.ClassifyComponent("DriveshaftBuilder","","",true)==ModuleCategory.Powertrain
        &&ModuleDestructionMath.ClassifyComponent("FuelTank","","Fuel",true)==ModuleCategory.Fuel
        &&ModuleDestructionMath.ClassifyComponent("AmmoRack","","Ammo",true)==ModuleCategory.Ammo
        &&ModuleDestructionMath.ClassifyComponent("CrewSeat","","Gunner",true)==ModuleCategory.Interior
        &&ModuleDestructionMath.ClassifyComponent("Radio","","",true)==ModuleCategory.Interior
        &&ModuleDestructionMath.ClassifyComponent("TraverseMotor","","",true)==ModuleCategory.Interior
        &&ModuleDestructionMath.ClassifyComponent("VehicleLight","","Lamp",true)==ModuleCategory.Exterior
        &&ModuleDestructionMath.ClassifyComponent("SpareWheel","","",true)==ModuleCategory.Exterior
        &&ModuleDestructionMath.ClassifyComponent("GunnerSight","","Sight",true)==ModuleCategory.Exterior
        &&ModuleDestructionMath.ClassifyComponent("GunnerSight","","Sight",false)==ModuleCategory.None
        &&ModuleDestructionMath.ClassifyComponent("PlateStructure","","",true)==ModuleCategory.None
        &&ModuleDestructionMath.ClassifyComponent("Cannon","","",true)==ModuleCategory.None
        &&ModuleDestructionMath.ClassifyComponent("WheelArray","","",true)==ModuleCategory.None
        &&ModuleDestructionMath.ClassifyComponent("VehicleObjectModel","ReliktERA","Relikt",true)==ModuleCategory.None,
        "1.1.0 ClassifyComponent categories & exclusions verified");

    Check(ModuleDestructionMath.ClassifyComponent("TurretBasket","basket","basket",true)==ModuleCategory.None
        &&ModuleDestructionMath.ClassifyComponent("TurretBasket","","",false)==ModuleCategory.None
        &&PartFilter.IsCoreComponent("TurretBasket","basket"),
        "turret basket carrying Carousel ammunition cannot become a loose module or fitting");
    Check(ModuleDestructionMath.IsInternalByDefault(ModuleCategory.Powertrain)
        &&ModuleDestructionMath.IsInternalByDefault(ModuleCategory.Ammo)
        &&ModuleDestructionMath.IsInternalByDefault(ModuleCategory.Interior)
        &&!ModuleDestructionMath.IsInternalByDefault(ModuleCategory.Exterior)
        &&!ModuleDestructionMath.IsInternalByDefault(ModuleCategory.Fuel),
        "1.1.0 IsInternalByDefault flags verified");

    double sExt=ModuleDestructionMath.ModuleStrength(ModuleCategory.Exterior,175.0,35.0,0.40);
    double sFuel=ModuleDestructionMath.ModuleStrength(ModuleCategory.Fuel,175.0,35.0,0.65);
    double sAmmo=ModuleDestructionMath.ModuleStrength(ModuleCategory.Ammo,175.0,35.0,0.65);
    double sInt=ModuleDestructionMath.ModuleStrength(ModuleCategory.Interior,175.0,35.0,0.65);
    double sPow=ModuleDestructionMath.ModuleStrength(ModuleCategory.Powertrain,175.0,35.0,0.85);
    Check(sExt<sFuel&&sFuel<sAmmo&&sAmmo<sInt&&sInt<sPow,
        $"1.1.0 ModuleStrength order: ext={sExt:F1} < fuel={sFuel:F1} < ammo={sAmmo:F1} < int={sInt:F1} < pow={sPow:F1}");

    double effD=ModuleDestructionMath.EffectiveBlastDistance(0.35,0.40);
    double tnt75=BlastBreachMath.TntEquivalent(75.0,false,0.0);
    double tnt152=BlastBreachMath.TntEquivalent(152.0,false,0.0);
    double tnt250=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    double ds75=BlastBreachMath.DestructionScale(1.35,tnt75);
    double ds152=BlastBreachMath.DestructionScale(1.35,tnt152);
    double ds250=BlastBreachMath.DestructionScale(1.35,tnt250);
    double d75Ext=ModuleDestructionMath.ModuleBlastDamage(ModuleCategory.Exterior,190.0,75.0,effD,0.50,20.0,ds75);
    double d75Pow=ModuleDestructionMath.ModuleBlastDamage(ModuleCategory.Powertrain,190.0,75.0,effD,0.50,20.0,ds75);
    double d152Pow=ModuleDestructionMath.ModuleBlastDamage(ModuleCategory.Powertrain,190.0,152.0,effD,0.50,20.0,ds152);
    double turStr=ModuleDestructionMath.TurretDetachStrength(320.0,0.75);
    double turD75=ModuleDestructionMath.TurretBlastDamage(190.0,75.0,effD,0.50,20.0,ds75);
    double turD250=ModuleDestructionMath.TurretBlastDamage(190.0,250.0,effD,0.50,20.0,ds250);
    Check(Math.Abs(effD-0.15)<1e-6&&d75Ext>=sExt&&d75Pow<sPow&&d152Pow>=sPow&&turD75<turStr&&turD250>=turStr,
        $"1.1.0 Blast calibration: 75mmExt={d75Ext:F1} (>={sExt:F1}), 75mmPow={d75Pow:F1} (<{sPow:F1}), 152mmPow={d152Pow:F1}, 75mmTur={turD75:F1} (<{turStr:F1}), 250mmTur={turD250:F1}");

    Check(!ModuleDestructionMath.IsModuleSupportLost(0.05,0.12)
        &&ModuleDestructionMath.IsModuleSupportLost(0.05,0.35)
        &&ModuleDestructionMath.IsModuleSupportLost(0.05,double.PositiveInfinity)
        &&!ModuleDestructionMath.IsModuleSupportLost(0.50,double.PositiveInfinity),
        "1.1.0 IsModuleSupportLost rules verified");

    double[] tInt=new[]{0.02,0.03,0.03,0.04,0.02,0.03,0.04,0.02};
    double[] tKeep=new[]{0.02,0.03,0.03,0.45,0.50,0.50,0.50,0.02}; // 4/8 = 50% >= 40%
    double[] tBlow=new[]{0.55,0.60,0.65,0.04,0.70,0.75,0.03,0.80}; // 2/8 = 25% < 40%
    Check(!ModuleDestructionMath.IsTurretSupportLost(tInt,tKeep,out _,out _)
        &&ModuleDestructionMath.IsTurretSupportLost(tInt,tBlow,out int ti,out int tn)&&ti==8&&tn==2,
        "1.1.0 IsTurretSupportLost thresholds verified");

    double accDrop=ModuleDestructionMath.TurretDecoupleAccel(CannonDetachCause.MountLost,15.0,1.0);
    double accBlast=ModuleDestructionMath.TurretDecoupleAccel(CannonDetachCause.DirectBlast,15.0,2.0);
    var kPow=ModuleDestructionMath.ComputeModuleDebrisKinematics(ModuleCategory.Powertrain,ModuleDetachCause.MountLost,new V3(0,2,0),new V3(0,2,1),true,1.0,7);
    var kExt=ModuleDestructionMath.ComputeModuleDebrisKinematics(ModuleCategory.Exterior,ModuleDetachCause.DirectBlast,new V3(0,2,0),new V3(0,2,1),true,2.0,7);
    Check(accDrop<accBlast&&accDrop>3.0&&accBlast>10.0&&VM.Len(kPow.Vel)<VM.Len(kExt.Vel)&&kPow.Vel.Y<0f&&kExt.SpinDegPerS>kPow.SpinDegPerS,
        $"1.1.0 Turret/Module kinematics: accDrop={accDrop:F1} accBlast={accBlast:F1} powV={VM.Len(kPow.Vel):F2} extV={VM.Len(kExt.Vel):F2}");
}

// ---- 1.1.2: composite/layered block detection ----
{
    Check(BlastBreachMath.IsCompositeBlockName("Composite armour plate [Solid block]")
        &&BlastBreachMath.IsCompositeBlockName("Composite armour plate [Layers] [FW75:1VPLboMw]")
        &&BlastBreachMath.IsCompositeBlockName(null,"uses ebCassette_user_2a7_side_turret")
        &&!BlastBreachMath.IsCompositeBlockName("La4 turret","regular turret armour")
        &&!BlastBreachMath.IsCompositeBlockName(null,null),
        "1.1.2 IsCompositeBlockName recognizes [Solid block], [Layers], [FW75:], and ebCassette");
}

// ---- 1.1.3/1.1.4: realistic composite breach scaling, smooth thickness-scaled blast holes & focused reach ----
{
    double tnt250=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    double bth135=BlastBreachMath.BreachThicknessScale(1.35,tnt250);
    double bth220=BlastBreachMath.BreachThicknessScale(2.20,tnt250);
    double cap220=125.0*bth220;
    Check(bth135>=1.15&&bth135<=1.40&&bth220>=1.30&&bth220<=1.60&&cap220<220.0&&cap220>150.0,
        $"1.1.3/1.1.4 BreachThicknessScale: @1.35={bth135:F2}, @2.20={bth220:F2} (cap={cap220:F1}mm -> 220mm resists, 150mm breaches)");

    double ts5=BlastBreachMath.ThicknessHoleScale(5.0);
    double ts30=BlastBreachMath.ThicknessHoleScale(30.0);
    double ts75=BlastBreachMath.ThicknessHoleScale(75.0);
    double ts150=BlastBreachMath.ThicknessHoleScale(150.0);
    Check(Math.Abs(ts5-1.0)<1e-6&&ts30<ts5&&ts75<ts30&&ts150<ts75&&ts150>=0.50&&ts150<=0.62,
        $"1.1.4 ThicknessHoleScale: 5mm={ts5:F2} > 30mm={ts30:F2} > 75mm={ts75:F2} > 150mm={ts150:F2}");

    double rb220=BlastBreachMath.BlastReachBoost(tnt250,2.20);
    double rbMax=BlastBreachMath.BlastReachBoost(40.0,3.0);
    Check(rb220>1.3&&rb220<=2.0&&rbMax<=2.0,
        $"1.1.4 Focused BlastReachBoost: @2.20={rb220:F2}, max={rbMax:F2}");

    double r5=BlastBreachMath.BreachHoleRadiusM(cap220,5.0,250.0,0.38,tnt250,2.20);
    double r30=BlastBreachMath.BreachHoleRadiusM(cap220,30.0,250.0,0.38,tnt250,2.20);
    double r50=BlastBreachMath.BreachHoleRadiusM(cap220,50.0,250.0,0.38,tnt250,1.80);
    double r75=BlastBreachMath.BreachHoleRadiusM(cap220,75.0,250.0,0.38,tnt250,2.20);
    double r120=BlastBreachMath.BreachHoleRadiusM(cap220,120.0,250.0,0.38,tnt250,1.80);
    double r150=BlastBreachMath.BreachHoleRadiusM(cap220,150.0,250.0,0.38,tnt250,2.20);
    double rFloor250=BlastBreachMath.BreachHoleRadiusM(cap220,180.0,250.0,0.38,tnt250,1.0);
    double rMaxed120=BlastBreachMath.BreachHoleRadiusM(28.8*BlastBreachMath.BreachThicknessScale(1.80,tnt250),25.5,120.0,0.38,tnt250,1.80);
    double rNormal75=BlastBreachMath.BreachHoleRadiusM(25.0,15.0,75.0,0.38,BlastBreachMath.TntEquivalent(75.0,false,0.0),1.35);
    Check(r5>=0.85&&r5>r30&&r30>r75&&r75>r150&&r50>=0.55&&r120>=0.35&&r150>=0.16&&rFloor250>=0.16&&rMaxed120>=0.30&&rNormal75<=0.25,
        $"1.1.4 Mega-TNT & normal HE holes: 75mm={rNormal75:F2}m maxed120={rMaxed120:F2}m 250@50={r50:F2}m @120={r120:F2}m @150={r150:F2}m");
}

// ---- 1.1.4: BlastShockwaveMath & AddonPlateMath ----
{
    double tnt250=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    double dZero=BlastShockwaveMath.WaveDelaySeconds(0.20,tnt250);
    double dMid=BlastShockwaveMath.WaveDelaySeconds(1.80,tnt250);
    double dFar=BlastShockwaveMath.WaveDelaySeconds(15.0,tnt250);
    double bRad=BlastShockwaveMath.ShockwaveBuckleRadiusM(0.45,tnt250);
    Check(dZero==0.0&&dMid>=0.015&&dMid<=0.20&&dFar==0.20&&bRad>=1.0&&bRad<=1.90,
        $"1.1.4 WaveDelay & BuckleRadius: d0={dZero:F3}s d1.8={dMid:F3}s dFar={dFar:F3}s buckleR={bRad:F2}m");

    bool okHeat=BlastShockwaveMath.ComputeTankImpulse(new V3(0,1,3),new V3(0,1,0),new V3(0,1,1.5f),50000,125,0.2,1.0,1.0,true,out _,out _,out _);
    bool ok75=BlastShockwaveMath.ComputeTankImpulse(new V3(0,1,2.2f),new V3(0,1,0),new V3(0,1,1.5f),50000,75,BlastBreachMath.TntEquivalent(75,false,0),1.0,1.0,false,out _,out _,out double dv75);
    bool ok250=BlastShockwaveMath.ComputeTankImpulse(new V3(0,1,2.2f),new V3(0,1,0),new V3(0,1,1.5f),50000,250,tnt250,2.5,1.0,false,out var imp250,out var ap250,out double dv250);
    double vertV=imp250.Y/50000.0;
    double arm=VM.Len(VM.Sub(ap250,new V3(0,1,0)));
    Check(!okHeat&&ok75&&dv75<0.40&&ok250&&dv250>=0.50&&dv250<=5.5&&vertV<=1.2501&&imp250.Z<0&&arm<=2.201,
        $"1.1.4 ComputeTankImpulse: heat={okHeat}, 75mm dv={dv75:F2}m/s, 250mm dv={dv250:F2}m/s (vy={vertV:F2}, arm={arm:F2}m)");

    double[] pInit=new[]{0.02,0.03,0.04,0.03,0.04};
    double[] pKeep=new[]{0.02,0.48,0.45,0.04,0.04}; // 3/5 = 60% >= 38%
    double[] pLost=new[]{0.55,0.60,0.50,0.04,0.58}; // 1/5 = 20% < 38%
    bool keepLost=AddonPlateMath.IsAddonSupportLost(pInit,pKeep,out int si1,out int sn1);
    bool lostLost=AddonPlateMath.IsAddonSupportLost(pInit,pLost,out int si2,out int sn2);
    Check(!keepLost&&si1==5&&sn1==3&&lostLost&&si2==5&&sn2==1,
        $"1.1.4 IsAddonSupportLost: keep={sn1}/{si1}, lost={sn2}/{si2}");
}

// ---- 1.1.5: APHE detonation support + combined penetration hole & forged crater dent ----
{
    double aphe250Breach=BlastBreachMath.EffectiveBreachMm("aphe",250,true,0.0,20.0);
    double aphe75Breach=BlastBreachMath.EffectiveBreachMm("aphe",75,true,0.0,20.0);
    double aphe250Tnt=BlastBreachMath.TntEquivalent(250,true,0.0,"aphe");
    double he250Tnt=BlastBreachMath.TntEquivalent(250,true,500.0,"he");
    Check(aphe250Breach>55.0&&aphe75Breach>4.0&&aphe75Breach<8.0&&aphe250Tnt>3.5&&aphe250Tnt<6.0&&Math.Abs(he250Tnt-12.5)<1e-6,
        $"1.1.5 APHE telemetry fallback: 250mm breach={aphe250Breach:F1}mm (tnt={aphe250Tnt:F2}), 75mm={aphe75Breach:F1}mm, HE250={he250Tnt:F2}");

    double rAphe250=PenetrationHoleMath.ComputeHoleRadiusM(250,14.0,60.0,false);
    Check(rAphe250>0.14&&rAphe250<=0.22,
        $"1.1.5 ComputeHoleRadiusM 250mm APHE: R={rAphe250*1000:F1}mm (>140mm clamp, <=220mm)");

    var k250=PenetrationHoleMath.ClassifyHole(250,14.0,false);
    var kHeat=PenetrationHoleMath.ClassifyHole(6,0.4,false);
    var kRod=PenetrationHoleMath.ClassifyHole(26,9.0,false);
    bool ok250=PenetrationHoleMath.ComputeEntryCraterDent(k250,250,14.0,80.0,rAphe250,28.0,1.45,out double cDepth,out double cRad,out double cLip);
    bool okHeat=PenetrationHoleMath.ComputeEntryCraterDent(kHeat,6,0.4,80.0,0.025,28.0,1.45,out _,out _,out _);
    bool okRod=PenetrationHoleMath.ComputeEntryCraterDent(kRod,26,9.0,80.0,0.032,28.0,1.45,out _,out _,out _);
    Check(ok250&&cDepth>=20.0&&cRad>=0.35&&cLip>0.4&&!okHeat&&!okRod,
        $"1.1.5 ComputeEntryCraterDent: 250mm depth={cDepth:F1}mm R={cRad:F2}m lip={cLip:F2}, heat={okHeat}, rod={okRod}");

    // Combined PunchChannel + DentField.ApplyRich crater on a subdivided flat plate
    var cVerts=new List<V3>();
    var cTris=new List<int>();
    int gridN=24;float halfW=1.2f;
    for(int iy=0;iy<=gridN;iy++)
        for(int ix=0;ix<=gridN;ix++)
            cVerts.Add(new V3(-halfW+2f*halfW*ix/gridN,-halfW+2f*halfW*iy/gridN,0f));
    for(int iy=0;iy<gridN;iy++)
        for(int ix=0;ix<gridN;ix++)
        {
            int v0=iy*(gridN+1)+ix,v1=v0+1,v2=v0+(gridN+1),v3=v2+1;
            cTris.Add(v0);cTris.Add(v1);cTris.Add(v2);
            cTris.Add(v1);cTris.Add(v3);cTris.Add(v2);
        }
    var cCell=new int[cTris.Count/3];
    var smC=new SubdivMesh(cVerts.ToArray(),null,null,null,null,null,new[]{cTris.ToArray()},null,new[]{cCell},null,0.20);
    var brkC=new HashSet<int>();
    int punchedC=HolePunch.PunchChannel(smC,new V3(0,0,0),new V3(0,0,1),rAphe250,0.1,0.1,0.1,PlateSide.Whole,999,brkC,12345u,out _,out _);
    brkC.Add(999);
    smC.Alive=new List<bool>(CellMask.AliveVertices(smC.FlatBasis.Length,smC.FlatTris,smC.FlatTriCell!,c=>brkC.Contains(c)));
    var cEv=new DentEvent(new V3(0,0,0),new V3(0,0,1),cDepth/1000.0,cRad,PlateSide.Whole,DentStyle.Kinetic,new V3(0,0,1),0.08,cLip,0.0,777u);
    int cMoved=DentField.ApplyRich(cEv,smC,null);
    bool holeHasDead=smC.Alive.Contains(false);
    double maxZIn=0,minZOut=0;
    for(int i=0;i<smC.Basis.Count;i++)
    {
        if(!smC.Alive[i])continue;
        if(smC.Disp[i].Z>maxZIn)maxZIn=smC.Disp[i].Z;
        if(smC.Disp[i].Z<minZOut)minZOut=smC.Disp[i].Z;
    }
    Check(punchedC>0&&holeHasDead&&cMoved>10&&maxZIn>0.005&&minZOut<-0.002,
        $"1.1.5 Combined Hole+Crater mesh: punched={punchedC}, moved={cMoved}, dishIn={maxZIn*1000:F1}mm, rimOut={minZOut*1000:F1}mm");
}

// ---- 1.1.6: Grounded shockwave hull impulse bounds ----
{
    double tnt250g=BlastBreachMath.TntEquivalent(250.0,true,500.0);
    bool okG=BlastShockwaveMath.ComputeTankImpulse(new V3(0,2.2f,2.2f),new V3(0,1,0),new V3(0,2.2f,1.5f),40000,250,tnt250g,2.8,1.0,false,out var impG,out var apG,out double dvG);
    double vertVg=impG.Y/40000.0;
    double armG=VM.Len(VM.Sub(apG,new V3(0,1,0)));
    Check(okG&&dvG<=3.201&&vertVg<=0.5501&&armG<=1.501,
        $"1.1.6 Grounded ComputeTankImpulse: dv={dvG:F2}m/s (vy={vertVg:F2}, arm={armG:F2}m)");
}

// One hull mesh can contain the hit skin, its reverse face, and a shielded lower glacis.
{
    V3[] face(float z)=>new[]{new V3(-0.02f,-0.02f,z),new V3(0,0.02f,z),new V3(0.02f,-0.02f,z)};
    var shell=new SubdivMesh(face(0).Concat(face(0.005f)).Concat(face(0.22f)).ToArray(),null,null,null,null,null,
        new[]{new[]{0,1,2,3,5,4,6,7,8}},null,null,null,0.25);
    var axis=new V3(0,0,1);
    double limit=BlastSkin.WallReach(5,1);
    var accel=new TriAccel();
    bool Shielded(float z,Func<int,bool>? alive=null)=>BlastOcclusion.SegmentBlocked(accel,shell.FlatBasis,shell.FlatTris,
        shell.TopologyVersion,new V3(0,0,-0.08f),new V3(0,0,z),0.003,0.005,alive);
    Check(!Shielded(0)&&Shielded(0.22f)&&!Shielded(0.22f,i=>i==2),"the same hull blocks blast LOS until a real opening exists");
    int lostFaces=HolePunch.Punch(shell,default,axis,0.44,PlateSide.Whole,HoleMath.HoleIdBase,new HashSet<int>(),1,out _,out _,limit);
    Check(lostFaces==2,"5 mm upper plate tears on both faces without cutting the shielded lower plate in the same mesh");
    var shock=new DentEvent(default,axis,0.125,1.04,PlateSide.Whole,DentStyle.Blast,axis,0.005,0,0,1,limit);
    Check(DentField.ApplyRich(shock,shell)==6&&VM.Len(shell.Disp[6])==0,"buckling stays on the struck wall");
    var loose=BlastSkin.HeatDent(39,0.375,125,0);
    var close=BlastSkin.HeatDent(39,0.375,125,0.74);
    Check(loose.DepthMm==8&&loose.RadiusM==0.125&&close.DepthMm is >3 and <4,"125 mm HEAT has a local shallow dent, reduced again by nearby backing");
    Check(BlastSkin.HeatDent(1,0.06,125,0)==(1,0.06),"small HEAT dents never grow to the cap");
    Check(BlastSkin.HeatContact("heat",true,true,true,true,0)&&BlastSkin.HeatContact("heat",false,false,false,true,.005),
        "Embedded HEAT and a contact-only explosion on a solid block leave a closed scorch");
    Check(!BlastSkin.HeatContact("heat",true,true,false,true,0)&&!BlastSkin.HeatContact("heat",true,false,true,true,0)
        &&!BlastSkin.HeatContact("heat",false,false,false,true,.03)&&!BlastSkin.HeatContact("hesh",false,false,false,true,0),
        "No second impact on a perforation, adjacent plate or unrelated explosion");
    var scar=GlowRingMeshBuilder.BuildContactScorch(default,axis,VM.Mul(axis,-1),.031,.003);
    Check(VM.Len(scar.Verts[0])<.003&&scar.Verts.All(v=>VM.Dot(v,axis)<0)&&scar.Verts.Any(v=>VM.Len(v)>.14),
        "The contact mark covers the centre, faces out and extends beyond the crater");
    Check(BlastSkin.MatchesHeMark(default,axis,112,112,125)&&BlastSkin.MatchesHeMark(new V3(0,0,0.7f),axis,125,112,125),
        "HE carrier and nominal calibre marks match on the 20 mm skin and across the gap");
    Check(!BlastSkin.MatchesHeMark(default,axis,6,112,125)&&!BlastSkin.MatchesHeMark(new V3(0.2f,0,0.3f),axis,125,112,125)
        &&!BlastSkin.MatchesHeMark(new V3(0,0,-0.5f),axis,112,112,125),"ignore HEAT jets, nearby shots and marks behind the source");
}

// The front edge of the T-72B cassette stops short of the end of the upper plate.
{
    var axis=new V3(0,0,1);
    var covered=new V3(0,0.28f,0);
    var freeEdge=new V3(0,-0.28f,0);
    BackingSamples Patch(float z,Mat4? transform=null)
    {
        var b=new BackingSamples(default,axis,0.005,0.44,transform);
        b.Sample(Mat4.Identity(),new TriAccel(),new[]{new V3(-1,-0.10f,z),new V3(1,-0.10f,z),new V3(0,1,z)},
            new[]{0,1,2},1,null);
        return b;
    }
    var lip=Patch(0.0271f);
    lip.CassetteMm=291.7;
    lip.SetBreach(36);
    Check(lip.LipOnly&&lip.LocalTear(0.43,default)==0&&lip.LocalTear(0.43,covered)==0
        &&lip.LocalTear(0.43,freeEdge)>0&&lip.MaxTear(0.43)<0.26,
        "UFP edge shot only permits tearing on the unsupported lip");
    var testVerts=new List<V3>();
    for(int y=-40;y<=40;y++)
    {
        float m=y/100f;
        testVerts.AddRange(new[]{new V3(-0.002f,m,0),new V3(0.002f,m,0),new V3(0,m+0.001f,0)});
    }
    var strip=new SubdivMesh(testVerts.ToArray(),null,null,null,null,null,new[]{Enumerable.Range(0,testVerts.Count).ToArray()},null,null,null,0.1);
    int lipCount=HolePunch.Punch(strip,default,axis,0.43,PlateSide.Whole,HoleMath.HoleIdBase,new HashSet<int>(),7,out int left,out int totalStrip,0.01,lip);
    Check(lipCount>0&&lipCount+left==totalStrip&&Enumerable.Range(0,totalStrip).Where(i=>strip.FlatTriCell![i]==HoleMath.HoleIdBase)
        .All(i=>testVerts[i*3].Y< -0.10f&&testVerts[i*3].Y> -0.36f),"partial tear keeps centre and backed triangles intact");
    lip.SetBreach(300);
    Check(!lip.LipOnly&&lip.LocalTear(0.43,default)>0,"overmatched backing permits a centre breach");
    var upperBacking=Patch(0.0272f);
    Check(Math.Abs(upperBacking.Support-0.273)<0.001&&upperBacking.LocalTear(0.44,covered)<0.29&&upperBacking.LocalTear(0.44,freeEdge)==0.44,
        "22.2 mm gap leaves an asymmetric tear with the uncovered edge free");
    var field=new DentField(new[]{covered,freeEdge},null,0.3);
    var dent=new DentEvent(default,axis,0.0975,0.841,PlateSide.Whole,DentStyle.Blast,axis,0.005,0,0,1){Backing=upperBacking};
    field.ApplyRich(dent);
    Check(Math.Abs(field.Disp[0].Z-0.0322)<0.0001&&field.Disp[1].Z>0.07,
        "upper plate stops at the backing allowance while the exposed edge buckles");
    field.ApplyRich(dent);
    Check(field.Disp[0].Z<0.0323&&field.Disp[1].Z>0.14,"repeated hits cannot stack inward movement through the cassette");
    Check(Patch(0.0272f,Mat4.Reflection(0,1,0,0,0,0)).LocalTear(0.44,covered)==0.44,
        "a mirrored panel follows the same world-space coverage");
    var distant=Patch(0.2622f);
    Check(!distant.HasBacking&&distant.LocalTear(0.44,covered)==0.44&&distant.LimitInward(covered,default,axis).Z==1,
        "a 257.2 mm gap leaves the original deformation intact");
    var touching=Patch(0.005f);
    var face=new SubdivMesh(new[]{new V3(-0.02f,0.2f,0),new V3(0,0.22f,0),new V3(0.02f,0.2f,0),
        new V3(-0.02f,-0.2f,0),new V3(0,-0.22f,0),new V3(0.02f,-0.2f,0)},null,null,null,null,null,
        new[]{new[]{0,1,2,3,4,5}},null,null,null,0.25);
    var lost=HolePunch.Punch(face,default,axis,0.44,PlateSide.Whole,HoleMath.HoleIdBase,new HashSet<int>(),1,out _,out _,0.01,touching);
    Check(lost==1&&face.FlatTriCell![1]==HoleMath.HoleIdBase,"only the unsupported lip is cut at equal radial distance");
}

// Composite backing is sampled from the rear of the skin, along its normal.
{
    bool Close(double x,double y)=>Math.Abs(x-y)<0.0001;
    BackingSamples SampleAt(float z,float half=1,Func<int,bool>? alive=null,Mat4? transform=null)
    {
        var v=new[]{new V3(-half,-half,z),new V3(-half,half,z),new V3(half,half,z),new V3(half,-half,z)};
        var tri=new[]{0,1,2,0,2,3};
        var field=new BackingSamples(default,new V3(0,0,1),0.020,0.30);
        field.Sample(transform??Mat4.Identity(),new TriAccel(),v,tri,0,alive);
        field.CassetteMm=130;
        return field;
    }
    double SupportAt(float z,float half=1,Func<int,bool>? alive=null,Mat4? transform=null)
        =>SampleAt(z,half,alive,transform).Support;
    Check(SampleAt(0.020f).HoldsSkin(36)&&SampleAt(0.010f).HoldsSkin(36),
        "HE leaves a continuous outer surface over a touching or overlapping cassette");
    Check(SampleAt(0.0422f).HoldsSkin(36)&&SampleAt(0.0472f).HoldsSkin(36),
        "full UFP coverage holds the skin across the measured 22.2 and 27.2 mm gaps");
    Check(!SampleAt(0.050f).HoldsSkin(36)&&!SampleAt(0.3f).HoldsSkin(36)
        &&!SampleAt(0.02f,0.04f).HoldsSkin(36)&&!SampleAt(0.02f,1,_=>false).HoldsSkin(36),
        "spaced, partial and destroyed backing allow tears");
    var thin=new BackingSamples(default,new V3(0,0,1),0.005,0.44);
    thin.Sample(Mat4.Identity(),new TriAccel(),new[]{new V3(-1,-1,0.0271f),new V3(0,1,0.0271f),new V3(1,-1,0.0271f)},new[]{0,1,2},1,null);
    var push=new V3(0,0,0.1f);
    var first=thin.LimitInward(default,default,push);
    Check(Close(first.Z,0.0251)&&Close(thin.LimitInward(default,first,push).Z,first.Z),
        "repeated hits on the 5 mm UFP keep the skin in front of the cassette");
    Check(Close(SampleAt(0.010f).LimitInward(default,default,push).Z,0.008),
        "overlap limits travel to the actual clearance at the outer surface");
    Check(!SampleAt(0.020f).HoldsSkin(130)&&!SampleAt(0.020f).HoldsSkin(160),
        "a blast capable of breaching the cassette can still open the outer layer");
    Check(Close(SupportAt(0.010f),1)&&Close(SupportAt(0.020f),1)&&Close(SupportAt(0.025f),1),"overlap, contact, 5 mm gap");
    Check(Close(SupportAt(0.030f),0.8)&&Close(SupportAt(0.040f),0.4),"10 and 20 mm gap taper");
    Check(Close(SupportAt(0.050f),0)&&SupportAt(0.15f)==0&&SupportAt(-0.02f)==0,"spaced and forward armour");
    Check(SupportAt(0.02f,0.04f) is >0 and <1&&SupportAt(0.02f,1,_=>false)==0,"partial coverage and missing backing");
    Check(Close(SupportAt(-0.02f,1,null,Mat4.Reflection(0,0,1,0,0,0)),1),"mirrored backing");
    var scaled=new Mat4(new float[]{1,0,0,0, 0,1,0,0, 0,0,2,0, 0,0,0,1});
    Check(Close(SupportAt(0.06f,1,null,scaled),0.8),"measure the gap in world units on a scaled cassette");
    var adjacent=new Mat4(new float[]{1,0,0,0.12f, 0,1,0,0, 0,0,1,0, 0,0,0,1});
    Check(SupportAt(0.02f,0.08f,null,adjacent)==0,"a cassette beside the impact cannot protect the centre");
    Check(BlastSkin.CanSupport("he",20)&&BlastSkin.CanSupport("hesh",20)
        &&!BlastSkin.CanSupport("he",61)&&BlastSkin.CanSupport("heat",20)
        &&!BlastSkin.CanSupport("aphe",20)&&!BlastSkin.CanSupport("",20),"HE, HESH and HEAT dents probe backing independently of skin perforation");
    var gapProbe=new BackingSamples(default,new V3(0,0,1),0.020,0.19);
    void ProbeAt(float z)=>gapProbe.Sample(Mat4.Identity(),new TriAccel(),
        new[]{new V3(-1,-1,z),new V3(0,1,z),new V3(1,-1,z)},new[]{0,1,2},0,null);
    Check(!double.IsFinite(gapProbe.CenterGapMm),"no false contact when backing is missing");
    ProbeAt(0.75f);
    Check(Close(gapProbe.CenterGapMm,730)&&gapProbe.Support==0,"report distant gap without supporting the skin");
    ProbeAt(0.02f);
    ProbeAt(0.25f);
    Check(Close(gapProbe.CenterGapMm,0)&&gapProbe.Support==1,"report nearest backing independently of plate order");
    Check(BlastSkin.TearRadius(0.4,0)==0.4&&BlastSkin.TearRadius(0.4,1)<0.2
        &&BlastSkin.TearRadius(0.4,1)>0&&BlastSkin.TearRadius(0.4,0.5)>BlastSkin.TearRadius(0.4,1),"backing controls visible tear");
}
{
    // Equal-area halves with one half split into four triangles. A mirrored face is independent.
    var v=new[]{new V3(0,0,0),new V3(1,0,0),new V3(0,1,0),new V3(1,1,0),
        new V3(0.5f,0,0),new V3(0,0.5f,0),new V3(0.5f,0.5f,0)};
    var smArea=new SubdivMesh(v,null,null,null,null,null,new[]{new[]{0,4,5,4,1,6,5,6,2,4,6,5},new[]{1,3,2,0,1,2}},
        null,new[]{new[]{1,1,1,1},new[]{2,3}},new[]{new byte[]{1,1,1,1},new byte[]{1,2}},0.1);
    var lost=new HashSet<int>{1};
    var area=BlastSkin.Surface(smArea,PlateSide.Original,lost,Mat4.Identity());
    Check(area.Total==1&&area.Remaining==0.5&&!area.Collapses(15,0),"80% of triangles lost but only 50% of area");
    lost.Add(2);
    Check(BlastSkin.Surface(smArea,PlateSide.Original,lost,Mat4.Identity()).Collapses(15,1)
        &&!BlastSkin.Surface(smArea,PlateSide.Mirror,lost,Mat4.Identity()).Collapses(15,0),"cumulative loss, fully removed and mirrored sides");
    var remnant=new BlastSkin.SurfaceArea(2,0.3);
    Check(remnant.Collapses(15,0)&&!remnant.Collapses(15,1)&&!remnant.Collapses(100,0),"backing retains a torn remnant and protects thick hulls");
}
{
    // Same 1.2 x 0.48 m front panel and blast with and without a touching cassette.
    BlastSkin.SurfaceArea Tear(double support)
    {
        var skin=new SubdivMesh(new[]{new V3(-0.6f,0,-0.24f),new V3(-0.6f,0,0.24f),
            new V3(0.6f,0,0.24f),new V3(0.6f,0,-0.24f)},null,null,null,null,null,
            new[]{new[]{0,1,2,2,3,0}},null,null,null,0.2);
        var normal=new V3(0,1,0);
        double r=BlastSkin.TearRadius(0.5,support);
        double scale=Math.Max(1,r/0.4),sub=r+0.75*0.22*Math.Sqrt(scale);
        LocalSubdiv.RefineGraded(skin,default,sub,normal,DentMath.NormalReach(sub),0.065*scale,0.036*scale,5,20000,PlateSide.Whole,null);
        var lost=new HashSet<int>();
        HolePunch.Punch(skin,default,normal,r,PlateSide.Whole,HoleMath.HoleIdBase,lost,2654435761u,out _,out _);
        lost.Add(HoleMath.HoleIdBase);
        return BlastSkin.Surface(skin,PlateSide.Whole,lost,Mat4.Identity());
    }
    var free=Tear(0);
    var backed=Tear(1);
    Check(Math.Abs(free.Total-0.576)<1e-5&&Math.Abs(backed.Total-free.Total)<1e-5,"adaptive subdivision preserves measured surface");
    Check(free.Collapses(15,0)&&!backed.Collapses(15,1)&&backed.Remaining>0.75*backed.Total&&backed.Remaining<backed.Total,
        $"free skin collapses, backed skin has a local tear (remaining {free.Remaining/free.Total:P1} vs {backed.Remaining/backed.Total:P1})");
}
Console.WriteLine($"SUMMARY {pass} PASS, {fail} FAIL");
return fail==0?0:1;

sealed class FlatGround:IGround
{
    public double Y;public bool Slab;
    public bool Cast(V3 from,V3 to,out V3 point,out V3 normal,out double fraction)
    {
        point=to;normal=new V3(0,1,0);fraction=1;
        bool cross=Slab?to.Y<=Y:(from.Y>Y&&to.Y<=Y);
        if(!cross)return false;
        fraction=from.Y==to.Y?1:(from.Y-Y)/(from.Y-to.Y);point=new V3(from.X+(to.X-from.X)*(float)fraction,(float)Y,from.Z+(to.Z-from.Z)*(float)fraction);return true;
    }
}
