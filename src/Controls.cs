using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Media;

// Картинка клавиатуры: тёмные клавиши, из-под которых светит подсветка.
public class Board : FrameworkElement
{
    public Func<BoardKey, Color> Glow = k => Colors.Black;
    public Func<BoardKey, string> Note = k => null;      // что назначено
    public Func<BoardKey, Color> Cap = k => Colors.Transparent; // особый цвет клавиши
    public Action<BoardKey> Picked; public bool Drag, Mini; public BoardKey Selected;
    BoardKey last;
    static readonly Typeface Face = new Typeface(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    static readonly Brush Frame = Frozen(new LinearGradientBrush(Color.FromRgb(44, 47, 53), Color.FromRgb(31, 33, 38), 90));

    static Brush Frozen(Brush b) { b.Freeze(); return b; }
    static Brush Solid(Color c) { return Frozen(new SolidColorBrush(c)); }

    public Board()
    {
        AutomationProperties.SetName(this, "Клавиатура");
        Focusable = true; FocusVisualStyle = null;
    }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this); }
    double Unit { get { return Math.Max(1, Math.Min(ActualWidth / 16.5, ActualHeight / 6.5)); } }
    Point Origin { get { return new Point((ActualWidth - Unit * 16) / 2, (ActualHeight - Unit * 6) / 2); } }
    Rect Place(BoardKey k)
    {
        double u = Unit, gap = u * 0.055; var o = Origin;
        return new Rect(o.X + k.Box.X * u + gap, o.Y + k.Box.Y * u + gap, k.Box.Width * u - gap * 2, u - gap * 2);
    }

    void Pick(Point p, bool first)
    {
        var k = KeyLayout.Keys.FirstOrDefault(i => Place(i).Contains(p));
        if (k == null || Picked == null || (!first && k == last)) return;
        last = k; Picked(k); InvalidateVisual();
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); CaptureMouse(); Pick(e.GetPosition(this), true); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }
    protected override void OnMouseMove(MouseEventArgs e) { if (Drag && e.LeftButton == MouseButtonState.Pressed && IsMouseCaptured) Pick(e.GetPosition(this), false); }

    // Стрелками можно ходить по клавишам, Enter или пробел выбирает.
    protected override void OnKeyDown(KeyEventArgs e)
    {
        int dx = e.Key == Key.Right ? 1 : e.Key == Key.Left ? -1 : 0, dy = e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0;
        if (Mini || Picked == null) return;
        if ((e.Key == Key.Enter || e.Key == Key.Space) && last != null) { Picked(last); InvalidateVisual(); e.Handled = true; return; }
        if (dx == 0 && dy == 0) return;
        e.Handled = true;
        if (last == null) last = KeyLayout.Keys[0];
        else
        {
            var row = KeyLayout.Keys.Where(k => k.Row == last.Row + dy).ToList();
            if (row.Count == 0) return;
            last = dy != 0 ? row.OrderBy(k => Math.Abs(k.X - last.X)).First() : row[Math.Max(0, Math.Min(row.Count - 1, row.IndexOf(last) + dx))];
        }
        InvalidateVisual();
    }
    protected override void OnGotKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }
    protected override void OnLostKeyboardFocus(KeyboardFocusChangedEventArgs e) { InvalidateVisual(); }

    protected override void OnRender(DrawingContext g)
    {
        double u = Unit; var o = Origin; double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        g.DrawRoundedRectangle(Frame, null, new Rect(o.X - u * 0.22, o.Y - u * 0.22, u * 16.44, u * 6.44), u * 0.25, u * 0.25);
        g.DrawRoundedRectangle(Solid(Color.FromRgb(17, 18, 20)), null, new Rect(o.X - u * 0.04, o.Y - u * 0.04, u * 16.08, u * 6.08), u * 0.14, u * 0.14);
        foreach (var k in KeyLayout.Keys) // сначала весь свет, чтобы он не ложился на соседние клавиши
        {
            var c = Glow(k); if (c == Colors.Black) continue;
            var r = Place(k);
            for (int i = 3; i >= 0; i--)
            {
                double grow = u * 0.035 * i;
                g.DrawRoundedRectangle(Solid(Color.FromArgb((byte)(i == 0 ? 255 : 110 - i * 28), c.R, c.G, c.B)), null, Rect.Inflate(r, grow, grow), u * 0.12 + grow, u * 0.12 + grow);
            }
        }
        foreach (var k in KeyLayout.Keys)
        {
            var r = Place(k); var glow = Glow(k); var cap = Cap(k); string note = Note(k); bool lit = glow != Colors.Black;
            var face = Rect.Inflate(r, -u * 0.035, -u * 0.035);
            bool letter = k.Name.Length == 1 || k.Name == "Пробел";
            var body = cap != Colors.Transparent ? cap : letter ? Color.FromRgb(50, 53, 60) : Color.FromRgb(39, 42, 48);
            if (Mini) { g.DrawRoundedRectangle(Solid(lit ? glow : body), null, face, u * 0.12, u * 0.12); continue; }
            g.DrawRoundedRectangle(Solid(Lighting.Blend(body, glow, lit ? 0.16 : 0)), null, face, u * 0.1, u * 0.1);
            g.DrawRoundedRectangle(Solid(Color.FromArgb(16, 255, 255, 255)), null, new Rect(face.X + u * 0.06, face.Y + u * 0.03, face.Width - u * 0.12, face.Height - u * 0.14), u * 0.09, u * 0.09);
            // подпись светится цветом подсветки, но остаётся читаемой
            var ink = cap != Colors.Transparent ? Color.FromRgb(20, 20, 22) : lit ? Lighting.Blend(glow, Colors.White, 0.45) : Color.FromRgb(214, 215, 218);
            var name = Text(L.T(k.Name), k.Name.Length == 1 ? u * 0.29 : u * 0.2, ink, face.Width - u * 0.06, dpi);
            double shift = note == null ? 0 : u * 0.14;
            g.DrawText(name, new Point(face.X + (face.Width - name.Width) / 2, face.Y + (face.Height - name.Height) / 2 - shift));
            if (note != null)
            {
                var t = Text(L.T(note), Math.Max(9, u * 0.165), Color.FromRgb(255, 150, 100), face.Width - u * 0.08, dpi);
                g.DrawText(t, new Point(face.X + (face.Width - t.Width) / 2, face.Bottom - u * 0.1 - t.Height));
            }
            if (k == Selected) g.DrawRoundedRectangle(null, new Pen(Solid(Color.FromRgb(255, 122, 61)), 2.5), r, u * 0.12, u * 0.12);
            else if (IsKeyboardFocused && k == last) g.DrawRoundedRectangle(null, new Pen(Brushes.White, 1.5), r, u * 0.12, u * 0.12);
        }
    }

    static FormattedText Text(string s, double size, Color c, double width, double dpi)
    {
        return new FormattedText(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, size, Solid(c), dpi) { MaxTextWidth = Math.Max(1, width), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
    }
}

