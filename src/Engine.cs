// Выполняет назначения клавиш и макросы. Заводская прошивка K2 их хранит, но не исполняет, поэтому это делает программа.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

public class Engine
{
    class Job { public byte[] Def; public List<uint> Steps; public volatile bool Stop; public int Running; }

    // shortcut: Windows не говорит, с какой клавиатуры нажатие, поэтому назначения действуют на все сразу; если помешает, различать через Raw Input
    volatile Dictionary<int, Job> jobs = new Dictionary<int, Job>();
    readonly Dictionary<int, Job> held = new Dictionary<int, Job>(); // отпускание идёт по тому назначению, которое нажали, даже если его уже поменяли
    KeyHook hook;

    public bool Active { get { return jobs.Count > 0; } }

    public void Set(Setup s)
    {
        var next = new Dictionary<int, Job>();
        if (s.WinLock) next[0xE3] = next[0xE7] = new Job { Def = new byte[] { 5, 3, 0, 0 } };
        foreach (var k in KeyLayout.Keys.Where(k => k.Hid != 0).Concat(new[] { KeyLayout.FnDel }))
        {
            var def = s.Map.Get(k.Index); List<uint> steps;
            if (def[0] >= 1 && def[0] <= 6) next[k.Hid] = new Job { Def = def, Steps = s.Map.Macros.TryGetValue(k.Index, out steps) ? steps.ToList() : null };
        }
        StopMacros();
        if (next.Count > 0 && hook == null) Start();
        jobs = next;
    }

    // Отдельный поток: через него проходит каждое нажатие в Windows, окно программы не должно его тормозить.
    void Start()
    {
        InvalidOperationException error = null;
        using (var ready = new ManualResetEvent(false))
        {
            new Thread(() => {
                try { hook = new KeyHook(hid => jobs.ContainsKey(hid), Key, true); } catch (InvalidOperationException e) { error = e; }
                bool ok = error == null; ready.Set();
                if (ok) Dispatcher.Run();
            }) { IsBackground = true, Priority = ThreadPriority.Highest }.Start();
            ready.WaitOne();
        }
        if (error != null) throw error;
    }

    public void StopMacros()
    {
        var old = jobs.Values.ToList();
        foreach (var j in old) j.Stop = true;
        for (int i = 0; i < 25 && old.Any(j => j.Running == 1); i++) Thread.Sleep(10); // даём отпустить зажатые клавиши
    }

    void Key(int hid, bool down)
    {
        Job job; bool again = held.TryGetValue(hid, out job);
        if (!down) { held.Remove(hid); if (again) Act(job.Def, false, false); return; }
        if (!again) { if (!jobs.TryGetValue(hid, out job)) return; held[hid] = job; }
        if (job.Def[0] != 6) Act(job.Def, true, again);
        else if (!again) Play(job);
    }

    static void Act(byte[] d, bool down, bool again)
    {
        if (d[0] == 1 && d[1] == 3) { if (down) Wheel(d[2]); }
        else if (d[0] == 1) { if (!again) Mouse(d[2], down); }
        else if (d[0] == 3) Press(Media[d[1] | d[2] << 8], 0, true, down);
        else if (d[0] == 4) { if (down && !again && d[1] == 2) ThreadPool.QueueUserWorkItem(x => SetSuspendState(false, false, false)); }
        else if (d[0] == 2 && d[1] == 8 && d[2] == 0x0F) { if (down && !again) LockWorkStation(); } // Win+L Windows от программ не принимает
        else if (d[0] == 2)
        {
            var keys = Enumerable.Range(0, 8).Where(i => (d[1] >> i & 1) == 1).Select(i => 0xE0 + i).ToList();
            if (again) keys.Clear(); // держат клавишу: повторяем только её саму
            if (d[2] != 0) keys.Add(d[2]);
            if (!down) keys.Reverse();
            foreach (int k in keys) SendKey(k, down);
        }
    }

