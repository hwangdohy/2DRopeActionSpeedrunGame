using ZeroGRope.Core;

namespace ZeroGRope.Tests;

/// <summary>명세 14장의 테스트 18개. 각 테스트는 기본 Config에서 시작한다.</summary>
public class PhysicsTests
{
    const int Hz = 120;

    // ---------------------------------------------------------------- 헬퍼

    /// <summary>벽 없는 넓은 레벨 (경계 밖 사망/골이 끼어들지 않게 아주 크게).</summary>
    static Level OpenLevel(params Wall[] walls) => new()
    {
        Name = "test-open",
        Bounds = new Rect(-1e6, -1e6, 2e6, 2e6),
        Start = Vec2d.Zero,
        Goal = new Goal(9e5, 9e5, 1),
        Walls = walls.ToList(),
    };

    static GameState NewState(Level level, Action<Config>? tweak = null)
    {
        var cfg = new Config();
        tweak?.Invoke(cfg);
        return new GameState(cfg, level);
    }

    static int Ticks(double seconds) => (int)Math.Round(seconds * Hz);

    static void Run(GameState s, int ticks, InputFrame? frame = null)
    {
        frame ??= InputFrame.Empty;
        for (int i = 0; i < ticks; i++) s.Step(frame);
    }

    static InputFrame Events(params InputEvent[] ev) => new() { Events = ev };

    static double Speed(GameState s) => s.Player.Vel.Length;

    /// <summary>앵커 기준 접선 속도 크기 = |각운동량| / 거리.</summary>
    static double TangentialSpeed(GameState s, Vec2d anchor)
    {
        var d = s.Player.Pos - anchor;
        return Math.Abs(Vec2d.Cross(d, s.Player.Vel)) / d.Length;
    }

    static GameState Swinging(double radius, double speed, Action<Config>? tweak = null)
    {
        var s = NewState(OpenLevel(), tweak);
        s.Player.Pos = new Vec2d(radius, 0);
        s.Player.Vel = new Vec2d(0, speed);
        s.AttachRope(Vec2d.Zero);
        return s;
    }

    // ---------------------------------------------------------------- 1
    [Fact]
    public void T01_NoInput_VelocityConservedFor10s()
    {
        var s = NewState(OpenLevel());
        s.Player.Vel = new Vec2d(321.5, -173.25);
        double v0 = Speed(s);
        Run(s, Ticks(10));
        Assert.True(Math.Abs(Speed(s) - v0) < 0.005, $"speed {v0} -> {Speed(s)}");
    }

    // ---------------------------------------------------------------- 2
    [Fact]
    public void T02_RigidRope_FiveLaps_SpeedDriftUnder1Percent()
    {
        var s = Swinging(200, 400);
        double period = 2 * Math.PI * 200 / 400;
        double angle = 0, prevAng = 0;
        int ticks = 0;
        while (angle < 5 * 2 * Math.PI && ticks < Ticks(period * 6))
        {
            s.Step(InputFrame.Empty);
            ticks++;
            double a = Math.Atan2(s.Player.Pos.Y, s.Player.Pos.X);
            double da = a - prevAng;
            if (da < -Math.PI) da += 2 * Math.PI;
            if (da > Math.PI) da -= 2 * Math.PI;
            angle += da; prevAng = a;
        }
        Assert.True(angle >= 5 * 2 * Math.PI, $"only {angle / (2 * Math.PI):0.00} laps");
        double rel = Math.Abs(Speed(s) - 400) / 400;
        Assert.True(rel < 0.01, $"speed drift {rel:P3}");
        Assert.Equal(200, s.GetRopeInfo()!.Value.Dist, 3);
    }

