#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 背包数据结构 A/B 实验：二维数组格子 vs 物品自带形状。
/// 菜单：Tools > 深空当铺 > 背包 A-B 实验
/// </summary>
public sealed class InventoryBenchmarkWindow : EditorWindow
{
    public enum ShapeMode { All1x1, RectOnly, Irregular, Mixed }

    [SerializeField] int width = 12;
    [SerializeField] int height = 10;
    [SerializeField] int itemCount = 200;
    [SerializeField] int probeCount = 2000;
    [SerializeField] ShapeMode shapeMode = ShapeMode.Mixed;
    [SerializeField] bool allowRotation = true;
    [SerializeField] bool allowFlip = true;
    [SerializeField] int seed = 42;
    [SerializeField] int warmup = 2;
    [SerializeField] int rounds = 5;

    string report = "设置参数后点「运行实验」。";
    Vector2 scroll;

    [MenuItem("Tools/深空当铺/背包 A-B 实验")]
    static void Open() => GetWindow<InventoryBenchmarkWindow>("背包实验");

    void OnGUI()
    {
        EditorGUILayout.LabelField("容器", EditorStyles.boldLabel);
        width = EditorGUILayout.IntSlider("宽", width, 4, 40);
        height = EditorGUILayout.IntSlider("高", height, 4, 40);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("负载", EditorStyles.boldLabel);
        itemCount = EditorGUILayout.IntSlider("物品数", itemCount, 10, 2000);
        probeCount = EditorGUILayout.IntSlider("探测次数", probeCount, 100, 20000);
        shapeMode = (ShapeMode)EditorGUILayout.EnumPopup("形状集", shapeMode);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("规则", EditorStyles.boldLabel);
        allowRotation = EditorGUILayout.Toggle("允许旋转", allowRotation);
        allowFlip = EditorGUILayout.Toggle("允许翻转", allowFlip);
        seed = EditorGUILayout.IntField("随机种子", seed);

        EditorGUILayout.Space(6);
        EditorGUILayout.LabelField("测量", EditorStyles.boldLabel);
        warmup = EditorGUILayout.IntSlider("预热轮数", warmup, 0, 10);
        rounds = EditorGUILayout.IntSlider("测量轮数", rounds, 1, 20);

        EditorGUILayout.Space(10);
        if (GUILayout.Button("运行实验", GUILayout.Height(30)))
            RunExperiment();

        EditorGUILayout.Space(8);
        scroll = EditorGUILayout.BeginScrollView(scroll, GUILayout.MinHeight(180));
        EditorGUILayout.LabelField(report, EditorStyles.wordWrappedLabel);
        EditorGUILayout.EndScrollView();
    }

    // ---------------- 形状定义 ----------------

    sealed class ShapeDef
    {
        public readonly string Name;
        public readonly string[] Rows;
        public int W => Rows[0].Length;
        public int H => Rows.Length;

        public ShapeDef(string name, params string[] rows)
        {
            Name = name;
            Rows = rows;
        }
    }

    static readonly ShapeDef[] AllShapes =
    {
        new ShapeDef("1x1", "1"),
        new ShapeDef("1x2", "1", "1"),
        new ShapeDef("2x1", "11"),
        new ShapeDef("2x2", "11", "11"),
        new ShapeDef("1x3", "1", "1", "1"),
        new ShapeDef("L", "11", "10"),
        new ShapeDef("T", "111", "010"),
        new ShapeDef("U", "101", "111")
    };

    static ShapeDef[] BuildPool(ShapeMode mode)
    {
        switch (mode)
        {
            case ShapeMode.All1x1: return new[] { AllShapes[0] };
            case ShapeMode.RectOnly: return new[] { AllShapes[0], AllShapes[1], AllShapes[2], AllShapes[3], AllShapes[4] };
            case ShapeMode.Irregular: return new[] { AllShapes[5], AllShapes[6], AllShapes[7] };
            default: return AllShapes;
        }
    }

    static byte[] BuildData(ShapeDef s)
    {
        byte[] data = new byte[s.W * s.H];
        for (int y = 0; y < s.H; y++)
            for (int x = 0; x < s.W; x++)
                data[y * s.W + x] = s.Rows[y][x] == '1' ? (byte)1 : (byte)0;
        return data;
    }

