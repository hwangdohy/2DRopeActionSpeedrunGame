namespace ZeroGRope.Core;

public sealed class Player
{
    public Vec2d Pos;
    public Vec2d Vel;
    public int Boosts;
}

public sealed class Rope
{
    public Vec2d Anchor;
    /// <summary>자연 길이 (감기/풀기로 변함).</summary>
    public double L;
}

public sealed class PickupState
{
    public Vec2d Pos;
    public bool Active = true;
    public double RespawnAt;
}

/// <summary>부스트 발동 이펙트 (렌더링용, 물리에 영향 없음).</summary>
public sealed class BoostFx
{
    public const double Duration = 0.35;
    public Vec2d Pos;
    public Vec2d Dir;
    public double Life = Duration;
}

/// <summary>레벨별 최고 기록 저장소. 실패해도 예외를 밖으로 던지지 않아야 한다.</summary>
public interface IBestStore
{
    long? Get(string key);
    void Set(string key, long ticks);
}

public readonly record struct RopeInfo(double Dist, double L, bool Taut, double AngMom, double ElasticEnergy);

/// <summary>
/// 게임 전체 상태 + 고정 틱 진행. index.html의 S / physicsTick / processQueue에 대응.
/// 렌더링 쪽은 이 객체를 읽기만 한다 (UpdateEffects 제외: 순수 연출용 타이머).
/// </summary>
public sealed class GameState
{
    public Config Config { get; set; }
    public List<Level> Levels { get; }
    public IBestStore? BestStore { get; set; }

    /// <summary>-1이면 Levels 목록에 없는 직접 넣은 레벨.</summary>
    public int LevelIndex { get; private set; }
    public Level Level { get; private set; } = null!;

    public Player Player { get; private set; } = new();
    public Rope? Rope { get; internal set; }
    public List<PickupState> Pickups { get; } = new();

    public long Tick { get; internal set; }
    public long TimerStartTick { get; private set; } = -1;
    public bool TimerRunning { get; private set; }
    public bool Finished { get; private set; }
    public long FinishTicks { get; private set; }
    public long? Best { get; private set; }
    public bool NewRecord { get; private set; }

    /// <summary>외력 누적 (ApplyForce). 틱 끝에 0으로 리셋.</summary>
    public double Fx { get; internal set; }
    public double Fy { get; internal set; }

    /// <summary>레벨이 (재)로드될 때마다 증가. 서브스텝 중 사망 감지용.</summary>
    public int Gen { get; private set; }
    public int DeathCount { get; private set; }

    /// <summary>현재 틱의 홀드 입력.</summary>
    public bool ReelIn { get; internal set; }
    public bool ReelOut { get; internal set; }

    // ---- 연출 (렌더 dt로 감소)
    public double DeathFlash { get; private set; }
    public List<BoostFx> BoostEffects { get; } = new();

    public GameState(Config config, IEnumerable<Level> levels, IBestStore? bestStore = null)
    {
        Config = config;
        Levels = levels.ToList();
        BestStore = bestStore;
        if (Levels.Count > 0) LoadLevel(0);
    }

    /// <summary>목록에 없는 레벨 하나로 시작 (테스트용).</summary>
    public GameState(Config config, Level level, IBestStore? bestStore = null)
    {
        Config = config;
        Levels = new List<Level>();
        BestStore = bestStore;
        LoadLevel(level);
    }

    public void LoadLevel(int index)
    {
        LevelIndex = index;
        Reset(Levels[index]);
    }

    public void LoadLevel(Level level)
    {
        LevelIndex = -1;
        Reset(level);
    }

    /// <summary>현재 레벨 처음부터 (R).</summary>
    public void Restart()
    {
        if (LevelIndex >= 0 && LevelIndex < Levels.Count) LoadLevel(LevelIndex);
        else LoadLevel(Level);
    }

    void Reset(Level level)
    {
        Level = level;
        Player = new Player { Pos = level.Start, Vel = Vec2d.Zero, Boosts = Config.StartBoosts };
        Rope = null;
        Pickups.Clear();
        foreach (var pk in level.Pickups) Pickups.Add(new PickupState { Pos = pk });
        Tick = 0; TimerStartTick = -1; TimerRunning = false; Finished = false; FinishTicks = 0;
        NewRecord = false;
        BoostEffects.Clear();
        Gen++;
        Best = SafeGetBest();
    }

