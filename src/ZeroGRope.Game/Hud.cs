using System.Globalization;
using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>화면 좌표계 HUD: 부스트, 타이머, 조작 안내, 골/사망/디버그 오버레이, 짧은 알림.</summary>
public sealed class Hud
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    static readonly string[] Controls =
    {
        "LMB HOLD: ROPE   RMB HOLD: REEL IN   CTRL HOLD: REEL OUT   WASD+SHIFT: BOOST",
        "R: RESTART   1-9 / [ ]: LEVEL   F1: DEBUG   F2: TUNING   F3: SAVE CONFIG   F5: RELOAD LEVELS   ESC: QUIT",
    };

    string _msg = "";
    double _msgTime;
    Color _msgColor = Color.White;

    public void Flash(string message, bool error = false, double seconds = 2.5)
    {
        _msg = message;
        _msgTime = seconds;
        _msgColor = error ? Draw2D.Hex("#FF8A80") : Draw2D.Hex("#7EE787");
    }

    public void Update(double dt) { if (_msgTime > 0) _msgTime -= dt; }

    public static string FormatTicks(long? ticks, int hz)
    {
        if (ticks is not { } tk) return "--:--.---";
        double t = (double)tk / hz;
        long m = (long)Math.Floor(t / 60);
        double s = t - m * 60;
        return m.ToString("00", Inv) + ":" + s.ToString("00.000", Inv);
    }

    public void Draw(Draw2D d, GameState s, int W, int H, bool showDebug, double fps, int stepsPerSec)
    {
        var cfg = s.Config;
        var p = s.Player;

        // ---- 부스트 (좌상단, 크게)
        var boostColor = p.Boosts > 0 ? Draw2D.Hex("#4DD9FF") : Draw2D.Hex("#4A5468");
        int slots = Math.Max(cfg.MaxBoosts, p.Boosts);
        for (int i = 0; i < slots; i++)
        {
            var c = new Vector2(20 + 16 + i * 40, 16 + 22);
            if (i < p.Boosts) d.FillDiamond(c, 15, 21, boostColor);
            else d.DiamondOutline(c, 13, 19, 3, boostColor);
        }
        d.Text($"BOOST {p.Boosts}/{cfg.MaxBoosts}", 22, 68, 2, Draw2D.Hex("#8FA3C4"));

        // ---- 타이머 (상단 가운데)
        d.TextCentered(FormatTicks(s.ElapsedTicks, cfg.PhysicsHz), W / 2f, 16, 4, s.Finished ? Draw2D.Hex("#7EE787") : Color.White);
        string lvlNo = s.LevelIndex >= 0 ? $"[{s.LevelIndex + 1}/{s.Levels.Count}] " : "";
        d.TextCentered($"BEST {FormatTicks(s.Best, cfg.PhysicsHz)}   ·   {lvlNo}{s.Level.Name}", W / 2f, 52, 2, Draw2D.Hex("#8FA3C4"));
        d.TextCentered(s.Level.Hint ?? "", W / 2f, 74, 1.5f, Draw2D.Hex("#5D6B85"));

        // ---- 조작 안내 (좌하단)
        for (int i = 0; i < Controls.Length; i++)
            d.Text(Controls[i], 20, H - 44 + i * 20, 1.5f, Draw2D.Hex("#5D6B85"));

        // ---- 짧은 알림
        if (_msgTime > 0)
        {
            float a = (float)Math.Min(1, _msgTime / 0.5);
            d.TextCentered(_msg, W / 2f, 100, 2, _msgColor * a);
        }

        // ---- 골 도달
        if (s.Finished)
        {
            d.Rect(W / 2f - 260, H / 2f - 60, 520, 120, Draw2D.Rgba(5, 7, 11, 0.7f));
            d.TextCentered(FormatTicks(s.FinishTicks, cfg.PhysicsHz), W / 2f, H / 2f - 40, 5, Draw2D.Hex("#7EE787"));
            d.TextCentered(s.NewRecord ? "NEW BEST!  ·  R TO RESTART" : "R TO RESTART  ·  ] NEXT LEVEL",
                W / 2f, H / 2f + 14, 2, s.NewRecord ? Draw2D.Hex("#FFD166") : Draw2D.Hex("#C7D2E6"));
        }

        // ---- 사망 플래시
        if (s.DeathFlash > 0)
            d.Rect(0, 0, W, H, Draw2D.Rgba(255, 60, 80, (float)Math.Min(1, s.DeathFlash * 1.2)));

        // ---- 디버그
        if (showDebug)
        {
            var ri = s.GetRopeInfo();
            double sp = p.Vel.Length;
            string[] dl =
            {
                "SPEED     " + sp.ToString("0.00", Inv),
                "VEL       (" + p.Vel.X.ToString("0.0", Inv) + ", " + p.Vel.Y.ToString("0.0", Inv) + ")",
                "ROPE      " + (ri is { } r
                    ? (r.Taut ? "TAUT" : "slack") + "  L=" + r.L.ToString("0.0", Inv) + "  DIST=" + r.Dist.ToString("0.0", Inv)
                    : "-"),
                "ANGMOM    " + (ri is { } r2 ? r2.AngMom.ToString("0.0", Inv) : "-"),
                "ENERGY    " + s.TotalEnergy().ToString("0.0", Inv),
                "STIFFNESS " + (cfg.RopeStiffness >= 1 ? "RIGID" : cfg.RopeStiffness.ToString("0.000", Inv)),
                "FPS " + fps.ToString("0", Inv) + "   PHYSICS TICKS/S " + stepsPerSec,
            };
            float lh = 18;
            d.Rect(14, 96, 420, dl.Length * lh + 14, Draw2D.Rgba(5, 7, 11, 0.75f));
            for (int i = 0; i < dl.Length; i++) d.Text(dl[i], 22, 104 + i * lh, 2, Draw2D.Hex("#C7D2E6"));
        }
    }
}