    // 方案 A 用：旋转/翻转后的相对格子（已归一化到 0 起点）
    static (int x, int y)[] BuildPoints(ShapeDef s, int rot, bool flip)
    {
        List<(int, int)> pts = new List<(int, int)>();
        for (int y = 0; y < s.H; y++)
        {
            for (int x = 0; x < s.W; x++)
            {
                if (s.Rows[y][x] != '1') continue;
                int lx = x, ly = y;
                if (flip) lx = s.W - 1 - lx;
                switch (rot)
                {
                    case 1: { int nx = ly, ny = s.W - 1 - lx; lx = nx; ly = ny; break; }
                    case 2: lx = s.W - 1 - lx; ly = s.H - 1 - ly; break;
                    case 3: { int nx = s.H - 1 - ly, ny = lx; lx = nx; ly = ny; break; }
                }
                pts.Add((lx, ly));
            }
        }
        if (pts.Count == 0) return Array.Empty<(int, int)>();

        int minX = int.MaxValue, minY = int.MaxValue;
        foreach (var p in pts)
        {
            if (p.Item1 < minX) minX = p.Item1;
            if (p.Item2 < minY) minY = p.Item2;
        }
        var result = new (int, int)[pts.Count];
        for (int i = 0; i < pts.Count; i++)
            result[i] = (pts[i].Item1 - minX, pts[i].Item2 - minY);
        return result;
    }

    // ---------------- 方案 A：二维数组格子 ----------------

    sealed class GridArrayInventory
    {
        readonly int[,] cells;
        public readonly int W, H;
        public int Filled { get; private set; }
        int nextId;

        public GridArrayInventory(int w, int h)
        {
            W = w;
            H = h;
            cells = new int[w, h];
        }

        public bool TryFindSlot(ShapeDef s, bool rot, bool flip, out int ox, out int oy, out int o, out bool f)
        {
            int nRot = rot ? 4 : 1, nFlip = flip ? 2 : 1;
            for (int r = 0; r < nRot; r++)
            {
                for (int fi = 0; fi < nFlip; fi++)
                {
                    bool fv = fi == 1;
                    var pts = BuildPoints(s, r, fv);
                    if (pts.Length == 0) continue;
                    int cw = 0, ch = 0;
                    foreach (var p in pts)
                    {
                        if (p.Item1 + 1 > cw) cw = p.Item1 + 1;
                        if (p.Item2 + 1 > ch) ch = p.Item2 + 1;
                    }
                    if (cw > W || ch > H) continue;

                    for (int y = 0; y <= H - ch; y++)
                    {
                        for (int x = 0; x <= W - cw; x++)
                        {
                            bool ok = true;
                            foreach (var p in pts)
                            {
                                if (cells[x + p.Item1, y + p.Item2] != 0)
                                {
                                    ok = false;
                                    break;
                                }
                            }
                            if (ok)
                            {
                                ox = x; oy = y; o = r; f = fv;
                                return true;
                            }
                        }
                    }
                }
            }
            ox = oy = o = -1;
            f = false;
            return false;
        }

        public bool TryPlace(ShapeDef s, bool rot, bool flip)
        {
            if (!TryFindSlot(s, rot, flip, out int x, out int y, out int r, out bool f)) return false;
            var pts = BuildPoints(s, r, f);
            int id = ++nextId;
            foreach (var p in pts) cells[x + p.Item1, y + p.Item2] = id;
            Filled += pts.Length;
            return true;
        }

        public bool HasFreeCell()
        {
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    if (cells[x, y] == 0) return true;
            return false;
        }

        public string Export()
        {
            var sb = new StringBuilder(W * H);
            for (int y = 0; y < H; y++)
                for (int x = 0; x < W; x++)
                    sb.Append(cells[x, y] == 0 ? '.' : '#');
            return sb.ToString();
        }
    }

    // ---------------- 方案 B：物品自带形状 ----------------

    sealed class ShapeItem
    {
        public byte[] Data;
        public int W, H;
        public int MinX, MinY, MaxX, MaxY;
        public int Rot;
        public bool Flip;

