using System.Numerics;
using System.Globalization;

namespace SprocketSmokeLaunchers;

// Store integer units so blueprints round-trip independently of the editor locale.
public readonly record struct Launcher(int Count, int Spread, int IntervalMs, int Speed, int Elevation)
{
    public static readonly Launcher Default = new(3, 24, 0, 15, 45);
    public bool Valid => Count is >= 1 and <= MaxTubes && Spread is >= 0 and <= 120 &&
        IntervalMs is >= 0 and <= 1000 && Speed is >= 5 and <= 22 && Elevation is >= 20 and <= 65 &&
        Columns is >= 1 and <= MaxTubes && GapMm is >= 0 and <= 300 && RowGapMm is >= 0 and <= 300 &&
        LengthMm is >= 100 and <= 800 && DiameterMm is >= 30 and <= 200;

    public int Columns { get; init; } = MaxTubes;
    public int GapMm { get; init; } = 15;
    public int RowGapMm { get; init; } = 60;
    public int LengthMm { get; init; } = 280;
    public int DiameterMm { get; init; } = 90;
    public bool HidePlate { get; init; } = false;
    private const string NaturalOrder = "01234567";
    private string Order { get; init; } = NaturalOrder;

    public const int MaxTubes = 8;
    // A null angle follows the bank. Retain hidden tubes when shrinking the bank.
    public readonly record struct Aim(int? Pitch = null, int? Yaw = null, int? WaitMs = null);
    private readonly record struct Aims(Aim A, Aim B, Aim C, Aim D, Aim E, Aim F, Aim G, Aim H);
    private Aims Overrides { get; init; } = default;

    public Aim GetAim(int i) => i switch
    {
        0 => Overrides.A, 1 => Overrides.B, 2 => Overrides.C, 3 => Overrides.D,
        4 => Overrides.E, 5 => Overrides.F, 6 => Overrides.G, 7 => Overrides.H,
        _ => throw new ArgumentOutOfRangeException(nameof(i))
    };

    public Launcher WithAim(int i, Aim aim)
    {
        if (aim.Pitch is < 0 or > 90 || aim.Yaw is < -180 or > 180 || aim.WaitMs is < 0 or > 5000)
            throw new ArgumentOutOfRangeException(nameof(aim));
        var next = i switch
        {
            0 => Overrides with { A=aim }, 1 => Overrides with { B=aim },
            2 => Overrides with { C=aim }, 3 => Overrides with { D=aim },
            4 => Overrides with { E=aim }, 5 => Overrides with { F=aim },
            6 => Overrides with { G=aim }, 7 => Overrides with { H=aim },
            _ => throw new ArgumentOutOfRangeException(nameof(i))
        };
        return this with { Overrides=next };
    }

    public string Save()
    {
        var common = FormattableString.Invariant($"{Count}:{Spread}:{IntervalMs}:{Speed}:{Elevation}");
        var fields = new string[MaxTubes];
        for (int i=0; i<MaxTubes; i++)
        {
            var aim = GetAim(i);
            fields[i] = FormattableString.Invariant($"{aim.Pitch},{aim.Yaw},{aim.WaitMs}");
        }
        var layout = FormattableString.Invariant($"{Columns}:{GapMm}:{RowGapMm}:{LengthMm}:{DiameterMm}:{(HidePlate?1:0)}:{Order}");
        return "3:" + common + ":" + string.Join(":",fields) + ":" + layout;
    }

    public static Launcher Load(string? value)
    {
        if (value == null || value.Length > 256) return Default;
        var fields = value.Split(':');
        const int layout = 6 + MaxTubes;
        bool v3 = fields[0] == "3";
        if (fields.Length != (fields[0] switch { "1"=>6, "2"=>layout, "3"=>layout+7, _=>-1 })) return Default;
        Span<int> n = stackalloc int[5];
        for (int i = 0; i < n.Length; i++)
            if (!int.TryParse(fields[i+1], NumberStyles.None, CultureInfo.InvariantCulture, out n[i])) return Default;
        var result = new Launcher(n[0], n[1], n[2], n[3], n[4]);
        if (!result.Valid) return Default;
        if (fields[0]=="1") return result;
        if (v3)
        {
            for (int i=0; i<n.Length; i++)
                if (!int.TryParse(fields[layout+i],NumberStyles.None,CultureInfo.InvariantCulture,out n[i])) return Default;
            string order=fields[layout+6];
            if (fields[layout+5] is not ("0" or "1") || order.Length!=MaxTubes || !NaturalOrder.All(order.Contains)) return Default;
            result=result with { Columns=n[0], GapMm=n[1], RowGapMm=n[2], LengthMm=n[3], DiameterMm=n[4],
                HidePlate=fields[layout+5]=="1", Order=order };
            if (!result.Valid) return Default;
        }
        for (int i=0; i<MaxTubes; i++)
        {
            var pair = fields[6+i].Split(',');
            if (pair.Length != (v3 ? 3 : 2)) return Default;
            int? pitch=null, yaw=null;
            if (pair[0].Length>0)
            {
                if (!int.TryParse(pair[0],NumberStyles.None,CultureInfo.InvariantCulture,out int p) || p>90) return Default;
                pitch=p;
            }
            if (pair[1].Length>0)
            {
                if (!int.TryParse(pair[1],NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int y) || y is < -180 or > 180) return Default;
                yaw=y;
            }
            int? wait=null;
            if (v3 && pair[2].Length>0)
            {
                if (!int.TryParse(pair[2],NumberStyles.None,CultureInfo.InvariantCulture,out int ms) || ms>5000) return Default;
                wait=ms;
            }
            result=result.WithAim(i,new Aim(pitch,yaw,wait));
        }
        return result;
    }

    public float Heading(int i) => GetAim(i).Yaw ?? (Count == 1 ? 0f : (i / (Count - 1f) - .5f) * Spread);
    public int Pitch(int i) => GetAim(i).Pitch ?? Elevation;
    // A permutation of physical tube IDs. Skip hidden tubes without losing their positions.
    public int TubeAt(int position)
    {
        foreach (char id in Order)
            if (id-'0'<Count && position--==0) return id-'0';
        throw new ArgumentOutOfRangeException(nameof(position));
    }
    public int PositionOf(int tube)
    {
        for (int i=0; i<Count; i++) if (TubeAt(i)==tube) return i;
        throw new ArgumentOutOfRangeException(nameof(tube));
    }
    public Launcher SwapInto(int tube,int position)
    {
        if (tube<0 || tube>=Count) throw new ArgumentOutOfRangeException(nameof(tube));
        var ids=Order.ToCharArray();
        int a=Order.IndexOf((char)('0'+tube)), b=Order.IndexOf((char)('0'+TubeAt(position)));
        (ids[a],ids[b])=(ids[b],ids[a]);
        return this with { Order=new string(ids) };
    }
    public int WaitBefore(int tube) => GetAim(tube).WaitMs ?? (TubeAt(0)==tube ? 0 : IntervalMs);
    public float Delay(int tube)
    {
        int elapsed=0;
        for (int i=0; i<Count; i++)
        {
            int id=TubeAt(i);
            elapsed+=WaitBefore(id);
            if (id==tube) return elapsed/1000f;
        }
        throw new ArgumentOutOfRangeException(nameof(tube));
    }

    public float Length => LengthMm*.001f;
    public float Radius => DiameterMm*.0005f;
    public float Bore => DiameterMm/1200f;
    public int Rows => (Count+Columns-1)/Columns;
    private float Across => (DiameterMm+GapMm)*.001f;
    private float Depth => (DiameterMm+RowGapMm)*.001f;
    public static readonly Vector3 Right = new(.8660254f, 0, -.5f);
    public static readonly Vector3 Forward = new(.5f, 0, .8660254f);
    // Swing the parent frame onto the hit plane, then apply the player's
    // rotation about its normal. Projecting parent up onto a nearly flat roof
    // can reverse heading when crossing the native .99 alignment threshold.
    internal static Quaternion MountRotation(Quaternion parent,Vector3 normal,float degrees)
    {
        var local=Vector3.Normalize(Vector3.Transform(normal,Quaternion.Inverse(parent)));
        var axis=Vector3.Cross(Vector3.UnitY,local);
        float length=axis.Length();
        var tilt=length>1e-6f
            ? Quaternion.CreateFromAxisAngle(axis/length,MathF.Atan2(length,local.Y))
            : local.Y<0 ? Quaternion.CreateFromAxisAngle(Vector3.UnitX,MathF.PI) : Quaternion.Identity;
        var spin=Quaternion.CreateFromAxisAngle(Vector3.UnitY,degrees*(MathF.PI/180));
        return Quaternion.Normalize(parent*tilt*spin);
    }
    public Vector3 Base(int i)
    {
        if (i<0 || i>=Count) throw new ArgumentOutOfRangeException(nameof(i));
        int row=i/Columns, width=Math.Min(Columns,Count-row*Columns);
        return Right*((i%Columns-(width-1)*.5f)*Across) + Forward*(((Rows-1)*.5f-row)*Depth)
            + Vector3.UnitY*(Radius+.02f);
    }
    public Vector3 Axis(int i)
    {
        if (i < 0 || i >= Count) throw new ArgumentOutOfRangeException(nameof(i));
        float yaw = (30 + Heading(i)) * MathF.PI / 180, pitch = Pitch(i) * MathF.PI / 180;
        return new(MathF.Sin(yaw)*MathF.Cos(pitch), MathF.Sin(pitch), MathF.Cos(yaw)*MathF.Cos(pitch));
    }
    public Vector3 Muzzle(int i) => Base(i) + Axis(i) * (Length + TriLauncherGeometry.MuzzleClearance);

    public const int Segments = 32;
    public void Build(List<Vector3> vertices, List<int> indices)
    {
        var mesh = new LauncherMesh(vertices,indices);
        for (int i=0; i<Count; i++)
            mesh.Barrel(Base(i),Axis(i),Length,Radius,Bore*.5f);
        if (!HidePlate)
        {
            mesh.Frame(this,Across,Depth);
            for (int i=0; i<Count; i++)
                mesh.Holder(Base(i),Axis(i),Length,Radius);
        }
    }
}

public static class SmokeScreen
{
    // Finite segment against an ellipsoid centred on the rendered cloud.
    public static bool Blocks(Vector3 eye, Vector3 target, Vector3 center, float age)
    {
        // A narrow source jet is not cover. Track the spreading opaque core,
        // excluding the transparent wisps above and outside the screen.
        float density = SmokeRules.Opacity(age)*Math.Clamp((age-.8f)/.58f,0,1);
        if (density < .25f) return false;
        float radius=.21f+3.46f*(1-MathF.Exp(-1.6f*age))+.064f*age;
        var radii = new Vector3(radius,3.35f,radius) * MathF.Sqrt(density);
        var a = (eye-center)/radii;
        var d = (target-eye)/radii;
        float length = d.LengthSquared();
        if (!(length > 0)) return false;
        float t = Math.Clamp(-Vector3.Dot(a,d)/length,0,1);
        return (a+t*d).LengthSquared() < 1;
    }
}
