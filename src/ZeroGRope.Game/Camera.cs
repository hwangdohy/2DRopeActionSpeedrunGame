using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>플레이어 + 앞보기를 지수 감쇠로 따라가고, 속력에 따라 줌아웃.</summary>
public sealed class Camera
{
    const double LookAheadMax = 450;

    public double X, Y, Zoom = 1;
    public int ViewW = 1280, ViewH = 720;

    public double BaseScale => Math.Min(ViewW / 1600.0, ViewH / 900.0);
    public double Scale => BaseScale * Zoom;

    public void Snap(Vec2d p) { X = p.X; Y = p.Y; }

    public void Update(double dt, Vec2d pos, Vec2d vel, Config cfg)
    {
        double sp = vel.Length;
        double lx = vel.X * cfg.CameraLookAhead, ly = vel.Y * cfg.CameraLookAhead;
        double ll = Vec2d.Hypot(lx, ly);
        if (ll > LookAheadMax) { lx *= LookAheadMax / ll; ly *= LookAheadMax / ll; }
        double k = 1 - Math.Exp(-dt * 6);
        X += (pos.X + lx - X) * k;
        Y += (pos.Y + ly - Y) * k;
        double f = Math.Clamp(sp / cfg.CameraZoomSpeedRef, 0, 1);
        double tz = cfg.CameraZoomMin + (cfg.CameraZoomMax - cfg.CameraZoomMin) * f;
        Zoom += (tz - Zoom) * (1 - Math.Exp(-dt * 2.5));
    }

    /// <summary>화면 좌표 → 월드 좌표 (카메라 역변환).</summary>
    public Vec2d ScreenToWorld(double sx, double sy)
    {
        double s = Scale;
        return new Vec2d(X + (sx - ViewW / 2.0) / s, Y + (sy - ViewH / 2.0) / s);
    }

    public Matrix Transform
    {
        get
        {
            float s = (float)Scale;
            return Matrix.CreateTranslation((float)-X, (float)-Y, 0)
                 * Matrix.CreateScale(s, s, 1)
                 * Matrix.CreateTranslation(ViewW / 2f, ViewH / 2f, 0);
        }
    }
}
