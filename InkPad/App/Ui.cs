using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using InkPad.Core;

namespace InkPad.App;

// Colors, icons and small building blocks shared by both windows.
public static class Ui
{
    static IBrush B(string hex) => new SolidColorBrush(Color.Parse(hex));
    public static readonly IBrush Back = B("#232427"), Side = B("#1b1c1e"), Panel = B("#2c2d31"), Line = B("#44464b"), Ink = B("#f1f1f2"), Soft = B("#b4b6bb"), Hot = B("#ff7a66"), OnHot = B("#1b1c1e"), Clear = Brushes.Transparent;

    public static readonly Dictionary<string, string> Icons = new()
    {
        ["add"] = "M12,5 V19 M5,12 H19", ["more"] = "M5,12 H5.1 M12,12 H12.1 M19,12 H19.1", ["side"] = "M4,5 H20 V19 H4 Z M9.5,5 V19",
        ["undo"] = "M8,5 L4,9 L8,13 M4,9 H14 A6,6 0 0 1 14,21 H11", ["redo"] = "M16,5 L20,9 L16,13 M20,9 H10 A6,6 0 0 0 10,21 H13",
        ["Select"] = "M5,3 L19,11 L13,13 L10,19 Z", ["Pen"] = "M4,20 L5,15 L16,4 L20,8 L9,19 Z", ["Marker"] = "M9,14 L6,17 V20 H10 L12,18 M9,14 L12,18 L20,9 L15,4 Z M4,21 H20",
        ["Erase"] = "M8,20 L3,15 L14,4 L20,10 L10,20 Z M8,10 L14,16 M10,20 H20", ["Type"] = "M5,7 V5 H19 V7 M12,5 V19 M9,19 H15", ["Line"] = "M5,19 L19,5",
        ["Arrow"] = "M5,19 L19,5 M10,5 H19 V14", ["Box"] = "M4,6 H20 V18 H4 Z", ["Oval"] = "M3.5,12 A8.5,6.5 0 1 1 20.5,12 A8.5,6.5 0 1 1 3.5,12 Z",
    };

    public static Control Icon(string name) => new Viewbox { Width = 20, Height = 20, Child = new Canvas { Width = 24, Height = 24, Children = { new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(Icons[name]), Stroke = Ink, StrokeThickness = name == "more" ? 3 : 1.8, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round } } } };

    public static Button Button(object content, Action click, string look = "", string? tip = null)
    {
        var b = new Button { Content = content, Background = Clear, MinHeight = 40, Padding = new(12, 0), CornerRadius = new(8), VerticalContentAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Center, Focusable = true };
        if (look == "go") { b.Background = Hot; b.Foreground = OnHot; b.FontWeight = FontWeight.Bold; }
        if (look == "wide") { b.HorizontalAlignment = HorizontalAlignment.Stretch; b.BorderBrush = Line; b.BorderThickness = new(1); }
        if (tip != null) { ToolTip.SetTip(b, tip); AutomationProperties.SetName(b, tip); }
        b.Click += (_, _) => click(); return b;
    }

    public static Button IconButton(string icon, string tip, Action click) { var b = Button(Icon(icon), click, "", tip); b.Width = 40; b.Padding = default; b.Focusable = false; return b; }
    public static TextBlock Text(string s, double size = 14, IBrush? color = null, bool bold = false) => new() { Text = s, FontSize = size, Foreground = color ?? Ink, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
    public static Control Row(string label, Control c) { DockPanel.SetDock(c, Dock.Right); c.VerticalAlignment = VerticalAlignment.Center; return new DockPanel { MinHeight = 44, Children = { c, Text(label) } }; }

    // A small window that asks for one line of text. Gives back null if it was cancelled.
    public static async Task<string?> Ask(Window owner, string title, string value)
    {
        var box = new TextBox { Text = value, MaxLength = 60 }; string? result = null;
        var w = new Window { Title = title, Width = 380, SizeToContent = SizeToContent.Height, CanResize = false, Background = Panel, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        void Ok() { result = box.Text?.Trim(); w.Close(); }
        w.Content = new StackPanel { Margin = new(20), Spacing = 14, Children = { Text(title, 18, null, true), box, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { Button("Cancel", w.Close), Button("Save", Ok, "go") } } } };
        w.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Ok(); } if (e.Key == Key.Escape) w.Close(); };
        w.Opened += (_, _) => { box.Focus(); box.SelectAll(); };
        await w.ShowDialog(owner); return string.IsNullOrEmpty(result) ? null : result;
    }

    public static async Task<bool> Confirm(Window owner, string title, string text, string yes)
    {
        bool ok = false; var w = new Window { Title = title, Width = 400, SizeToContent = SizeToContent.Height, CanResize = false, Background = Panel, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        w.Content = new StackPanel { Margin = new(20), Spacing = 14, Children = { Text(title, 18, null, true), Text(text), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Children = { Button("Cancel", w.Close), Button(yes, () => { ok = true; w.Close(); }, "go") } } } };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        await w.ShowDialog(owner); return ok;
    }
}

