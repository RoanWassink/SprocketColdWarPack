namespace SprocketExpandedBallistics;

internal static class ConstructionPreviewTests
{
    internal static void Run(Action<bool,string> check)
    {
        var modes=Enum.GetValues<ComposerApplyChoice>().Select(c=>new ConstructionPreview.Mode(c,false,false))
            .Append(new(ComposerApplyChoice.ThicknessOnly,true,false)).Append(new(ComposerApplyChoice.SolidBlock,false,true)).ToArray();
        check(modes.Select(m=>m.Key).Distinct().Count()==modes.Length,"distinct drawing keys");
        var export=Environment.GetEnvironmentVariable("EB_CONSTRUCTION_GALLERY");
        foreach(var (w,px) in new[]{(280,1f),(420,814f/610f),(504,1f),(720,1.5f)})
        {
            var seen=new HashSet<int>();
            foreach(var mode in modes)
            {
                var sink=new Fix0226BComposerTests.RasterSink(w,ConstructionPreview.Height,px){Labels=new()};
                ConstructionPreview.Draw(sink,mode,w,ConstructionPreview.Height);
                check(sink.Texts==(w<420?0:3)&&sink.Regions==0&&sink.Labels.All(l=>l.X+l.Text.Length*8<w),"layout "+mode);
                check(sink.Shapes is >30 and <450,"bounded shape count "+mode);
                int hash=17,bright=0,amber=0,liner=0;
                foreach(uint rgba in sink.Pixels)
                {
                    // The example core and its dark neighbour must both be
                    // visible on the model, even without the wide legend.
                    if(rgba==0xff339edc)amber++;
                    if(rgba==0xff3e5154)liner++;
                    if((rgba>>8&255)>170)bright++;
                    hash=unchecked(hash*31+(int)rgba);
                }
                check(bright>150&&seen.Add(hash),"visible, distinct model "+mode+" at "+w);
                check(amber>50&&liner>20,$"visible layer bands {mode} at {w} ({amber}, {liner})");
                if(w==504&&!string.IsNullOrEmpty(export))
                {
                    Directory.CreateDirectory(export);
                    var path=Path.Combine(export,mode.Key.ToString("D2"));
                    File.WriteAllBytes(path+".rgba",System.Runtime.InteropServices.MemoryMarshal.AsBytes(sink.Pixels).ToArray());
                    File.WriteAllLines(path+".txt",sink.Labels.Select(l=>FormattableString.Invariant($"{l.X}|{l.Y}|{l.Text}|{l.Colour}")));
                }
            }
        }
    }
}
