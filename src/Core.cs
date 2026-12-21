// Связь с Keychron K2 (RGB, ANSI) на заводской прошивке, только по USB-кабелю, и её форматы данных.
// Протокол: документ Keychron "Game Keyboard Communication Protocol" и OpenRGB (issue 1790).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

public class KeyboardLink : IDisposable
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sec, uint disp, uint flags, IntPtr tmpl);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll", SetLastError = true)] static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int n);

    const string HidClass = "{4d1e55b2-f16f-11cf-88cb-001111000030}";
    public const int Page = 64, LedPages = 18;
    readonly SafeFileHandle handle;

    KeyboardLink(SafeFileHandle h) { handle = h; }
    public void Dispose() { handle.Dispose(); }

    public static KeyboardLink Find()
    {
        using (var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\DeviceClasses\" + HidClass))
            foreach (var name in root.GetSubKeyNames())
            {
                if (name.IndexOf("VID_05AC&PID_024F&MI_00", StringComparison.OrdinalIgnoreCase) < 0) continue;
                var h = CreateFile(@"\\?\" + name.Substring(4), 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
                var product = new byte[128];
                // Тот же номер 05AC:024F у других Keychron и у Apple, поэтому сверяем имя.
                if (!h.IsInvalid && HidD_GetProductString(h, product, product.Length)
                    && Encoding.Unicode.GetString(product).Split('\0')[0] == "Keychron K2") return new KeyboardLink(h);
                h.Dispose();
            }
        return null;
    }

    public static bool Present() { using (var k = Find()) return k != null; }

    public static KeyboardLink Open()
    {
        var k = Find();
        if (k == null) throw new IOException("Клавиатура не найдена. Подключи K2 кабелем и поставь боковой переключатель в положение Cable.");
        return k;
    }

    void Send(byte[] data, int offset)
    {
        var b = new byte[Page + 1];
        Array.Copy(data, offset, b, 1, Page);
        if (!HidD_SetFeature(handle, b, b.Length)) throw new IOException("Клавиатура не приняла данные. Проверь кабель.");
        Thread.Sleep(10);
    }

    byte[] Receive()
    {
        var b = new byte[Page + 1];
        if (!HidD_GetFeature(handle, b, b.Length)) throw new IOException("Клавиатура не ответила. Проверь кабель.");
        Thread.Sleep(10);
        return b.Skip(1).ToArray();
    }

    void Command(byte cmd, int pages)
    {
        var b = new byte[Page];
        b[0] = 4; b[1] = cmd; b[8] = (byte)pages;
        Send(b, 0);
    }

    void Confirm(byte cmd)
    {
        var r = Receive();
        if (r[0] != 4 || r[1] != cmd || r[3] != 1) throw new IOException("Клавиатура отклонила команду 0x" + cmd.ToString("X2") + ". Попробуй ещё раз.");
    }

    byte[] Read(byte cmd, int pages)
    {
        Command(cmd, pages);
        var data = new byte[pages * Page];
        var first = Receive();
        // После смены подсветки клавиатура сначала присылает подтверждение, и только потом данные.
        if (first[0] == 4 && first[1] == cmd && first[3] == 1 && first[8] == pages) first = Receive();
        first.CopyTo(data, 0);
        for (int i = 1; i < pages; i++) Receive().CopyTo(data, i * Page);
        Command(2, 0); Confirm(2);
        return data;
    }

    void Write(byte writeCmd, byte readCmd, byte[] data)
    {
        Command(writeCmd, data.Length / Page); Confirm(writeCmd);
        Thread.Sleep(40); // стирание флеш-памяти
        for (int i = 0; i < data.Length; i += Page) Send(data, i);
        Command(2, 0); Confirm(2);
        if (!Read(readCmd, data.Length / Page).SequenceEqual(data))
            throw new IOException("Клавиатура сохранила не то, что было отправлено. Запиши ещё раз.");
    }

    public byte[] ReadLeds() { return Read(0x12, LedPages); }
    public void WriteLeds(byte[] d) { Write(0x13, 0x12, d); }

    public void Apply(bool customization)
    {
        byte cmd = (byte)(customization ? 0x18 : 0x19);
        Command(cmd, 0); Confirm(cmd);
        Command(0xF0, 0);
    }
}

public class BoardKey
{
    public string Name; public int Index, Hid, Row; public Rect Box;
    public double X { get { return Box.X + Box.Width / 2; } }
    public double Y { get { return Box.Y + 0.5; } }
}

public static class KeyLayout
{
    public static readonly List<BoardKey> Keys = Build();
    // Insert на K2 это Fn + Del. На картинке его нет, место 0 в таблице клавиатуры свободно.
    public static readonly BoardKey Del = Keys.First(k => k.Hid == 0x4C), FnDel = new BoardKey { Name = "Fn + Del", Index = 0, Hid = 0x49 };

    static List<BoardKey> Build()
    {
        // имя:номер в таблицах клавиатуры:код USB HID[:ширина]
        string[] rows = {
            "Esc:143:29 F1:2:3A F2:3:3B F3:4:3C F4:5:3D F5:6:3E F6:7:3F F7:8:40 F8:9:41 F9:10:42 F10:11:43 F11:12:44 F12:13:45 PrtSc:14:46 Del:15:4C Light:16:0",
            "`:18:35 1:19:1E 2:20:1F 3:21:20 4:22:21 5:23:22 6:24:23 7:25:24 8:26:25 9:27:26 0:28:27 -:29:2D =:30:2E Backspace:31:2A:2 PgUp:32:4B",
            "Tab:34:2B:1.5 Q:35:14 W:36:1A E:37:08 R:38:15 T:39:17 Y:40:1C U:41:18 I:42:0C O:43:12 P:44:13 [:45:2F ]:46:30 \\:47:31:1.5 PgDn:48:4E",
            "Caps:50:39:1.75 A:51:04 S:52:16 D:53:07 F:54:09 G:55:0A H:56:0B J:57:0D K:58:0E L:59:0F ;:60:33 ':61:34 Enter:63:28:2.25 Home:64:4A",
            "Shift:66:E1:2.25 Z:67:1D X:68:1B C:69:06 V:70:19 B:71:05 N:72:11 M:73:10 ,:74:36 .:75:37 /:76:38 Shift:77:E5:1.75 ↑:78:52 End:79:4D",
            "Ctrl:81:E0:1.25 Win:82:E3:1.25 Alt:83:E2:1.25 Пробел:84:2C:6.25 Alt:85:E6 Fn:86:0 Ctrl:87:E4 ←:88:50 ↓:89:51 →:90:4F" };
        var keys = new List<BoardKey>();
        for (int r = 0; r < rows.Length; r++)
        {
            double x = 0;
            foreach (var item in rows[r].Split(' '))
            {
                var p = item.Split(':');
                double w = p.Length > 3 ? double.Parse(p[3], CultureInfo.InvariantCulture) : 1;
                keys.Add(new BoardKey { Name = p[0], Index = int.Parse(p[1]), Hid = Convert.ToInt32(p[2], 16), Row = r, Box = new Rect(x, r, w, 1) });
                x += w;
            }
        }
        return keys;
    }
}

// Готовое действие для клавиши: 4 байта в том виде, в каком их хранит клавиатура.
public class Choice
{
    public string Name, Hint; public byte[] Def;
    public Choice(string name, int page, int a, int b, string hint = null) { Name = name; Hint = hint; Def = new byte[] { (byte)page, (byte)a, (byte)b, 0 }; }
}

public static class Codes
{
    public static readonly string[] Modifiers = { "Ctrl", "Shift", "Alt", "Win", "Ctrl справа", "Shift справа", "Alt справа", "Win справа" };
    static readonly string[] Names = { "Enter", "Esc", "Backspace", "Tab", "Пробел", "-", "=", "[", "]", "\\", null, ";", "'", "`", ",", ".", "/", "Caps Lock",
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12", "PrtSc", "Scroll Lock", "Pause", "Insert", "Home", "PgUp",
        "Delete", "End", "PgDn", "→", "←", "↓", "↑", "Num Lock", "Num /", "Num *", "Num −", "Num +", "Num Enter",
        "Num 1", "Num 2", "Num 3", "Num 4", "Num 5", "Num 6", "Num 7", "Num 8", "Num 9", "Num 0", "Num .", null, "Меню" };

    public static string Name(int hid)
    {
        if (hid >= 0x04 && hid <= 0x1D) return ((char)('A' + hid - 4)).ToString();
        if (hid >= 0x1E && hid <= 0x27) return ((hid - 0x1D) % 10).ToString();
        if (hid >= 0x28 && hid < 0x28 + Names.Length && Names[hid - 0x28] != null) return Names[hid - 0x28];
        if (hid >= 0xE0 && hid <= 0xE7) return Modifiers[hid - 0xE0];
        return "код " + hid.ToString("X2");
    }

    static IEnumerable<Choice> Range(int from, int to) { return Enumerable.Range(from, to - from + 1).Where(h => h != 0x32 && h != 0x64).Select(h => new Choice(Name(h), 2, 0, h)); }
    static Choice Combo(string name, string hint, int mods, int hid) { return new Choice(name, 2, mods, hid, hint); }

    const int C = 1, S = 2, A = 4, W = 8;
    public static readonly KeyValuePair<string, Choice[]>[] Groups = {
        Group("Нет на K2", Range(0x49, 0x49).Concat(Range(0x47, 0x48)).Concat(Range(0x65, 0x65)).Concat(new[] { new Choice(Modifiers[7], 2, 1 << 7, 0) }).Concat(Range(0x53, 0x63))),
        Group("Буквы и цифры", Range(0x04, 0x27).Concat(Range(0x2C, 0x38))),
        Group("Служебные", Range(0x3A, 0x45).Concat(Range(0x28, 0x2B)).Concat(Range(0x39, 0x39)).Concat(Range(0x46, 0x46)).Concat(Range(0x4A, 0x52))
            .Concat(Enumerable.Range(0, 7).Select(i => new Choice(Modifiers[i], 2, 1 << i, 0)))),
        Group("Сочетания", new[] {
            Combo("Копировать", "Ctrl + C", C, 0x06), Combo("Вставить", "Ctrl + V", C, 0x19), Combo("Вырезать", "Ctrl + X", C, 0x1B),
            Combo("Отменить", "Ctrl + Z", C, 0x1D), Combo("Повторить", "Ctrl + Y", C, 0x1C), Combo("Выделить всё", "Ctrl + A", C, 0x04),
            Combo("Сохранить", "Ctrl + S", C, 0x16), Combo("Найти", "Ctrl + F", C, 0x09), Combo("Снимок области", "Win + Shift + S", W | S, 0x16),
            Combo("Буфер обмена", "Win + V", W, 0x19), Combo("Эмодзи", "Win + .", W, 0x37), Combo("Сменить язык", "Win + Пробел", W, 0x2C),
            Combo("Другое окно", "Alt + Tab", A, 0x2B), Combo("Закрыть окно", "Alt + F4", A, 0x3D), Combo("Рабочий стол", "Win + D", W, 0x07),
            Combo("Проводник", "Win + E", W, 0x08), Combo("Блокировка", "Win + L", W, 0x0F), Combo("Диспетчер задач", "Ctrl + Shift + Esc", C | S, 0x29),
            Combo("Новая вкладка", "Ctrl + T", C, 0x17), Combo("Закрыть вкладку", "Ctrl + W", C, 0x1A), Combo("Вернуть вкладку", "Ctrl + Shift + T", C | S, 0x17),
            Combo("Стол слева", "Win + Ctrl + ←", W | C, 0x50), Combo("Стол справа", "Win + Ctrl + →", W | C, 0x4F) }),
        Group("Мультимедиа", new[] {
            new Choice("Громче", 3, 0xE9, 0), new Choice("Тише", 3, 0xEA, 0), new Choice("Без звука", 3, 0xE2, 0),
            new Choice("Пауза", 3, 0xCD, 0, "Играть или пауза"), new Choice("След. трек", 3, 0xB5, 0), new Choice("Пред. трек", 3, 0xB6, 0), new Choice("Стоп", 3, 0xB7, 0),
            new Choice("Плеер", 3, 0x83, 1), new Choice("Калькулятор", 3, 0x92, 1), new Choice("Компьютер", 3, 0x94, 1), new Choice("Почта", 3, 0x8A, 1),
            new Choice("Браузер", 3, 0x23, 2), new Choice("Поиск", 3, 0x21, 2), new Choice("Назад", 3, 0x24, 2), new Choice("Вперёд", 3, 0x25, 2),
            new Choice("Обновить", 3, 0x27, 2), new Choice("Избранное", 3, 0x2A, 2) }),
        Group("Мышь", new[] {
            new Choice("Левая", 1, 1, 1), new Choice("Правая", 1, 1, 2), new Choice("Средняя", 1, 1, 4), new Choice("Мышь назад", 1, 1, 8),
            new Choice("Мышь вперёд", 1, 1, 16), new Choice("Колесо вверх", 1, 3, 1), new Choice("Колесо вниз", 1, 3, 0xFF) }),
        Group("Система", new[] {
            new Choice("Отключить", 5, 3, 0, "Клавиша ничего не делает"), new Choice("Сон", 4, 2, 0, "Усыпить компьютер") }),
    };

    static KeyValuePair<string, Choice[]> Group(string name, IEnumerable<Choice> items) { return new KeyValuePair<string, Choice[]>(name, items.ToArray()); }

    public static Choice Known(byte[] def)
    {
        return Groups.SelectMany(g => g.Value).FirstOrDefault(c => c.Def[0] == def[0] && c.Def[1] == def[1] && c.Def[2] == def[2]);
    }

    // Пусто, если клавиша работает как обычно.
    public static string Describe(byte[] def)
    {
        if (def[0] == 0) return null;
        if (def[0] == 6) return "Макрос";
        var known = Known(def);
        if (known != null) return known.Name;
        if (def[0] == 7) return string.Join(" ", def.Skip(1).Where(h => h != 0).Select(h => Name(h)));
        if (def[0] != 2) return "Другое";
        var parts = Enumerable.Range(0, 8).Where(i => (def[1] >> i & 1) == 1).Select(i => Modifiers[i]).ToList();
        if (def[2] != 0) parts.Add(Name(def[2]));
        return string.Join("+", parts);
    }

    // Скан-коды Windows (набор 1) -> коды USB HID
    static readonly byte[] Plain = {
        0, 0x29, 0x1E, 0x1F, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x2D, 0x2E, 0x2A, 0x2B,
        0x14, 0x1A, 0x08, 0x15, 0x17, 0x1C, 0x18, 0x0C, 0x12, 0x13, 0x2F, 0x30, 0x28, 0xE0, 0x04, 0x16,
        0x07, 0x09, 0x0A, 0x0B, 0x0D, 0x0E, 0x0F, 0x33, 0x34, 0x35, 0xE1, 0x31, 0x1D, 0x1B, 0x06, 0x19,
        0x05, 0x11, 0x10, 0x36, 0x37, 0x38, 0xE5, 0x55, 0xE2, 0x2C, 0x39, 0x3A, 0x3B, 0x3C, 0x3D, 0x3E,
        0x3F, 0x40, 0x41, 0x42, 0x43, 0x48, 0x47, 0x5F, 0x60, 0x61, 0x56, 0x5C, 0x5D, 0x5E, 0x57, 0x59,
        0x5A, 0x5B, 0x62, 0x63, 0, 0, 0, 0x44, 0x45 };
    static readonly Dictionary<int, byte> Extended = new Dictionary<int, byte> {
        {0x1C,0x58},{0x1D,0xE4},{0x35,0x54},{0x36,0xE5},{0x37,0x46},{0x38,0xE6},{0x45,0x53},{0x47,0x4A},{0x48,0x52},{0x49,0x4B},{0x4B,0x50},
        {0x4D,0x4F},{0x4F,0x4D},{0x50,0x51},{0x51,0x4E},{0x52,0x49},{0x53,0x4C},{0x5B,0xE3},{0x5C,0xE7},{0x5D,0x65} };

    public static int FromScan(int scan, bool extended)
    {
        byte hid;
        if (extended) return Extended.TryGetValue(scan, out hid) ? hid : 0;
        return scan < Plain.Length ? Plain[scan] : 0;
    }

    public static bool ToScan(int hid, out int scan, out bool extended)
    {
        extended = false; scan = hid == 0 ? -1 : Array.IndexOf(Plain, (byte)hid);
        if (scan >= 0) return true;
        extended = true; scan = Extended.FirstOrDefault(e => e.Value == hid).Key;
        return scan != 0;
    }
}

public static class Macro
{
    public static uint Key(int hid, bool down) { return (uint)((down ? 0xB0 : 0x30) << 24 | hid << 16); }
    public static uint Delay(long ms) { return 0x50000000u | (uint)Math.Min(Math.Max(ms, 1), 60000); }
    public static bool IsDelay(uint step) { return (step >> 28 & 7) == 5; }
    public static int Ms(uint step) { return (int)(step & 0xFFFFFFF); }

    public static IEnumerable<uint> Mouse(Choice c)
    {
        uint kind = c.Def[1] == 3 ? 2u : 1u, code = (uint)c.Def[2] << 16;
        yield return 0x80000000u | kind << 28 | code;
        if (kind == 2) yield break;
        yield return Delay(20);
        yield return kind << 28 | code;
    }

    public static string Describe(uint s)
    {
        if (IsDelay(s)) return Ms(s) + " мс";
        uint kind = s >> 28 & 7; int code = (int)(s >> 16 & 0xFF);
        if (kind == 3) return (s >> 31 == 1 ? "↧ " : "↥ ") + Codes.Name(code);
        var c = Codes.Known(new byte[] { 1, (byte)(kind == 2 ? 3 : 1), (byte)code });
        return (kind == 2 ? "" : s >> 31 == 1 ? "↧ " : "↥ ") + (c == null ? "мышь" : c.Name);
    }

    const string En = "`1234567890-=qwertyuiop[]\\asdfghjkl;'zxcvbnm,./", EnShift = "~!@#$%^&*()_+QWERTYUIOP{}|ASDFGHJKL:\"ZXCVBNM<>?";
    const string Ru = "ё1234567890-=йцукенгшщзхъ\\фывапролджэячсмитьбю.", RuShift = "Ё!\"№;%:?*()_+ЙЦУКЕНГШЩЗХЪ/ФЫВАПРОЛДЖЭЯЧСМИТЬБЮ,";

    // Клавиатура шлёт клавиши, а не буквы, поэтому при нажатии должна быть включена та же раскладка.
    public static List<uint> Type(string text)
    {
        bool russian = text.Any(ch => ch >= 'Ѐ' && ch <= 'ӿ');
        string plain = russian ? Ru : En, shifted = russian ? RuShift : EnShift;
        var steps = new List<uint>();
        foreach (char ch in text.Replace("\r", ""))
        {
            int at = plain.IndexOf(ch), up = at < 0 ? shifted.IndexOf(ch) : -1, hid;
            if (ch == ' ') hid = 0x2C;
            else if (ch == '\n') hid = 0x28;
            else if (ch == '\t') hid = 0x2B;
            else if (at < 0 && up < 0) throw new InvalidOperationException("Символ «" + ch + "» нельзя набрать в " + (russian ? "русской" : "английской") + " раскладке.");
            else { string name = En[Math.Max(at, up)].ToString().ToUpperInvariant(); hid = KeyLayout.Keys.First(k => k.Name == name).Hid; }
            if (up >= 0) steps.Add(Key(0xE1, true));
            steps.Add(Key(hid, true)); steps.Add(Delay(10)); steps.Add(Key(hid, false));
            if (up >= 0) steps.Add(Key(0xE1, false));
            steps.Add(Delay(10));
        }
        return steps;
    }
}

// Назначения клавиш: 4 байта на клавишу, макросы лежат отдельно и нумеруются при упаковке.
public class KeyMap
{
    public byte[] Defs = new byte[144 * 4];
    public Dictionary<int, List<uint>> Macros = new Dictionary<int, List<uint>>();

    public byte[] Get(int index) { return Defs.Skip(index * 4).Take(4).ToArray(); }

    public void Set(int index, params byte[] def)
    {
        def.CopyTo(Defs, index * 4);
        if (def[0] != 6) Macros.Remove(index);
        else if (!Macros.ContainsKey(index)) Macros[index] = new List<uint>();
    }

    static byte[] Own(BoardKey k) { return k.Hid >= 0xE0 ? new byte[] { 2, (byte)(1 << k.Hid - 0xE0), 0, 0 } : new byte[] { 2, 0, (byte)k.Hid, 0 }; }

    void Put(BoardKey k, byte[] def, List<uint> steps)
    {
        Set(k.Index, def.SequenceEqual(Own(k)) ? new byte[4] : def); if (steps != null) Macros[k.Index] = steps;
    }

    // Меняет местами то, что клавиши делают сейчас, вместе с макросами.
    public void Swap(BoardKey a, BoardKey b)
    {
        byte[] da = Get(a.Index), db = Get(b.Index); List<uint> ma, mb;
        Macros.TryGetValue(a.Index, out ma); Macros.TryGetValue(b.Index, out mb);
        Put(a, db[0] == 0 ? Own(b) : db, mb); Put(b, da[0] == 0 ? Own(a) : da, ma);
    }

    public bool InsertSwapped
    {
        get { return Get(KeyLayout.Del.Index).SequenceEqual(Own(KeyLayout.FnDel)) && Get(KeyLayout.FnDel.Index).SequenceEqual(Own(KeyLayout.Del)); }
        set { Set(KeyLayout.Del.Index, value ? Own(KeyLayout.FnDel) : new byte[4]); Set(KeyLayout.FnDel.Index, value ? Own(KeyLayout.Del) : new byte[4]); }
    }

    public int MacroBytes { get { return 400 + Macros.Sum(m => 8 + m.Value.Count * 4); } }

    public void Validate()
    {
        var empty = KeyLayout.Keys.FirstOrDefault(k => Macros.ContainsKey(k.Index) && Macros[k.Index].Count == 0);
        if (empty != null) throw new InvalidOperationException("Макрос на клавише " + empty.Name + " пустой. Запиши его или убери.");
        if (Macros.Any(m => m.Value.Count > ushort.MaxValue)) throw new InvalidOperationException("Макрос слишком длинный. Сделай его короче.");
    }

    // Возвращает страницы макросов (пусто, если их нет) и проставляет номера в Defs.
    public byte[] PackMacros()
    {
        if (Macros.Count == 0) return new byte[0];
        var data = new byte[((MacroBytes + 63) / 64 + 1) * 64]; // плюс контрольная страница
        int number = 0, at = 400;
        foreach (var m in Macros.OrderBy(m => m.Key))
        {
            BitConverter.GetBytes(at).CopyTo(data, number * 4);
            BitConverter.GetBytes((ushort)m.Value.Count).CopyTo(data, at); at += 8;
            foreach (var step in m.Value) { BitConverter.GetBytes(step).CopyTo(data, at); at += 4; }
            Defs[m.Key * 4 + 1] = (byte)number++;
        }
        data[data.Length - 2] = 0xAA; data[data.Length - 1] = 0x55;
        return data;
    }

    public static KeyMap Parse(byte[] defs, Func<byte[]> readMacros)
    {
        var map = new KeyMap { Defs = (byte[])defs.Clone() };
        byte[] data = null;
        for (int i = 0; i < defs.Length / 4; i++)
        {
            if (defs[i * 4] != 6) continue;
            data = data ?? readMacros();
            var steps = map.Macros[i] = new List<uint>();
            int slot = defs[i * 4 + 1] * 4;
            int at = slot < 400 && slot + 4 <= data.Length ? BitConverter.ToInt32(data, slot) : 0;
            if (at < 400 || at > data.Length - 8) continue;
            int count = BitConverter.ToUInt16(data, at);
            for (int n = 0; n < count && at + 12 + n * 4 <= data.Length; n++) steps.Add(BitConverter.ToUInt32(data, at + 8 + n * 4));
        }
        return map;
    }
}

// Все настройки вместе. В таком же виде лежат в файле профиля и в settings.k2. В саму клавиатуру уходит только подсветка.
public class Setup
{
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("K2P1");
    const int LedSize = KeyboardLink.LedPages * 64, KeySize = 144 * 4, Fixed = 4 + LedSize + KeySize + 64;
    public byte[] Leds = new byte[LedSize], Game = new byte[64]; public KeyMap Map = new KeyMap();

    public bool WinLock { get { return Game[1] == 1; } set { Game[1] = (byte)(value ? 1 : 0); Game[62] = 0xAA; Game[63] = 0x55; } }

    // Всё, кроме подсветки: это выполняет программа.
    public byte[] KeyPart() { return Pack().Skip(4 + LedSize).ToArray(); }

    public byte[] Pack()
    {
        var macros = Map.PackMacros(); // сначала макросы: они меняют номера в Defs
        return Magic.Concat(Leds).Concat(Map.Defs).Concat(Game).Concat(macros).ToArray();
    }

    public static Setup Unpack(byte[] b)
    {
        if (b.Length < Fixed || (b.Length - Fixed) % 64 != 0 || !b.Take(4).SequenceEqual(Magic)) throw new InvalidOperationException("Это не профиль K2 или файл повреждён.");
        return new Setup {
            Leds = b.Skip(4).Take(LedSize).ToArray(),
            Map = KeyMap.Parse(b.Skip(4 + LedSize).Take(KeySize).ToArray(), () => b.Skip(Fixed).ToArray()),
            Game = b.Skip(4 + LedSize + KeySize).Take(64).ToArray() };
    }

    public Setup Copy() { return Unpack(Pack()); }
}

public class Effect
{
    public string Name; public byte Mode; public bool Mono, Speed; public string Directions;
    public Effect(string name, int mode, bool mono = true, bool speed = true, string dirs = null) { Name = name; Mode = (byte)mode; Mono = mono; Speed = speed; Directions = dirs; }
}

public static class Lighting
{
    public const int ColorsAt = 8 * 64, ActiveAt = 17 * 64;
    public static readonly Effect Custom = new Effect("Свой рисунок", 0x80, false, false), Off = new Effect("Выключить", 0x80, false, false);
    public static readonly Effect[] All = {
        Custom, new Effect("Ровный свет", 1, true, false), new Effect("Дыхание", 7), new Effect("Смена цветов", 8, false),
        new Effect("Волна", 11, dirs: "→←"), new Effect("Перелив", 10, dirs: "↑↓"), new Effect("Круги", 9), new Effect("По краям", 12, dirs: "→←"),
        new Effect("Змейка", 16, dirs: "→←"), new Effect("Бегущая линия", 17), new Effect("Косые линии", 18), new Effect("Туда-сюда", 19, dirs: "→←"),
        new Effect("Звёзды", 4), new Effect("Дождь", 5), new Effect("Конфетти", 6, false),
        new Effect("Вспышка", 2), new Effect("Затухание", 3), new Effect("Линии от нажатия", 13), new Effect("Косые от нажатия", 14), new Effect("Круги от нажатия", 15),
        Off };

    public static void Set(byte[] leds, Effect e, Color c, bool rainbow, int brightness, int speed, int direction)
    {
        var rec = new byte[16];
        rec[0] = e.Mode;
        if (e.Mono && !rainbow) { rec[1] = c.R; rec[2] = c.G; rec[3] = c.B; }
        rec[8] = (byte)(e.Mode != 0x80 && (rainbow || !e.Mono) ? 1 : 0);
        // «Выключить» и «Свой рисунок» в клавиатуре это один режим 0x80, различаем их яркостью.
        rec[9] = (byte)(e == Off ? 0 : e == Custom ? Math.Max(brightness, 1) : brightness); rec[10] = (byte)speed; rec[11] = (byte)direction;
        rec[14] = 0xAA; rec[15] = 0x55;
        rec.CopyTo(leds, (e.Mode == 0x80 ? 19 : e.Mode - 1) * 16);
        Array.Clear(leds, ActiveAt, 64);
        rec.CopyTo(leds, ActiveAt);
    }

    public static Effect Active(byte[] leds)
    {
        byte mode = leds[ActiveAt];
        if (mode == 0x80) return leds[ActiveAt + 9] == 0 ? Off : Custom;
        return All.FirstOrDefault(e => e.Mode == mode) ?? All[1];
    }

    public static Color Main(byte[] leds) { return Color.FromRgb(leds[ActiveAt + 1], leds[ActiveAt + 2], leds[ActiveAt + 3]); }
    public static bool Rainbow(byte[] leds) { return leds[ActiveAt + 8] == 1; }

    public static Color GetColor(byte[] leds, int index)
    {
        int at = ColorsAt + index * 4;
        return Color.FromRgb(leds[at + 1], leds[at + 2], leds[at + 3]);
    }

    public static void SetColor(byte[] leds, int index, Color c)
    {
        int at = ColorsAt + index * 4;
        leds[at] = 0x80; leds[at + 1] = c.R; leds[at + 2] = c.G; leds[at + 3] = c.B;
    }

    public static Color Hsv(double h, double s, double v)
    {
        h = (h - Math.Floor(h)) * 6;
        Func<double, byte> ch = n => { double k = (n + h) % 6; return (byte)Math.Round(255 * v * (1 - s * Math.Max(0, Math.Min(1, Math.Min(k, 4 - k))))); };
        return Color.FromRgb(ch(5), ch(3), ch(1));
    }

    public static void ToHsv(Color c, out double h, out double s, out double v)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0, max = Math.Max(r, Math.Max(g, b)), d = max - Math.Min(r, Math.Min(g, b));
        h = d == 0 ? 0 : (max == r ? (g - b) / d + 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4) / 6 % 1;
        s = max == 0 ? 0 : d / max; v = max;
    }

    public static Color Blend(Color a, Color b, double t)
    {
        return Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    static double Noise(double a, double b) { double x = Math.Sin(a * 12.9898 + b * 78.233) * 43758.5453; return x - Math.Floor(x); }
    static double Frac(double x) { return x - Math.Floor(x); }

    // Картинка для экрана. Это приближение: настоящие эффекты рисует сама клавиатура.
    public static Color Preview(byte[] leds, BoardKey k, double time)
    {
        var e = Active(leds); int at = ActiveAt;
        if (e == Off) return Colors.Black;
        double bright = 0.25 + 0.75 * leds[at + 9] / 15.0;
        if (leds[at + 9] == 0) bright = 0;
        if (e == Custom) return Blend(Colors.Black, GetColor(leds, k.Index), bright);

        double t = time * (0.25 + leds[at + 10] / 15.0), x = k.X / 16, y = k.Y / 6, v = 1, hue = x;
        bool back = (leds[at + 11] & 1) == 1;
        double beat = Math.Floor(t * 1.2), age = Frac(t * 1.2); // для эффектов от нажатия: «нажимаем» случайную клавишу
        var hit = KeyLayout.Keys[(int)(Noise(beat, 7) * KeyLayout.Keys.Count)];
        double dx = Math.Abs(k.X - hit.X), dy = Math.Abs(k.Y - hit.Y);
        Func<double, double, double> pulse = (pos, width) => Math.Max(0, 1 - Math.Abs(pos) / width);
        switch (e.Mode)
        {
            case 2: v = k == hit ? 1 - age : 0; hue = Noise(beat, 3); break;
            case 3: v = k == hit ? age : 1; break;
            case 4: { double p = t * 0.8 + Noise(k.Index, 1); v = Noise(k.Index, Math.Floor(p)) > 0.7 ? Math.Sin(Frac(p) * Math.PI) : 0; hue = Noise(k.Index, Math.Floor(p) + 5); break; }
            case 5: { double p = Frac(t * 0.7 + Noise(Math.Floor(k.X), 2)); v = pulse(p * 1.4 - y - 0.1, 0.25); hue = Noise(Math.Floor(k.X), 9); break; }
            case 6: hue = Noise(k.Index, Math.Floor(t * 1.5 + Noise(k.Index, 4))); break;
            case 7: v = 0.5 - 0.5 * Math.Cos(t * 3); hue = Math.Floor(t * 3 / (2 * Math.PI)) * 0.17; break;
            case 8: hue = t * 0.2; break;
            case 9: { double r = Math.Sqrt(Math.Pow(k.X - 8, 2) + Math.Pow((k.Y - 3) * 1.5, 2)) / 8; hue = r - t * 0.4; v = 0.5 + 0.5 * Math.Sin(hue * 2 * Math.PI); break; }
            case 10: hue = y * 0.6 + (back ? -t : t) * 0.4; v = 0.5 + 0.5 * Math.Sin(hue * 2 * Math.PI); break;
            case 11: hue = x + (back ? t : -t) * 0.4; v = 0.5 + 0.5 * Math.Sin(hue * 2 * Math.PI); break;
            case 12: hue = Math.Atan2(k.Y - 3, (k.X - 8) / 2.5) / (2 * Math.PI) + (back ? t : -t) * 0.3; v = 0.5 + 0.5 * Math.Sin(hue * 2 * Math.PI); break;
            case 13: v = dy < 0.5 ? pulse(dx - age * 10, 1.6) * (1 - age * 0.5) : 0; hue = Noise(beat, 3); break;
            case 14: v = Math.Abs(dx - dy * 1.2) < 0.8 ? pulse(dy - age * 6, 1.6) * (1 - age * 0.5) : 0; hue = Noise(beat, 3); break;
            case 15: v = pulse(Math.Sqrt(dx * dx + dy * dy) - age * 9, 1.5) * (1 - age * 0.6); hue = Noise(beat, 3); break;
            case 16: { double pos = k.Row * 16 + (k.Row % 2 == 0 ? k.X : 16 - k.X), head = Frac(back ? -t * 0.12 : t * 0.12) * 110, tail = back ? pos - head : head - pos; v = tail >= 0 && tail < 12 ? 1 - tail / 12 : 0; hue = head / 110; break; }
            case 17: v = pulse(k.Y - 3 - 2.2 * Math.Sin(k.X * 0.5 - t * 3), 1.6); break;
            case 18: v = 0.5 + 0.5 * Math.Sin((k.X + k.Y * 1.3) * 0.9 - t * 4); hue = x + t * 0.1; break;
            case 19: v = pulse(x - (0.5 - 0.5 * Math.Cos(t * 1.6 + (back ? Math.PI : 0))), 0.16); break;
        }
        bool full = Rainbow(leds) || !e.Mono;
        // радужные переливы горят ровно, меняется только цвет
        if (full && (e.Mode >= 9 && e.Mode <= 12)) v = 1;
        return Blend(Colors.Black, full ? Hsv(hue, 1, 1) : Main(leds), v * bright);
    }

    public static bool Moves(Effect e) { return e.Mode != 1 && e.Mode != 0x80; }
}

public static class SelfTest
{
    static void Check(bool ok, string what) { if (!ok) throw new Exception("Проверка не прошла: " + what); }

    public static void Run()
    {
        var keys = KeyLayout.Keys;
        Check(keys.Count == 84 && keys.Select(k => k.Index).Distinct().Count() == 84, "84 разные клавиши");
        Check(keys.GroupBy(k => k.Row).All(r => r.Max(k => k.Box.Right) == 16), "ряды одной ширины");
        Check(keys.Where(k => k.Hid != 0).Select(k => k.Hid).Distinct().Count() == 82, "коды клавиш не повторяются");
        Check(keys.Where(k => k.Name.Length == 1 || k.Name[0] == 'F' && k.Hid != 0).All(k => Codes.Name(k.Hid) == k.Name), "названия совпадают с кодами");
        Check(Codes.FromScan(0x2E, false) == 0x06 && Codes.FromScan(0x58, false) == 0x45 && Codes.FromScan(0x53, true) == 0x4C && Codes.FromScan(0x45, false) == 0x48, "скан-коды");
        Check(Codes.Describe(new byte[] { 2, 1, 6, 0 }) == "Копировать" && Codes.Describe(new byte[] { 2, 5, 4, 0 }) == "Ctrl+Alt+A" && Codes.Describe(new byte[4]) == null, "описание действия");

        int scan; bool ext;
        foreach (var c in Codes.Groups.SelectMany(g => g.Value))
            Check(c.Def[0] == 2 ? c.Def[2] == 0 || Codes.ToScan(c.Def[2], out scan, out ext) && Codes.FromScan(scan, ext) == c.Def[2] : c.Def[0] != 3 || Engine.Media.ContainsKey(c.Def[1] | c.Def[2] << 8), "программа умеет нажать: " + c.Name);
        foreach (var k in keys.Where(k => k.Hid != 0)) Check(Codes.ToScan(k.Hid, out scan, out ext) && Codes.FromScan(scan, ext) == k.Hid, "скан-код " + k.Name);

        Func<string, string> typed = s => string.Join(" ", Macro.Type(s).Where(x => !Macro.IsDelay(x)).Select(Macro.Describe));
        Check(typed("aB") == "↧ A ↥ A ↧ Shift ↧ B ↥ B ↥ Shift", "английский текст: " + typed("aB"));
        Check(typed("Я.") == "↧ Shift ↧ Z ↥ Z ↥ Shift ↧ / ↥ /", "русский текст: " + typed("Я."));
        try { Macro.Type("€"); Check(false, "неизвестный символ"); } catch (InvalidOperationException) { }

        var s1 = new Setup(); var map = s1.Map;
        map.Set(50, 6, 0, 0, 0); map.Macros[50].AddRange(new[] { Macro.Key(0xE0, true), Macro.Delay(20), Macro.Key(0xE0, false) });
        map.Set(13, 6, 0, 1, 3); map.Macros[13].Add(Macro.Key(0x04, true));
        map.Set(14, 5, 3, 0, 0);
        s1.WinLock = true;
        var data = map.PackMacros();
        Check(data.Length == 512 && data[510] == 0xAA && data[511] == 0x55 && BitConverter.ToInt32(data, 0) == 400 && BitConverter.ToInt32(data, 4) == 412, "таблица макросов");
        Check(BitConverter.ToString(data, 420, 4) == "00-00-E0-B0", "шаг макроса");
        var back = s1.Copy();
        Check(back.WinLock && back.Map.Macros.Count == 2 && back.Map.Macros[50].SequenceEqual(map.Macros[50]) && back.Pack().SequenceEqual(s1.Pack()), "профиль читается обратно");
        var broken = s1.Pack(); for (int i = 1796; i < broken.Length; i++) broken[i] = 0xFF;
        Check(Setup.Unpack(broken).Map.Macros[50].Count == 0, "повреждённые макросы не роняют программу");
        try { Setup.Unpack(new byte[10]); Check(false, "чужой файл"); } catch (InvalidOperationException) { }
        map.Macros[13].Clear();
        try { map.Validate(); Check(false, "пустой макрос"); } catch (InvalidOperationException) { }
        map.Macros[13].AddRange(new uint[70000]);
        try { map.Validate(); Check(false, "слишком длинный макрос"); } catch (InvalidOperationException) { }

        Check(keys.All(k => k.Index != KeyLayout.FnDel.Index && k.Hid != KeyLayout.FnDel.Hid), "место для Fn + Del свободно");
        foreach (int hid in new[] { 0x49, 0x47, 0x48, 0x65, 0x53, 0x59, 0x63 }) Check(Codes.Groups[0].Value.Any(c => c.Def[2] == hid), "клавиша, которой нет на K2: " + Codes.Name(hid));
        var sw = new KeyMap(); BoardKey caps = keys.First(k => k.Name == "Caps"), ctrl = keys.First(k => k.Name == "Ctrl"), f12 = keys.First(k => k.Name == "F12");
        sw.Swap(caps, ctrl); Check(Codes.Describe(sw.Get(caps.Index)) == "Ctrl" && Codes.Describe(sw.Get(ctrl.Index)) == "Caps Lock", "обмен клавиш");
        sw.Swap(caps, ctrl); Check(sw.Defs.All(b => b == 0), "обмен туда и обратно");
        sw.Set(f12.Index, 6, 0, 1, 3); sw.Macros[f12.Index].Add(Macro.Key(0x04, true)); sw.Swap(f12, caps);
        Check(Codes.Describe(sw.Get(f12.Index)) == "Caps Lock" && sw.Macros.Count == 1 && sw.Macros[caps.Index].Count == 1 && sw.Get(caps.Index)[3] == 3, "обмен с макросом");
        sw.InsertSwapped = true; Check(sw.InsertSwapped && Codes.Describe(sw.Get(KeyLayout.Del.Index)) == "Insert", "Del и Insert");
        sw.InsertSwapped = false; Check(!sw.InsertSwapped && sw.Get(0)[0] == 0, "Del и Insert обратно");

        var leds = new byte[18 * 64];
        foreach (var e in Lighting.All)
        {
            Lighting.Set(leds, e, Colors.Red, false, 15, 5, 1); Check(Lighting.Active(leds) == e, e.Name);
            foreach (var k in keys) for (double t = 0; t < 9; t += 0.7) Lighting.Preview(leds, k, t);
        }
        foreach (var c in new[] { Colors.Red, Colors.Lime, Colors.Blue, Colors.White, Colors.Black, Color.FromRgb(255, 122, 61) })
        { double h, s, v; Lighting.ToHsv(c, out h, out s, out v); Check(Lighting.Hsv(h, s, v) == c, "цвет " + c); }
    }
}

// Перевод интерфейса: строки «русский⇒перевод» из lang\xx.txt. Склеенные фразы переводятся по кускам.
public static class L
{
    public static readonly Dictionary<string, string> Names = new Dictionary<string, string> {
        { "en", "English" }, { "es", "Español" }, { "de", "Deutsch" }, { "fr", "Français" }, { "pt", "Português" },
        { "zh", "中文" }, { "tr", "Türkçe" }, { "uk", "Українська" }, { "ka", "ქართული" } };
    static Dictionary<string, string> map; static string[] parts;
    public static string Code = "ru";
    public static bool On { get { return map != null; } }

    public static void Start(string home)
    {
        try {
            // Пока язык не выбран в настройках, берём язык Windows; перевода нет: английский.
            string pick = File.Exists(Path.Combine(home, "language.txt")) ? File.ReadAllText(Path.Combine(home, "language.txt")).Trim() : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            if (pick != "ru" && !File.Exists(Path.Combine(home, "lang", pick + ".txt"))) pick = "en";
            string file = Path.Combine(home, "lang", pick + ".txt");
            if (pick == "ru" || !File.Exists(file)) return;
            map = new Dictionary<string, string>();
            foreach (var line in File.ReadAllLines(file, Encoding.UTF8)) { int i = line.IndexOf('⇒'); if (i > 0 && i < line.Length - 1) map[line.Substring(0, i)] = line.Substring(i + 1); }
            parts = map.Keys.Where(k => k.Length >= 2).OrderByDescending(k => k.Length).ToArray();
            Code = pick;
        } catch (IOException) { map = null; } catch (UnauthorizedAccessException) { map = null; }
    }

    public static string T(string s)
    {
        if (map == null || string.IsNullOrEmpty(s)) return s;
        string r; if (map.TryGetValue(s, out r)) return r;
        if (!s.Any(ch => ch >= 'А' && ch <= 'я' || ch == 'ё' || ch == 'Ё')) return s;
        foreach (var k in parts) if (s.Contains(k)) s = s.Replace(k, map[k]);
        return s;
    }
}