    // ---------------------------------------------------------------- 3
    [Fact]
    public void T03_RigidRope_Reel200To100_TangentialSpeedDoubles()
    {
        var s = Swinging(200, 400);
        double vt0 = TangentialSpeed(s, Vec2d.Zero);
        var reel = new InputFrame { ReelIn = true };
        int guard = 0;
        while (s.Rope!.L > 100 + 1e-9 && guard++ < 1000) s.Step(reel);
        // 감기 속도가 틱 단위로 딱 떨어지지 않으면(285px/s → 틱당 2.375) 100 바로 아래에서 멈춘다.
        double perTick = s.Config.ReelSpeed / s.Config.PhysicsHz;
        Assert.InRange(s.Rope.L, 100 - perTick - 1e-9, 100 + 1e-9);
        // 감기가 끝난 순간에 측정한다. 윈치 출력 제한(ReelPower) 때문에 빨라질수록 감기가 느려져서,
        // 직전에 안쪽으로 끌려가던 속도가 남아 줄이 살짝 느슨할 수 있다(r ≤ L). 각운동량은 팽팽하든 느슨하든
        // 보존되므로 실제 거리 r 기준으로 확인한다.
        double r = s.GetRopeInfo()!.Value.Dist;
        // (느슨 판정은 직선으로 예측하므로 느슨한 서브스텝에서 L을 아주 조금 넘을 수 있다: +0.1 허용)
        Assert.InRange(r, s.Rope.L - 2, s.Rope.L + 0.1);
        // 각운동량 보존: 접선 속도 비 = 200 / r (r = 100이면 2.00). 명세의 ±0.03(±1.5%)과 같은 허용치.
        double ratio = TangentialSpeed(s, Vec2d.Zero) / vt0;
        double expected = 200 / r;
        Assert.InRange(ratio, expected * 0.985, expected * 1.015);
    }

    // ---------------------------------------------------------------- 4
    [Fact]
    public void T04_RigidRope_Unreel150To300_TangentialSpeedHalves()
    {
        var s = Swinging(150, 400);
        double vt0 = TangentialSpeed(s, Vec2d.Zero);
        var unreel = new InputFrame { ReelOut = true };
        int guard = 0;
        while (s.Rope!.L < 300 - 1e-9 && guard++ < 1000) s.Step(unreel);
        Assert.Equal(300, s.Rope.L, 6);
        // 다시 팽팽해질 때까지 진행
        guard = 0;
        while (s.GetRopeInfo()!.Value.Dist < s.Rope.L - 1e-6 && guard++ < 10000) s.Step(InputFrame.Empty);
        Assert.True(guard < 10000, "rope never became taut again");
        Run(s, 2);
        double ratio = TangentialSpeed(s, Vec2d.Zero) / vt0;
        Assert.InRange(ratio, 0.49, 0.51);
    }

    // ---------------------------------------------------------------- 5
    [Theory]
    [InlineData(0.5)]
    [InlineData(0.95)]
    [InlineData(0.01)]
    public void T05_ElasticRope_10s_NoNaN_EnergyConserved(double stiffness)
    {
        var s = NewState(OpenLevel(), c => c.RopeStiffness = stiffness);
        s.Player.Pos = new Vec2d(200, 0);
        s.Player.Vel = new Vec2d(300, 400); // 바깥쪽 300 + 접선 400
        s.AttachRope(Vec2d.Zero);
        double e0 = s.TotalEnergy();
        double maxStretch = 0;
        for (int i = 0; i < Ticks(10); i++)
        {
            s.Step(InputFrame.Empty);
            var ri = s.GetRopeInfo()!.Value;
            maxStretch = Math.Max(maxStretch, ri.Dist - ri.L);
            Assert.False(double.IsNaN(s.Player.Pos.X) || double.IsNaN(s.Player.Pos.Y) ||
                         double.IsNaN(s.Player.Vel.X) || double.IsNaN(s.Player.Vel.Y), $"NaN at tick {i}");
        }
        double rel = Math.Abs(s.TotalEnergy() - e0) / e0;
        Assert.True(rel < 0.01, $"energy drift {rel:P3}");
        if (stiffness == 0.01) Assert.True(maxStretch >= 100, $"max stretch {maxStretch:0.0}");
    }

    // ---------------------------------------------------------------- 6
    [Fact]
    public void T06_AddMode_LeftBoostCancelsRightwardVelocity()
    {
        var s = NewState(OpenLevel(), c => c.BoostMode = "add");
        s.Player.Vel = new Vec2d(450, 0);
        s.Step(Events(InputEvent.Boost(false, true, false, false)));
        Assert.Equal(0, Speed(s));
    }

    // ---------------------------------------------------------------- 7
    [Fact]
    public void T07_SetMode_UpBoostOverwritesVelocity()
    {
        var s = NewState(OpenLevel());
        Assert.Equal("set", s.Config.BoostMode);
        s.Player.Vel = new Vec2d(900, 300);
        s.Step(Events(InputEvent.Boost(true, false, false, false)));
        Assert.Equal(0.0, s.Player.Vel.X);
        Assert.Equal(-450.0, s.Player.Vel.Y);
    }