        public byte Get(int gx, int gy)
        {
            int lx = gx - MinX, ly = gy - MinY;
            int ox, oy;
            switch (Rot)
            {
                case 0: ox = lx; oy = ly; break;
                case 1: ox = W - 1 - ly; oy = lx; break;
                case 2: ox = W - 1 - lx; oy = H - 1 - ly; break;
                default: ox = ly; oy = H - 1 - lx; break;
            }
            if (Flip) ox = W - 1 - ox;
            if (ox < 0 || ox >= W || oy < 0 || oy >= H) return 0;
            return Data[oy * W + ox];
        }
    }

    sealed class ShapeInventory
    {
        readonly List<ShapeItem> items = new List<ShapeItem>();
        public readonly int W, H;
        public int Filled { get; private set; }

        public ShapeInventory(int w, int h)
        {
            W = w;
            H = h;
        }

        public bool TryFindSlot(ShapeDef s, bool rot, bool flip, out int ox, out int oy, out int o, out bool f)
        {
            int nRot = rot ? 4 : 1, nFlip = flip ? 2 : 1;
            byte[] data = BuildData(s);
            var probe = new ShapeItem { Data = data, W = s.W, H = s.H };

            for (int r = 0; r < nRot; r++)
            {
                for (int fi = 0; fi < nFlip; fi++)
                {
                    bool fv = fi == 1;
                    probe.Rot = r;
                    probe.Flip = fv;
                    int gw = (r % 2 != 0) ? s.H : s.W;
                    int gh = (r % 2 != 0) ? s.W : s.H;
                    if (gw > W || gh > H) continue;

                    for (int y = 0; y <= H - gh; y++)
                    {
                        for (int x = 0; x <= W - gw; x++)
                        {
                            probe.MinX = x; probe.MinY = y;
                            probe.MaxX = x + gw - 1; probe.MaxY = y + gh - 1;
                            bool ok = true;
                            foreach (var it in items)
                            {
                                if (probe.MaxX < it.MinX || probe.MinX > it.MaxX ||
                                    probe.MaxY < it.MinY || probe.MinY > it.MaxY) continue;
                                int sy = Math.Max(probe.MinY, it.MinY);
                                int ey = Math.Min(probe.MaxY, it.MaxY);
                                int sx = Math.Max(probe.MinX, it.MinX);
                                int ex = Math.Min(probe.MaxX, it.MaxX);
                                for (int gy = sy; gy <= ey && ok; gy++)
                                    for (int gx = sx; gx <= ex; gx++)
                                        if (probe.Get(gx, gy) != 0 && it.Get(gx, gy) != 0)
                                        {
                                            ok = false;
                                            break;
                                        }
                                if (!ok) break;
                            }
                            if (ok)
                            {
                                ox = x; oy = y; o = r; f = fv;
                                return true;
                            }
                        }
                    }
                }
            }
            ox = oy = o = -1;
            f = false;
            return false;
        }

        public bool TryPlace(ShapeDef s, bool rot, bool flip)
        {
            if (!TryFindSlot(s, rot, flip, out int x, out int y, out int r, out bool f)) return false;
            int gw = (r % 2 != 0) ? s.H : s.W;
            int gh = (r % 2 != 0) ? s.W : s.H;
            var item = new ShapeItem
            {
                Data = BuildData(s), W = s.W, H = s.H,
                MinX = x, MinY = y, MaxX = x + gw - 1, MaxY = y + gh - 1,
                Rot = r, Flip = f
            };
            items.Add(item);
            Filled += CountCells(item);
            return true;
        }

        static int CountCells(ShapeItem item)
        {
            int n = 0;
            for (int y = 0; y < item.H; y++)
                for (int x = 0; x < item.W; x++)
                    if (item.Data[y * item.W + x] != 0) n++;
            return n;
        }

        public bool HasFreeCell()
        {
            for (int y = 0; y < H; y++)
            {
                for (int x = 0; x < W; x++)
                {
                    bool free = true;
                    foreach (var it in items)
                        if (it.Get(x, y) != 0) { free = false; break; }
                    if (free) return true;
                }
            }
            return false;
        }

        public string Export()
        {
            var sb = new StringBuilder();
            foreach (var it in items)
                sb.Append(it.MinX).Append(',').Append(it.MinY).Append(',')
                  .Append(it.Rot).Append(',').Append(it.Flip ? 1 : 0).Append(';');
            return sb.ToString();
        }
    }

    // ---------------- 实验 ----------------

