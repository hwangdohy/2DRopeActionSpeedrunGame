using ZeroGRope.Core;

namespace ZeroGRope.Tests;

public class TasTests
{
    static Level Level1() => LevelLoader.Load(Path.Combine(AppContext.BaseDirectory, "levels", "level1.json"));

    static (long, long, long, long, long, int) Run(Level level, IEnumerable<InputFrame> frames)
    {
        var s = new GameState(new Config(), level);
        foreach (var f in frames) s.Step(f);
        var p = s.Player;
        return (BitConverter.DoubleToInt64Bits(p.Pos.X), BitConverter.DoubleToInt64Bits(p.Pos.Y),
                BitConverter.DoubleToInt64Bits(p.Vel.X), BitConverter.DoubleToInt64Bits(p.Vel.Y), s.Tick, s.Player.Boosts);
    }

    [Fact]
    public void Parse_BuildsEventsOnPressTicks()
    {
        var tas = TasScript.Parse("""
            level level1
            # comment
              3
              1,B,UR
              4,G,500,350   # fire
              2,G,I
              2
            ***
              5,O
            """);
        Assert.Equal("level1", tas.LevelId);
        Assert.Equal(17, tas.TotalTicks);
        Assert.Equal(12, tas.BreakpointTick);
        var f = tas.BuildFrames();
        Assert.Equal(17, f.Count);
        Assert.Empty(f[0].Events);
        Assert.Equal(InputEventType.Boost, Assert.Single(f[3].Events).Type);
        Assert.True(f[3].Events[0].W && f[3].Events[0].D && !f[3].Events[0].A && !f[3].Events[0].S);
        var fire = Assert.Single(f[4].Events);
        Assert.Equal((InputEventType.Rope, 500.0, 350.0), (fire.Type, fire.X, fire.Y));
        Assert.Empty(f[5].Events);
        Assert.True(f[8].ReelIn && f[9].ReelIn);
        Assert.Equal(InputEventType.RopeRelease, Assert.Single(f[10].Events).Type);
        Assert.True(f[12].ReelOut);
    }

    [Fact]
    public void Parse_RefireWhileHolding_ReleasesThenFires()
    {
        var f = TasScript.Parse("2,G,500,350\n2,G,1300,250").BuildFrames();
        Assert.Equal(new[] { InputEventType.RopeRelease, InputEventType.Rope }, f[2].Events.Select(e => e.Type));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("abc")]
    [InlineData("5,G")]          // 새로 누르는데 조준 없음
    [InlineData("5,Q")]          // 모르는 입력
    [InlineData("5,R")]          // 방향만 있고 B 없음
    public void Parse_RejectsBadLines(string text)
    {
        var ex = Assert.Throws<TasParseException>(() => TasScript.Parse(text));
        Assert.Equal(1, ex.LineNo);
    }

    [Fact]
    public void Recording_RoundTrips_BitIdentical()
    {
        // 사람이 친 것 같은 입력: 로프, 감기, 놓기, 부스트, 같은 틱에 놓고 다시 쏘기, 빗나간 로프
        var frames = new List<InputFrame>();
        void Add(int n, bool rin = false, bool rout = false, params InputEvent[] first)
        {
            for (int i = 0; i < n; i++)
                frames.Add(new InputFrame { ReelIn = rin, ReelOut = rout, Events = i == 0 ? first : Array.Empty<InputEvent>() });
        }
        Add(7);
        Add(1, first: InputEvent.Boost(false, false, true, true));
        Add(1, first: InputEvent.Boost(true, false, false, false));   // 바로 다음 틱에 또 부스트 (2개 다 씀)
        Add(12, first: InputEvent.FireRope(500.123456789, 350.987654321));
        Add(40, rin: true);
        Add(9, rout: true);
        Add(1, first: new[] { InputEvent.ReleaseRope(), InputEvent.FireRope(1300.5, 250.25) });
        Add(30, rin: true);
        Add(3, first: InputEvent.ReleaseRope());
        Add(1, first: InputEvent.Boost(true, false, false, true));
        Add(2, first: InputEvent.Boost(false, false, false, true));  // 바로 이어서 또 부스트
        Add(5, first: InputEvent.FireRope(-9999, -9999));            // 빗나감
        Add(60, first: InputEvent.ReleaseRope());

        string text = TasScript.FromFrames(frames, "level1");
        var replay = TasScript.Parse(text).BuildFrames();
        Assert.Equal(frames.Count, replay.Count);
        Assert.Equal(Run(Level1(), frames), Run(Level1(), replay));
    }

    [Fact]
    public void ShippedTasFiles_ParseAndFinishTheirLevel()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "tas");
        if (!Directory.Exists(dir)) return;
        foreach (var file in Directory.GetFiles(dir, "*.tas"))
        {
            var tas = TasScript.Parse(File.ReadAllText(file));
            Assert.NotNull(tas.LevelId);
            var level = LevelLoader.Load(Path.Combine(AppContext.BaseDirectory, "levels", tas.LevelId + ".json"));
            var s = new GameState(new Config(), level);
            foreach (var f in tas.BuildFrames()) { s.Step(f); if (s.Finished) break; }
            Assert.True(s.Finished, $"{Path.GetFileName(file)} did not finish {tas.LevelId}");
            Assert.Equal(0, s.DeathCount);
        }
    }
}
