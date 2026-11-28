using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>
/// 연출 (juice). 물리 틱 전후의 상태를 비교해서 사건(부스트, 로프, 튕김, 사망, 픽업, 골)을 알아내고
/// 파티클·링·잔상·화면 흔들림을 만든다. GameState를 읽기만 하므로 물리와 결정론에는 영향이 없다.
/// 연출용 난수는 물리와 따로 쓴다.
/// </summary>
public sealed class Effects
{
    // ---------------------------------------------------------------- 데이터
    struct Particle
    {
        public Vector2 Pos, Vel;
        public float Life, MaxLife, Size, Drag;
        public Color Color;
    }

    struct Ring
    {
        public Vector2 Pos;
        public float R0, R1, Life, MaxLife;
        public Color Color;
    }

    struct Ghost
    {
        public Vector2 Pos;
        public float Life;
        public Color Color;
    }

    /// <summary>틱 직전 상태 (사건 감지용).</summary>
    public struct Snapshot
    {
        public Vec2d Pos, Vel;
        public int Boosts, Deaths, Gen;
        public bool HasRope, Finished;
        public Vec2d RopeAnchor;
        public ulong PickupMask;
    }

    readonly List<Particle> _particles = new();
    readonly List<Ring> _rings = new();
    readonly List<Ghost> _ghosts = new();
    readonly Random _rng = new(12345);

    double _shake;          // 흔들림 세기 (아트 픽셀)
    double _ghostTimer;     // 잔상을 찍는 간격
    double _boostTrail;     // 부스트 직후 잔상을 강제로 남기는 시간
    double _goalPulse;
    public double Time { get; private set; }
    /// <summary>최근 픽업/부스트 후 플레이어가 잠깐 하얗게 빛나는 시간.</summary>
    public double PlayerFlash { get; private set; }

    /// <summary>플레이어 색: 부스트 0개(더 못 씀) / 1개 / 2개 이상.</summary>
    public static Color PlayerColor(int boosts) => Palette.Player[Math.Clamp(boosts, 0, Palette.Player.Length - 1)];

    static readonly Color Cyan = Palette.Boost;
    static readonly Color Gold = Palette.AnchorCore;
    static readonly Color Green = Palette.Goal;
    static readonly Color Spark = Palette.Rope;
    static readonly Color Red = Palette.DeathSpike;