    static void Play(Job job)
    {
        if (Interlocked.CompareExchange(ref job.Running, 1, 0) == 1) { if (job.Def[2] == 2) job.Stop = true; return; }
        new Thread(() => {
            var pressed = new List<uint>(); int times = job.Def[2] == 1 ? Math.Max((int)job.Def[3], 1) : 1;
            for (int n = 0; !job.Stop && (job.Def[2] == 2 || n < times); n++)
            {
                foreach (uint s in job.Steps)
                {
                    if (job.Stop) break;
                    if (Macro.IsDelay(s)) { for (int left = Macro.Ms(s); left > 0 && !job.Stop; left -= 50) Thread.Sleep(Math.Min(left, 50)); continue; }
                    uint up = s & 0x7FFFFFFF; pressed.Remove(up);
                    if (s != up && (s >> 28 & 7) != 2) pressed.Add(up);
                    Step(s);
                }
                Thread.Sleep(10); // макрос без пауз на повторе иначе забил бы очередь Windows
            }
            foreach (uint up in pressed) Step(up);
            job.Stop = false; Interlocked.Exchange(ref job.Running, 0);
        }) { IsBackground = true }.Start();
    }

    static void Step(uint s)
    {
        uint kind = s >> 28 & 7; int code = (int)(s >> 16 & 0xFF); bool down = s >> 31 == 1;
        if (kind == 1) Mouse(code, down); else if (kind == 2) Wheel(code); else SendKey(code, down);
    }

    // ---------- отправка в Windows ----------

    public const int Mark = 0x4B32; // метка своих нажатий, чтобы не перехватить их самим

    public static readonly Dictionary<int, ushort> Media = new Dictionary<int, ushort> { // код USB -> клавиша Windows
        {0xE9,0xAF},{0xEA,0xAE},{0xE2,0xAD},{0xCD,0xB3},{0xB5,0xB0},{0xB6,0xB1},{0xB7,0xB2},{0x183,0xB5},{0x192,0xB7},{0x194,0xB6},{0x18A,0xB4},
        {0x223,0xAC},{0x221,0xAA},{0x224,0xA6},{0x225,0xA7},{0x227,0xA8},{0x22A,0xAB} };

    static void SendKey(int hid, bool down)
    {
        int scan; bool extended;
        if (!Codes.ToScan(hid, out scan, out extended)) return;
        // Эти клавиши Windows по скан-коду путает: Pause с Num Lock, цифровой блок со стрелками.
        ushort vk = (ushort)(hid == 0x48 ? 0x13 : hid == 0x53 ? 0x90 : hid >= 0x59 && hid <= 0x61 ? 0x61 + hid - 0x59 : hid == 0x62 ? 0x60 : hid == 0x63 ? 0x6E : 0);
        Press(vk, scan, extended, down);
    }

    static void Press(ushort vk, int scan, bool extended, bool down)
    {
        Send(new Input { Type = 1, Data = new Union { Key = new KeyInput { Vk = vk, Scan = (ushort)scan, Flags = (vk == 0 ? 8u : 0) | (extended ? 1u : 0) | (down ? 0 : 2u), Extra = (UIntPtr)Mark } } });
    }

    static void Mouse(int button, bool down)
    {
        uint flag = button == 1 ? 2u : button == 2 ? 8u : button == 4 ? 0x20u : 0x80u;
        Send(new Input { Data = new Union { Mouse = new MouseInput { Flags = down ? flag : flag * 2, Data = button == 8 ? 1 : button == 16 ? 2 : 0, Extra = (UIntPtr)Mark } } });
    }

    static void Wheel(int code) { Send(new Input { Data = new Union { Mouse = new MouseInput { Flags = 0x800, Data = code == 1 ? 120 : -120, Extra = (UIntPtr)Mark } } }); }

    static void Send(Input i) { SendInput(1, new[] { i }, Marshal.SizeOf(typeof(Input))); } // окна «от администратора» нажатий не принимают, исправить это отсюда нельзя

    [StructLayout(LayoutKind.Sequential)] struct MouseInput { public int X, Y, Data; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] struct KeyInput { public ushort Vk, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Union { [FieldOffset(0)] public MouseInput Mouse; [FieldOffset(0)] public KeyInput Key; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public int Type; public Union Data; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, Input[] i, int size);
    [DllImport("user32.dll")] static extern bool LockWorkStation();
    [DllImport("powrprof.dll")] static extern bool SetSuspendState(bool hibernate, bool force, bool noWake);
}
