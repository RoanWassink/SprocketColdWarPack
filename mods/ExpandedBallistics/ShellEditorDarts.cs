using System.Globalization;
using SprocketUiKit;
namespace SprocketExpandedBallistics;

internal static partial class ShellEditorPanel
{
    private static bool millimetres=true,advancedCalibration;
    private static bool Detailed()=>model?.Behavior=="apfsds"&&model.Active("rodModel")&&model.Choice("rodModel")=="detailed";
    private static bool UseMm()=>Detailed()&&millimetres&&cannonContext!=null;
    private static bool ShowDartField(string key)=>key switch
    {
        "penetratorDiameterFactor" or "penetratorLengthInCalibres"=>!UseMm(),
        "penetrationQuality"=>!Detailed()||advancedCalibration||model?.FieldError(key)!=null,
        _=>true
    };
    private static string DartHelp(string group)=>group switch
    {
        "Tail"=>"The dart uses fins for stability. Changing the tail alone does not change drag.",
        "Propulsion"=>"The gun sets the starting speed. A heavier round takes more energy to launch.",
        "Body"=>"Standard keeps the original shell behaviour. Detailed lets a dart bend, tilt or crack as it passes through armour.",
        "Effect"=>"A dart can still damage equipment after passing through a plate. Check how much penetration it has left.",
        "Carrier"=>"The sabot holds the dart in the barrel. The loader needs space for the full round.",
        _=>model?.Description(group)??""
    };
    private static void DartMaterials(Stack body)
    {
        var choices=body.Stack(6);choices.VisibleWhen(Detailed);
        choices.Label("Material starting points",TextStyle.Label);
        var buttons=choices.Row(8);
        void Preset(string label,double density,string response)=>buttons.Button(label,()=>{
            model?.SetNumber("penetratorDensity",density);
            model?.SetChoice("rodResponse",response);
        }).Flex();
        Preset("Steel",7850,"tough");Preset("Tungsten alloy",17500,"balanced");Preset("Dense alloy",18000,"brittle");
        choices.Label("Each preset sets density and how the dart responds to stress. You can change either value below.",TextStyle.Small).Wrap();
        choices.Label("A heavier sabot can slow the launch. It falls away at the muzzle. Leave the weight at zero to keep the original launch speed.",TextStyle.Small).Wrap();
        choices.Label("To carry damage between plates, open Protection in Mod Settings. Turn on Projectile-dependent APFSDS protection and set Grouped block mode to PerInterval.",TextStyle.Small).Wrap()
            .VisibleWhen(()=>!Adaptive);
    }
    private static bool Adaptive=>RuntimeGroupedProtection.ProjectileDependentComposites&&GroupedProtection.Mode==GroupedBlockMode.PerInterval;
    private static void DartDimensions(Stack body)
    {
        var box=body.Stack(6);box.VisibleWhen(()=>Detailed()&&cannonContext!=null);
        var units=box.Row(8);
        units.Label("Enter sizes in").Flex();
        units.Segmented(new[]{"Millimetres","Calibres"},()=>millimetres?0:1,i=>millimetres=i==0).Width(342);
        box.Label(()=> FormattableString.Invariant($"Sizes are shown for this {cannonContext?.CalibreMm:0.##} mm gun. On another gun they scale with the bore."),TextStyle.Small).Wrap();
        foreach(var key in new[]{"penetratorDiameterFactor","penetratorLengthInCalibres"})
        {
            var f=ShellEditorModel.FieldsByKey[key];
            var row=box.Row(8);row.VisibleWhen(UseMm).Error(()=>model?.FieldError(key));
            row.Label(ShellEditorText.Caption(key)).Flex();
            double Bore()=>cannonContext?.CalibreMm??100;
            row.Slider(()=>(model?.Number(key)??0)*Bore(),v=>model?.EditMillimetres(key,v.ToString("R",CultureInfo.InvariantCulture)),
                ()=>f.Min*Bore(),()=>f.Max*Bore(),.1).WithField(84).OnFieldChange(v=>model?.EditMillimetres(key,v)).Width(342);
            row.Label("mm",TextStyle.Small).Width(64);
        }
    }
    internal static void TestDart(Sprocket.Vehicles.Cannons.Cannon cannon,string id,Action refreshAction,Action redrawAction)
    {
        if(panel?.IsOpen==true&&model?.Dirty==true){panel.Open();panel.SetStatus("Finish your current shell edits first.",StatusKind.Info);return;}
        if(!TryOpen(cannon,refreshAction,false,redrawAction)||model==null)return;
        model.Select(id);SyncSelection();
        if(model.SelectedId==id)ShowDartPage();
    }

