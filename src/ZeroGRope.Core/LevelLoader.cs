using System.Text.Json;

namespace ZeroGRope.Core;

/// <summary>levels/*.json 런타임 로더.</summary>
public static class LevelLoader
{
    sealed class XY { public double X { get; set; } public double Y { get; set; } }
    sealed class GoalDto { public double X { get; set; } public double Y { get; set; } public double R { get; set; } = 40; }
    sealed class RectDto { public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; } }
    sealed class WallDto
    {
        public double X { get; set; } public double Y { get; set; } public double W { get; set; } public double H { get; set; }
        public bool Grapple { get; set; }
        public string? Mode { get; set; }
    }
    sealed class LevelDto
    {
        public string? Name { get; set; }
        public string? Hint { get; set; }
        public RectDto? Bounds { get; set; }
        public bool BorderGrapple { get; set; } = true;
        public XY? Start { get; set; }
        public GoalDto? Goal { get; set; }
        public List<WallDto>? Walls { get; set; }
        public List<XY>? Anchors { get; set; }
        public List<XY>? Pickups { get; set; }
    }

    static readonly JsonSerializerOptions Opts = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static Level Parse(string json)
    {
        var d = JsonSerializer.Deserialize<LevelDto>(json, Opts) ?? throw new InvalidDataException("empty level json");
        if (d.Bounds is null) throw new InvalidDataException("level json: 'bounds' is required");
        var bounds = new Rect(d.Bounds.X, d.Bounds.Y, d.Bounds.W, d.Bounds.H);
        // ASSUMPTION: start가 없으면 bounds 중앙, goal이 없으면 (0,0,r40), borderGrapple이 없으면 true.
        var level = new Level
        {
            Name = d.Name ?? "",
            Hint = d.Hint ?? "",
            Bounds = bounds,
            BorderGrapple = d.BorderGrapple,
            Start = d.Start is null ? new Vec2d(bounds.X + bounds.W / 2, bounds.Y + bounds.H / 2) : new Vec2d(d.Start.X, d.Start.Y),
            Goal = d.Goal is null ? new Goal(0, 0, 40) : new Goal(d.Goal.X, d.Goal.Y, d.Goal.R),
        };
        // 테두리 벽 먼저 (index.html과 같은 순서 → 충돌 판정 순서까지 동일)
        level.Walls.AddRange(Level.CreateBorder(bounds, d.BorderGrapple));
        foreach (var w in d.Walls ?? new())
            level.Walls.Add(new Wall(w.X, w.Y, w.W, w.H, w.Grapple, string.IsNullOrEmpty(w.Mode) ? null : w.Mode));
        foreach (var a in d.Anchors ?? new()) level.Anchors.Add(new Vec2d(a.X, a.Y));
        foreach (var p in d.Pickups ?? new()) level.Pickups.Add(new Vec2d(p.X, p.Y));
        return level;
    }

    public static Level Load(string path)
    {
        var level = Parse(File.ReadAllText(path));
        level.Id = Path.GetFileNameWithoutExtension(path);
        return level;
    }

    /// <summary>파싱 + 에디터 저장용 추가 검사. 문제가 있으면 InvalidDataException.</summary>
    public static Level Validate(string json)
    {
        var level = Parse(json);
        var b = level.Bounds;
        if (!(b.W > 0 && b.H > 0)) throw new InvalidDataException("bounds w/h must be > 0");
        if (!(level.Goal.R > 0)) throw new InvalidDataException("goal r must be > 0");
        // 앞의 4개는 자동 생성된 테두리 벽
        for (int i = 4; i < level.Walls.Count; i++)
        {
            var w = level.Walls[i];
            if (!(w.W > 0 && w.H > 0)) throw new InvalidDataException($"wall #{i - 3}: w/h must be > 0");
            if (w.Mode is not (null or "bounce" or "death" or "stick"))
                throw new InvalidDataException($"wall #{i - 3}: unknown mode '{w.Mode}'");
        }
        return level;
    }
}
