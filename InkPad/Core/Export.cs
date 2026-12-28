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

    // Text you can paste into Fusion's node area. It makes one InkNotes group that reads the picture made by InkMap.
    // Only alpha is worked out per pixel. The merge (set to Subtractive) then multiplies the color by it, which keeps it quick.
    // Per ink that is a color, a Custom Tool that shows the pixels the pen has reached, and a merge, however much is written.
    public static string Fusion(string mapFile, IReadOnlyList<(bool Marker, string Hex)> inks, double seconds, double fps)
    {
        int frames = Math.Max(1, (int)Math.Round(seconds * fps)); int n = inks.Count;
        const string frame = "Width = Input { Value = 1920, }, Height = Input { Value = 1080, }, UseFrameFormatSettings = Input { Value = 1, }, GlobalOut = Input { Value = 20000, }, ";
        var pub = new StringBuilder(); var tools = new StringBuilder(); string prev = "InkCtrl";
        for (int i = 0; i < n; i++)
        {
            var (marker, hex) = inks[i]; string ink = Sheet.InkName(hex), nm = (marker ? "Marker" : "") + ink;
            var rgb = new[] { 1, 3, 5 }.Select(k => F(Convert.ToInt32(hex.Substring(k, 2), 16) / 255.0)).ToArray();
            // Fusion counts height from the bottom and the panels run from the top.
            string y = n == 1 ? "y" : $"(y+{n - 1 - i})/{n}";
            tools.Append($"\t\t\t\tInkColor{nm} = Background {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{ {frame}TopLeftRed = Input {{ Value = {rgb[0]}, }}, TopLeftGreen = Input {{ Value = {rgb[1]}, }}, TopLeftBlue = Input {{ Value = {rgb[2]}, }}, TopLeftAlpha = Input {{ Value = 1, }}, }},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 0, {(i + 1) * 99} }} }},\n\t\t\t\t}},\n")
                .Append($"\t\t\t\tInkDraw{nm} = Custom {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{\n")
                .Append($"\t\t\t\t\t\tImage1 = Input {{ SourceOp = \"InkColor{nm}\", Source = \"Output\", }}, Image2 = Input {{ SourceOp = \"InkMap\", Source = \"Output\", }},\n")
                .Append("\t\t\t\t\t\tNumberIn1 = Input { Value = 1, Expression = \"InkCtrl.Progress\", }, NumberIn2 = Input { Value = 0, Expression = \"InkCtrl.Thickness\", }, NumberIn3 = Input { Value = 0, Expression = \"InkCtrl.Softness\", },\n")
                .Append($"\t\t\t\t\t\tAlphaExpression = Input {{ Value = \"max(0,min(1,((getg2b(x,{y})-0.5)*{F(InkMap.Range * 2)}+n2)/(1+n3)+0.5))*max(0,min(1,(n1-getr2b(x,{y}))*400))\", }},\n")
                .Append($"\t\t\t\t\t}},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 110, {(i + 1) * 99} }} }},\n\t\t\t\t}},\n")
                .Append($"\t\t\t\tInkMerge{i + 1} = Merge {{\n\t\t\t\t\tInputs = {{ Background = Input {{ SourceOp = \"{prev}\", Source = \"Output\", }}, Foreground = Input {{ SourceOp = \"InkDraw{nm}\", Source = \"Output\", }}, PerformDepthMerge = Input {{ Value = 0, }}, SubtractiveAdditive = Input {{ Value = 0, }}, {(marker ? "Blend = Input { Value = 0.35, }, " : "")}}},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 220, {(i + 1) * 99} }} }},\n\t\t\t\t}},\n");
            prev = "InkMerge" + (i + 1); string[] ch = ["Red", "Green", "Blue"];
            for (int j = 0; j < 3; j++)
                pub.Append($"\t\t\t\t{nm}{ch[j]} = InstanceInput {{ SourceOp = \"InkColor{nm}\", Source = \"TopLeft{ch[j]}\", {(j == 0 ? $"Name = \"{ink}{(marker ? " highlighter" : " ink")}\", " : "")}ControlGroup = {i + 1}, Default = {rgb[j]}, }},\n");
        }
        static string Slider(string id, int min, int max, int def) => $"{id} = {{ LINKS_Name = \"{id}\", LINKID_DataType = \"Number\", INPID_InputControl = \"SliderControl\", INP_MinScale = {min}, INP_MaxScale = {max}, INP_Default = {def}, INP_SplineType = \"Default\", ICS_ControlPage = \"Controls\", }}, ";
        static string Publish(string id, int min, int max, int def) => $"\t\t\t\t{id} = InstanceInput {{ SourceOp = \"InkCtrl\", Source = \"{id}\", Name = \"{id}\", MinScale = {min}, MaxScale = {max}, Default = {def}, }},\n";
        string path = mapFile.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return "{\n\tTools = ordered() {\n\t\tInkNotes = GroupOperator {\n\t\t\tNameSet = true,\n\t\t\tInputs = ordered() {\n"
            + Publish("Progress", 0, 1, 1) + Publish("Thickness", -6, 10, 0) + Publish("Softness", 0, 20, 0) + pub + "\t\t\t},\n"
            + $"\t\t\tOutputs = {{ MainOutput1 = InstanceOutput {{ SourceOp = \"{prev}\", Source = \"Output\", }}, }},\n\t\t\tViewInfo = GroupInfo {{ Pos = {{ 0, 0 }} }},\n\t\t\tTools = ordered() {{\n"
            + $"\t\t\t\tInkMap = Loader {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tClips = {{ Clip {{ ID = \"Clip1\", Filename = \"{path}\", FormatID = \"PNGFormat\", StartFrame = -1, LengthSetManually = true, TrimIn = 0, TrimOut = 0, ExtendFirst = 0, ExtendLast = 0, Loop = 1, AspectMode = 0, Depth = 0, TimeCode = 0, GlobalStart = -2000000000, GlobalEnd = 0, }}, }},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 0, -99 }} }},\n\t\t\t\t}},\n"
            + $"\t\t\t\tInkCtrl = Background {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{ {frame}TopLeftRed = Input {{ Value = 0, }}, TopLeftGreen = Input {{ Value = 0, }}, TopLeftBlue = Input {{ Value = 0, }}, TopLeftAlpha = Input {{ Value = 0, }}, Progress = Input {{ SourceOp = \"InkCtrlProgress\", Source = \"Value\", }}, Thickness = Input {{ Value = 0, }}, Softness = Input {{ Value = 0, }}, }},\n"
            + $"\t\t\t\t\tUserControls = ordered() {{ {Slider("Progress", 0, 1, 1)}{Slider("Thickness", -6, 10, 0)}{Slider("Softness", 0, 20, 0)}}},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 220, 0 }} }},\n\t\t\t\t}},\n"
            + $"\t\t\t\tInkCtrlProgress = BezierSpline {{\n\t\t\t\t\tSplineColor = {{ Red = 255, Green = 107, Blue = 87 }},\n\t\t\t\t\tKeyFrames = {{ [0] = {{ 0, RH = {{ {F(frames / 3.0)}, 0.333333 }}, Flags = {{ Linear = true }} }}, [{frames}] = {{ 1, LH = {{ {F(frames * 2 / 3.0)}, 0.666667 }}, Flags = {{ Linear = true }} }} }},\n\t\t\t\t}},\n"
            + tools + "\t\t\t},\n\t\t},\n\t},\n\tActiveTool = \"InkNotes\",\n}\n";
    }
}