    // Capture on entry. UI callbacks only read the cached strings until a
    // comparison input changes. No scene probes or simulation in drawing.
    private static DartView? dartView;
    private static readonly string[] dartTabs={"Flight","Armour","Compare"};
    private static readonly int[] ranges=DartReadout.Ranges;
    private static int dartRevision;
    private sealed class DartView
    {
        internal readonly DartPerformance Mine;
        internal readonly ShellPreviewCannon Gun;
        internal readonly ProtectionFactorTable[] Plates;
        internal readonly ShellProfile[] Others;
        private readonly DartPerformance?[] comparisons;
        internal readonly string[] PlateNames,OtherNames;
        internal int Tab,Plate,Other,Range,Angle;
        internal DartReadout Current=null!;
        internal DartReadout? Rival;
        internal readonly CassettePreset[] Presets;
        internal string Wear="",OtherError="";
        internal DartView(ShellProfile p,ShellPreviewCannon gun)
        {
            Gun=gun;Mine=DartPerformance.Create(p,gun);
            var catalog=RuntimeArmourResponses.Snapshot;
            var available=catalog.Protection?.Where(t=>catalog.Cassettes?.ContainsKey(t.Key)==true)
                .OrderBy(t=>t.Value.Label).ToArray();
            Plates=available?.Select(t=>t.Value).ToArray()??Array.Empty<ProtectionFactorTable>();
            Presets=available?.Select(t=>catalog.Cassettes![t.Key].Preset).ToArray()??Array.Empty<CassettePreset>();
            PlateNames=Plates.Select(t=>t.Label).ToArray();
            Others=RuntimeShellSelection.Profiles.Where(q=>DartPerformance.Supported(q)&&!q.Archived).OrderBy(q=>q.Id==p.Id).ToArray();
            comparisons=new DartPerformance?[Others.Length];
            OtherNames=Others.Select(q=>q.Label+(q.Id==p.Id?" (saved)":"")).ToArray();
            Update();
        }
        internal void Update()
        {
            dartRevision++;
            DartReadout Sample(DartPerformance d)=>new(d,Plates.Length>0?Plates[Plate]:null,Range,Angle,Adaptive);
            Current=Sample(Mine);
            Wear=Plates.Length>0?Current.Trials[Current.Index].Wear?.Summary??"":"";
            Rival=null;OtherError="";
            if(Tab!=2)return;
            if(Others.Length==0){OtherError="Save another APFSDS shell to compare it.";return;}
            try{Rival=Sample(comparisons[Other]??=DartPerformance.Create(Others[Other],Gun));}
            catch(Exception ex) when(ex is ArgumentException or InvalidOperationException)
            {OtherError="This round cannot be fired from the current gun.";}
        }
    }
    private static void ShowDartPage()
    {
        model?.Refresh(true);
        if(model?.LiveProfile is not {} p||!DartPerformance.Supported(p)||cannonContext==null)return;
        try{dartView=new(string.IsNullOrWhiteSpace(model.Label)?p:p with{Label=model.Label},cannonContext);panel?.Push("dart");}
        catch(Exception ex) when(ex is ArgumentException or InvalidOperationException)
        {panel?.SetStatus("This gun cannot launch the selected dart with these settings.",StatusKind.Warning);}
    }
    private static void BuildDartPage(Stack page)
    {
        var head=page.Row(10);head.Padding(12,14,4,14);
        head.Label(()=>dartView?.Mine.Profile.Label??"",TextStyle.Heading).Wrap().Flex();
        head.Segmented(dartTabs,()=>dartView?.Tab??0,i=>{if(dartView is {} v){v.Tab=i;v.Update();}}).Width(420);
        head.Button("Back to editor",()=>panel?.Pop()).WithIcon(Icon.ChevronLeft);
        var scroll=page.ScrollView().Fill().Stack(10);scroll.Padding(8,14,12,14);
        var picks=scroll.Stack(8);picks.VisibleWhen(()=>dartView?.Tab>0);
        var range=picks.Row(8);range.Label("Distance").Width(180);
        range.Segmented(ranges.Select(m=>m+" m").ToArray(),()=>Array.IndexOf(ranges,dartView?.Range??0),i=>{
            if(dartView is {} v&&i>=0&&i<ranges.Length){v.Range=ranges[i];v.Update();}
        }).Flex();
        var target=picks.Row(8);target.VisibleWhen(()=>dartView?.Plates.Length>0);
        target.Label("Armour preset").Width(180);
        target.Dropdown(()=>dartView?.PlateNames??Array.Empty<string>(),()=>dartView?.Plate??0,i=>{
            if(dartView is {} v&&i>=0&&i<v.Plates.Length){v.Plate=i;v.Update();}
        }).Flex();
        target.Label("Angle from straight on").Width(168);
        target.Slider(()=>dartView?.Angle??0,val=>{if(dartView is {} v){v.Angle=(int)Math.Clamp(val,0,85);v.Update();}},()=>0,()=>85,1).WithField(60).Width(284);
        target.Label("°").Width(18);
        picks.Label("No armour presets are loaded.",TextStyle.Small).VisibleWhen(()=>dartView?.Plates.Length==0);
        var compare=picks.Row(8);compare.VisibleWhen(()=>dartView?.Tab==2&&dartView.Others.Length>0);
        compare.Label("Compare with").Width(180);
        compare.Dropdown(()=>dartView?.OtherNames??Array.Empty<string>(),()=>dartView?.Other??0,i=>{
            if(dartView is {} v&&i>=0&&i<v.Others.Length){v.Other=i;v.Update();}
        }).Flex();
        picks.Label(()=>dartView?.OtherError??"",TextStyle.Small).VisibleWhen(()=>dartView?.Tab==2&&dartView.OtherError.Length>0);
        void Sheet(int tab,int height)
        {
            var area=scroll.Stack(8);
            area.VisibleWhen(()=>dartView is {} v&&v.Tab==tab&&(tab!=1||v.Plates.Length>0));
            area.Canvas(height,d=>{
                if(dartView is not {} v||v.Tab!=tab)return;
                DartTestDrawing.Draw(new CassetteComposerPanel.PainterSink(d),d.Size.x,d.Size.y,tab,
                    v.Current,v.Rival,v.Presets.Length>0?v.Presets[v.Plate]:null);
            }).Version(()=>dartRevision);
        }
        Sheet(0,DartTestDrawing.FlightHeight);
        Sheet(1,DartTestDrawing.ArmourHeight);
        Sheet(2,DartTestDrawing.CompareHeight);
        scroll.Label(()=>dartView?.Wear??"",TextStyle.Label).Wrap().VisibleWhen(()=>dartView is {Tab:1,Wear.Length:>0});
        scroll.Label("This dart has reached its penetration limit. Raising quality further has no effect.",TextStyle.Small).Wrap().VisibleWhen(()=>dartView is {Tab:0,Mine.Limited:true});
        scroll.Label("Penetration is measured in millimetres of equivalent steel. Flight assumes still air and a level shot.",TextStyle.Small).Wrap();
        scroll.Label("This test covers one armour preset. Use the armour simulator to include the rest of the vehicle.",TextStyle.Small).Wrap().VisibleWhen(()=>dartView?.Tab>0);
        scroll.Label("Carousel loaders check the projectile and charge separately. Bustle loaders need room for the whole round.",TextStyle.Small).Wrap().VisibleWhen(()=>dartView?.Tab!=1);
    }
}