    static double Measure(Action action, int warmup, int rounds)
    {
        for (int i = 0; i < warmup; i++) action();
        var sw = Stopwatch.StartNew();
        for (int i = 0; i < rounds; i++) action();
        sw.Stop();
        return sw.Elapsed.TotalMilliseconds / rounds;
    }

    void RunExperiment()
    {
        ShapeDef[] pool = BuildPool(shapeMode);
        var rng = new System.Random(seed);
        var seq = new ShapeDef[itemCount];
        for (int i = 0; i < itemCount; i++) seq[i] = pool[rng.Next(pool.Length)];

        double fillA = Measure(() =>
        {
            var inv = new GridArrayInventory(width, height);
            for (int i = 0; i < itemCount; i++) inv.TryPlace(seq[i], allowRotation, allowFlip);
        }, warmup, rounds);

        double fillB = Measure(() =>
        {
            var inv = new ShapeInventory(width, height);
            for (int i = 0; i < itemCount; i++) inv.TryPlace(seq[i], allowRotation, allowFlip);
        }, warmup, rounds);

        var invA = new GridArrayInventory(width, height);
        var invB = new ShapeInventory(width, height);
        for (int i = 0; i < itemCount; i++)
        {
            invA.TryPlace(seq[i], allowRotation, allowFlip);
            invB.TryPlace(seq[i], allowRotation, allowFlip);
        }

        double probeA = Measure(() =>
        {
            for (int i = 0; i < probeCount; i++)
                invA.TryFindSlot(seq[i % itemCount], allowRotation, allowFlip, out _, out _, out _, out _);
        }, warmup, rounds);

        double probeB = Measure(() =>
        {
            for (int i = 0; i < probeCount; i++)
                invB.TryFindSlot(seq[i % itemCount], allowRotation, allowFlip, out _, out _, out _, out _);
        }, warmup, rounds);

        double freeA = Measure(() =>
        {
            for (int i = 0; i < probeCount; i++) invA.HasFreeCell();
        }, warmup, rounds);

        double freeB = Measure(() =>
        {
            for (int i = 0; i < probeCount; i++) invB.HasFreeCell();
        }, warmup, rounds);

        int exportN = Math.Max(10, probeCount / 10);
        double exportA = Measure(() =>
        {
            for (int i = 0; i < exportN; i++) invA.Export();
        }, warmup, rounds);

        double exportB = Measure(() =>
        {
            for (int i = 0; i < exportN; i++) invB.Export();
        }, warmup, rounds);

        var sb = new StringBuilder();
        sb.AppendLine($"背包 A/B 实验　{width}x{height} / {itemCount}件 / {shapeMode} / 旋转{(allowRotation ? "开" : "关")} / 翻转{(allowFlip ? "开" : "关")} / 种子{seed}");
        sb.AppendLine($"预热 {warmup} 轮，测量 {rounds} 轮取平均。单位：毫秒。");
        sb.AppendLine();
        sb.AppendLine("场景".PadRight(22) + "二维数组".PadLeft(12) + "形状方案".PadLeft(12) + "B/A".PadLeft(10));
        sb.AppendLine(new string('-', 56));
        AppendRow(sb, $"批量填充 {itemCount} 件", fillA, fillB);
        AppendRow(sb, $"放置探测 {probeCount} 次", probeA, probeB);
        AppendRow(sb, $"空位扫描 {probeCount} 次", freeA, freeB);
        AppendRow(sb, $"状态导出 {exportN} 次", exportA, exportB);
        sb.AppendLine();
        sb.AppendLine($"填充格数：二维数组 {invA.Filled} / 形状方案 {invB.Filled}（{width * height} 格）—— 两侧应一致，否则算法不等价。");
        sb.AppendLine("A = 全局 int[,] 格子表；B = List<物品> + 每物品 byte[] 形状。同一形状序列、同一查找顺序。");

        report = sb.ToString();
        UnityEngine.Debug.Log(report);
        Repaint();
    }

    static void AppendRow(StringBuilder sb, string label, double a, double b)
    {
        sb.AppendLine(label.PadRight(20) + a.ToString("F3").PadLeft(12) + b.ToString("F3").PadLeft(12) + (b / a).ToString("F2").PadLeft(10) + "x");
    }
}
#endif