// Выбор цвета: квадрат «насыщенность и яркость» и полоска оттенка справа.
public class Picker : FrameworkElement
{
    const double Bar = 18, Gap = 12;
    double h = 0.05, s = 0.8, v = 1; bool onBar;
    public Action<Color> Changed;
    static readonly Brush Rainbow = new LinearGradientBrush(new GradientStopCollection(Enumerable.Range(0, 7).Select(i => new GradientStop(Lighting.Hsv(i / 6.0, 1, 1), i / 6.0))), 90);

    public Picker() { AutomationProperties.SetName(this, "Выбор цвета мышью. Рядом есть поле для кода цвета"); Cursor = Cursors.Cross; }

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() { return new System.Windows.Automation.Peers.FrameworkElementAutomationPeer(this); }

    public void Set(Color c)
    {
        double nh, ns, nv; Lighting.ToHsv(c, out nh, out ns, out nv);
        if (Lighting.Hsv(h, s, v) == c) return; // иначе у серых и чёрного потеряется оттенок
        if (ns > 0 && nv > 0) h = nh;
        s = ns; v = nv; InvalidateVisual();
    }

    void Move(Point p)
    {
        double w = ActualWidth - Bar - Gap;
        Func<double, double, double> part = (x, max) => Math.Max(0, Math.Min(1, x / max));
        if (onBar) h = Math.Min(part(p.Y, ActualHeight), 0.999); else { s = part(p.X, w); v = 1 - part(p.Y, ActualHeight); }
        InvalidateVisual(); if (Changed != null) Changed(Lighting.Hsv(h, s, v));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { onBar = e.GetPosition(this).X > ActualWidth - Bar - Gap / 2; CaptureMouse(); Move(e.GetPosition(this)); }
    protected override void OnMouseMove(MouseEventArgs e) { if (IsMouseCaptured) Move(e.GetPosition(this)); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { ReleaseMouseCapture(); }

    protected override void OnRender(DrawingContext g)
    {
        double w = Math.Max(1, ActualWidth - Bar - Gap), t = ActualHeight; var area = new Rect(0, 0, w, t);
        var clear = Color.FromArgb(0, 255, 255, 255);
        g.DrawRoundedRectangle(new SolidColorBrush(Lighting.Hsv(h, 1, 1)), null, area, 8, 8);
        g.DrawRoundedRectangle(new LinearGradientBrush(Colors.White, clear, 0), null, area, 8, 8);
        g.DrawRoundedRectangle(new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90), null, area, 8, 8);
        g.DrawRoundedRectangle(Rainbow, null, new Rect(w + Gap, 0, Bar, t), 6, 6);
        var pen = new Pen(Brushes.White, 2.5); var dark = new Pen(new SolidColorBrush(Color.FromArgb(140, 0, 0, 0)), 1);
        var at = new Point(Math.Max(7, Math.Min(w - 7, s * w)), Math.Max(7, Math.Min(t - 7, (1 - v) * t)));
        g.DrawEllipse(null, dark, at, 8, 8); g.DrawEllipse(null, pen, at, 6.5, 6.5);
        g.DrawRoundedRectangle(null, pen, new Rect(w + Gap - 1, Math.Max(0, Math.Min(t - 8, h * t - 4)), Bar + 2, 8), 3, 3);
    }
}

// Ловит клавиши для записи макроса и для проверки, пока открыто наше окно.
public class KeyHook : IDisposable
{
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, uint thread);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern IntPtr GetModuleHandle(string name);

