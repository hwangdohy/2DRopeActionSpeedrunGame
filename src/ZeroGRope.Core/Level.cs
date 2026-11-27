namespace ZeroGRope.Core;

public sealed record Rect(double X, double Y, double W, double H);

public sealed class Wall
{
    public double X { get; set; }
    public double Y { get; set; }
    public double W { get; set; }
    public double H { get; set; }
    public bool Grapple { get; set; }
    /// <summary>null이면 Config.WallMode를 따른다.</summary>
    public string? Mode { get; set; }

    public Wall() { }
    public Wall(double x, double y, double w, double h, bool grapple = false, string? mode = null)
    { X = x; Y = y; W = w; H = h; Grapple = grapple; Mode = mode; }

    public string EffectiveMode(Config cfg) => string.IsNullOrEmpty(Mode) ? cfg.WallMode : Mode!;
}

public sealed record Goal(double X, double Y, double R);

public sealed class Level
{
    /// <summary>파일 이름 (확장자 제외). 최고 기록 키, 에디터/핫 리로드에서 레벨을 찾는 데 쓴다.</summary>
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Hint { get; set; } = "";
    public Rect Bounds { get; set; } = new(0, 0, 1000, 1000);
    public bool BorderGrapple { get; set; } = true;
    public Vec2d Start { get; set; }
    public Goal Goal { get; set; } = new(0, 0, 40);
    /// <summary>테두리 벽 포함 (LevelLoader/CreateBorder가 앞쪽에 추가).</summary>
    public List<Wall> Walls { get; set; } = new();
    public List<Vec2d> Anchors { get; set; } = new();
    public List<Vec2d> Pickups { get; set; } = new();

    /// <summary>bounds 바깥에 두께 t의 테두리 벽 4개 (index.html border()와 동일 순서).</summary>
    public static List<Wall> CreateBorder(Rect b, bool grapple, double t = 40) => new()
    {
        new Wall(b.X - t, b.Y - t, b.W + 2 * t, t, grapple),
        new Wall(b.X - t, b.Y + b.H, b.W + 2 * t, t, grapple),
        new Wall(b.X - t, b.Y, t, b.H, grapple),
        new Wall(b.X + b.W, b.Y, t, b.H, grapple),
    };
}