    float R(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

    public void Clear()
    {
        _particles.Clear(); _rings.Clear(); _ghosts.Clear();
        _shake = 0; _boostTrail = 0; PlayerFlash = 0;
    }

    // ---------------------------------------------------------------- 사건 감지
    public static Snapshot Take(GameState s)
    {
        ulong mask = 0;
        for (int i = 0; i < s.Pickups.Count && i < 64; i++) if (s.Pickups[i].Active) mask |= 1UL << i;
        return new Snapshot
        {
            Pos = s.Player.Pos, Vel = s.Player.Vel, Boosts = s.Player.Boosts,
            Deaths = s.DeathCount, Gen = s.Gen, HasRope = s.Rope != null, Finished = s.Finished,
            RopeAnchor = s.Rope?.Anchor ?? default, PickupMask = mask,
        };
    }

    public void AfterTick(GameState s, in Snapshot b)
    {
        var p = s.Player;
        if (s.Gen != b.Gen)
        {
            // 레벨이 다시 로드됨: 사망이면 터지는 연출, 아니면(R, 레벨 변경) 조용히 정리
            _ghosts.Clear();
            if (s.DeathCount > b.Deaths) DeathBurst(V(b.Pos), PlayerColor(b.Boosts));
            return;
        }
        if (p.Boosts < b.Boosts && s.BoostEffects.Count > 0) BoostBurst(V(p.Pos), V(s.BoostEffects[^1].Dir));
        if (!b.HasRope && s.Rope != null) RopeAttach(V(s.Rope.Anchor));
        if (b.HasRope && s.Rope == null) RopeRelease(V(b.RopeAnchor));
        for (int i = 0; i < s.Pickups.Count && i < 64; i++)
            if ((b.PickupMask & (1UL << i)) != 0 && !s.Pickups[i].Active) PickupBurst(V(s.Pickups[i].Pos));
        if (!b.Finished && s.Finished) GoalBurst(new Vector2((float)s.Level.Goal.X, (float)s.Level.Goal.Y), (float)s.Level.Goal.R);
        DetectImpact(s, b);
    }

    /// <summary>벽 충돌: 한 틱 사이에 속도의 한 축이 뒤집히거나(튕김) 0이 되고(달라붙음), 실제로 그쪽에 벽이 있을 때.</summary>
    void DetectImpact(GameState s, in Snapshot b)
    {
        var p = s.Player;
        double hw = s.Config.PlayerWidth / 2, hh = s.Config.PlayerHeight / 2;
        bool stuck = p.Vel.X == 0 && p.Vel.Y == 0 && b.Vel.Length > 80;
        for (int axis = 0; axis < 2; axis++)
        {
            double v0 = axis == 0 ? b.Vel.X : b.Vel.Y, v1 = axis == 0 ? p.Vel.X : p.Vel.Y;
            bool flipped = Math.Abs(v0) > 80 && v0 * v1 < 0 && Math.Abs(v1) > Math.Abs(v0) * 0.3;
            if (!flipped && !(stuck && Math.Abs(v0) > 80)) continue;
            double side = Math.Sign(v0);
            if (!WallTouching(s, axis, side)) continue;
            var contact = axis == 0
                ? new Vector2((float)(p.Pos.X + side * hw), (float)p.Pos.Y)
                : new Vector2((float)p.Pos.X, (float)(p.Pos.Y + side * hh));
            var normal = axis == 0 ? new Vector2((float)-side, 0) : new Vector2(0, (float)-side);
            ImpactBurst(contact, normal, (float)Math.Abs(v0));
        }
    }

    static bool WallTouching(GameState s, int axis, double side)
    {
        var p = s.Player.Pos;
        double hw = s.Config.PlayerWidth / 2 + (axis == 0 ? 1.0 : -0.5);
        double hh = s.Config.PlayerHeight / 2 + (axis == 1 ? 1.0 : -0.5);
        double cx = p.X + (axis == 0 ? side * 1.0 : 0), cy = p.Y + (axis == 1 ? side * 1.0 : 0);
        foreach (var w in s.Level.Walls)
            if (cx + hw > w.X && cx - hw < w.X + w.W && cy + hh > w.Y && cy - hh < w.Y + w.H) return true;
        return false;
    }

    // ---------------------------------------------------------------- 연출 종류
    void Emit(Vector2 pos, Vector2 vel, float life, float size, Color color, float drag = 3f) =>
        _particles.Add(new Particle { Pos = pos, Vel = vel, Life = life, MaxLife = life, Size = size, Color = color, Drag = drag });

    void AddRing(Vector2 pos, float r0, float r1, float life, Color color) =>
        _rings.Add(new Ring { Pos = pos, R0 = r0, R1 = r1, Life = life, MaxLife = life, Color = color });

    public void AddShake(double artPixels) => _shake = Math.Max(_shake, artPixels);

    void BoostBurst(Vector2 pos, Vector2 dir)
    {
        // 진행 반대 방향으로 분사 + 옆으로 퍼지는 고리
        var n = new Vector2(-dir.Y, dir.X);
        for (int i = 0; i < 18; i++)
        {
            var v = -dir * R(150, 520) + n * R(-160, 160);
            Emit(pos - dir * 6, v, R(0.2f, 0.45f), R(1, 2), i % 3 == 0 ? Color.White : Cyan, 4f);
        }
        AddRing(pos, 6, 34, 0.25f, Cyan);
        _boostTrail = 0.35;
        PlayerFlash = 0.12;
        AddShake(1);
    }

    void RopeAttach(Vector2 anchor)
    {
        AddRing(anchor, 6, 28, 0.25f, Gold);
        for (int i = 0; i < 8; i++)
        {
            float a = R(0, MathF.Tau);
            Emit(anchor, new Vector2(MathF.Cos(a), MathF.Sin(a)) * R(60, 180), R(0.15f, 0.3f), 1, Gold, 6f);
        }
    }

    void RopeRelease(Vector2 anchor)
    {
        for (int i = 0; i < 4; i++)
        {
            float a = R(0, MathF.Tau);
            Emit(anchor, new Vector2(MathF.Cos(a), MathF.Sin(a)) * R(30, 90), R(0.12f, 0.22f), 1, Gold * 0.7f, 6f);
        }
    }

    void ImpactBurst(Vector2 contact, Vector2 normal, float speed)
    {
        int count = (int)Math.Clamp(speed / 90, 4, 16);
        var tangent = new Vector2(-normal.Y, normal.X);
        for (int i = 0; i < count; i++)
        {
            var v = normal * R(60, 220) * Math.Min(2f, speed / 500) + tangent * R(-260, 260);
            Emit(contact, v, R(0.18f, 0.4f), R(1, 2), i % 2 == 0 ? Spark : Palette.WallLight, 5f);
        }
        AddShake(Math.Clamp(speed / 450, 0.5, 3));
    }

    void DeathBurst(Vector2 pos, Color body)
    {
        for (int i = 0; i < 26; i++)
        {
            float a = R(0, MathF.Tau);
            var v = new Vector2(MathF.Cos(a), MathF.Sin(a)) * R(80, 420);
            Emit(pos, v, R(0.35f, 0.7f), R(1, 3), i % 3 == 0 ? Red : body, 2.5f);
        }
        AddRing(pos, 8, 60, 0.3f, Red);
        AddShake(4);
    }

    void PickupBurst(Vector2 pos)
    {
        for (int i = 0; i < 14; i++)
        {
            float a = MathF.Tau * i / 14;
            Emit(pos, new Vector2(MathF.Cos(a), MathF.Sin(a)) * R(120, 220), R(0.25f, 0.45f), 1, i % 2 == 0 ? Cyan : Color.White, 4f);
        }
        AddRing(pos, 4, 40, 0.3f, Cyan);
        PlayerFlash = 0.2;
    }

    void GoalBurst(Vector2 pos, float r)
    {
        for (int i = 0; i < 40; i++)
        {
            float a = R(0, MathF.Tau);
            Emit(pos + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r * 0.5f,
                 new Vector2(MathF.Cos(a), MathF.Sin(a)) * R(120, 480), R(0.5f, 1.1f), R(1, 3),
                 i % 3 == 0 ? Color.White : i % 3 == 1 ? Green : Gold, 1.8f);
        }
        AddRing(pos, r, r * 3, 0.5f, Green);
        AddRing(pos, r * 0.5f, r * 2, 0.35f, Color.White);
        AddShake(2);
    }

    // ---------------------------------------------------------------- 매 프레임
    public void Update(double dt, GameState s, bool pixelMode, Camera cam)
    {
        Time += dt;
        float fdt = (float)dt;
        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var q = _particles[i];
            q.Life -= fdt;
            if (q.Life <= 0) { _particles.RemoveAt(i); continue; }
            q.Pos += q.Vel * fdt;
            q.Vel *= MathF.Max(0, 1 - q.Drag * fdt);
            _particles[i] = q;
        }
        for (int i = _rings.Count - 1; i >= 0; i--)
        {
            var r = _rings[i]; r.Life -= fdt;
            if (r.Life <= 0) _rings.RemoveAt(i); else _rings[i] = r;
        }
        for (int i = _ghosts.Count - 1; i >= 0; i--)
        {
            var g = _ghosts[i]; g.Life -= fdt;
            if (g.Life <= 0) _ghosts.RemoveAt(i); else _ghosts[i] = g;
        }

        // 잔상: 빠르거나 방금 부스트했을 때 (셀레스테 대시 잔상처럼)
        _boostTrail -= dt;
        PlayerFlash -= dt;
        _ghostTimer -= dt;
        double speed = s.Player.Vel.Length;
        if (!s.Finished && (speed > 560 || _boostTrail > 0) && _ghostTimer <= 0)
        {
            _ghostTimer = 1.0 / 30;
            _ghosts.Add(new Ghost { Pos = V(s.Player.Pos), Life = 0.22f, Color = PlayerColor(s.Player.Boosts) });
        }

        // 골은 천천히 맥박
        _goalPulse -= dt;
        if (_goalPulse <= 0 && !s.Finished)
        {
            _goalPulse = 1.1;
            var g = s.Level.Goal;
            AddRing(new Vector2((float)g.X, (float)g.Y), (float)g.R, (float)g.R * 1.6f, 0.9f, Green * 0.6f);
        }

        // 화면 흔들림 (픽셀 모드는 아트 픽셀 단위로 딱딱 끊어서)
        _shake *= Math.Exp(-dt * 10);
        if (_shake < 0.25) { _shake = 0; cam.ShakeX = cam.ShakeY = 0; }
        else
        {
            double ax = (_rng.NextDouble() * 2 - 1) * _shake, ay = (_rng.NextDouble() * 2 - 1) * _shake;
            if (pixelMode) { ax = Math.Round(ax); ay = Math.Round(ay); }
            cam.ShakeX = ax * Camera.PixelWorld;
            cam.ShakeY = ay * Camera.PixelWorld;
        }
    }