    // ---------------------------------------------------------------- 7b (추가 규칙)
    [Fact]
    public void T07b_SetMode_SameDirectionBoost_MultipliesCurrentSpeed()
    {
        var s = NewState(OpenLevel());
        double m = s.Config.BoostSameDirMultiplier; // 기본 1.5
        s.Player.Vel = new Vec2d(600, 0);
        s.Step(Events(InputEvent.Boost(false, false, false, true))); // 오른쪽 = 진행 방향
        Assert.Equal(new Vec2d(600 * m, 0), s.Player.Vel);

        // 20° 어긋난 진행 방향도 "같은 방향" (22.5° 이내) → 부스트 방향으로 배율만큼
        s.Player.Vel = new Vec2d(Math.Cos(20 * Math.PI / 180) * 500, Math.Sin(20 * Math.PI / 180) * 500);
        s.Step(Events(InputEvent.Boost(false, false, false, true)));
        Assert.Equal(500 * m, s.Player.Vel.X, 9);
        Assert.Equal(0, s.Player.Vel.Y, 9);
    }

    [Fact]
    public void T07c_SetMode_SameDirectionBoost_Edges()
    {
        var s = NewState(OpenLevel(), c => c.StartBoosts = c.MaxBoosts = 5);
        // 느릴 때: 배율을 곱해도(150) boostPower보다 작으면 boostPower
        s.Player.Vel = new Vec2d(100, 0);
        s.Step(Events(InputEvent.Boost(false, false, false, true)));
        Assert.Equal(new Vec2d(450, 0), s.Player.Vel);

        // 45° 다른 방향(대각선)은 같은 방향 아님 → 일반 set 부스트
        s.Player.Vel = new Vec2d(800, 0);
        s.Step(Events(InputEvent.Boost(false, false, true, true)));
        Assert.Equal(450, s.Player.Vel.Length, 9);

        // 반대 방향 → 일반 set 부스트
        s.Player.Vel = new Vec2d(800, 0);
        s.Step(Events(InputEvent.Boost(false, true, false, false)));
        Assert.Equal(new Vec2d(-450, 0), s.Player.Vel);

        // 정지 상태 → 일반 부스트
        s.Player.Vel = Vec2d.Zero;
        s.Step(Events(InputEvent.Boost(true, false, false, false)));
        Assert.Equal(new Vec2d(0, -450), s.Player.Vel);
    }

    // ---------------------------------------------------------------- 8
    [Fact]
    public void T08_BoostWithoutDirection_DoesNotConsume()
    {
        var s = NewState(OpenLevel());
        int b0 = s.Player.Boosts;
        s.Step(Events(InputEvent.Boost(false, false, false, false)));
        Assert.Equal(b0, s.Player.Boosts);
        s.Step(Events(InputEvent.Boost(true, false, true, false))); // W+S
        Assert.Equal(b0, s.Player.Boosts);
        s.Step(Events(InputEvent.Boost(false, true, false, true))); // A+D
        Assert.Equal(b0, s.Player.Boosts);
        Assert.Equal(-1, s.TimerStartTick);
    }

    // ---------------------------------------------------------------- 9
    [Fact]
    public void T09_VeryFast_DoesNotTunnelThroughThinWall()
    {
        var s = NewState(OpenLevel(new Wall(100, -500, 4, 1000)));
        s.Player.Vel = new Vec2d(200000, 0);
        for (int i = 0; i < Ticks(0.5); i++)
        {
            s.Step(InputFrame.Empty);
            Assert.True(s.Player.Pos.X + s.Config.PlayerWidth / 2 <= 100, $"tunneled: x={s.Player.Pos.X} at tick {i}");
        }
        Assert.True(s.Player.Vel.X < 0);
    }

