using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>
/// 플레이어 + 앞보기를 지수 감쇠로 따라가고, 속력에 따라 줌아웃.
///
/// 픽셀 모드: 월드를 저해상도 "아트 픽셀"(1px = PixelWorld 월드 단위)로 그린 뒤 정수 배율로 확대한다.
/// 줌은 연속값 대신 정수 배율(예: 3배 → 2배)로 바뀌고, 바뀔 때만 잠깐 부드럽게 넘어간다.
/// 그래서 멈춰 있을 때는 픽셀이 항상 고르게 보인다 (픽셀아트가 지글거리지 않음).
/// </summary>
public sealed class Camera
{
    const double LookAheadMax = 450;

    /// <summary>아트 픽셀 1개 = 월드 몇 단위. 2.5면 플레이어(20×28)가 8×11 픽셀.</summary>
    public const double PixelWorld = 2.5;

    public double X, Y, Zoom = 1;
    public int ViewW = 1280, ViewH = 720;

    public bool PixelMode = true;
    /// <summary>화면 px / 아트 px. 목표 정수 배율로 부드럽게 수렴.</summary>
    public double DisplayScale = 2;
    public int TargetPixelScale = 2;

    /// <summary>화면 흔들림 (월드 단위, 그리는 동안만 더해진다).</summary>
    public double ShakeX, ShakeY;

    public double BaseScale => Math.Min(ViewW / 1600.0, ViewH / 900.0);

    /// <summary>화면 px / 월드 단위.</summary>
    public double Scale => PixelMode ? DisplayScale / PixelWorld : BaseScale * Zoom;

    public void Snap(Vec2d p)
    {
        X = p.X; Y = p.Y;
        TargetPixelScale = DesiredPixelScale(BaseScale * Zoom * PixelWorld, null);
        DisplayScale = TargetPixelScale;
    }

    /// <summary>원하는 연속 배율에 가장 가까운 정수. 경계에서 왔다 갔다 하지 않게 현재 값 근처에 여유를 둔다.</summary>
    static int DesiredPixelScale(double desired, int? current)
    {
        int r = Math.Max(1, (int)Math.Round(desired));
        if (current is { } c && r != c && Math.Abs(desired - c) < 0.5 + 0.2) return c; // 히스테리시스
        return r;
    }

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

        // 픽셀 모드: 연속 줌을 정수 배율로 바꾸고, 바뀔 때만 짧게 넘어간다
        TargetPixelScale = DesiredPixelScale(BaseScale * Zoom * PixelWorld, TargetPixelScale);
        DisplayScale += (TargetPixelScale - DisplayScale) * (1 - Math.Exp(-dt * 14));
        if (Math.Abs(DisplayScale - TargetPixelScale) < 0.002) DisplayScale = TargetPixelScale;
    }

    /// <summary>화면 좌표 → 월드 좌표 (카메라 역변환). 흔들림은 무시 (조준이 흔들리지 않게).</summary>
    public Vec2d ScreenToWorld(double sx, double sy)
    {
        double s = Scale;
        return new Vec2d(X + (sx - ViewW / 2.0) / s, Y + (sy - ViewH / 2.0) / s);
    }

    /// <summary>벡터 모드용 월드 → 화면 변환.</summary>
    public Matrix Transform
    {
        get
        {
            float s = (float)Scale;
            return Matrix.CreateTranslation((float)-(X + ShakeX), (float)-(Y + ShakeY), 0)
                 * Matrix.CreateScale(s, s, 1)
                 * Matrix.CreateTranslation(ViewW / 2f, ViewH / 2f, 0);
        }
    }

    // ---------------------------------------------------------------- 픽셀 모드 렌더 타깃 배치

    /// <summary>
    /// 픽셀 모드에서 저해상도 타깃에 그릴 영역. 타깃의 (0,0)은 월드 (OriginX, OriginY)이고,
    /// 다 그린 타깃을 화면에 (BlitX, BlitY)부터 DisplayScale 배로 찍으면 카메라가 정확히 화면 가운데에 온다.
    /// 원점은 아트 픽셀 격자에 맞추고, 남는 소수 부분은 화면 쪽에서 밀어서 스크롤만 부드럽게 한다.
    /// </summary>
    public (int artW, int artH, double originX, double originY, float blitX, float blitY) PixelLayout()
    {
        double s = DisplayScale;
        int artW = (int)Math.Ceiling(ViewW / s) + 2, artH = (int)Math.Ceiling(ViewH / s) + 2;
        double leftArt = (X + ShakeX - ViewW / 2.0 / Scale) / PixelWorld;
        double topArt = (Y + ShakeY - ViewH / 2.0 / Scale) / PixelWorld;
        double ix = Math.Floor(leftArt), iy = Math.Floor(topArt);
        return (artW, artH, ix * PixelWorld, iy * PixelWorld,
                (float)(-(leftArt - ix) * s), (float)(-(topArt - iy) * s));
    }
}
