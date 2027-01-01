using System.Text.Json;
namespace SprocketExpandedBallistics;

internal static class DartLightTests
{
    internal static void Run(Action<bool,string> check)
    {
        float Width(float range,float fov=5,float age=.1f,float dot=1,bool hit=false)
            =>DartLight.Width(range,fov,1080,age,dot,hit);
        foreach(int distance in DartReadout.Ranges.Skip(1))
        {
            float w=Width(distance);
            float pixels=w*1080/(2*distance*MathF.Tan(5*MathF.PI/360));
            check(w is >0 and <=2.4f&&pixels>=9.8f,"tracer size at 12× and "+distance+" m");
            check(Width(distance,dot:-1)==0&&Width(distance,dot:0)==0,"hidden to the front and side");
            check(Width(distance,age:.01f)==0&&Width(distance,age:4)==0,"ignition and burnout");
            check(Width(distance,age:.08f,hit:true)<Width(distance,age:0,hit:true)||distance<=700,"flash fades");
        }
        check(Width(700,hit:true)==0&&Width(3000,hit:true)>0&&Width(3000,age:.16f,hit:true)==0,"distant flash only");
        check(Width(3000,60)>0&&Width(4001)==0&&Width(float.NaN)==0&&Width(1000,float.NaN)==0,"cutoff and invalid camera");
        if(Environment.GetEnvironmentVariable("EB_FORENSIC_SESSION") is not {} path)return;
        using var session=JsonDocument.Parse(File.ReadAllText(path));
        var shots=session.RootElement.GetProperty("shots").Deserialize<CombatReportShot[]>(new JsonSerializerOptions{PropertyNameCaseInsensitive=true})!;
        foreach(var shot in shots)
        {
            var m=CombatForensics.Build(shot);
            check(m.ShotLine.Contains(shot.Profile)&&!m.ShotLine.Contains(" Layers: "),"compact shot label");
            check(!m.Headline.Contains("Perforation of the protective envelope"),"plain-language outcome");
            Console.WriteLine($"{m.Number}  {m.ShotLine}  {m.Headline}  {m.Initial:0.#} / {m.Protection.EntryMm:0.#} / {m.Residual:0.#}");
        }
    }
}
