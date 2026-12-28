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

    // Text is what gets pasted. Colors are the color nodes, bottom to top. Last is the tool whose output is the whole page.
    // Wires are the ones between nodes, so a script can check them after pasting.
    public record Nodes(string Text, string[] Colors, string Last, (string To, string Input, string From)[] Wires);

    // The page as Fusion nodes, with nothing in them about style: one node per color, merged, and one Progress control.
    //   InkMap (the picture) ── White ──┐
    //                        ── Coral ──┴ Merge
    // Resolve works out every node again for every frame, even ones that never change, and reads the picture again too. So the
    // parts that don't move sit behind Time Stretchers held at frame 0, which Resolve keeps in memory. What's left per frame is
    // one Brightness Contrast (which reveals) and one Merge per color, and those run on the graphics card.
    public static Nodes Fusion(string mapFile, IReadOnlyList<InkMap.Ink> inks, double seconds, double fps, double ink)
    {
        // The front of the line fades over a little time, not distance, so a fast line would get a long blurry tip. Ink is the length
        // of all the lines in pixels, which gives the time the pen takes to cross about one pixel: crisp, without stair steps.
        string tip = $"({F(Math.Clamp(1.2 / Math.Max(1, ink), .00003, .002))}+0.01*InkCtrl.SoftTip)", low = $"0.90002-InkCtrl.Progress*(0.80004+{tip})";
        int n = inks.Count, frames = Math.Max(1, (int)Math.Round(seconds * fps)); var (across, down) = InkMap.Grid(n); var b = new StringBuilder("{\n\tTools = ordered() {\n");
        const string frame = "Width = Input { Value = 1920, }, Height = Input { Value = 1080, }, UseFrameFormatSettings = Input { Value = 1, }, GlobalOut = Input { Value = 200000, }, ";
        static string Wire(string id, string from) => $"{id} = Input {{ SourceOp = \"{from}\", Source = \"Output\", }}, ";
        static string Set(string id, string v) => $"{id} = Input {{ Value = {v}, }}, ";
        static string Live(string id, string v, string e) => $"{id} = Input {{ Value = {v}, Expression = \"{e}\", }}, ";
        static string Paint(string[] c, string alpha) => frame + Set("TopLeftRed", c[0]) + Set("TopLeftGreen", c[1]) + Set("TopLeftBlue", c[2]) + Set("TopLeftAlpha", alpha);
        static string Tool(string tabs, string name, string kind, string inputs, int x, int y, string more = "") => $"{tabs}{name} = {kind} {{\n{tabs}\tNameSet = true,\n{tabs}\tInputs = {{ {inputs}}},\n{more}{tabs}\tViewInfo = OperatorInfo {{ Pos = {{ {x}, {y} }} }},\n{tabs}}},\n";
        string[] black = ["0", "0", "0"]; const string In = "\t\t\t\t";

        string path = mapFile.Replace("\\", "\\\\").Replace("\"", "\\\"");
        b.Append($"\t\tInkMap = Loader {{\n\t\t\tNameSet = true,\n\t\t\tClips = {{ Clip {{ ID = \"Clip1\", Filename = \"{path}\", FormatID = \"PNGFormat\", StartFrame = -1, LengthSetManually = true, TrimIn = 0, TrimOut = 0, ExtendFirst = 0, ExtendLast = 0, Loop = 1, AspectMode = 0, Depth = 0, TimeCode = 0, GlobalStart = -2000000000, GlobalEnd = 0, }}, }},\n\t\t\tViewInfo = OperatorInfo {{ Pos = {{ -220, {(n - 1) * 33} }} }},\n\t\t}},\n");

        // One control for all colors, with a keyframe at the start and one where the writing ends.
        b.Append("\t\tProgress = GroupOperator {\n\t\t\tNameSet = true,\n\t\t\tInputs = ordered() { Progress = InstanceInput { SourceOp = \"InkCtrl\", Source = \"Progress\", Name = \"Progress\", MinScale = 0, MaxScale = 1, Default = 1, }, SoftTip = InstanceInput { SourceOp = \"InkCtrl\", Source = \"SoftTip\", Name = \"Soft tip\", MinScale = 0, MaxScale = 1, Default = 0, }, },\n\t\t\tOutputs = { MainOutput1 = InstanceOutput { SourceOp = \"InkCtrl\", Source = \"Output\", }, },\n"
            + $"\t\t\tViewInfo = GroupInfo {{ Pos = {{ -220, {n * 66 + 33} }} }},\n\t\t\tTools = ordered() {{\n"
            + Tool(In, "InkCtrl", "Background", Paint(black, "0") + "Progress = Input { SourceOp = \"InkCtrlProgress\", Source = \"Value\", }, " + Set("SoftTip", "0"), 0, 0, $"{In}\tUserControls = ordered() {{ Progress = {{ LINKS_Name = \"Progress\", LINKID_DataType = \"Number\", INPID_InputControl = \"SliderControl\", INP_MinScale = 0, INP_MaxScale = 1, INP_Default = 1, INP_SplineType = \"Default\", ICS_ControlPage = \"Controls\", }}, SoftTip = {{ LINKS_Name = \"Soft tip\", LINKID_DataType = \"Number\", INPID_InputControl = \"SliderControl\", INP_MinScale = 0, INP_MaxScale = 1, INP_MinAllowed = 0, INP_Default = 0, INP_SplineType = \"Default\", ICS_ControlPage = \"Controls\", }}, }},\n")
            + $"{In}InkCtrlProgress = BezierSpline {{\n{In}\tSplineColor = {{ Red = 255, Green = 107, Blue = 87 }},\n{In}\tKeyFrames = {{ [0] = {{ 0, RH = {{ {F(frames / 3.0)}, 0.333333 }}, Flags = {{ Linear = true }} }}, [{frames}] = {{ 1, LH = {{ {F(frames * 2 / 3.0)}, 0.666667 }}, Flags = {{ Linear = true }} }} }},\n{In}}},\n\t\t\t}},\n\t\t}},\n");

        var names = new List<string>(); var wires = new List<(string, string, string)>(); string last = "";
        for (int i = 0; i < n; i++)
        {
            var (marker, hex) = inks[i]; string name = Sheet.InkName(hex) + (marker ? "Highlighter" : ""), id = "Ink" + name; names.Add(name);
            var rgb = new[] { 1, 3, 5 }.Select(k => F(Convert.ToInt32(hex.Substring(k, 2), 16) / 255.0)).ToArray(); string[] ch = ["Red", "Green", "Blue"];
            // Where this color's panel is in the picture. Fusion counts height from the bottom, and the panels run from the top.
            string spot = (across == 1 ? "x" : $"(x+{i / down})/{across}") + "," + (down == 1 ? "y" : $"(y+{down - 1 - i % down})/{down}");
            b.Append($"\t\t{name} = GroupOperator {{\n\t\t\tNameSet = true,\n\t\t\tInputs = ordered() {{\n");
            for (int j = 0; j < 3; j++) b.Append($"{In}{ch[j]} = InstanceInput {{ SourceOp = \"{id}Color\", Source = \"TopLeft{ch[j]}\", {(j == 0 ? "Name = \"Color\", " : "")}ControlGroup = 1, Default = {rgb[j]}, }},\n");
            b.Append($"\t\t\t}},\n\t\t\tOutputs = {{ MainOutput1 = InstanceOutput {{ SourceOp = \"{id}\", Source = \"Output\", }}, }},\n\t\t\tViewInfo = GroupInfo {{ Pos = {{ 0, {i * 66} }} }},\n\t\t\tTools = ordered() {{\n")
             .Append(Tool(In, id + "Color", "Background", Paint(rgb, "1"), 0, 0))
             .Append(Tool(In, id + "Empty", "Background", Paint(black, "0"), 330, -33))
             .Append(Tool(In, id + "Fill", "Custom", Wire("Image1", id + "Color") + Wire("Image2", "InkMap") + $"AlphaExpression = Input {{ Value = \"getg2b({spot})\", }}, ", 110, 0))
             .Append(Tool(In, id + "FillHold", "TimeStretcher", Wire("Input", id + "Fill") + Set("SourceTime", "0") + Set("InterpolateBetweenFrames", "0"), 220, 0))
             .Append(Tool(In, id + "Time", "Custom", Wire("Image1", id + "Color") + Wire("Image2", "InkMap") + $"AlphaExpression = Input {{ Value = \"getr2b({spot})\", }}, ", 110, 66))
             .Append(Tool(In, id + "TimeHold", "TimeStretcher", Wire("Input", id + "Time") + Set("SourceTime", "0") + Set("InterpolateBetweenFrames", "0"), 220, 66))
             .Append(Tool(In, id + "Reveal", "BrightnessContrast", Wire("Input", id + "TimeHold") + Live("Low", "0.09998", low) + Live("High", "0.1", $"{low}+{tip}") + Set("ClipBlack", "1") + Set("ClipWhite", "1") + Set("Alpha", "1"), 330, 66))
             .Append(Tool(In, id, "Merge", Wire("Background", id + "Empty") + Wire("Foreground", id + "FillHold") + Wire("EffectMask", id + "Reveal") + Set("PerformDepthMerge", "0") + Set("SubtractiveAdditive", "0") + (marker ? Set("Blend", "0.35") : ""), 440, 0))
             .Append("\t\t\t},\n\t\t},\n");
            if (i == 0) { last = id; continue; }
            string merge = "InkMerge" + (n == 2 ? "" : i); b.Append(Tool("\t\t", merge, "Merge", Wire("Background", last) + Wire("Foreground", id) + Set("PerformDepthMerge", "0"), 220 + (i - 1) * 110, i * 66)); wires.Add((merge, "Background", last)); wires.Add((merge, "Foreground", id)); last = merge;
        }
        return new(b.Append("\t},\n}\n").ToString(), names.ToArray(), last, wires.ToArray());
    }
}