    // ASSUMPTION: best.json 키는 레벨 파일 이름(Level.Id, 예: "level1"). Id가 없으면 목록 순서/이름으로 대신한다.
    string BestKey =>
        !string.IsNullOrEmpty(Level.Id) ? Level.Id
        : LevelIndex >= 0 ? $"level{LevelIndex + 1}" : $"custom:{Level.Name}";

    /// <summary>
    /// 레벨 목록을 바꾼다 (파일 추가/삭제 반영). 지금 플레이 중인 레벨은 리셋하지 않고, 새 목록에서의 위치만 갱신.
    /// currentIndex가 -1이면 지금 레벨은 목록 밖으로 취급.
    /// </summary>
    public void ReplaceLevelList(IEnumerable<Level> levels, int currentIndex)
    {
        Levels.Clear();
        Levels.AddRange(levels);
        LevelIndex = currentIndex >= 0 && currentIndex < Levels.Count ? currentIndex : -1;
    }

    long? SafeGetBest()
    {
        try { return BestStore?.Get(BestKey); } catch { return null; }
    }

    void SafeSetBest(long ticks)
    {
        try { BestStore?.Set(BestKey, ticks); } catch { /* 저장 실패해도 게임은 계속 */ }
    }

    /// <summary>외력 훅 (다음 단계 중력 존/블랙홀용). 틱 동안 누적, 틱 끝에 0.</summary>
    public void ApplyForce(double fx, double fy) { Fx += fx; Fy += fy; }

    public void StartTimer()
    {
        if (TimerStartTick < 0 && !Finished) { TimerStartTick = Tick; TimerRunning = true; }
    }

    public long ElapsedTicks
    {
        get
        {
            if (Finished) return FinishTicks;
            if (TimerStartTick < 0) return 0;
            return Tick - TimerStartTick;
        }
    }

    internal void Kill()
    {
        // ASSUMPTION: 사망 = 레벨 처음부터 재시작 (타이머도 리셋). index.html kill()과 동일.
        DeathFlash = 0.25;
        DeathCount++;
        Restart();
    }

    // =================================================================
    // 로프 / 부스트
    // =================================================================
    public void ReleaseRope() => Rope = null;

    /// <summary>조준점 방향으로 로프 발사. 걸리면 true.</summary>
    public bool FireRope(double aimX, double aimY)
    {
        if (Rope != null) return false;
        var c = Physics.CastRope(this, aimX, aimY);
        if (c is not { Hit: { Ok: true } hit }) return false;
        AttachRope(hit.Point);
        return true;
    }

    /// <summary>지정 지점에 로프를 건다. 걸린 순간의 거리가 자연 길이 L.</summary>
    public void AttachRope(Vec2d anchor)
    {
        Rope = new Rope { Anchor = anchor, L = (Player.Pos - anchor).Length };
    }

    /// <summary>WASD 방향 부스트. 소모했으면 true.</summary>
    public bool DoBoost(bool w, bool a, bool s, bool d)
    {
        double dx = (d ? 1 : 0) - (a ? 1 : 0), dy = (s ? 1 : 0) - (w ? 1 : 0);
        if (dx == 0 && dy == 0) return false;      // 방향 없음 → 소모 안 함
        if (Player.Boosts <= 0) return false;
        double n = Vec2d.Hypot(dx, dy); dx /= n; dy /= n;
        if (Config.BoostMode == "set")
        {
            // 진행 방향과 같은 방향(±BoostSameDirAngle 이내)으로 부스트하면 현재 속력 × BoostSameDirMultiplier.
            // ASSUMPTION: 결과 속력은 최소 boostPower (느리게 날 때 같은 방향 부스트가 일반 부스트보다 약해지지 않게).
            // ASSUMPTION: 방향은 부스트 방향으로 맞춘다 (set 모드와 같은 규칙). add 모드에는 적용하지 않는다.
            double power = Config.BoostPower;
            var v = Player.Vel;
            double sp = v.Length;
            if (sp > 1e-9 && Config.BoostSameDirMultiplier > 1)
            {
                double cos = (v.X * dx + v.Y * dy) / sp;
                if (cos >= Math.Cos(Config.BoostSameDirAngle * Math.PI / 180))
                    power = Math.Max(power, sp * Config.BoostSameDirMultiplier);
            }
            Player.Vel = new Vec2d(dx * power, dy * power);
        }
        else Player.Vel = new Vec2d(Player.Vel.X + dx * Config.BoostPower, Player.Vel.Y + dy * Config.BoostPower);
        Player.Boosts--;
        BoostEffects.Add(new BoostFx { Pos = Player.Pos, Dir = new Vec2d(dx, dy) });
        return true;
    }

