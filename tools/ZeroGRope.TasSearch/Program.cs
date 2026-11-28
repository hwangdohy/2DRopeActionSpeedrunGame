using System.Diagnostics;
using ZeroGRope.Core;

// =====================================================================
// TAS 자동 탐색: 레벨을 깨는 빠른 입력을 컴퓨터가 찾아서 .tas 파일로 저장한다.
//
//   dotnet run --project tools/ZeroGRope.TasSearch -c Release -- levels/level1.json --seconds 60 --out tas/level1.tas
//
// 입력을 "구간" 목록으로 표현한다. 구간마다: 몇 틱 동안 / 시작할 때 부스트 방향 / 로프(유지·놓기·앵커 i에 걸기·각도 k로 쏘기) / 감기·풀기.
// 여러 스레드가 각자 무작위로 시작해서 조금씩 바꿔 보며(언덕 오르기 + 가끔 나쁜 쪽도 허용) 더 빠른 것을 남긴다.
// 아직 못 깬 입력은 "벽을 돌아가는 거리"로 골에 얼마나 가까이 갔는지로 비교한다.
// =====================================================================

string? levelPath = null, outPath = null, seedPath = null, reportPath = null;
double seconds = 60;
int maxTicks = 2400;
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--seconds": seconds = double.Parse(args[++i]); break;
        case "--out": outPath = args[++i]; break;
        case "--max-ticks": maxTicks = int.Parse(args[++i]); break;
        case "--seed-tas": seedPath = args[++i]; break;
        case "--report": reportPath = args[++i]; break;
        default: levelPath = args[i]; break;
    }
}

// --report tas/level1.tas : TAS를 재생해서 기록과 속도(최고/평균)만 출력
if (reportPath != null)
{
    var script = TasScript.Parse(File.ReadAllText(reportPath));
    string lp = levelPath ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(reportPath))!, "..", "levels", script.LevelId + ".json");
    var rl = LevelLoader.Load(lp);
    var st = new GameState(new Config(), rl);
    double peak = 0, sum = 0; int n = 0;
    foreach (var f in script.BuildFrames())
    {
        st.Step(f);
        double sp = st.Player.Vel.Length;
        peak = Math.Max(peak, sp);
        if (st.TimerStartTick >= 0) { sum += sp; n++; }
        if (st.Finished || st.DeathCount > 0) break;
    }
    Console.WriteLine($"{Path.GetFileName(reportPath)}: {(st.Finished ? $"finish {st.FinishTicks} ticks ({st.FinishTicks / 120.0:0.000}s)" : st.DeathCount > 0 ? "DIED" : "did not finish")}, peak speed {peak:0}, avg speed {(n > 0 ? sum / n : 0):0}");
    return st.Finished ? 0 : 4;
}
if (levelPath == null) { Console.WriteLine("usage: TasSearch <level.json> [--seconds 60] [--out file.tas] [--max-ticks 2400]"); return 1; }

var level = LevelLoader.Load(levelPath);
var cfg = new Config();
var field = new DistanceField(level, cfg);
Console.WriteLine($"level {level.Id}: start {level.Start}, goal ({level.Goal.X},{level.Goal.Y}), path distance {field.At(level.Start):0}");

var sw = Stopwatch.StartNew();
var deadline = TimeSpan.FromSeconds(seconds);
object gate = new();
Result? best = null;
long evals = 0;

