using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;

public class Ui
{
    static readonly string Home = AppDomain.CurrentDomain.BaseDirectory, BackupFile = Path.Combine(Home, "backup", "led.bin"), SettingsFile = Path.Combine(Home, "settings.k2"), ProfileDir = Path.Combine(Home, "profiles");
    static readonly Color Orange = Color.FromRgb(255, 122, 61), Teal = Color.FromRgb(88, 190, 165);

    public readonly Window Window;
    readonly Board board = new Board(); readonly Picker picker = new Picker();
    readonly Stopwatch clock = Stopwatch.StartNew();
    readonly Engine engine = new Engine(); readonly System.Windows.Forms.NotifyIcon tray = new System.Windows.Forms.NotifyIcon();
    Setup now = new Setup(), saved = new Setup(); // saved: последнее сохранённое, клавиши и макросы из него работают
    byte[] lit; // подсветка, которая лежит в клавиатуре; null: неизвестно
    bool online, busy, loading, quitting, told; string trouble; string page = ""; Color paint = Orange;
    KeyHook hook; bool recording; long lastStep; string keyTab = Codes.Groups[0].Key;
    readonly HashSet<int> tested = new HashSet<int>(); int mostHeld;
    BoardKey swapFrom; // ждём щелчка по второй клавише

    T Get<T>(string name) where T : class { return (T)Window.FindName(name); }
    Button Btn(string name) { return Get<Button>(name); }
    static void Show(UIElement e, bool on) { e.Visibility = on ? Visibility.Visible : Visibility.Collapsed; }
    // Checked, а не Click: так переключатель работает и из программы чтения с экрана.
    void Toggled(CheckBox c, Action act) { c.Checked += delegate { if (!loading) act(); }; c.Unchecked += delegate { if (!loading) act(); }; }
    Style Look(string key) { return (Style)Window.Resources[key]; }

    public Ui()
    {
        L.Start(Home);
        using (var s = typeof(Ui).Assembly.GetManifestResourceStream("ui.xaml")) Window = (Window)XamlReader.Load(s);
        Get<Border>("BoardHost").Child = board; Get<Border>("PickerHost").Child = picker;
        board.Picked = KeyPicked;
        foreach (var p in Pages) { string id = p[0]; Get<RadioButton>("Nav" + id).Checked += delegate { ShowPage(id); }; }
        Btn("BrightRestore").Click += delegate { RestoreBright(); };
        BuildLight(); BuildKeys(); BuildMacro(); BuildOther(); BuildTray(); BuildLang(); Translate(Window);
        if (File.Exists(SettingsFile) && !Try(delegate { saved = Setup.Unpack(File.ReadAllBytes(SettingsFile)); now = saved.Copy(); engine.Set(saved); })) trouble = Get<TextBlock>("Status").Text;

        var anim = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        anim.Tick += delegate { if (page == "Light" && Window.IsVisible && Window.WindowState != WindowState.Minimized && SystemParameters.ClientAreaAnimation && Lighting.Moves(Lighting.Active(now.Leds))) board.InvalidateVisual(); };
        anim.Start();
        var watch = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        watch.Tick += delegate { Watch(); };
        Window.SourceInitialized += delegate { DarkTitle(); };
        Window.Loaded += delegate { Get<RadioButton>("NavLight").IsChecked = true; if (trouble != null) Say(trouble, true); Watch(); watch.Start(); };
        Window.Closing += (s, e) => {
            if (quitting) return;
            e.Cancel = true;
            StopHook(); Window.Hide(); // крестик всегда прячет к часам; запись в клавиатуру, если идёт, доделается
            if (!told) tray.ShowBalloonTip(5000, "Keychron K2", L.T("Программа осталась у часов. Выйти совсем: правой кнопкой по значку."), System.Windows.Forms.ToolTipIcon.Info);
            told = true;
        };
    }

