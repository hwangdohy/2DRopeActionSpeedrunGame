using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>F2 게임 내 텍스트 튜닝 메뉴. 화살표 키만 사용 (게임 입력과 겹치지 않게).</summary>
public sealed class TuningMenu
{
    sealed class Item
    {
        public required string Label;
        public required Func<Config, string> Show;
        /// <summary>(config, 방향 ±1, 10배 여부)</summary>
        public required Action<Config, int, bool> Adjust;
    }

    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const double StiffMin = 0.01, StiffMax = 1.0;

    readonly List<Item> _items;
    int _sel;
    Keys _repeatKey = Keys.None;
    double _repeatTimer;

    public bool Open { get; set; }

    // ASSUMPTION: 각 항목의 범위·한 칸 크기는 index.html 슬라이더(min/max/step)와 같다.
    // ropeStiffness는 로그 슬라이더 0..1000에서 한 칸 = 10 (Shift = 100).
    public TuningMenu()
    {
        _items = new()
        {
            new Item
            {
                // 로그 스케일 슬라이더 0..1000 (index.html과 동일한 매핑)
                Label = "ropeStiffness",
                Show = c => c.RopeStiffness >= 1 ? "1.00 RIGID" : c.RopeStiffness.ToString("0.000", Inv),
                Adjust = (c, dir, big) =>
                {
                    double lmin = Math.Log(StiffMin), lmax = Math.Log(StiffMax);
                    double pos = Math.Round((Math.Log(Math.Clamp(c.RopeStiffness, StiffMin, StiffMax)) - lmin) / (lmax - lmin) * 1000);
                    pos = Math.Clamp(pos + dir * (big ? 100 : 10), 0, 1000);
                    c.RopeStiffness = pos >= 1000 ? 1.0 : Math.Exp(lmin + (lmax - lmin) * pos / 1000);
                },
            },
            Num("boostPower", c => c.BoostPower, (c, v) => c.BoostPower = v, 10, 50, 1500),
            Num("reelInSpeed", c => c.ReelSpeed, (c, v) => c.ReelSpeed = v, 5, 20, 1000),
            Num("reelOutSpeed", c => c.ReelOutSpeed, (c, v) => c.ReelOutSpeed = v, 5, 20, 1000),
            new Item
            {
                Label = "reelPower",
                Show = c => c.ReelPower <= 0 ? "0 (UNLIMITED)" : (c.ReelPower / 1000).ToString("0", Inv) + "K",
                Adjust = (c, dir, big) => c.ReelPower = Math.Clamp(Math.Round((c.ReelPower + dir * 20_000 * (big ? 10 : 1)) / 20_000) * 20_000, 0, 4_000_000),
            },
            Num("ropeMaxLength", c => c.RopeMaxLength, (c, v) => c.RopeMaxLength = v, 10, 100, 1200),
            Num("restitution", c => c.Restitution, (c, v) => c.Restitution = v, 0.01, 0, 1, "0.00"),
            new Item
            {
                Label = "maxSpeed",
                Show = c => c.MaxSpeed <= 0 ? "0 (UNLIMITED)" : c.MaxSpeed.ToString("0", Inv),
                Adjust = (c, dir, big) => c.MaxSpeed = Math.Clamp(Math.Round(c.MaxSpeed + dir * 50 * (big ? 10 : 1)), 0, 4000),
            },
            Choice("boostMode", c => c.BoostMode, (c, v) => c.BoostMode = v, "set", "add"),
            Num("sameDirBoostMult", c => c.BoostSameDirMultiplier, (c, v) => c.BoostSameDirMultiplier = v, 0.1, 1, 5, "0.0"),
            Choice("wallMode", c => c.WallMode, (c, v) => c.WallMode = v, "bounce", "death", "stick"),
        };
    }

