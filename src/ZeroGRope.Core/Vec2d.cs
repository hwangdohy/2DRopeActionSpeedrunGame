namespace ZeroGRope.Core;

/// <summary>double 정밀도 2D 벡터. 물리는 전부 이걸로 계산한다.</summary>
public readonly record struct Vec2d(double X, double Y)
{
    public static readonly Vec2d Zero = new(0, 0);

    public double Length => Math.Sqrt(X * X + Y * Y);
    public double LengthSquared => X * X + Y * Y;

    public static Vec2d operator +(Vec2d a, Vec2d b) => new(a.X + b.X, a.Y + b.Y);
    public static Vec2d operator -(Vec2d a, Vec2d b) => new(a.X - b.X, a.Y - b.Y);
    public static Vec2d operator -(Vec2d a) => new(-a.X, -a.Y);
    public static Vec2d operator *(Vec2d a, double s) => new(a.X * s, a.Y * s);
    public static Vec2d operator *(double s, Vec2d a) => new(a.X * s, a.Y * s);
    public static Vec2d operator /(Vec2d a, double s) => new(a.X / s, a.Y / s);

    public static double Dot(Vec2d a, Vec2d b) => a.X * b.X + a.Y * b.Y;

    /// <summary>2D 외적 a.X*b.Y - a.Y*b.X.</summary>
    public static double Cross(Vec2d a, Vec2d b) => a.X * b.Y - a.Y * b.X;

    /// <summary>Math.hypot와 같은 의미 (index.html 대응).</summary>
    public static double Hypot(double x, double y) => Math.Sqrt(x * x + y * y);

    public override string ToString() => $"({X:0.###}, {Y:0.###})";
}
