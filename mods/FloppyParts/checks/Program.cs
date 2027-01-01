using System.Numerics;
using SprocketFloppyParts;

foreach (var motion in new[] { MotionProfile.Cloth, MotionProfile.Rubber })
{
    var rest = new[] { Vector3.Zero, Vector3.UnitX * 0.3f, Vector3.UnitY * 0.2f };
    var pins = new PinResult(new[] { true, true, true }, new[] { 0, 1, 2 }, rest,
        new float[3], false, 3, 3);
    var solver = new XpbdClothSolver(motion, rest, Enumerable.Repeat(Vector3.UnitZ, 3).ToArray(),
        new[] { 0, 1, 2 }, Array.Empty<SheetEdge>(), Array.Empty<BendingPair>(), new int[3], 1, pins, Vector3.One);
    var output = new Vector3[3];
    var frames = Enumerable.Repeat(Matrix4x4.Identity, 3).ToArray();
    void Tick() => solver.Step(1f / 60, 0, frames, 0.62f, 0.35f, 0, 35, 4, output);
    void Check(int i, float offset, string test)
    {
        float error = Vector3.Distance(output[i], rest[i] + offset * Vector3.UnitX);
        if (!(error < 0.001f)) throw new Exception($"{motion} {test} error {error} m");
    }

    solver.ResetToRest(frames, output);
    frames[1] = Matrix4x4.CreateTranslation(0.1f, 0, 0);
    Tick();
    Check(1, 0.1f, "normal articulation");
    for (int step = 1; step <= 24; step++)
    {
        frames[0] = Matrix4x4.CreateTranslation(step * 0.25f, 0, 0);
        frames[2] = Matrix4x4.CreateTranslation(step * 0.25f + 0.05f, 0, 0);
        Tick();
    }
    Check(0, 0, "carrier");
    Check(1, 0, "detached turret");
    Check(2, 0.05f, "other attachment moving with turret");
    frames[0] = frames[2] = Matrix4x4.Identity;
    solver.ResetToRest(frames, output);
    Tick();
    Check(1, 0.1f, "reset");
    Console.WriteLine($"{motion} passed");
}