    // ---------------------------------------------------------------- 10
    [Fact]
    public void T10_PerfectBounceBox_20s_SpeedExact_StaysInside()
    {
        var bounds = new Rect(0, 0, 400, 300);
        var level = new Level
        {
            Name = "box", Bounds = bounds, Start = new Vec2d(200, 150), Goal = new Goal(-5000, -5000, 1),
            Walls = Level.CreateBorder(bounds, false),
        };
        var s = NewState(level, c => c.Restitution = 1.0);
        s.Player.Vel = new Vec2d(523.7, 317.3);
        double v0 = Speed(s);
        double hw = s.Config.PlayerWidth / 2, hh = s.Config.PlayerHeight / 2;
        for (int i = 0; i < Ticks(20); i++)
        {
            s.Step(InputFrame.Empty);
            var p = s.Player.Pos;
            Assert.True(p.X - hw >= 0 && p.X + hw <= 400 && p.Y - hh >= 0 && p.Y + hh <= 300, $"escaped at tick {i}: {p}");
        }
        Assert.Equal(0, s.DeathCount);
        Assert.True(Math.Abs(Speed(s) - v0) < 1e-6, $"speed {v0} -> {Speed(s)}");
    }

    // ---------------------------------------------------------------- 11
    [Fact]
    public void T11_DiagonalCornerHit_KeepsSpeed_DoesNotStick()
    {
        // 확장 박스 모서리 = (100 - 10, 100 - 14) = (90, 86). 그 점을 정확히 지나는 대각선.
        var s = NewState(OpenLevel(new Wall(100, 100, 100, 100)), c => c.Restitution = 1.0);
        s.Player.Pos = new Vec2d(40, 36);
        s.Player.Vel = new Vec2d(300, 300);
        double v0 = Speed(s);
        Run(s, Ticks(0.5));
        Assert.True(Math.Abs(Speed(s) - v0) < 1e-9, $"speed {v0} -> {Speed(s)}");
        var before = s.Player.Pos;
        Run(s, Ticks(0.5));
        Assert.True((s.Player.Pos - before).Length > 100, "player got stuck at the corner");
        Assert.Equal(-300, s.Player.Vel.X, 9);
        Assert.Equal(-300, s.Player.Vel.Y, 9);
        // 벽과 겹치지 않음
        var p = s.Player.Pos;
        Assert.False(p.X + 10 > 100 && p.X - 10 < 200 && p.Y + 14 > 100 && p.Y - 14 < 200);
    }

    // ---------------------------------------------------------------- 12
    [Fact]
    public void T12_FloorBounce_KeepsTangential_FlipsNormal()
    {
        var s = NewState(OpenLevel(new Wall(-1000, 500, 2000, 40)));
        s.Player.Pos = new Vec2d(0, 400);
        s.Player.Vel = new Vec2d(200, 300);
        int guard = 0;
        while (s.Player.Vel.Y > 0 && guard++ < 1000) s.Step(InputFrame.Empty);
        Assert.Equal(200.0, s.Player.Vel.X);
        Assert.True(s.Player.Vel.Y < 0);
        Assert.Equal(-300 * s.Config.Restitution, s.Player.Vel.Y, 9);
    }

    // ---------------------------------------------------------------- 13
    [Fact]
    public void T13_DeathWall_ResetsToStart()
    {
        var level = OpenLevel(new Wall(100, -500, 40, 1000, mode: "death"));
        level.Start = new Vec2d(-50, 20);
        var s = NewState(level);
        s.Player.Vel = new Vec2d(500, 0);
        s.StartTimer();
        Run(s, Ticks(1));
        Assert.Equal(1, s.DeathCount);
        Assert.Equal(level.Start, s.Player.Pos);
        Assert.Equal(Vec2d.Zero, s.Player.Vel);
        Assert.Equal(-1, s.TimerStartTick);
    }

    // ---------------------------------------------------------------- 14
    [Fact]
    public void T14_StickWall_StopsAtSurface_BoostEscapes()
    {
        var s = NewState(OpenLevel(new Wall(100, -500, 40, 1000, mode: "stick")));
        s.Player.Vel = new Vec2d(400, 120);
        Run(s, Ticks(1));
        Assert.Equal(Vec2d.Zero, s.Player.Vel);
        double hw = s.Config.PlayerWidth / 2;
        Assert.Equal(100 - hw - Config.Skin, s.Player.Pos.X, 9);
        var stuck = s.Player.Pos;
        Run(s, 10);
        Assert.Equal(stuck, s.Player.Pos);
        s.Step(Events(InputEvent.Boost(false, true, false, false))); // 왼쪽
        Run(s, Ticks(0.5));
        Assert.True(s.Player.Pos.X < stuck.X - 100, $"did not escape: {s.Player.Pos}");
        Assert.Equal(-s.Config.BoostPower, s.Player.Vel.X);
    }