    readonly Proc proc; readonly IntPtr hook; readonly Func<int, bool> take; readonly Action<int, bool> key; readonly bool repeats;
    public readonly HashSet<int> Held = new HashSet<int>();

    // take решает, забрать ли клавишу у Windows; repeats: сообщать и об автоповторе
    public KeyHook(Func<int, bool> take, Action<int, bool> key, bool repeats = false)
    {
        this.take = take; this.key = key; this.repeats = repeats; proc = Handle; // ссылку держим в поле, иначе её соберёт сборщик мусора
        hook = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
        if (hook == IntPtr.Zero) throw new InvalidOperationException("Windows не дала следить за клавишами.");
    }
    public void Dispose() { UnhookWindowsHookEx(hook); }

    IntPtr Handle(int code, IntPtr w, IntPtr l)
    {
        if (code == 0 && System.Runtime.InteropServices.Marshal.ReadIntPtr(l, 16).ToInt64() != Engine.Mark)
        {
            int scan = System.Runtime.InteropServices.Marshal.ReadInt32(l, 4), flags = System.Runtime.InteropServices.Marshal.ReadInt32(l, 8);
            int hid = Codes.FromScan(scan, (flags & 1) == 1); bool down = (flags & 0x80) == 0;
            // отпускание глотаем, только если глотали нажатие: иначе клавиша «залипнет» в Windows
            if (hid != 0 && (Held.Contains(hid) || down && take(hid)))
            {
                if (down ? Held.Add(hid) || repeats : Held.Remove(hid)) key(hid, down);
                return (IntPtr)1;
            }
        }
        return CallNextHookEx(hook, code, w, l);
    }
}
