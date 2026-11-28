using System.Globalization;
using System.Text;

namespace ZeroGRope.Core;

/// <summary>TAS 파일 문법 오류 (몇 번째 줄인지 포함).</summary>
public sealed class TasParseException : Exception
{
    public int LineNo { get; }
    public TasParseException(int lineNo, string message) : base($"line {lineNo}: {message}") { LineNo = lineNo; }
}

/// <summary>TAS 한 줄: 몇 틱 동안 어떤 입력을 누르고 있는지.</summary>
public sealed record TasLine(
    int LineNo, int StartTick, int Ticks,
    bool Rope, double? AimX, double? AimY,
    bool ReelIn, bool ReelOut,
    bool Boost, bool Up, bool Down, bool Left, bool Right,
    string Text);

/// <summary>
/// TAS(Tool-Assisted Speedrun) 입력 파일. 셀레스테 TAS처럼 "틱 수, 누르고 있는 입력" 줄을 쌓는다.
/// 1틱 = 1/120초. 물리가 결정론적이라 같은 파일은 항상 같은 결과를 낸다.
///
/// <code>
/// level level1          # 어느 레벨인지 (파일 이름)
///   20                  # 20틱 동안 아무것도 안 누름
///    1,B,R              # 부스트: B가 있는 줄의 첫 틱에 한 번 발동. 방향 U D L R (UR처럼 붙여도 됨)
///   40,G,500,350        # 로프: G가 새로 눌린 틱에 (500,350) 쪽으로 발사, 40틱 동안 유지
///   30,G,I              # 로프 유지 + 감기(I). 풀기는 O
///   10                  # G가 빠지면 그 틱에 로프 해제
/// ***                   # 중단점: 재생하다가 여기서 멈춤
/// </code>
///
/// 규칙
/// - 로프는 "눌린 순간"에 발동한다 (앞 줄에 G가 없다가 이번 줄에 생긴 첫 틱). G가 빠진 줄의 첫 틱에 해제.
/// - 이미 G를 누르고 있는데 좌표를 다시 적으면 그 틱에 놓았다가 바로 다시 쏜다.
/// - 부스트는 B가 있는 줄마다 그 줄의 첫 틱에 한 번 (줄 길이와 상관없이).
/// - G를 새로 누를 때는 조준 좌표(월드 좌표)가 꼭 필요하다.
/// </summary>
public sealed class TasScript
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string? LevelId { get; private set; }
    public List<TasLine> Lines { get; } = new();
    public int TotalTicks { get; private set; }
    /// <summary>*** 줄이 있으면 그 위치(틱). 없으면 null.</summary>
    public int? BreakpointTick { get; private set; }

    public static TasScript Parse(string text)
    {
        var s = new TasScript();
        int tick = 0, lineNo = 0;
        foreach (var rawLine in text.Replace("\r\n", "\n").Split('\n'))
        {
            lineNo++;
            string line = rawLine;
            int hash = line.IndexOf('#');
            if (hash >= 0) line = line[..hash];
            line = line.Trim();
            if (line.Length == 0) continue;
            if (line == "***") { s.BreakpointTick ??= tick; continue; }
            if (line.StartsWith("level ", StringComparison.OrdinalIgnoreCase)) { s.LevelId = line[6..].Trim(); continue; }

            var tok = line.Split(',').Select(t => t.Trim()).ToArray();
            if (!int.TryParse(tok[0], NumberStyles.Integer, Inv, out int ticks) || ticks < 1)
                throw new TasParseException(lineNo, $"맨 앞은 1 이상의 틱 수여야 합니다: '{tok[0]}'");

            bool rope = false, reelIn = false, reelOut = false, boost = false, u = false, d = false, l = false, r = false;
            double? ax = null, ay = null;
            for (int i = 1; i < tok.Length; i++)
            {
                string t = tok[i].ToUpperInvariant();
                switch (t)
                {
                    case "": break;
                    case "G":
                        rope = true;
                        if (i + 2 < tok.Length &&
                            double.TryParse(tok[i + 1], NumberStyles.Float, Inv, out var x) &&
                            double.TryParse(tok[i + 2], NumberStyles.Float, Inv, out var y))
                        { ax = x; ay = y; i += 2; }
                        break;
                    case "I": reelIn = true; break;
                    case "O": reelOut = true; break;
                    case "B": boost = true; break;
                    default:
                        if (t.All(c => c is 'U' or 'D' or 'L' or 'R'))
                        {
                            foreach (char c in t) { if (c == 'U') u = true; if (c == 'D') d = true; if (c == 'L') l = true; if (c == 'R') r = true; }
                            break;
                        }
                        throw new TasParseException(lineNo, $"모르는 입력 '{tok[i]}' (G x y / I / O / B / U D L R)");
                }
            }
            if ((u || d || l || r) && !boost) throw new TasParseException(lineNo, "방향(U D L R)은 B(부스트)와 같이 써야 합니다");
            s.Lines.Add(new TasLine(lineNo, tick, ticks, rope, ax, ay, reelIn, reelOut, boost, u, d, l, r, rawLine.Trim()));
            tick += ticks;
        }
        s.TotalTicks = tick;
        s.Validate();
        return s;
    }

    void Validate()
    {
        bool prevRope = false;
        foreach (var ln in Lines)
        {
            if (ln.Rope && !prevRope && ln.AimX == null)
                throw new TasParseException(ln.LineNo, "로프(G)를 새로 누를 때는 조준 좌표가 필요합니다. 예: G,500,350");
            prevRope = ln.Rope;
        }
    }

    /// <summary>틱별 InputFrame 목록으로 펼친다. lineOfTick[i] = i번째 틱이 속한 줄 번호.</summary>
    public List<InputFrame> BuildFrames(out int[] lineOfTick)
    {
        var frames = new List<InputFrame>(TotalTicks);
        lineOfTick = new int[TotalTicks];
        bool prevRope = false;
        foreach (var ln in Lines)
        {
            for (int k = 0; k < ln.Ticks; k++)
            {
                var ev = new List<InputEvent>(2);
                if (k == 0)
                {
                    if (ln.Rope && (!prevRope || ln.AimX != null))
                    {
                        if (prevRope) ev.Add(InputEvent.ReleaseRope());           // 다시 쏘기
                        ev.Add(InputEvent.FireRope(ln.AimX!.Value, ln.AimY!.Value));
                    }
                    if (!ln.Rope && prevRope) ev.Add(InputEvent.ReleaseRope());
                    if (ln.Boost) ev.Add(InputEvent.Boost(ln.Up, ln.Left, ln.Down, ln.Right));
                }
                lineOfTick[frames.Count] = ln.LineNo;
                frames.Add(new InputFrame { ReelIn = ln.ReelIn, ReelOut = ln.ReelOut, Events = ev.Count == 0 ? Array.Empty<InputEvent>() : ev.ToArray() });
            }
            prevRope = ln.Rope;
        }
        return frames;
    }

    public List<InputFrame> BuildFrames() => BuildFrames(out _);

    // =================================================================
    // 녹화 → TAS 텍스트
    // =================================================================

    /// <summary>
    /// 레벨 시작부터 기록한 틱별 입력을 TAS 텍스트로 바꾼다 (같은 입력이 이어지면 한 줄로 합침).
    /// 다시 읽어서 재생하면 원래 입력과 같은 결과가 나온다.
    /// </summary>
    public static string FromFrames(IReadOnlyList<InputFrame> frames, string? levelId, string? comment = null)
    {
        var sb = new StringBuilder();
        sb.AppendLine("# Zero-G Rope TAS  (1 tick = 1/120 s)");
        if (comment != null) sb.AppendLine("# " + comment);
        if (levelId != null) sb.AppendLine("level " + levelId);
        sb.AppendLine("# ticks, inputs:  G x y = rope (aim), I = reel in, O = reel out, B + U/D/L/R = boost");

        bool rope = false;
        // 현재 쌓는 줄
        int count = 0;
        string? key = null;      // 합칠 수 있는지 비교용 (조준/부스트 없는 상태)
        string? head = null;     // 줄의 입력 부분
        bool canMerge = false;

        void Flush()
        {
            if (count > 0) sb.AppendLine($"{count,5}{(head!.Length > 0 ? "," + head : "")}");
            count = 0; key = null; head = null; canMerge = false;
        }

        foreach (var f in frames)
        {
            double? ax = null, ay = null;
            string? boost = null;
            foreach (var e in f.Events)
            {
                switch (e.Type)
                {
                    case InputEventType.Rope: rope = true; ax = e.X; ay = e.Y; break;
                    case InputEventType.RopeRelease: rope = false; break;
                    case InputEventType.Boost:
                        boost = (e.W ? "U" : "") + (e.S ? "D" : "") + (e.A ? "L" : "") + (e.D ? "R" : "");
                        break;
                }
            }
            // 로프를 놓았다가 같은 틱에 다시 쏜 경우도 rope=true + 좌표로 남는다 (재생 시 다시 쏘기)
            var parts = new List<string>();
            if (rope) parts.Add(ax != null ? $"G,{ax.Value.ToString("R", Inv)},{ay!.Value.ToString("R", Inv)}" : "G");
            if (f.ReelIn) parts.Add("I");
            if (f.ReelOut) parts.Add("O");
            string baseKey = $"{(rope ? "G" : "")}|{(f.ReelIn ? "I" : "")}|{(f.ReelOut ? "O" : "")}";
            if (boost != null)
            {
                parts.Add("B");
                if (boost.Length > 0) parts.Add(boost);
            }
            bool special = ax != null || boost != null;

            if (!special && canMerge && key == baseKey) { count++; continue; }
            Flush();
            head = string.Join(",", parts);
            key = baseKey;
            count = 1;
            // 부스트 줄은 1틱으로 끊는다 (뒤 틱들이 합쳐져도 부스트는 한 번뿐이지만, 읽기 쉽게)
            canMerge = boost == null;
        }
        Flush();
        return sb.ToString();
    }
}