    void BuildTray()
    {
        tray.Icon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName); tray.Text = "Keychron K2"; tray.Visible = true;
        tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Open(); };
        tray.ContextMenu = new System.Windows.Forms.ContextMenu(new[] {
            new System.Windows.Forms.MenuItem(L.T("Открыть"), delegate { Open(); }), new System.Windows.Forms.MenuItem(L.T("Выход"), delegate { Quit(); }) });
    }

    public void Open() { Window.Show(); if (Window.WindowState == WindowState.Minimized) Window.WindowState = WindowState.Normal; Window.Activate(); }

    void Quit()
    {
        if (busy) return;
        if (Dirty)
        {
            Open();
            if (MessageBox.Show(Window, L.T("Изменения не сохранены. Закрыть без них?"), "Keychron K2", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        }
        quitting = true; StopHook(); engine.StopMacros(); tray.Dispose(); Application.Current.Shutdown();
    }

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr w, int attr, ref int value, int size);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(uint action, uint param, IntPtr pv, uint flags);
    void DarkTitle()
    {
        var h = new WindowInteropHelper(Window).Handle; int dark = 1, color = 0x1A1716; // BGR, как фон окна
        DwmSetWindowAttribute(h, 20, ref dark, 4); DwmSetWindowAttribute(h, 35, ref color, 4);
    }

    // ---------- общее ----------

    static readonly string[][] Pages = {
        new[] { "Light", "Подсветка", "Выбери эффект, раскрась клавиши сам или поставь флаг." },
        new[] { "Keys", "Клавиши", "Щёлкни по клавише и выбери, что она будет делать. Действует, пока программа запущена." },
        new[] { "Macro", "Макросы", "Щёлкни по клавише, на которую повесить макрос, и запиши нажатия. Действует, пока программа запущена." },
        new[] { "Profiles", "Профили", "Подсветка, клавиши и макросы вместе, под своим названием." },
        new[] { "Test", "Проверка клавиш", "Нажимай все клавиши подряд: рабочие закрасятся." },
        new[] { "More", "Настройки", "Игровой режим, сброс и полезные сочетания." } };

    void ShowPage(string id)
    {
        StopHook(); page = id; swapFrom = null;
        foreach (var p in Pages) { Show(Get<FrameworkElement>("Page" + p[0]), p[0] == id); if (p[0] == id) { Get<TextBlock>("Title").Text = p[1]; Get<TextBlock>("Hint").Text = p[2]; } }
        Show(Get<Border>("BoardHost"), id != "Profiles" && id != "More");
        board.Drag = id == "Light"; board.Selected = id == "Keys" || id == "Macro" ? board.Selected : null;
        board.Glow = k => id == "Light" ? Lighting.Preview(now.Leds, k, clock.Elapsed.TotalSeconds) : Colors.Black;
        board.Note = k => id == "Keys" || id == "Macro" ? Codes.Describe(now.Map.Get(k.Index)) : null;
        board.Cap = k => id != "Test" || k.Hid == 0 ? Colors.Transparent : hook != null && hook.Held.Contains(k.Hid) ? Orange : tested.Contains(k.Hid) ? Teal : Colors.Transparent;
        Say("");
        if (id == "Test") StartHook((hid, down) => Tested(hid, down));
        Refresh();
    }

    bool LightDirty { get { return lit == null || !now.Leds.SequenceEqual(lit); } }
    bool Dirty { get { return online && LightDirty || !now.KeyPart().SequenceEqual(saved.KeyPart()); } }

    void Refresh()
    {
        if (page == "Light") RefreshLight();
        if (page == "Keys") RefreshKeys();
        if (page == "Macro") RefreshMacro();
        if (page == "Profiles") RefreshProfiles();
        if (page == "Test") RefreshTest();
        if (page == "More") { loading = true; Get<CheckBox>("WinLock").IsChecked = now.WinLock; Get<CheckBox>("AutoStart").IsChecked = AutoStart; loading = false; }
        Changed();
    }

    void Changed()
    {
        bool dirty = Dirty;
        if (dirty && !saving) SaveSoon();
        Translate(Window);
        board.InvalidateVisual();
    }

    void Say(string text, bool bad = false)
    {
        // зелёные подтверждения не показываем: только ошибки и подсказки, что делать дальше
        if (!bad && !text.StartsWith("Идёт запись") && !text.StartsWith("Теперь щёлкни")) text = "";
        var s = Get<TextBlock>("Status"); s.Text = L.T(text); s.Foreground = new SolidColorBrush(bad ? Color.FromRgb(255, 138, 120) : Color.FromRgb(140, 210, 185));
    }

    // Язык: русский встроен, остальные лежат файлами lang\xx.txt рядом с программой.
    public static bool Restart;
    void BuildLang()
    {
        // английский первым, остальные по алфавиту своих названий
        var langs = new[] { new KeyValuePair<string, string>("ru", "Русский") }.Concat(L.Names.Where(p => File.Exists(Path.Combine(Home, "lang", p.Key + ".txt"))))
            .OrderBy(p => p.Key != "en").ThenBy(p => p.Value, StringComparer.Ordinal);
        foreach (var p in langs)
        {
            var code = p.Key; var chip = new RadioButton { Content = p.Value, Style = Look("Chip"), GroupName = "lang", IsChecked = code == L.Code, Tag = "lang" };
            chip.Checked += delegate {
                if (code == L.Code || !Try(delegate { File.WriteAllText(Path.Combine(Home, "language.txt"), code); })) return;
                Restart = true; Quit(); if (!quitting) Restart = false;
            };
            Get<WrapPanel>("Lang").Children.Add(chip);
        }
    }

    // Переводим всё, что видно в окне; строки, которых нет в словаре, остаются как есть.
    static void Translate(object o)
    {
        if (!L.On) return;
        var d = o as DependencyObject; if (d == null || d is FrameworkElement && "lang".Equals(((FrameworkElement)d).Tag)) return; // названия языков не переводим
        var tb = d as TextBlock; if (tb != null && tb.Inlines.Count <= 1) { var t = L.T(tb.Text); if (t != tb.Text) tb.Text = t; }
        var c = d as ContentControl; if (c != null && c.Content is string) { var t = L.T((string)c.Content); if (t != (string)c.Content) c.Content = t; }
        var fe = d as FrameworkElement;
        if (fe != null && fe.ToolTip is string) fe.ToolTip = L.T((string)fe.ToolTip);
        var n = AutomationProperties.GetName(d); if (!string.IsNullOrEmpty(n)) { var t = L.T(n); if (t != n) AutomationProperties.SetName(d, t); }
        foreach (var child in LogicalTreeHelper.GetChildren(d)) Translate(child);
    }

    bool Ask(string text) { return MessageBox.Show(Window, L.T(text), "Keychron K2", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK; }

    // Ошибки файлов и клавиатуры показываем внизу окна, остальные скрывать нельзя.
    bool Try(Action work)
    {
        try { work(); return true; }
        catch (IOException e) { Say(e.Message, true); }
        catch (InvalidOperationException e) { Say(e.Message, true); }
        catch (UnauthorizedAccessException e) { Say(e.Message, true); }
        return false;
    }

    async Task<bool> WithKeyboard(string text, Action<KeyboardLink> work)
    {
        busy = true;
        Exception error = null;
        try { await Task.Run(() => { using (var kb = KeyboardLink.Open()) work(kb); }); }
        catch (IOException e) { error = e; }
        busy = false;
        if (error != null) Say(error.Message, true);
        return error == null;
    }

    void SetOnline(bool on)
    {
        online = on;
        Get<System.Windows.Shapes.Ellipse>("Dot").Fill = new SolidColorBrush(on ? Teal : Color.FromRgb(230, 110, 90));
        Get<TextBlock>("Link").Text = on ? "K2 подключена по кабелю" : "K2 не видна. Подключи кабель, переключатель сбоку на Cable";
    }

    async void Watch()
    {
        if (busy || !Window.IsVisible) return;
        bool here = KeyboardLink.Present();
        if (here == online && here) return;
        if (!here) { SetOnline(false); Changed(); return; }
        bool keep = lit != null && LightDirty; // кабель отходил, а правки остались
        byte[] read = null;
        if (!await WithKeyboard("Читаю подсветку клавиатуры…", kb => read = kb.ReadLeds())) return;
        Try(delegate {
            Directory.CreateDirectory(Path.GetDirectoryName(BackupFile));
            if (!File.Exists(BackupFile)) File.WriteAllBytes(BackupFile, read);
        });
        lit = read; if (!keep) now.Leds = (byte[])read.Clone();
        SetOnline(true); Refresh();
    }

    void RestoreBright()
    {
        if (!online) { Say("Подключи клавиатуру кабелем.", true); return; }
        lit = null; Save("Подсветка вернулась как в программе.");
    }

    // Отдельной кнопки сохранения нет: всё сохраняется само через 0,4 с после последней правки.
    DispatcherTimer saveTimer; bool saving;
    void SaveSoon()
    {
        if (saveTimer == null) {
            saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
            saveTimer.Tick += delegate { saveTimer.Stop(); if (busy || recording || Mouse.LeftButton == MouseButtonState.Pressed) SaveSoon(); else if (Dirty) Save(); };
        }
        saveTimer.Stop(); saveTimer.Start();
    }

    void LightChanged() { RefreshLight(); Changed(); }

    async void Save(string done = "")
    {
        if (busy) { SaveSoon(); return; }
        saving = true;
        bool hooked = hook != null && !recording; StopHook(); Setup copy = null;
        bool ok = Try(delegate { now.Map.Validate(); copy = now.Copy(); Store(copy.Pack()); engine.Set(copy); });
        if (ok)
        {
            saved = copy;
            if (!LightDirty) Say(done);
            else if (!online) Say((done + " Подсветка запишется, когда подключишь кабель.").Trim(), true);
            else if (await WithKeyboard("Записываю в клавиатуру…", kb => { kb.WriteLeds(copy.Leds); kb.Apply(Lighting.Active(copy.Leds) == Lighting.Custom); })) { lit = copy.Leds; Say(done); }
            else { lit = null; ok = false; } // запись могла оборваться на середине
        }
        if (page == "Test" && hooked) StartHook((hid, down) => Tested(hid, down));
        if (ok) { saving = false; Changed(); } else { Changed(); saving = false; }
    }

    // Через временный файл: если запись оборвётся, старые настройки останутся целыми.
    static void Store(byte[] data)
    {
        string temp = SettingsFile + ".tmp"; File.WriteAllBytes(temp, data);
        if (File.Exists(SettingsFile)) File.Replace(temp, SettingsFile, null); else File.Move(temp, SettingsFile);
    }

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    static string RunLine { get { return "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" --tray"; } }
    static bool AutoStart
    {
        get { using (var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && RunLine.Equals(k.GetValue("Keychron K2")); }
        set { using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey)) if (value) k.SetValue("Keychron K2", RunLine); else k.DeleteValue("Keychron K2", false); }
    }

    void StartHook(Action<int, bool> key) { StopHook(); Try(delegate { hook = new KeyHook(hid => Window.IsActive && !busy, key); }); }

    void StopHook()
    {
        if (hook == null) return;
        var held = hook.Held.ToList(); hook.Dispose(); hook = null;
        if (!recording) return;
        recording = false;
        foreach (int hid in held) CurrentSteps.Add(Macro.Key(hid, false)); // иначе клавиша в макросе останется зажатой
        Btn("Record").Content = "● Записать нажатия";
        RefreshMacro(); Changed();
        Say(CurrentSteps.Count == 0 ? "Ничего не записано." : "Запись готова.", CurrentSteps.Count == 0);
    }

    void KeyPicked(BoardKey k)
    {
        if (page == "Light") { PaintKey(k); return; }
        if (page != "Keys" && page != "Macro") return;
        var from = swapFrom; swapFrom = null;
        StopHook(); board.Selected = k;
        if (from == k) Say("Обмен отменён.");
        else if (from != null && !Editable(k)) Say("С клавишей " + k.Name + " поменять нельзя: ею управляет сама клавиатура.", true);
        else if (from != null) { now.Map.Swap(from, k); Say("Клавиши " + from.Name + " и " + k.Name + " поменялись местами."); }
        Refresh();
    }

    Button Add(Panel to, object content, Action click, string hint = null, string style = null)
    {
        var b = new Button { Content = content, ToolTip = hint };
        if (style != null) b.Style = Look(style);
        b.Click += delegate { click(); }; to.Children.Add(b); return b;
    }

    // ---------- подсветка ----------

    Effect Fx { get { return Lighting.Active(now.Leds); } }

    void SetFx(Effect e, bool rainbow)
    {
        int dir = e.Directions == null ? 0 : (e.Directions[0] == '↑' ? 2 : 0) + (Get<RadioButton>("Dir1").IsChecked == true ? 1 : 0);
        int bright = Whole(Get<Slider>("Bright").Value);
        Lighting.Set(now.Leds, e, paint, rainbow, bright, e.Speed ? Whole(Get<Slider>("Speed").Value) : 0, dir);
    }

    static int Whole(double value) { return (int)Math.Round(value, MidpointRounding.AwayFromZero); }

    // Кружок плавно идёт за мышью, откуда бы ни потянули; changed зовём, только когда сменилось целое значение.
    static void Smooth(Slider s, Action changed)
    {
        const double thumb = 16; // ширина кружка в ui.xaml
        Action<MouseEventArgs> follow = e => s.Value = (e.GetPosition(s).X - thumb / 2) / Math.Max(1, s.ActualWidth - thumb) * s.Maximum;
        s.PreviewMouseLeftButtonDown += (o, e) => { s.Focus(); if (s.CaptureMouse()) follow(e); e.Handled = true; };
        s.PreviewMouseMove += (o, e) => { if (s.IsMouseCaptured) follow(e); };
        s.PreviewMouseLeftButtonUp += (o, e) => { if (s.IsMouseCaptured) s.ReleaseMouseCapture(); };
        s.LostMouseCapture += delegate { s.Value = Whole(s.Value); };
        s.ValueChanged += (o, e) => { if (Whole(e.OldValue) != Whole(e.NewValue)) changed(); };
    }

    void LightEdited() { if (loading) return; SetFx(Fx, Get<CheckBox>("Rainbow").IsChecked == true); LightChanged(); }

    void BuildLight()
    {
        foreach (var e in Lighting.All)
        {
            var fx = e; var chip = new RadioButton { Content = e.Name, Tag = e, Style = Look("Chip"), GroupName = "fx" };
            chip.Checked += delegate { if (loading) return; SetFx(fx, fx.Mono && Get<CheckBox>("Rainbow").IsChecked == true); LightChanged(); if (fx == Lighting.Custom) Get<RadioButton>("TabDraw").IsChecked = true; };
            Get<WrapPanel>("Effects").Children.Add(chip);
        }
        foreach (var tab in new[] { "Fx", "Draw", "Flags" }) Get<RadioButton>("Tab" + tab).Checked += delegate { RefreshLight(); };
        foreach (var s in new[] { "Bright", "Speed" }) { Smooth(Get<Slider>(s), LightEdited); Get<Slider>(s).LostMouseCapture += delegate { RefreshLight(); }; }
        foreach (var d in new[] { "Dir0", "Dir1" }) Get<RadioButton>(d).Checked += delegate { LightEdited(); };
        Toggled(Get<CheckBox>("Rainbow"), LightEdited);

        picker.Changed = c => SetPaint(c);
        var hex = Get<TextBox>("Hex");
        hex.TextChanged += delegate {
            int v; string t = hex.Text.TrimStart('#');
            if (!loading && t.Length == 6 && int.TryParse(t, System.Globalization.NumberStyles.HexNumber, null, out v)) SetPaint(Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v));
        };
        foreach (var s in "FF0000 FF5A00 FFBE00 00FF00 00FFB0 00AAFF 0028FF 8000FF FF00C0 FFFFFF".Split(' '))
        {
            var c = (Color)ColorConverter.ConvertFromString("#" + s);
            var b = Add(Get<WrapPanel>("Swatches"), null, () => SetPaint(c), "#" + s, "Swatch"); b.Background = new SolidColorBrush(c); AutomationProperties.SetName(b, "Цвет #" + s);
        }

        Action<string, Func<BoardKey, bool>> group = (name, test) => Add(Get<WrapPanel>("PaintGroups"), name, () => PaintAll(k => test(k) ? paint : Lighting.GetColor(now.Leds, k.Index)));
        group("Все", k => true); group("WASD", k => "WASD".Contains(k.Name)); group("Стрелки", k => "←↑↓→".Contains(k.Name)); group("F1–F12", k => k.Hid >= 0x3A && k.Hid <= 0x45);
        group("Цифры", k => k.Hid >= 0x1E && k.Hid <= 0x27); group("Буквы", k => k.Hid >= 0x04 && k.Hid <= 0x1D); group("Остальные", k => k.Hid < 0x04 || k.Hid > 0x27 && (k.Hid < 0x3A || k.Hid > 0x45) && !"←↑↓→".Contains(k.Name));

        Scheme("Радуга", "FF0000 FFC000 00FF00 00E0FF 2000FF FF00D0"); Scheme("Закат", "FF1800 FF6000 FF2070 7000FF"); Scheme("Океан", "00FFC0 0090FF 0010FF");
        Scheme("Лес", "B0FF00 00FF30 009060"); Scheme("Неон", "FF00B0 7000FF 00E0FF"); Scheme("Лава", "FFC000 FF3000 A00000"); Scheme("Лёд", "FFFFFF 60D0FF 0060FF");

        foreach (var f in Flag.All)
        {
            var flag = f; var box = new StackPanel { Width = 78 };
            box.Children.Add(new Image { Source = f.Picture(), Height = 44, Margin = new Thickness(0, 0, 0, 5) });
            box.Children.Add(new TextBlock { Text = f.Name, FontSize = 11.5, TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = Add(Get<WrapPanel>("Flags"), box, () => { flag.Paint(now.Leds); SetFx(Lighting.Custom, false); LightChanged(); Say(flag.Name + ": флаг сейчас загорится на K2."); }, f.Name);
            b.Padding = new Thickness(7); AutomationProperties.SetName(b, "Флаг: " + f.Name);
        }
    }

    void Scheme(string name, string colors)
    {
        var stops = colors.Split(' ').Select(s => (Color)ColorConverter.ConvertFromString("#" + s)).ToArray();
        var b = Add(Get<WrapPanel>("Schemes"), name, () => PaintAll(k => {
            double at = (k.X - 0.5) / 15 * (stops.Length - 1); int i = Math.Min((int)at, stops.Length - 2); return Lighting.Blend(stops[i], stops[i + 1], at - i); }));
        b.Background = new LinearGradientBrush(new GradientStopCollection(stops.Select((c, i) => new GradientStop(Lighting.Blend(c, Colors.Black, 0.35), i / (stops.Length - 1.0)))), 0);
    }

    void SetPaint(Color c)
    {
        paint = c;
        if (Fx.Mono) { SetFx(Fx, false); }
        LightChanged();
    }

    void PaintAll(Func<BoardKey, Color> color)
    {
        foreach (var k in KeyLayout.Keys) Lighting.SetColor(now.Leds, k.Index, color(k));
        SetFx(Lighting.Custom, false); LightChanged();
    }

    void PaintKey(BoardKey k)
    {
        if (Get<RadioButton>("TabDraw").IsChecked != true) Get<RadioButton>("TabDraw").IsChecked = true;
        if (Fx == Lighting.Custom && Get<RadioButton>("Pipette").IsChecked == true) { paint = Lighting.GetColor(now.Leds, k.Index); Get<RadioButton>("Brush").IsChecked = true; RefreshLight(); return; }
        Lighting.SetColor(now.Leds, k.Index, Get<RadioButton>("Eraser").IsChecked == true ? Colors.Black : paint);
        if (Fx != Lighting.Custom) SetFx(Lighting.Custom, false);
        LightChanged();
    }

    void RefreshLight()
    {
        if (loading) return;
        loading = true;
        var e = Fx; int at = Lighting.ActiveAt; bool draw = Get<RadioButton>("TabDraw").IsChecked == true, flags = Get<RadioButton>("TabFlags").IsChecked == true;
        foreach (RadioButton c in Get<WrapPanel>("Effects").Children) c.IsChecked = c.Tag == e;
        Show(Get<WrapPanel>("Effects"), !draw && !flags); Show(Get<StackPanel>("Draw"), draw); Show(Get<WrapPanel>("Flags"), flags);
        if (now.Leds[at] != 0 && e.Mono && !Lighting.Rainbow(now.Leds)) paint = Lighting.Main(now.Leds);
        picker.Set(paint); Get<Border>("ColorNow").Background = new SolidColorBrush(paint);
        var hex = Get<TextBox>("Hex"); if (!hex.IsKeyboardFocused) hex.Text = "#" + paint.ToString().Substring(3);
        var bright = Get<Slider>("Bright"); var speed = Get<Slider>("Speed"); // пока тянут мышью, кружок не поправляем
        if (e != Lighting.Off && !bright.IsMouseCaptured) bright.Value = now.Leds[at + 9];
        if (e.Speed && !speed.IsMouseCaptured) speed.Value = now.Leds[at + 10];
        Get<TextBlock>("BrightText").Text = now.Leds[at + 9].ToString(); Get<TextBlock>("SpeedText").Text = now.Leds[at + 10].ToString();
        if (e.Directions != null)
            for (int i = 0; i < 2; i++) { var d = Get<RadioButton>("Dir" + i); d.Content = e.Directions[i].ToString(); d.IsChecked = (now.Leds[at + 11] & 1) == i; AutomationProperties.SetName(d, new[] { "Направление: ", "Направление: " }[i] + e.Directions[i]); }
        Get<CheckBox>("Rainbow").IsChecked = Lighting.Rainbow(now.Leds);
        Show(Get<StackPanel>("ColorBox"), !flags && (e.Mono || draw)); Show(Get<StackPanel>("BrightBox"), e != Lighting.Off);
        Show(Get<StackPanel>("SpeedBox"), e.Speed); Show(Get<StackPanel>("DirBox"), e.Directions != null); Show(Get<CheckBox>("Rainbow"), e.Mono);
        loading = false;
        board.InvalidateVisual();
    }

    // ---------- клавиши ----------

    static bool Editable(BoardKey k) { return k != null && k.Hid != 0; }

    void BuildKeys()
    {
        foreach (var g in Codes.Groups)
        {
            string name = g.Key; var chip = new RadioButton { Content = name, Style = Look("Tab"), GroupName = "ktab", IsChecked = name == keyTab };
            chip.Checked += delegate { keyTab = name; RefreshKeys(); };
            Get<WrapPanel>("KeyTabs").Children.Add(chip);
        }
        foreach (var m in ModBoxes) Toggled(m, delegate {
            var d = now.Map.Get(board.Selected.Index); if (d[0] != 2) return;
            int mods = d[1] & 0xF0 | ModBits;
            now.Map.Set(board.Selected.Index, (byte)(mods == 0 && d[2] == 0 ? 0 : 2), (byte)mods, d[2], 0); Refresh(); // без кода и модификаторов клавиша бы умерла
        });
        Btn("KeyReset").Click += delegate {
            if (board.Selected == KeyLayout.Del) now.Map.InsertSwapped = false; else now.Map.Set(board.Selected.Index, 0, 0, 0, 0);
            Refresh();
        };
        Btn("KeySwap").Click += delegate { swapFrom = board.Selected; Say("Теперь щёлкни на картинке по второй клавише. Чтобы отменить, щёлкни снова по " + swapFrom.Name + "."); };
        Toggled(Get<CheckBox>("InsertSwap"), delegate {
            bool on = Get<CheckBox>("InsertSwap").IsChecked == true; now.Map.InsertSwapped = on; Refresh();
            Say((on ? "Del станет Insert, а Fn + Del будет удалять." : "Del и Insert снова на своих местах.") + "");
        });
    }

    CheckBox[] ModBoxes { get { return new[] { "ModCtrl", "ModShift", "ModAlt", "ModWin" }.Select(n => Get<CheckBox>(n)).ToArray(); } }
    int ModBits { get { return ModBoxes.Select((m, i) => m.IsChecked == true ? 1 << i : 0).Sum(); } }

    void RefreshKeys()
    {
        if (swapFrom != null) { swapFrom = null; Say(""); } // занялись другим: обмен отменяется
        loading = true; Get<CheckBox>("InsertSwap").IsChecked = now.Map.InsertSwapped; loading = false;
        var k = board.Selected; bool can = Editable(k); var d = can ? now.Map.Get(k.Index) : new byte[4]; string does = Codes.Describe(d);
        Get<TextBlock>("KeyTitle").Text = k == null ? "Выбери клавишу на картинке" : !can ? "Клавишу " + k.Name + " менять нельзя: ею управляет сама клавиатура" : k.Name + "  →  " + (does ?? "как обычно");
        Show(Btn("KeyReset"), can && does != null); Show(Btn("KeySwap"), can); Show(Get<StackPanel>("KeyBody"), can);
        if (!can) return;
        bool plain = Codes.Groups.TakeWhile(g => g.Key != keyTab).Count() < 3; // недостающие, буквы и служебные можно сочетать с Ctrl, Shift, Alt, Win
        Show(Get<StackPanel>("Mods"), plain); Get<ScrollViewer>("TileScroll").Height = plain ? 158 : 190;
        loading = true;
        for (int i = 0; i < 4; i++) ModBoxes[i].IsChecked = d[0] == 2 ? (d[1] >> i & 1) == 1 : ModBoxes[i].IsChecked == true && d[0] == 0;
        loading = false;
        var tiles = Get<WrapPanel>("KeyTiles"); tiles.Children.Clear();
        foreach (var c in Codes.Groups.First(g => g.Key == keyTab).Value)
        {
            var item = c; bool on = d[0] == c.Def[0] && d[2] == c.Def[2] && (plain && c.Def[2] != 0 || d[1] == c.Def[1]);
            var b = Add(tiles, c.Name, () => {
                var def = (byte[])item.Def.Clone(); if (plain) def[1] |= (byte)ModBits;
                now.Map.Set(k.Index, def); Refresh();
            }, c.Hint, on ? "Primary" : null);
            b.MinWidth = 44;
        }
    }

    // ---------- макросы ----------

    bool HasMacro { get { return board.Selected != null && now.Map.Macros.ContainsKey(board.Selected.Index); } }
    List<uint> CurrentSteps { get { return now.Map.Macros[board.Selected.Index]; } }

    void BuildMacro()
    {
        Btn("Record").Click += delegate { if (recording) StopHook(); else StartRecording(); };
        Btn("StepDelete").Click += delegate {
            var at = SelectedSteps; if (at.Count == 0) { Say("Сначала выбери шаг в списке.", true); return; }
            foreach (int i in at.AsEnumerable().Reverse()) CurrentSteps.RemoveAt(i);
            StepsChanged(Math.Min(at[0], CurrentSteps.Count - 1));
        };
        Btn("StepUp").Click += delegate { MoveStep(-1); }; Btn("StepDown").Click += delegate { MoveStep(1); };
        Btn("MacroDelete").Click += delegate { now.Map.Set(board.Selected.Index, 0, 0, 0, 0); Refresh(); Say("Макрос убран."); };
        Btn("AddText").Click += delegate {
            List<uint> typed = null; var box = Get<TextBox>("TextBoxMacro");
            if (box.Text != "" && Try(delegate { typed = Macro.Type(box.Text); })) { Insert(typed); box.Clear(); }
        };
        Btn("AddDelay").Click += delegate {
            int ms; if (!Number("DelayBox", 1, 60000, out ms)) return;
            var at = SelectedSteps; // если выбрана пауза, меняем её, а не добавляем новую
            if (at.Count == 1 && Macro.IsDelay(CurrentSteps[at[0]])) { CurrentSteps[at[0]] = Macro.Delay(ms); StepsChanged(at[0]); } else Insert(new[] { Macro.Delay(ms) });
        };
        Btn("AllDelays").Click += delegate {
            int ms; if (!Number("DelayBox", 1, 60000, out ms)) return;
            for (int i = 0; i < CurrentSteps.Count; i++) if (Macro.IsDelay(CurrentSteps[i])) CurrentSteps[i] = Macro.Delay(ms);
            StepsChanged(-1);
        };
        foreach (var c in Codes.Groups.First(g => g.Key == "Мышь").Value) { var item = c; Add(Get<WrapPanel>("MouseSteps"), c.Name, () => Insert(Macro.Mouse(item))); }
        foreach (var n in new[] { "Once", "Until", "Times" }) Get<RadioButton>(n).Checked += delegate { RepeatEdited(); };
        Get<TextBox>("TimesBox").TextChanged += delegate { if (Get<RadioButton>("Times").IsChecked == true) RepeatEdited(); };
        Get<ListBox>("MacroList").SelectionChanged += delegate {
            var item = Get<ListBox>("MacroList").SelectedItem as ListBoxItem; if (loading || item == null) return;
            StopHook(); board.Selected = (BoardKey)item.Tag; Refresh();
        };
        Get<ListBox>("Steps").SelectionChanged += delegate {
            var at = SelectedSteps; if (!loading && at.Count == 1 && Macro.IsDelay(CurrentSteps[at[0]])) Get<TextBox>("DelayBox").Text = Macro.Ms(CurrentSteps[at[0]]).ToString();
        };
    }

    List<int> SelectedSteps { get { var l = Get<ListBox>("Steps"); return l.SelectedItems.Cast<object>().Select(i => l.Items.IndexOf(i)).OrderBy(i => i).ToList(); } }

    bool Number(string box, int min, int max, out int value)
    {
        if (int.TryParse(Get<TextBox>(box).Text, out value) && value >= min && value <= max) return true;
        Say("Нужно число от " + min + " до " + max + ".", true); return false;
    }

    bool NeedMacro()
    {
        if (!Editable(board.Selected)) { Say("Сначала выбери клавишу на картинке.", true); return false; }
        if (!HasMacro) now.Map.Set(board.Selected.Index, 6, 0, 0, 0);
        return true;
    }

    void Insert(IEnumerable<uint> added)
    {
        if (!NeedMacro()) return;
        var at = SelectedSteps; int to = at.Count == 0 ? CurrentSteps.Count : at.Last() + 1; var list = added.ToList();
        CurrentSteps.InsertRange(to, list); StepsChanged(at.Count == 0 ? -1 : to + list.Count - 1);
    }

    void MoveStep(int by)
    {
        var at = SelectedSteps; if (at.Count != 1) { Say("Выбери один шаг, который нужно передвинуть.", true); return; }
        int to = at[0] + by; if (to < 0 || to >= CurrentSteps.Count) return;
        var s = CurrentSteps[at[0]]; CurrentSteps.RemoveAt(at[0]); CurrentSteps.Insert(to, s); StepsChanged(to);
    }

    void StepsChanged(int select) { Say(""); RefreshMacro(); Get<ListBox>("Steps").SelectedIndex = select; Changed(); }

    void RepeatEdited()
    {
        if (loading || !HasMacro) return;
        int n = 0; if (Get<RadioButton>("Times").IsChecked == true && !Number("TimesBox", 1, 255, out n)) return;
        now.Map.Set(board.Selected.Index, 6, 0, (byte)(Get<RadioButton>("Until").IsChecked == true ? 2 : n > 0 ? 1 : 0), (byte)n); Say(""); Changed();
    }

    void StartRecording()
    {
        if (!NeedMacro()) return;
        CurrentSteps.Clear(); lastStep = 0;
        StartHook((hid, down) => {
            if (CurrentSteps.Count > 0) CurrentSteps.Add(Macro.Delay(clock.ElapsedMilliseconds - lastStep));
            lastStep = clock.ElapsedMilliseconds; CurrentSteps.Add(Macro.Key(hid, down)); RefreshMacro();
        });
        if (hook == null) return;
        recording = true; Btn("Record").Content = "■ Остановить"; RefreshMacro(); Changed();
        Say("Идёт запись. Нажимай клавиши, потом щёлкни мышью «Остановить».");
    }

    void RefreshMacro()
    {
        loading = true;
        var k = board.Selected; bool has = HasMacro; var list = Get<ListBox>("MacroList"); var steps = Get<ListBox>("Steps");
        list.Items.Clear();
        foreach (var key in KeyLayout.Keys.Where(i => now.Map.Macros.ContainsKey(i.Index))) list.Items.Add(new ListBoxItem { Content = key.Name, Tag = key, IsSelected = key == k });
        steps.Items.Clear();
        if (has) foreach (var s in CurrentSteps) steps.Items.Add(new ListBoxItem { Content = Macro.Describe(s), Opacity = Macro.IsDelay(s) ? 0.6 : 1 });
        if (recording && steps.Items.Count > 0) steps.ScrollIntoView(steps.Items[steps.Items.Count - 1]);
        Get<TextBlock>("MacroTitle").Text = !Editable(k) ? "Выбери клавишу на картинке" : has ? "Макрос на клавише " + k.Name : "На клавише " + k.Name + " макроса пока нет";
        foreach (var b in new[] { "StepUp", "StepDown", "StepDelete", "MacroDelete" }) Show(Btn(b), has && !recording);
        Show(Btn("Record"), Editable(k)); Show(Get<ScrollViewer>("MacroTools"), Editable(k) && !recording);
        var d = has ? now.Map.Get(k.Index) : new byte[4];
        Get<RadioButton>("Once").IsChecked = d[2] == 0; Get<RadioButton>("Times").IsChecked = d[2] == 1; Get<RadioButton>("Until").IsChecked = d[2] == 2;
        if (d[2] == 1 && !Get<TextBox>("TimesBox").IsKeyboardFocused) Get<TextBox>("TimesBox").Text = Math.Max((int)d[3], 1).ToString();
        loading = false;
        board.InvalidateVisual();
    }

    // ---------- профили, проверка, настройки ----------

    void BuildOther()
    {
        Btn("ProfileSave").Click += delegate {
            string name = Get<TextBox>("ProfileName").Text.Trim();
            if (name == "" || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.EndsWith(".")) { Say("Напиши название без знаков \\ / : * ? \" < > |", true); return; }
            string file = Path.Combine(ProfileDir, name + ".k2");
            if (File.Exists(file) && !Ask("Профиль «" + name + "» уже есть. Заменить его?")) return;
            if (Try(delegate { now.Map.Validate(); Directory.CreateDirectory(ProfileDir); File.WriteAllBytes(file, now.Pack()); })) { Get<TextBox>("ProfileName").Clear(); RefreshProfiles(); Say("Профиль «" + name + "» сохранён."); }
        };
        Btn("ProfileImport").Click += delegate {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Профиль K2|*.k2" }; if (d.ShowDialog(Window) != true) return;
            string file = Path.Combine(ProfileDir, Path.GetFileName(d.FileName));
            if (File.Exists(file) && !Ask("Такой профиль уже есть. Заменить его?")) return;
            if (Try(delegate { var b = File.ReadAllBytes(d.FileName); Setup.Unpack(b); Directory.CreateDirectory(ProfileDir); File.WriteAllBytes(file, b); })) { RefreshProfiles(); Say("Профиль добавлен."); }
        };
        Btn("ProfileFolder").Click += delegate { Try(delegate { Directory.CreateDirectory(ProfileDir); Process.Start(ProfileDir); }); };
        Btn("TestReset").Click += delegate { tested.Clear(); mostHeld = 0; Get<TextBlock>("TestLast").Text = ""; RefreshTest(); };
        Toggled(Get<CheckBox>("WinLock"), delegate { now.WinLock = Get<CheckBox>("WinLock").IsChecked == true; Changed(); });
        // Повтор клавиш: SPI_SETKEYBOARDDELAY (0..3 = 250..1000 мс) и SPI_SETKEYBOARDSPEED (0..31 ≈ 2,5..30 в секунду), с записью в профиль Windows.
        var delay = Get<Slider>("RepeatDelay"); var speed = Get<Slider>("RepeatSpeed");
        delay.Value = SystemParameters.KeyboardDelay; speed.Value = SystemParameters.KeyboardSpeed;
        Action repeatText = () => { Get<TextBlock>("RepeatDelayText").Text = L.T((250 + 250 * Whole(delay.Value)) + " мс"); Get<TextBlock>("RepeatSpeedText").Text = L.T(Whole(speed.Value) + " из 31"); };
        repeatText();
        Smooth(delay, () => { SystemParametersInfo(0x17, (uint)Whole(delay.Value), IntPtr.Zero, 3); repeatText(); });
        Smooth(speed, () => { SystemParametersInfo(0x0B, (uint)Whole(speed.Value), IntPtr.Zero, 3); repeatText(); });
        Toggled(Get<CheckBox>("AutoStart"), delegate { if (Try(delegate { AutoStart = Get<CheckBox>("AutoStart").IsChecked == true; })) Say("Готово."); });
        Btn("ResetKeys").Click += delegate { if (Ask("Убрать все назначения клавиш и макросы?")) { now.Map = new KeyMap(); Changed(); Say("Готово."); } };
        Btn("ResetMacros").Click += delegate { if (Ask("Удалить все макросы?")) { foreach (int i in now.Map.Macros.Keys.ToList()) now.Map.Set(i, 0, 0, 0, 0); Changed(); Say("Готово."); } };
        Btn("ResetAll").Click += delegate {
            if (!Ask("Вернуть подсветку, которая была до первого запуска, и убрать все назначения клавиш и макросы?")) return;
            if (Try(delegate { var old = File.ReadAllBytes(BackupFile); if (old.Length != now.Leds.Length) throw new IOException("Файл backup\\led.bin повреждён."); now = new Setup { Leds = old }; })) { Changed(); Save("Всё вернулось как было."); }
        };
    }

    void RefreshProfiles()
    {
        var panel = Get<WrapPanel>("Profiles"); panel.Children.Clear();
        var files = Directory.Exists(ProfileDir) ? Directory.GetFiles(ProfileDir, "*.k2") : new string[0];
        Show(Get<TextBlock>("NoProfiles"), files.Length == 0);
        foreach (var f in files)
        {
            string file = f, name = Path.GetFileNameWithoutExtension(f); Setup setup = null;
            if (!Try(delegate { setup = Setup.Unpack(File.ReadAllBytes(file)); })) { Say("Профиль «" + name + "» не читается: файл повреждён.", true); continue; }
            var box = new StackPanel { Width = 250 };
            box.Children.Add(new Board { Mini = true, Focusable = false, IsHitTestVisible = false, Width = 250, Height = 100, Margin = new Thickness(0, 0, 0, 12), Glow = k => Lighting.Preview(setup.Leds, k, 2) });
            box.Children.Add(new TextBlock { Text = name, Style = Look("H"), TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new WrapPanel(); box.Children.Add(row);
            Add(row, "Включить", () => { now = setup.Copy(); Changed(); Save("Профиль «" + name + "» включён."); }, null, "Primary");
            Add(row, "Удалить", () => { if (Ask("Удалить профиль «" + name + "»? Вернуть его будет нельзя.") && Try(delegate { File.Delete(file); })) RefreshProfiles(); });
            panel.Children.Add(new Border { Style = Look("CardBox"), Margin = new Thickness(0, 0, 14, 14), Child = box });
        }
    }

    void Tested(int hid, bool down)
    {
        if (down) { tested.Add(hid); mostHeld = Math.Max(mostHeld, hook.Held.Count); Get<TextBlock>("TestLast").Text = "Последняя: " + Codes.Name(hid); }
        RefreshTest();
    }

    void RefreshTest()
    {
        int all = KeyLayout.Keys.Count(k => k.Hid != 0), done = KeyLayout.Keys.Count(k => tested.Contains(k.Hid));
        Get<TextBlock>("TestCount").Text = done == all ? "Все клавиши работают" : "Проверено " + done + " из " + all;
        Get<TextBlock>("TestMax").Text = mostHeld == 0 ? "Можно зажать несколько сразу и посмотреть, сколько увидит компьютер." : "Больше всего одновременно: " + mostHeld;
        board.InvalidateVisual();
    }
}

public static class Program
{
    [DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int process);

    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Contains("--selftest")) { SelfTest.Run(); if (!Flag.WellFormed()) throw new Exception("Проверка не прошла: размеры флагов"); return; }
        bool first; using (new Mutex(true, "KeychronK2-control", out first)) using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, "KeychronK2-show"))
        {
            if (!first) // две копии перебивали бы друг другу обмен с клавиатурой
            {
                AllowSetForegroundWindow(-1); show.Set(); // просим первую копию показать окно, даже если она у часов
                return;
            }
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown }; var ui = new Ui();
            ThreadPool.RegisterWaitForSingleObject(show, delegate { app.Dispatcher.BeginInvoke(new Action(ui.Open)); }, null, -1, false);
            if (!args.Contains("--tray")) ui.Open();
            app.Run();
        }
        if (Ui.Restart) Process.Start(Process.GetCurrentProcess().MainModule.FileName);
    }
}
