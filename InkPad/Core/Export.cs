using System.Globalization;
using System.Text;

namespace InkPad.Core;

public static class Export
{
    // Always a dot for decimals, whatever the computer's language. A comma here would break the files.
    static string F(double v)
    {
        var s = v.ToString("F6", CultureInfo.InvariantCulture).TrimEnd('0').TrimEnd('.');
        return s is "-0" or "" ? "0" : s;
    }

    public static string Svg(IEnumerable<Stroke> list)
    {
        var sb = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 1920 1080\" width=\"1920\" height=\"1080\" fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\">\n");
        foreach (var s in list) sb.Append($"<path stroke=\"{s.Color}\" stroke-width=\"{F(s.Width)}\"{(s.Marker ? " stroke-opacity=\".35\"" : "")} d=\"{Curve.Of(s).PathData()}\"/>\n");
        return sb.Append("</svg>\n").ToString();
    }

    // Text you can paste into Fusion's node area: one InkNotes group that reads the picture made by InkMap.
    // Resolve works out every node again for every frame, even ones that never change, and reads the picture again too. So all
    // the heavy work sits behind Time Stretchers held at frame 0, which Resolve keeps in memory. What's left per frame is one
    // Brightness Contrast (which reveals) and one Merge per layer. Both run on the graphics card, and colors don't add to them.
    public static string Fusion(string mapFile, InkMap.Plan plan, double seconds, double fps)
    {
        int frames = Math.Max(1, (int)Math.Round(seconds * fps)), n = plan.Panels.Count, row = 0;
        const string frame = "Width = Input { Value = 1920, }, Height = Input { Value = 1080, }, UseFrameFormatSettings = Input { Value = 1, }, GlobalOut = Input { Value = 20000, }, ";
        var tools = new StringBuilder(); var pub = new StringBuilder();
        static string Wire(string id, string from) => $"{id} = Input {{ SourceOp = \"{from}\", Source = \"Output\", }}, ";
        static string Set(string id, string v) => $"{id} = Input {{ Value = {v}, }}, ";
        static string Live(string id, string v, string e) => $"{id} = Input {{ Value = {v}, Expression = \"{e}\", }}, ";
        void Tool(string name, string kind, string inputs, int column) => tools.Append($"\t\t\t\t{name} = {kind} {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{ {inputs}}},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ {column * 110}, {row * 33} }} }},\n\t\t\t\t}},\n");
        string Name(int ink) => (plan.Inks[ink].Marker ? "Marker" : "") + Sheet.InkName(plan.Inks[ink].Hex);
        // Fusion counts height from the bottom, and the panels run from the top.
        var (across, down) = InkMap.Grid(n);
        string At(int panel) => (across == 1 ? "x" : $"(x+{panel / down})/{across}") + "," + (down == 1 ? "y" : $"(y+{down - 1 - panel % down})/{down}");

        for (int i = 0; i < plan.Inks.Count; i++)
        {
            var (marker, hex) = plan.Inks[i]; var rgb = new[] { 1, 3, 5 }.Select(k => F(Convert.ToInt32(hex.Substring(k, 2), 16) / 255.0)).ToArray(); string[] ch = ["Red", "Green", "Blue"]; row++;
            Tool("InkColor" + Name(i), "Background", frame + Set("TopLeftRed", rgb[0]) + Set("TopLeftGreen", rgb[1]) + Set("TopLeftBlue", rgb[2]) + Set("TopLeftAlpha", "1"), 0);
            for (int j = 0; j < 3; j++) pub.Append($"\t\t\t\t{Name(i)}{ch[j]} = InstanceInput {{ SourceOp = \"InkColor{Name(i)}\", Source = \"TopLeft{ch[j]}\", {(j == 0 ? $"Name = \"{Sheet.InkName(hex)}{(marker ? " highlighter" : " ink")}\", " : "")}ControlGroup = {i + 1}, Default = {rgb[j]}, }},\n");
        }
        Tool("InkBlank", "Background", frame + Set("TopLeftRed", "0") + Set("TopLeftGreen", "0") + Set("TopLeftBlue", "0") + Set("TopLeftAlpha", "0"), 1);
        string last = "InkCtrl"; row = 0;
        foreach (var layer in plan.Panels.Select((p, i) => (p.Layer, p.Ink, Panel: i)).GroupBy(p => p.Layer).OrderBy(g => g.Key))
        {
            int l = layer.Key + 1; string stack = "InkBlank";
            foreach (var (_, ink, panel) in layer)
            {
                row++; string draw = $"InkDraw{l}{Name(ink)}", put = $"InkStack{l}{Name(ink)}";
                Tool(draw, "Custom", Wire("Image1", "InkColor" + Name(ink)) + Wire("Image2", "InkMap") + Live("NumberIn2", "0", "InkCtrl.Thickness") + Live("NumberIn3", "0", "InkCtrl.Softness")
                    + $"AlphaExpression = Input {{ Value = \"max(0,min(1,((getg2b({At(panel)})-0.5)*{F(InkMap.Range * 2)}+n2)/(1+n3)+0.5))\", }}, ", 2);
                Tool(put, "Merge", Wire("Background", stack) + Wire("Foreground", draw) + Set("PerformDepthMerge", "0") + Set("SubtractiveAdditive", "0") + (plan.Inks[ink].Marker ? Set("Blend", "0.35") : ""), 3); stack = put;
            }
            Tool("InkHold" + l, "TimeStretcher", Wire("Input", stack) + Set("SourceTime", "0") + Set("InterpolateBetweenFrames", "0"), 4);
            row++;
            Tool("InkTime" + l, "Custom", Wire("Image1", "InkColor" + Name(layer.First().Ink)) + Wire("Image2", "InkMap") + $"AlphaExpression = Input {{ Value = \"getr2b({At(layer.First().Panel)})\", }}, ", 2);
            Tool("InkTimeHold" + l, "TimeStretcher", Wire("Input", "InkTime" + l) + Set("SourceTime", "0") + Set("InterpolateBetweenFrames", "0"), 3);
            Tool("InkReveal" + l, "BrightnessContrast", Wire("Input", "InkTimeHold" + l) + Live("Low", "0.098", "0.9-0.802*InkCtrl.Progress") + Live("High", "0.1", "0.902-0.802*InkCtrl.Progress") + Set("ClipBlack", "1") + Set("ClipWhite", "1") + Set("Alpha", "1"), 4);
            Tool("InkMerge" + l, "Merge", Wire("Background", last) + Wire("Foreground", "InkHold" + l) + Wire("EffectMask", "InkReveal" + l) + Set("PerformDepthMerge", "0"), 5); last = "InkMerge" + l; row++;
        }
        static string Slider(string id, int min, int max, int def) => $"{id} = {{ LINKS_Name = \"{id}\", LINKID_DataType = \"Number\", INPID_InputControl = \"SliderControl\", INP_MinScale = {min}, INP_MaxScale = {max}, INP_Default = {def}, INP_SplineType = \"Default\", ICS_ControlPage = \"Controls\", }}, ";
        static string Publish(string id, int min, int max, int def) => $"\t\t\t\t{id} = InstanceInput {{ SourceOp = \"InkCtrl\", Source = \"{id}\", Name = \"{id}\", MinScale = {min}, MaxScale = {max}, Default = {def}, }},\n";
        string path = mapFile.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return "{\n\tTools = ordered() {\n\t\tInkNotes = GroupOperator {\n\t\t\tNameSet = true,\n\t\t\tInputs = ordered() {\n"
            + Publish("Progress", 0, 1, 1) + Publish("Thickness", -6, 10, 0) + Publish("Softness", 0, 20, 0) + pub + "\t\t\t},\n"
            + $"\t\t\tOutputs = {{ MainOutput1 = InstanceOutput {{ SourceOp = \"{last}\", Source = \"Output\", }}, }},\n\t\t\tViewInfo = GroupInfo {{ Pos = {{ 0, 0 }} }},\n\t\t\tTools = ordered() {{\n"
            + $"\t\t\t\tInkMap = Loader {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tClips = {{ Clip {{ ID = \"Clip1\", Filename = \"{path}\", FormatID = \"PNGFormat\", StartFrame = -1, LengthSetManually = true, TrimIn = 0, TrimOut = 0, ExtendFirst = 0, ExtendLast = 0, Loop = 1, AspectMode = 0, Depth = 0, TimeCode = 0, GlobalStart = -2000000000, GlobalEnd = 0, }}, }},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 0, -99 }} }},\n\t\t\t\t}},\n"
            + $"\t\t\t\tInkCtrl = Background {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{ {frame}TopLeftRed = Input {{ Value = 0, }}, TopLeftGreen = Input {{ Value = 0, }}, TopLeftBlue = Input {{ Value = 0, }}, TopLeftAlpha = Input {{ Value = 0, }}, Progress = Input {{ SourceOp = \"InkCtrlProgress\", Source = \"Value\", }}, Thickness = Input {{ Value = 0, }}, Softness = Input {{ Value = 0, }}, }},\n"
            + $"\t\t\t\t\tUserControls = ordered() {{ {Slider("Progress", 0, 1, 1)}{Slider("Thickness", -6, 10, 0)}{Slider("Softness", 0, 20, 0)}}},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 220, 0 }} }},\n\t\t\t\t}},\n"
            + $"\t\t\t\tInkCtrlProgress = BezierSpline {{\n\t\t\t\t\tSplineColor = {{ Red = 255, Green = 107, Blue = 87 }},\n\t\t\t\t\tKeyFrames = {{ [0] = {{ 0, RH = {{ {F(frames / 3.0)}, 0.333333 }}, Flags = {{ Linear = true }} }}, [{frames}] = {{ 1, LH = {{ {F(frames * 2 / 3.0)}, 0.666667 }}, Flags = {{ Linear = true }} }} }},\n\t\t\t\t}},\n"
            + tools + "\t\t\t},\n\t\t},\n\t},\n\tActiveTool = \"InkNotes\",\n}\n";
    }
}