int threads = Math.Max(1, Environment.ProcessorCount - 1);
var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
{
    var rng = new Random(1000 + t * 7919);
    var sim = new Simulator(level, cfg, field, maxTicks);
    while (sw.Elapsed < deadline)
    {
        // 새 출발점: 가끔은 지금까지 최고 기록에서 출발 (다듬기)
        Genome g;
        lock (gate) g = best != null && rng.NextDouble() < 0.5 ? best.Genome.Clone() : Genome.Random(rng, level);
        var cur = sim.Run(g);
        Interlocked.Increment(ref evals);
        double temp = 1.0;
        for (int it = 0; it < 4000 && sw.Elapsed < deadline; it++)
        {
            var cand = cur.Genome.Clone();
            cand.Mutate(rng, level);
            var r = sim.Run(cand);
            Interlocked.Increment(ref evals);
            if (r.Score <= cur.Score || rng.NextDouble() < Math.Exp((cur.Score - r.Score) / (temp * 400)))
                cur = r;
            temp *= 0.999;
            lock (gate)
            {
                if (best == null || cur.Score < best.Score)
                {
                    best = cur;
                    Console.WriteLine($"[{sw.Elapsed.TotalSeconds,6:0.0}s] {(cur.Finished ? $"FINISH {cur.FinishTicks} ticks ({cur.FinishTicks / 120.0:0.000}s)" : $"best dist {cur.BestDist:0}")}  segs {cur.Genome.Segs.Count}");
                }
            }
        }
    }
})).ToArray();
Task.WaitAll(tasks);

Console.WriteLine($"{evals:N0} runs in {sw.Elapsed.TotalSeconds:0}s");
if (best == null || !best.Finished) { Console.WriteLine("no finishing input found"); return 2; }

// 최고 기록을 다시 돌려서 실제 프레임을 TAS 텍스트로
var final = new Simulator(level, cfg, field, maxTicks).Run(best.Genome, keepFrames: true);
string text = TasScript.FromFrames(final.Frames!, level.Id,
    $"found by tools/ZeroGRope.TasSearch: {final.FinishTicks} ticks ({final.FinishTicks / 120.0:0.000}s)");

// 확인: TAS 파일을 다시 읽어서 재생하면 같은 기록이어야 한다
var check = new GameState(cfg, level);
foreach (var f in TasScript.Parse(text).BuildFrames()) { check.Step(f); if (check.Finished) break; }
if (!check.Finished || check.FinishTicks != final.FinishTicks)
{
    Console.WriteLine($"replay mismatch: {check.Finished} {check.FinishTicks}");
    return 3;
}
Console.WriteLine($"verified replay: {check.FinishTicks} ticks");
if (outPath != null)
{
    // 이미 있는 TAS가 지금 규칙에서도 깨고 더 빠르면(또는 같으면) 그대로 둔다
    if (File.Exists(outPath))
    {
        try
        {
            var old = new GameState(cfg, level);
            foreach (var f in TasScript.Parse(File.ReadAllText(outPath)).BuildFrames()) { old.Step(f); if (old.Finished || old.DeathCount > 0) break; }
            if (old.Finished && old.DeathCount == 0 && old.FinishTicks <= check.FinishTicks)
            {
                Console.WriteLine($"kept existing {outPath}: {old.FinishTicks} ticks (new search: {check.FinishTicks})");
                return 0;
            }
            Console.WriteLine(old.Finished ? $"existing {outPath}: {old.FinishTicks} ticks → replacing" : $"existing {outPath} no longer finishes → replacing");
        }
        catch (Exception e) { Console.WriteLine($"existing {outPath} unreadable ({e.Message}) → replacing"); }
    }
    File.WriteAllText(outPath, text);
    Console.WriteLine("saved " + outPath);
}
else Console.WriteLine(text);
return 0;

// =====================================================================
sealed record Result(Genome Genome, double Score, bool Finished, long FinishTicks, double BestDist, List<InputFrame>? Frames);

/// <summary>한 구간의 입력.</summary>
struct Seg
{
    public int Ticks;
    public int Boost;     // 0 = 없음, 1..8 = 방향
    public int Rope;      // -1 유지, -2 놓기, 0..A-1 앵커, 100+k = 각도 k (16방향)
    public int Reel;      // 0 없음, 1 감기, 2 풀기
}

sealed class Genome
{
    public List<Seg> Segs = new();
    public Genome Clone() => new() { Segs = new List<Seg>(Segs) };