    // ---------------------------------------------------------------- 그리기 (월드 좌표계)
    /// <summary>플레이어 뒤에 깔리는 것: 잔상.</summary>
    public void DrawBehindPlayer(Draw2D d, GameState s)
    {
        float hw = (float)s.Config.PlayerWidth / 2, hh = (float)s.Config.PlayerHeight / 2;
        foreach (var g in _ghosts)
        {
            float a = g.Life / 0.22f;
            d.Rect(g.Pos.X - hw, g.Pos.Y - hh, hw * 2, hh * 2, g.Color * (0.45f * a));
        }
    }

    /// <summary>위에 그리는 것: 파티클, 링. px = 1픽셀(아트 또는 화면)의 월드 크기.</summary>
    public void DrawOver(Draw2D d, float px, bool pixelMode)
    {
        foreach (var r in _rings)
        {
            float t = 1 - r.Life / r.MaxLife;
            float rad = r.R0 + (r.R1 - r.R0) * (1 - (1 - t) * (1 - t));
            d.Circle(r.Pos, rad, px * (pixelMode ? 1 : 2), r.Color * (1 - t));
        }
        foreach (var q in _particles)
        {
            float t = q.Life / q.MaxLife;
            float size = MathF.Max(1, MathF.Round(q.Size * (0.4f + 0.6f * t))) * px;
            float x = q.Pos.X, y = q.Pos.Y;
            if (pixelMode) { x = MathF.Floor(x / px) * px; y = MathF.Floor(y / px) * px; }
            d.Rect(x - size / 2, y - size / 2, size, size, q.Color * MathF.Min(1, t * 1.6f));
        }
    }

    static Vector2 V(Vec2d v) => new((float)v.X, (float)v.Y);
}