    // =================================================================
    // 틱
    // =================================================================
    void ProcessEvents(IReadOnlyList<InputEvent> events)
    {
        foreach (var ev in events)
        {
            if (Finished && ev.Type != InputEventType.Restart && ev.Type != InputEventType.Level) continue;
            switch (ev.Type)
            {
                case InputEventType.Rope: StartTimer(); FireRope(ev.X, ev.Y); break;
                case InputEventType.RopeRelease: ReleaseRope(); break;
                case InputEventType.Boost: if (DoBoost(ev.W, ev.A, ev.S, ev.D)) StartTimer(); break;
                case InputEventType.Restart: Restart(); return;
                case InputEventType.Level:
                    if (ev.LevelIndex >= 0 && ev.LevelIndex < Levels.Count) LoadLevel(ev.LevelIndex);
                    return;
            }
        }
    }

    /// <summary>물리 틱 1회 (1/PhysicsHz 초). 이벤트는 틱 시작에 처리.</summary>
    public void Step(InputFrame frame)
    {
        ReelIn = frame.ReelIn;
        ReelOut = frame.ReelOut;
        ProcessEvents(frame.Events);
        if (Finished) { Tick++; return; }
        if ((ReelIn || ReelOut) && Rope != null) StartTimer();
        int n = Config.Substeps;
        double h = 1.0 / Config.PhysicsHz / n;
        int gen = Gen;
        for (int i = 0; i < n; i++)
        {
            if (!Physics.Substep(this, h) || Gen != gen) break;
        }
        Fx = 0; Fy = 0;
        if (Gen != gen) return; // 사망으로 레벨이 리셋됨
        Tick++;
        var p = Player;
        // 픽업
        double now = (double)Tick / Config.PhysicsHz;
        foreach (var pk in Pickups)
        {
            if (!pk.Active)
            {
                if (Config.PickupRespawnTime > 0 && now >= pk.RespawnAt) pk.Active = true;
                continue;
            }
            // ASSUMPTION: 부스트가 꽉 차 있으면 픽업을 먹지 않고 남겨둔다.
            if (p.Boosts < Config.MaxBoosts && Physics.CircleHitsPlayer(this, pk.Pos.X, pk.Pos.Y, Config.PickupRadius))
            {
                p.Boosts++; pk.Active = false; pk.RespawnAt = now + Config.PickupRespawnTime;
            }
        }
        // 골
        var g = Level.Goal;
        if (Physics.CircleHitsPlayer(this, g.X, g.Y, g.R))
        {
            Finished = true;
            TimerRunning = false;
            FinishTicks = TimerStartTick < 0 ? 0 : Tick - TimerStartTick;
            if (Best == null || FinishTicks < Best) { Best = FinishTicks; NewRecord = true; SafeSetBest(FinishTicks); }
        }
        // 경계 밖
        double m = Config.OutOfBoundsMargin;
        var b = Level.Bounds;
        if (p.Pos.X < b.X - m || p.Pos.Y < b.Y - m || p.Pos.X > b.X + b.W + m || p.Pos.Y > b.Y + b.H + m) Kill();
    }

    /// <summary>연출 타이머 감소 (렌더 프레임 dt). 물리와 무관.</summary>
    public void UpdateEffects(double dt)
    {
        if (DeathFlash > 0) DeathFlash -= dt;
        foreach (var f in BoostEffects) f.Life -= dt;
        BoostEffects.RemoveAll(f => f.Life <= 0);
    }

    // =================================================================
    // 디버그 측정값
    // =================================================================
    public RopeInfo? GetRopeInfo()
    {
        var r = Rope;
        if (r == null) return null;
        var d = Player.Pos - r.Anchor;
        double dist = d.Length;
        bool elastic = Config.RopeStiffness < 1;
        double k = Math.Max(0.01, Config.RopeStiffness) * Config.RopeMaxSpringK;
        double ext = Math.Max(0, dist - r.L);
        return new RopeInfo(dist, r.L, dist >= r.L - 0.5,
            d.X * Player.Vel.Y - d.Y * Player.Vel.X,
            elastic ? 0.5 * k * ext * ext : 0);
    }

    public double TotalEnergy()
    {
        var ri = GetRopeInfo();
        return 0.5 * Player.Vel.LengthSquared + (ri?.ElasticEnergy ?? 0);
    }
}