    static Seg RandomSeg(Random r, Level level)
    {
        var s = new Seg { Ticks = 1 + r.Next(80), Boost = r.NextDouble() < 0.15 ? 1 + r.Next(8) : 0, Reel = r.Next(3) };
        double p = r.NextDouble();
        s.Rope = p < 0.35 ? -1 : p < 0.55 ? -2 : p < 0.85 && level.Anchors.Count > 0 ? r.Next(level.Anchors.Count) : 100 + r.Next(16);
        return s;
    }

    public static Genome Random(Random r, Level level)
    {
        var g = new Genome();
        int n = 2 + r.Next(8);
        for (int i = 0; i < n; i++) g.Segs.Add(RandomSeg(r, level));
        return g;
    }

    public void Mutate(Random r, Level level)
    {
        int kinds = 1 + (r.NextDouble() < 0.3 ? 1 : 0);
        for (int k = 0; k < kinds; k++)
        {
            int i = r.Next(Segs.Count);
            var s = Segs[i];
            switch (r.Next(9))
            {
                case 0: case 1: case 2: s.Ticks = Math.Clamp(s.Ticks + (r.NextDouble() < 0.6 ? r.Next(-3, 4) : r.Next(-25, 26)), 1, 200); break;
                case 3: s.Boost = r.NextDouble() < 0.5 ? 0 : 1 + r.Next(8); break;
                case 4: { double p = r.NextDouble(); s.Rope = p < 0.3 ? -1 : p < 0.5 ? -2 : p < 0.8 && level.Anchors.Count > 0 ? r.Next(level.Anchors.Count) : 100 + r.Next(16); break; }
                case 5: s.Reel = r.Next(3); break;
                case 6: if (Segs.Count < 16) { Segs.Insert(i, RandomSeg(r, level)); continue; } break;
                case 7: if (Segs.Count > 1) { Segs.RemoveAt(i); continue; } break;
                case 8:
                    if (s.Ticks > 2 && Segs.Count < 16)
                    {
                        int cut = 1 + r.Next(s.Ticks - 1);
                        var b = s; b.Ticks = s.Ticks - cut; b.Boost = 0; b.Rope = -1; s.Ticks = cut;
                        Segs[i] = s; Segs.Insert(i + 1, b); continue;
                    }
                    break;
            }
            Segs[i] = s;
        }
    }
}

/// <summary>입력 구간 목록을 실제 게임 물리로 돌려 점수를 매긴다.</summary>
sealed class Simulator
{
    static readonly (bool w, bool a, bool s, bool d)[] Dirs =
    {
        default, (true, false, false, false), (true, false, false, true), (false, false, false, true), (false, false, true, true),
        (false, false, true, false), (false, true, true, false), (false, true, false, false), (true, true, false, false),
    };
    readonly Level _level; readonly Config _cfg; readonly DistanceField _field; readonly int _maxTicks;
    public Simulator(Level level, Config cfg, DistanceField field, int maxTicks) { _level = level; _cfg = cfg; _field = field; _maxTicks = maxTicks; }