// Tools, inks, sizes and undo. Used by the main window and the overlay.
public class ToolBar : StackPanel
{
    static readonly (Tool Tool, string Name, Key Key)[] Tools =
    [
        (Tool.Select, "Select", Key.V), (Tool.Pen, "Pen", Key.P), (Tool.Marker, "Highlighter", Key.H), (Tool.Erase, "Eraser", Key.E), (Tool.Type, "Type", Key.T),
        (Tool.Line, "Line", Key.L), (Tool.Arrow, "Arrow", Key.A), (Tool.Box, "Box", Key.R), (Tool.Oval, "Circle", Key.C),
    ];
    public static Tool? For(Key k) { foreach (var t in Tools) if (t.Key == k) return t.Tool; return null; }

    public ToolBar(Editor ed)
    {
        Orientation = Orientation.Horizontal; Spacing = 2; var update = new List<Action>();
        void Gap() => Children.Add(new Border { Width = 1, Height = 24, Background = Ui.Line, Margin = new(5, 0) });
        void Mark(Button b, Func<bool> on) => update.Add(() => { b.BorderBrush = on() ? Ui.Ink : Ui.Clear; b.BorderThickness = new(2); b.Background = on() ? Ui.Line : Ui.Clear; });

        foreach (var (t, name, key) in Tools) { var b = Ui.IconButton(t.ToString(), $"{name} ({key})", () => ed.SetTool(t)); Mark(b, () => ed.Tool == t); Children.Add(b); }
        Gap();
        for (int i = 0; i < Sheet.Inks.Length; i++)
        {
            var (name, hex) = Sheet.Inks[i]; var b = Ui.IconButton("add", $"{name} ({i + 1})", () => ed.SetColor(hex)); b.Width = 34;
            b.Content = new Avalonia.Controls.Shapes.Ellipse { Width = 20, Height = 20, Fill = new SolidColorBrush(Color.Parse(hex)) }; Mark(b, () => ed.Color == hex); Children.Add(b);
        }
        var swatch = new Avalonia.Controls.Shapes.Ellipse { Width = 20, Height = 20, Stroke = Ui.Soft, StrokeThickness = 2, StrokeDashArray = [2, 2] };
        var mix = Ui.IconButton("add", "Custom color", () => { }); mix.Width = 34; mix.Content = swatch; mix.Flyout = Mixer(ed); Mark(mix, () => Sheet.Inks.All(k => k.Hex != ed.Color));
        update.Add(() => swatch.Fill = Sheet.Inks.All(k => k.Hex != ed.Color) ? new SolidColorBrush(Color.Parse(ed.Color)) : Ui.Clear); Children.Add(mix);
        Gap();
        for (int i = 0; i < 3; i++) { int n = i; var b = Ui.IconButton("add", new[] { "Thin", "Medium", "Thick" }[i], () => ed.SetSize(n)); b.Width = 34; b.Content = new Avalonia.Controls.Shapes.Ellipse { Width = 5 + i * 5, Height = 5 + i * 5, Fill = Ui.Ink }; Mark(b, () => ed.Size == n); Children.Add(b); }
        Gap();
        var undo = Ui.IconButton("undo", "Undo (Ctrl+Z)", ed.Undo); var redo = Ui.IconButton("redo", "Redo (Ctrl+Y)", ed.Redo); Children.Add(undo); Children.Add(redo);
        update.Add(() => { undo.IsHitTestVisible = ed.CanUndo; redo.IsHitTestVisible = ed.CanRedo; undo.Opacity = ed.CanUndo ? 1 : .35; redo.Opacity = ed.CanRedo ? 1 : .35; });
        void All() { foreach (var u in update) u(); }
        ed.Changed += All; All();
    }