    // ---------------------------------------------------------------- 15
    [Fact]
    public void T15_ReelFromRest_ThenRelease_KeepsFlying()
    {
        var level = OpenLevel();
        level.Anchors.Add(new Vec2d(300, 0));
        var s = NewState(level);
        Assert.Equal(Vec2d.Zero, s.Player.Vel);
        s.Step(Events(InputEvent.FireRope(300, 0)));
        Assert.NotNull(s.Rope);
        Run(s, Ticks(0.4), new InputFrame { ReelIn = true });
        s.Step(Events(InputEvent.ReleaseRope()));
        Assert.Null(s.Rope);
        var p0 = s.Player.Pos;
        Run(s, Ticks(1));
        double moved = (s.Player.Pos - p0).Length;
        Assert.True(moved >= 200, $"moved only {moved:0.0}px");
        Assert.Equal(2, s.Player.Boosts); // 부스트 0개 사용
    }

    // ---------------------------------------------------------------- 16
    [Fact]
    public void T16_NonGrappleWallBlocksRope_GrappleWallCatchesAtHitPoint()
    {
        var wall = new Wall(100, -50, 20, 100, grapple: false);
        var level = OpenLevel(wall);
        level.Anchors.Add(new Vec2d(200, 0));
        var s = NewState(level);
        Assert.False(s.FireRope(200, 0));
        Assert.Null(s.Rope);

        wall.Grapple = true;
        Assert.True(s.FireRope(200, 0));
        Assert.NotNull(s.Rope);
        Assert.Equal(new Vec2d(100, 0), s.Rope!.Anchor);
        Assert.Equal(100, s.Rope.L, 9);
    }

    // ---------------------------------------------------------------- 17
    [Fact]
    public void T17_Pickup_ThenGoal_BoostAdded_TimerStops()
    {
        var level = OpenLevel();
        level.Pickups.Add(new Vec2d(200, 0));
        level.Goal = new Goal(500, 0, 40);
        var s = NewState(level);
        s.Step(Events(InputEvent.Boost(false, false, false, true))); // 오른쪽, 부스트 2→1, 타이머 시작
        Assert.Equal(1, s.Player.Boosts);
        Assert.True(s.TimerRunning);
        int guard = 0;
        while (!s.Finished && guard++ < 1000) s.Step(InputFrame.Empty);
        Assert.True(s.Finished);
        Assert.Equal(2, s.Player.Boosts);
        Assert.False(s.Pickups[0].Active);
        long t = s.ElapsedTicks;
        Assert.True(t > 0);
        Assert.Equal(t, s.FinishTicks);
        var pos = s.Player.Pos;
        Run(s, 60);
        Assert.Equal(t, s.ElapsedTicks);
        Assert.Equal(pos, s.Player.Pos); // 물리 정지
        Assert.True(s.NewRecord);
    }

    // ---------------------------------------------------------------- 18
    [Fact]
    public void T18_Determinism_SameInputsGiveBitIdenticalResult()
    {
        var level = LevelLoader.Load(Path.Combine(AppContext.BaseDirectory, "levels", "level1.json"));
        var frames = BuildInputSequence();

        (long px, long py, long vx, long vy, long tick) Play()
        {
            var s = new GameState(new Config(), level);
            foreach (var f in frames) s.Step(f);
            var p = s.Player;
            return (BitConverter.DoubleToInt64Bits(p.Pos.X), BitConverter.DoubleToInt64Bits(p.Pos.Y),
                    BitConverter.DoubleToInt64Bits(p.Vel.X), BitConverter.DoubleToInt64Bits(p.Vel.Y), s.Tick);
        }

        var a = Play();
        var b = Play();
        Assert.Equal(a, b);
    }