    public Result Run(Genome g, bool keepFrames = false)
    {
        var s = new GameState(_cfg, _level);
        var frames = keepFrames ? new List<InputFrame>() : null;
        bool ropeHeld = false;
        double bestDist = _field.At(s.Player.Pos);
        int tick = 0;
        foreach (var seg in g.Segs)
        {
            for (int k = 0; k < seg.Ticks && tick < _maxTicks; k++, tick++)
            {
                var ev = new List<InputEvent>(3);
                if (k == 0)
                {
                    if (seg.Rope == -2 && ropeHeld) { ev.Add(InputEvent.ReleaseRope()); ropeHeld = false; }
                    else if (seg.Rope >= 0)
                    {
                        var p = s.Player.Pos;
                        Vec2d aim = seg.Rope >= 100
                            ? p + new Vec2d(Math.Cos(Math.PI * 2 * (seg.Rope - 100) / 16), Math.Sin(Math.PI * 2 * (seg.Rope - 100) / 16)) * 500
                            : _level.Anchors[seg.Rope];
                        if (ropeHeld) ev.Add(InputEvent.ReleaseRope());
                        ev.Add(InputEvent.FireRope(aim.X, aim.Y));
                        ropeHeld = true;
                    }
                    if (seg.Boost > 0) { var d = Dirs[seg.Boost]; ev.Add(InputEvent.Boost(d.w, d.a, d.s, d.d)); }
                }
                var f = new InputFrame { ReelIn = seg.Reel == 1 && ropeHeld, ReelOut = seg.Reel == 2 && ropeHeld, Events = ev.ToArray() };
                frames?.Add(f);
                s.Step(f);
                if (s.DeathCount > 0) return new Result(g, 2e6 + bestDist * 10, false, 0, bestDist, frames);
                if (s.Finished) return new Result(g, s.FinishTicks, true, s.FinishTicks, 0, frames);
                double dist = _field.At(s.Player.Pos);
                if (dist < bestDist) bestDist = dist;
            }
        }
        // 구간이 끝나도 관성으로 계속 날아가게 둔다 (입력 없이)
        if (ropeHeld) { var rel = new InputFrame { Events = new[] { InputEvent.ReleaseRope() } }; frames?.Add(rel); s.Step(rel); tick++; }
        for (; tick < _maxTicks; tick++)
        {
            frames?.Add(InputFrame.Empty);
            s.Step(InputFrame.Empty);
            if (s.DeathCount > 0) return new Result(g, 2e6 + bestDist * 10, false, 0, bestDist, frames);
            if (s.Finished) return new Result(g, s.FinishTicks, true, s.FinishTicks, 0, frames);
            double dist = _field.At(s.Player.Pos);
            if (dist < bestDist) bestDist = dist;
        }
        return new Result(g, 1e6 + bestDist * 10, false, 0, bestDist, frames);
    }
}

/// <summary>골까지 "벽을 돌아가는" 거리 (격자 다익스트라). 못 깬 입력끼리 비교하는 기준.</summary>
sealed class DistanceField
{
    const double Cell = 20;
    readonly double _x0, _y0; readonly int _w, _h; readonly float[] _d;

    public DistanceField(Level level, Config cfg)
    {
        var b = level.Bounds;
        _x0 = b.X; _y0 = b.Y;
        _w = (int)Math.Ceiling(b.W / Cell); _h = (int)Math.Ceiling(b.H / Cell);
        _d = Enumerable.Repeat(float.MaxValue, _w * _h).ToArray();
        double hw = cfg.PlayerWidth / 2, hh = cfg.PlayerHeight / 2;
        var blocked = new bool[_w * _h];
        for (int y = 0; y < _h; y++)
            for (int x = 0; x < _w; x++)
            {
                double cx = _x0 + (x + 0.5) * Cell, cy = _y0 + (y + 0.5) * Cell;
                blocked[y * _w + x] = level.Walls.Any(w => cx > w.X - hw && cx < w.X + w.W + hw && cy > w.Y - hh && cy < w.Y + w.H + hh);
            }
        var pq = new PriorityQueue<int, float>();
        int gi = Index(level.Goal.X, level.Goal.Y);
        _d[gi] = 0; pq.Enqueue(gi, 0);
        while (pq.TryDequeue(out int i, out float di))
        {
            if (di > _d[i]) continue;
            int x = i % _w, y = i / _w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if (nx < 0 || ny < 0 || nx >= _w || ny >= _h) continue;
                    int ni = ny * _w + nx;
                    if (blocked[ni]) continue;
                    float nd = di + (float)(Cell * (dx != 0 && dy != 0 ? 1.41421356 : 1));
                    if (nd < _d[ni]) { _d[ni] = nd; pq.Enqueue(ni, nd); }
                }
        }
    }

    int Index(double x, double y)
    {
        int cx = Math.Clamp((int)((x - _x0) / Cell), 0, _w - 1), cy = Math.Clamp((int)((y - _y0) / Cell), 0, _h - 1);
        return cy * _w + cx;
    }

    public double At(Vec2d p)
    {
        double v = _d[Index(p.X, p.Y)];
        return v == float.MaxValue ? 1e5 : v;
    }
}
