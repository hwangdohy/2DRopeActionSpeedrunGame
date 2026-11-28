using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>
/// 여러 겹의 별 배경 (패럴랙스). 무중력에선 기준점이 없어서 속도감이 안 느껴지는데,
/// 멀리 있는 별이 천천히 흐르는 것으로 움직임을 읽게 해준다. 빠르게 날면 별이 진행 반대 방향으로 늘어난다.
/// 별 위치는 칸 좌표의 해시로 정해서 저장 없이 무한히 깔린다 (매 프레임 같은 자리).
/// </summary>
public static class Background
{
    // (패럴랙스 비율, 칸 크기, 별 확률, 색, 크기[아트 px])
    static readonly (double f, double cell, double chance, Color color, int size)[] Layers =
    {
        (0.10, 90,  0.55, Palette.Stars[0], 1),
        (0.25, 130, 0.50, Palette.Stars[1], 1),
        (0.50, 200, 0.45, Palette.Stars[2], 1),
        (0.70, 420, 0.30, Palette.Stars[3], 2),
    };

    static uint Hash(int x, int y, int layer)
    {
        unchecked
        {
            uint h = (uint)x * 0x8DA6B343u ^ (uint)y * 0xD8163841u ^ (uint)layer * 0xCB1AB31Fu;
            h ^= h >> 13; h *= 0x5BD1E995u; h ^= h >> 15;
            return h;
        }
    }

    /// <summary>
    /// 월드 좌표계(SpriteBatch 변환이 걸린 상태)에서 그린다.
    /// camX/camY: 카메라 중심, viewL..viewB: 보이는 월드 영역, px: 화면/아트 1픽셀의 월드 크기, time: 반짝임용.
    /// </summary>
    public static void Draw(Draw2D d, double camX, double camY, double viewL, double viewT, double viewR, double viewB,
                            float px, Vec2d vel, double time)
    {
        double speed = vel.Length;
        // 빠를수록 별이 늘어나는 길이 (월드 단위/초 → 화면 길이)
        double streak = Math.Clamp((speed - 900) / 1400, 0, 1);
        Vector2 dir = speed > 1e-6 ? new Vector2((float)(-vel.X / speed), (float)(-vel.Y / speed)) : Vector2.Zero;

        for (int li = 0; li < Layers.Length; li++)
        {
            var (f, cell, chance, color, size) = Layers[li];
            // 레이어 공간 = 월드 - 카메라 × (1 - f). f가 작을수록 멀리 있어서 천천히 흐른다.
            double offX = camX * (1 - f), offY = camY * (1 - f);
            double l = viewL - offX, t = viewT - offY, r = viewR - offX, b = viewB - offY;
            int cx0 = (int)Math.Floor(l / cell) - 1, cx1 = (int)Math.Floor(r / cell) + 1;
            int cy0 = (int)Math.Floor(t / cell) - 1, cy1 = (int)Math.Floor(b / cell) + 1;
            if ((long)(cx1 - cx0) * (cy1 - cy0) > 20000) continue; // 극단적으로 줌아웃했을 때 보호

            float sz = size * px;
            // 가까운 레이어만 조금 늘어난다 (아트 픽셀 기준 최대 약 12px)
            float len = (float)(streak * 18 * f * f) * px;
            for (int cy = cy0; cy <= cy1; cy++)
                for (int cx = cx0; cx <= cx1; cx++)
                {
                    uint h = Hash(cx, cy, li);
                    if ((h & 0xFFFF) / 65535.0 > chance) continue;
                    double sx = (cx + ((h >> 16) & 0xFF) / 255.0) * cell + offX;
                    double sy = (cy + ((h >> 24) & 0xFF) / 255.0) * cell + offY;
                    // 느린 반짝임
                    float tw = 0.75f + 0.25f * MathF.Sin((float)(time * (0.8 + (h % 7) * 0.3) + (h % 100)));
                    var c = color * tw;
                    // 아트 픽셀 격자에 맞춘다
                    float x = MathF.Floor((float)sx / px) * px, y = MathF.Floor((float)sy / px) * px;
                    if (len > px * 1.5f)
                        d.Line(new Vector2(x, y), new Vector2(x + dir.X * len, y + dir.Y * len), sz, c * 0.6f);
                    else
                        d.Rect(x, y, sz, sz, c);
                }
        }
    }
}