    static Item Num(string label, Func<Config, double> get, Action<Config, double> set,
                    double step, double min, double max, string fmt = "0") => new()
    {
        Label = label,
        Show = c => get(c).ToString(fmt, Inv),
        Adjust = (c, dir, big) =>
        {
            double v = get(c) + dir * step * (big ? 10 : 1);
            v = Math.Round(v / step) * step; // 부동소수 누적 오차 제거
            set(c, Math.Clamp(v, min, max));
        },
    };

    static Item Choice(string label, Func<Config, string> get, Action<Config, string> set, params string[] opts) => new()
    {
        Label = label,
        Show = get,
        Adjust = (c, dir, _) =>
        {
            int i = Array.IndexOf(opts, get(c));
            if (i < 0) i = 0;
            set(c, opts[((i + dir) % opts.Length + opts.Length) % opts.Length]);
        },
    };

    /// <summary>키 입력 처리 (첫 누름 + 길게 누르면 반복).</summary>
    public void Update(KeyboardState kb, KeyboardState prev, double dt, Config cfg)
    {
        if (!Open) { _repeatKey = Keys.None; return; }
        bool big = kb.IsKeyDown(Keys.LeftShift) || kb.IsKeyDown(Keys.RightShift);
        foreach (var k in new[] { Keys.Up, Keys.Down, Keys.Left, Keys.Right })
        {
            if (kb.IsKeyDown(k) && prev.IsKeyUp(k)) { _repeatKey = k; _repeatTimer = 0.35; Apply(k, cfg, big); }
        }
        if (_repeatKey != Keys.None)
        {
            if (kb.IsKeyUp(_repeatKey)) _repeatKey = Keys.None;
            else
            {
                _repeatTimer -= dt;
                while (_repeatTimer <= 0) { Apply(_repeatKey, cfg, big); _repeatTimer += 0.05; }
            }
        }
    }

    void Apply(Keys k, Config cfg, bool big)
    {
        switch (k)
        {
            case Keys.Up: _sel = (_sel - 1 + _items.Count) % _items.Count; break;
            case Keys.Down: _sel = (_sel + 1) % _items.Count; break;
            case Keys.Left: _items[_sel].Adjust(cfg, -1, big); break;
            case Keys.Right: _items[_sel].Adjust(cfg, +1, big); break;
        }
    }

    public void Draw(Draw2D d, Config cfg, int screenW)
    {
        if (!Open) return;
        const float sc = 2f;
        float lh = BitmapFont.LineHeight * sc + 6;
        float w = 420, h = 24 + lh * (_items.Count + 2) + 10;
        float x = screenW - w - 12, y = 12;
        d.Rect(x, y, w, h, Draw2D.Rgba(14, 17, 25, 0.94f));
        d.RectOutline(x, y, w, h, 1, Draw2D.Hex("#283044"));
        d.Text("TUNING (F2)", x + 14, y + 12, sc, Draw2D.Hex("#8FA3C4"));
        float ry = y + 12 + lh * 1.3f;
        for (int i = 0; i < _items.Count; i++)
        {
            bool sel = i == _sel;
            if (sel) d.Rect(x + 6, ry - 4, w - 12, lh, Draw2D.Rgba(255, 209, 102, 0.12f));
            d.Text((sel ? "> " : "  ") + _items[i].Label, x + 10, ry, sc, sel ? Color.White : Draw2D.Hex("#DFE6F0"));
            string v = _items[i].Show(cfg);
            d.Text(v, x + w - 14 - BitmapFont.Measure(v, sc), ry, sc, Draw2D.Hex("#FFD166"));
            ry += lh;
        }
        d.Text("UP/DOWN SELECT  LEFT/RIGHT ADJUST", x + 14, ry + 4, 1.5f, Draw2D.Hex("#5D6B85"));
        d.Text("SHIFT = x10   F3 = SAVE CONFIG", x + 14, ry + 4 + 14, 1.5f, Draw2D.Hex("#5D6B85"));
    }
}