    // Hue, strength and brightness sliders. The color applies as you drag, and touches the selection only when you let go of the panel.
    static Flyout Mixer(Editor ed)
    {
        var h = new Slider { Maximum = 359, Value = 258 }; var s = new Slider { Maximum = 100, Value = 45 }; var v = new Slider { Maximum = 100, Value = 100 };
        var show = new Border { Height = 34, CornerRadius = new(8) };
        string Hex() { var c = new HsvColor(1, h.Value, s.Value / 100, v.Value / 100).ToRgb(); return $"#{c.R:x2}{c.G:x2}{c.B:x2}"; }
        void Paint() => show.Background = new SolidColorBrush(Color.Parse(Hex()));
        foreach (var x in new[] { h, s, v }) x.PropertyChanged += (_, e) => { if (e.Property == RangeBase.ValueProperty) Paint(); };
        Paint(); var f = new Flyout { Placement = PlacementMode.Bottom };
        f.Content = new StackPanel { Width = 240, Spacing = 4, Children = { show, Ui.Text("Color", 13, Ui.Soft), h, Ui.Text("Strength", 13, Ui.Soft), s, Ui.Text("Brightness", 13, Ui.Soft), v, Ui.Button("Use this color", () => { ed.SetColor(Hex()); f.Hide(); }, "go") } };
        return f;
    }
}

// Single-key shortcuts that work in both windows.
public static class Keys
{
    public static bool Tools(KeyEventArgs e, Editor ed)
    {
        var m = e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Alt | KeyModifiers.Meta); bool shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (m == KeyModifiers.Control)
            switch (e.Key)
            {
                case Key.Z: if (shift) ed.Redo(); else ed.Undo(); return true;
                case Key.Y: ed.Redo(); return true;
                case Key.A: ed.PickAll(); return true;
                case Key.D: ed.Paste(ed.Picked.ToArray(), ed.PickedPictures.ToArray(), 40); return true;
                default: return false;
            }
        if (m != KeyModifiers.None) return false;
        if (ToolBar.For(e.Key) is { } t && !shift) { ed.SetTool(t); return true; }
        int n = e.Key - Key.D1; if (n >= 0 && n < Sheet.Inks.Length && !shift) { ed.SetColor(Sheet.Inks[n].Hex); return true; }
        double by = shift ? 40 : 8;
        switch (e.Key)
        {
            case Key.OemOpenBrackets: ed.SetSize(ed.Size - 1); return true;
            case Key.OemCloseBrackets: ed.SetSize(ed.Size + 1); return true;
            case Key.Delete or Key.Back: ed.DeleteSelected(); return true;
            case Key.Left when ed.Selected.Count > 0: ed.Shift(-by, 0); return true;
            case Key.Right when ed.Selected.Count > 0: ed.Shift(by, 0); return true;
            case Key.Up when ed.Selected.Count > 0: ed.Shift(0, -by); return true;
            case Key.Down when ed.Selected.Count > 0: ed.Shift(0, by); return true;
            case Key.PageDown: ed.Turn(1); return true;
            case Key.PageUp: ed.Turn(-1); return true;
        }
        return false;
    }
}
