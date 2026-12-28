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

    // One InkNotes group for Resolve that reads the picture made by InkMap. It can be pasted in Fusion, or saved as a template
    // for the Edit page.
    // Resolve works out every node again for every frame, even ones that never change, and reads the picture again too. So the
    // whole look is worked out behind Time Stretchers held at frame 0, which Resolve keeps in memory. What's left per frame is
    // one Brightness Contrast (which reveals) and one Merge per layer. Both run on the graphics card. A slider only costs
    // something while it's being moved. Wobble is the exception: it keeps four versions in memory and steps through them.
    public static string Fusion(string mapFile, InkMap.Plan plan, double seconds, double fps)
    {
        int n = plan.Panels.Count, row = 0; var (across, down) = InkMap.Grid(n + 1);
        const string frame = "Width = Input { Value = 1920, }, Height = Input { Value = 1080, }, UseFrameFormatSettings = Input { Value = 1, }, GlobalOut = Input { Value = 20000, }, Depth = Input { Value = 4, }, ";
        var tools = new StringBuilder(); var pub = new StringBuilder(); int groups = 0;
        static string Wire(string id, string from) => $"{id} = Input {{ SourceOp = \"{from}\", Source = \"Output\", }}, ";
        static string Set(string id, string v) => $"{id} = Input {{ Value = {v}, }}, ";
        static string Live(string id, string v, string e) => $"{id} = Input {{ Value = {v}, Expression = \"{e}\", }}, ";
        static string Text(string id, string v) => $"{id} = Input {{ Value = \"{v}\", }}, ";
        static string Fit(string v) => $"max(0,min(1,{v}))";
        void Tool(string name, string kind, string inputs, int column, string more = "") => tools.Append($"\t\t\t\t{name} = {kind} {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tInputs = {{ {inputs}}},\n{more}\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ {column * 110}, {row * 33} }} }},\n\t\t\t\t}},\n");
        string Name(int ink) => (plan.Inks[ink].Marker ? "Marker" : "") + Sheet.InkName(plan.Inks[ink].Hex);
        string Title(int ink) => Sheet.InkName(plan.Inks[ink].Hex) + (plan.Inks[ink].Marker ? " highlighter" : "");
        static string[] Rgb(string hex) => new[] { 1, 3, 5 }.Select(k => F(Convert.ToInt32(hex.Substring(k, 2), 16) / 255.0)).ToArray();
        static string Paint(string[] c, string alpha) => frame + Set("TopLeftRed", c[0]) + Set("TopLeftGreen", c[1]) + Set("TopLeftBlue", c[2]) + Set("TopLeftAlpha", alpha);
        static string Slider(string id, double min, double max, double def) => $"{id} = {{ LINKS_Name = \"{id}\", LINKID_DataType = \"Number\", INPID_InputControl = \"SliderControl\", INP_MinScale = {F(min)}, INP_MaxScale = {F(max)}, INP_Default = {F(def)}, INP_SplineType = \"Default\", ICS_ControlPage = \"Controls\", }}, ";
        void Publish(string tool, string id, string key, string name, double min, double max, double def) => pub.Append($"\t\t\t\t{key} = InstanceInput {{ SourceOp = \"{tool}\", Source = \"{id}\", Name = \"{name}\", MinScale = {F(min)}, MaxScale = {F(max)}, Default = {F(def)}, }},\n");
        void PublishColor(string tool, string key, string name, string[] c)
        {
            groups++; string[] ch = ["Red", "Green", "Blue"];
            for (int j = 0; j < 3; j++) pub.Append($"\t\t\t\t{key}{ch[j]} = InstanceInput {{ SourceOp = \"{tool}\", Source = \"TopLeft{ch[j]}\", {(j == 0 ? $"Name = \"{name}\", " : "")}ControlGroup = {groups}, Default = {c[j]}, }},\n");
        }
        // Where a spot on the page is in the map. Fusion counts height from the bottom, and the panels run from the top.
        string At(int panel, string x, string y) => (across == 1 ? x : $"({x}+{panel / down})/{across}") + "," + (down == 1 ? y : $"({y}+{down - 1 - panel % down})/{down}");

        (string Id, string Name, double Min, double Max, double Def)[] looks =
        [
            ("Progress", "Reveal", 0, 1, 1), ("WriteOn", "Writing time (seconds)", 0, 20, seconds), ("Opacity", "Opacity", 0, 1, 1),
            ("Thickness", "Thickness", -6, 10, 0), ("Taper", "Taper ends", 0, 1, 0), ("Softness", "Softness", 0, 20, 0), ("Roughness", "Rough edges", 0, 6, 0), ("Chalk", "Chalk", 0, 1, 0),
            ("Wobble", "Wobble", 0, 6, 0), ("WobbleSpeed", "Wobble speed", 1, 24, 8), ("Glow", "Glow", 0, 1, 0), ("GlowSize", "Glow size", 1, 20, 14),
            ("Outline", "Outline", 0, 10, 0), ("Shadow", "Shadow", 0, 1, 0), ("ShadowX", "Shadow right", -16, 16, 5), ("ShadowY", "Shadow down", -16, 16, 5), ("ShadowBlur", "Shadow blur", 0, 10, 3),
        ];
        foreach (var l in looks) { if (l.Id == "Shadow") PublishColor("InkOutlineColor", "OutlineColor", "Outline color", ["0", "0", "0"]); Publish("InkCtrl", l.Id, l.Id, l.Name, l.Min, l.Max, l.Def); }
        PublishColor("InkShadowColor", "ShadowColor", "Shadow color", ["0", "0", "0"]);

        for (int i = 0; i < plan.Inks.Count; i++)
        {
            var c = Rgb(plan.Inks[i].Hex); row++; string tool = "InkColor" + Name(i);
            Tool(tool, "Background", Paint(c, "1") + Set("Extra", "0"), 0, $"\t\t\t\t\tUserControls = ordered() {{ {Slider("Extra", -6, 10, 0)}}},\n");
            PublishColor(tool, Name(i), Title(i) + " color", c); Publish(tool, "Extra", Name(i) + "Extra", Title(i) + " thickness", -6, 10, 0);
        }
        Tool("InkBlank", "Background", Paint(["0", "0", "0"], "0"), 1); Tool("InkSolid", "Background", Paint(["0", "0", "0"], "1"), 2);
        Tool("InkOutlineColor", "Background", Paint(["0", "0", "0"], "1"), 3); Tool("InkShadowColor", "Background", Paint(["0", "0", "0"], "1"), 4);

        string last = "InkCtrl"; row = 0; string fpsText = F(fps);
        string reveal = $"0.802*InkCtrl.Progress*min(1,time/max(1,InkCtrl.WriteOn*{fpsText}))";
        foreach (var layer in plan.Panels.Select((p, i) => (p.Layer, p.Ink, Panel: i)).GroupBy(p => p.Layer).OrderBy(g => g.Key))
        {
            int l = layer.Key + 1; string stack = "InkBlank";
            foreach (var (_, ink, panel) in layer)
            {
                row++; string shape = $"InkShape{l}{Name(ink)}", draw = $"InkDraw{l}{Name(ink)}", put = $"InkStack{l}{Name(ink)}";
                // First the shape: how far each pixel is inside the ink once thickness, taper, roughness and wobble have had their say.
                string wx = $"x+n4*(getr2b({At(n, "(x*0.7+n5*0.07)", "(y*0.7)")})-0.5)/960", wy = $"y+n4*(getr2b({At(n, "(x*0.7+0.25-n5*0.07)", "(y*0.7+0.28)")})-0.5)/540";
                string spot = At(panel, $"({wx})", $"({wy})"), deep = $"(getg2b({spot})-0.5)*{F(InkMap.Range * 2)}";
                Tool(shape, "Custom", Wire("Image1", "InkSolid") + Wire("Image2", "InkMap") + Live("NumberIn1", "0", $"InkCtrl.Thickness+InkColor{Name(ink)}.Extra") + Live("NumberIn2", "0", "InkCtrl.Taper") + Live("NumberIn3", "0", "InkCtrl.Roughness") + Live("NumberIn4", "0", "InkCtrl.Wobble") + Live("NumberIn5", "0", "time")
                    + Text("AlphaExpression", $"({deep}+n1-n2*16*getb2b({spot})+n3*2*(getg2b({At(n, "x", "y")})-0.5))/128+0.5") + Text("RedExpression", $"getb2b({At(n, "x", "y")})") + Text("GreenExpression", Fit($"({deep}+23.5)/6")), 2);
                // Then how much ink, outline and glow each pixel gets, and last the colors. Changing a color only redoes that last step.
                const string d = "(a2-0.5)*128"; string bits = "(1-n5*" + Fit("(r2-0.5)*4") + ")", fade = Fit($"1+({d}+n2)/max(1,n4)"), mix = $"InkMix{l}{Name(ink)}";
                Tool(mix, "Custom", Wire("Image1", "InkSolid") + Wire("Image2", shape) + Live("NumberIn1", "0", "InkCtrl.Softness") + Live("NumberIn2", "0", "InkCtrl.Outline") + Live("NumberIn3", "0", "InkCtrl.Glow") + Live("NumberIn4", "14", "InkCtrl.GlowSize") + Live("NumberIn5", "0", "InkCtrl.Chalk")
                    + Text("RedExpression", Fit($"{d}/(1+n1)+0.5") + "*" + bits) + Text("GreenExpression", Fit($"({d}+n2)/(1+n1)+0.5") + $"*min(1,g2*4)*{bits}") + Text("BlueExpression", $"n3*g2*{fade}*{fade}"), 3);
                const string all = "(g2+b2*(1-g2))"; string edge = Fit($"(g2-r2)/max(0.0001,{all})");
                Tool(draw, "Custom", Wire("Image1", "InkColor" + Name(ink)) + Wire("Image2", mix) + Wire("Image3", "InkOutlineColor") + Text("RedExpression", $"r1+(r3-r1)*{edge}") + Text("GreenExpression", $"g1+(g3-g1)*{edge}") + Text("BlueExpression", $"b1+(b3-b1)*{edge}") + Text("AlphaExpression", all), 4);
                Tool(put, "Merge", Wire("Background", stack) + Wire("Foreground", draw) + Set("PerformDepthMerge", "0") + Set("SubtractiveAdditive", "0") + (plan.Inks[ink].Marker ? Set("Blend", "0.35") : ""), 5); stack = put;
            }
            row++; const string cast = "n1*geta2b(x-n2/1920,y+n3/1080)";
            Tool("InkCast" + l, "Custom", Wire("Image1", "InkShadowColor") + Wire("Image2", stack) + Live("NumberIn1", "0", "InkCtrl.Shadow") + Live("NumberIn2", "5", "InkCtrl.ShadowX") + Live("NumberIn3", "5", "InkCtrl.ShadowY")
                + Text("RedExpression", "r1*" + cast) + Text("GreenExpression", "g1*" + cast) + Text("BlueExpression", "b1*" + cast) + Text("AlphaExpression", cast), 2);
            Tool("InkCastBlur" + l, "Blur", Wire("Input", "InkCast" + l) + Live("XBlurSize", "3", "InkCtrl.ShadowBlur"), 3);
            Tool("InkLook" + l, "Merge", Wire("Background", "InkCastBlur" + l) + Wire("Foreground", stack) + Set("PerformDepthMerge", "0"), 4);
            Tool("InkHold" + l, "TimeStretcher", Wire("Input", "InkLook" + l) + Live("SourceTime", "0", $"iif(InkCtrl.Wobble>0,floor(time*InkCtrl.WobbleSpeed/{fpsText})%4,0)") + Set("InterpolateBetweenFrames", "0"), 5);
            row++;
            Tool("InkTime" + l, "Custom", Wire("Image1", "InkSolid") + Wire("Image2", "InkMap") + Text("AlphaExpression", $"getr2b({At(layer.First().Panel, "x", "y")})"), 2);
            Tool("InkTimeHold" + l, "TimeStretcher", Wire("Input", "InkTime" + l) + Set("SourceTime", "0") + Set("InterpolateBetweenFrames", "0"), 3);
            Tool("InkReveal" + l, "BrightnessContrast", Wire("Input", "InkTimeHold" + l) + Live("Low", "0.098", "0.9-" + reveal) + Live("High", "0.1", "0.902-" + reveal) + Set("ClipBlack", "1") + Set("ClipWhite", "1") + Set("Alpha", "1"), 4);
            Tool("InkMerge" + l, "Merge", Wire("Background", last) + Wire("Foreground", "InkHold" + l) + Wire("EffectMask", "InkReveal" + l) + Live("Blend", "1", "InkCtrl.Opacity") + Set("PerformDepthMerge", "0"), 5); last = "InkMerge" + l; row++;
        }
        row = 0; Tool("InkCtrl", "Background", Paint(["0", "0", "0"], "0") + string.Concat(looks.Select(l => Set(l.Id, F(l.Def)))), 5, $"\t\t\t\t\tUserControls = ordered() {{ {string.Concat(looks.Select(l => Slider(l.Id, l.Min, l.Max, l.Def)))}}},\n");
        string path = mapFile.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return "{\n\tTools = ordered() {\n\t\tInkNotes = GroupOperator {\n\t\t\tNameSet = true,\n\t\t\tInputs = ordered() {\n" + pub + "\t\t\t},\n"
            + $"\t\t\tOutputs = {{ MainOutput1 = InstanceOutput {{ SourceOp = \"{last}\", Source = \"Output\", }}, }},\n\t\t\tViewInfo = GroupInfo {{ Pos = {{ 0, 0 }} }},\n\t\t\tTools = ordered() {{\n"
            + $"\t\t\t\tInkMap = Loader {{\n\t\t\t\t\tNameSet = true,\n\t\t\t\t\tClips = {{ Clip {{ ID = \"Clip1\", Filename = \"{path}\", FormatID = \"PNGFormat\", StartFrame = -1, LengthSetManually = true, TrimIn = 0, TrimOut = 0, ExtendFirst = 0, ExtendLast = 0, Loop = 1, AspectMode = 0, Depth = 0, TimeCode = 0, GlobalStart = -2000000000, GlobalEnd = 0, }}, }},\n\t\t\t\t\tViewInfo = OperatorInfo {{ Pos = {{ 0, -99 }} }},\n\t\t\t\t}},\n"
            + tools + "\t\t\t},\n\t\t},\n\t},\n\tActiveTool = \"InkNotes\",\n}\n";
    }
}