    // ---------------------------------------------------------------- 윈치 출력 제한 / 최고 속력 (추가 규칙)
    [Fact]
    public void Winch_EnergyGainedByReeling_IsBoundedByReelPower()
    {
        var s = Swinging(300, 600);
        double e0 = s.TotalEnergy();
        double seconds = 3;
        Run(s, Ticks(seconds), new InputFrame { ReelIn = true });
        double gained = s.TotalEnergy() - e0;
        Assert.True(gained > 0, "reeling should still add speed");
        Assert.True(gained <= s.Config.ReelPower * seconds * 1.05, $"gained {gained:0} > power × time {s.Config.ReelPower * seconds:0}");
        // 제한이 없으면 훨씬 많이 얻는다 (최소 길이까지 감기면 속도 7.5배)
        var free = Swinging(300, 600, c => { c.ReelPower = 0; c.MaxSpeed = 0; });
        Run(free, Ticks(seconds), new InputFrame { ReelIn = true });
        Assert.True(free.TotalEnergy() - e0 > gained * 3);
    }

    [Fact]
    public void MaxSpeed_DefaultIsHumanReactionLimit_AndIsNeverExceeded()
    {
        var cfg = new Config();
        Assert.Equal(1350 / 0.40, cfg.MaxSpeed, 9);
        // add 모드로 같은 방향 부스트를 계속 써도, 감기를 무제한으로 해도 상한을 넘지 않는다
        var s = NewState(OpenLevel(), c => { c.BoostMode = "add"; c.StartBoosts = c.MaxBoosts = 20; c.ReelPower = 0; });
        double peak = 0;
        for (int i = 0; i < 20; i++)
        {
            s.Step(Events(InputEvent.Boost(false, false, false, true)));
            peak = Math.Max(peak, Speed(s));
        }
        var r = Swinging(400, 1000, c => c.ReelPower = 0);
        for (int i = 0; i < Ticks(3); i++) { r.Step(new InputFrame { ReelIn = true }); peak = Math.Max(peak, Speed(r)); }
        Assert.True(peak <= cfg.MaxSpeed + 1e-6, $"peak {peak}");
    }

    // ---------------------------------------------------------------- 맵 파일 / 에디터 저장 검사
    [Fact]
    public void LevelFiles_AllPassEditorValidation_AndIdIsFileName()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "levels"), "*.json");
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            LevelLoader.Validate(File.ReadAllText(f));
            Assert.Equal(Path.GetFileNameWithoutExtension(f), LevelLoader.Load(f).Id);
        }
    }

    [Theory]
    [InlineData("""{ "bounds": { "x": 0, "y": 0, "w": 0, "h": 100 } }""")]
    [InlineData("""{ "bounds": { "x": 0, "y": 0, "w": 100, "h": 100 }, "goal": { "x": 1, "y": 1, "r": 0 } }""")]
    [InlineData("""{ "bounds": { "x": 0, "y": 0, "w": 100, "h": 100 }, "walls": [ { "x": 0, "y": 0, "w": 10, "h": -1 } ] }""")]
    [InlineData("""{ "bounds": { "x": 0, "y": 0, "w": 100, "h": 100 }, "walls": [ { "x": 0, "y": 0, "w": 10, "h": 10, "mode": "lava" } ] }""")]
    [InlineData("""{ "name": "no bounds" }""")]
    public void Validate_RejectsBrokenLevels(string json)
    {
        Assert.ThrowsAny<Exception>(() => LevelLoader.Validate(json));
    }

    /// <summary>레벨 1에서 로프·감기·풀기·부스트를 섞은 틱별 입력 시퀀스.</summary>
    static List<InputFrame> BuildInputSequence()
    {
        var f = new List<InputFrame>();
        void Hold(int n, bool reelIn = false, bool reelOut = false)
        { for (int i = 0; i < n; i++) f.Add(new InputFrame { ReelIn = reelIn, ReelOut = reelOut }); }

        f.Add(Events(InputEvent.FireRope(500, 350)));                 // 앵커 (500,350)
        Hold(50, reelIn: true);
        Hold(30);
        Hold(20, reelOut: true);
        f.Add(Events(InputEvent.ReleaseRope()));
        Hold(40);
        f.Add(Events(InputEvent.Boost(false, false, true, true)));     // 오른쪽 아래
        Hold(30);
        f.Add(Events(InputEvent.FireRope(1300, 750)));
        Hold(60, reelIn: true);
        f.Add(Events(InputEvent.ReleaseRope()));
        Hold(120);
        f.Add(Events(InputEvent.Boost(true, false, false, true)));
        Hold(200);
        return f;
    }
}
