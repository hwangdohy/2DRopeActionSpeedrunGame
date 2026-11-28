using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ZeroGRope.Game;

/// <summary>
/// 맨 뒤 하늘: 디더링 그라데이션 + 성운 + 달. 아주 멀리 있으므로 화면에 거의 고정되고 카메라를 따라 아주 조금만 흐른다.
/// 픽셀 텍스처로 한 번만 만들고(화면 크기가 바뀔 때만 다시), 정수 배율로 확대해서 그린다.
/// 화면 높이 360픽셀 기준이라 줌과 상관없이 하늘 픽셀 크기가 일정하다.
/// </summary>
public sealed class Sky : IDisposable
{
    const int Margin = 48;          // 패럴랙스로 흐를 여유 (하늘 픽셀)
    const double Parallax = 0.012;  // 카메라 1월드단위당 하늘이 움직이는 하늘 픽셀

    Texture2D? _tex;
    int _forW, _forH, _scale;

    static readonly float[,] Bayer =
    {
        { 0.5f / 16, 8.5f / 16, 2.5f / 16, 10.5f / 16 },
        { 12.5f / 16, 4.5f / 16, 14.5f / 16, 6.5f / 16 },
        { 3.5f / 16, 11.5f / 16, 1.5f / 16, 9.5f / 16 },
        { 15.5f / 16, 7.5f / 16, 13.5f / 16, 5.5f / 16 },
    };

    static double Hash(int x, int y)
    {
        unchecked
        {
            int h = x * 374761393 + y * 668265263;
            h = (h ^ (int)((uint)h >> 13)) * 1274126177;
            return (uint)(h ^ (int)((uint)h >> 16)) / 4294967295.0;
        }
    }

    static double Noise(double x, double y)
    {
        int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
        double xf = x - xi, yf = y - yi;
        double S(double t) => t * t * (3 - 2 * t);
        double a = Hash(xi, yi), b = Hash(xi + 1, yi), c = Hash(xi, yi + 1), d = Hash(xi + 1, yi + 1);
        double top = a + (b - a) * S(xf), bot = c + (d - c) * S(xf);
        return top + (bot - top) * S(yf);
    }

    void Build(GraphicsDevice gd, int screenW, int screenH)
    {
        _scale = Math.Max(1, (int)Math.Round(screenH / 360.0));
        int w = (int)Math.Ceiling(screenW / (double)_scale) + Margin * 2;
        int h = (int)Math.Ceiling(screenH / (double)_scale) + Margin * 2;
        var data = new Color[w * h];
        var sky = Palette.Sky; var neb = Palette.Nebula; var moon = Palette.Moon;

        // 달: 화면 오른쪽 위
        double mx = w - Margin - (w - 2 * Margin) * 0.16, my = Margin + (h - 2 * Margin) * 0.26, mr = (h - 2 * Margin) * 0.12;
        double lx = 0.62, ly = -0.62, lz = 0.48, ll = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        lx /= ll; ly /= ll; lz /= ll;

        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float th = Bayer[y & 3, x & 3];
                double t = (double)y / (h - 1) * 2;
                int band = Math.Min(1, (int)t);
                double f = t - band;
                Color col = f > th ? sky[band + 1] : sky[band];

                // 성운: 대각선 띠 모양
                double n = Noise(x / 70.0, y / 45.0) * 0.65 + Noise(x / 22.0 + 9, y / 22.0) * 0.35;
                double bandShape = Math.Max(0, 1 - Math.Abs(x * 0.45 + y - h * 0.9) / (h * 0.6));
                double v = n * bandShape * Palette.NebulaAmount * 1.7;
                if (v > 0.55 + th * 0.35) col = neb[1];
                else if (v > 0.28 + th * 0.35) col = neb[0];

                // 달 (오른쪽 위에서 빛을 받는 3단 음영)
                double dx = (x - mx) / mr, dy = (y - my) / mr, r2 = dx * dx + dy * dy;
                if (r2 < 1)
                {
                    double nz = Math.Sqrt(1 - r2);
                    double lit = dx * lx + dy * ly + nz * lz + (th - 0.5) * 0.28;
                    col = lit > 0.55 ? moon[0] : lit > 0.12 ? moon[1] : moon[2];
                }
                data[y * w + x] = col;
            }

        _tex?.Dispose();
        _tex = new Texture2D(gd, w, h);
        _tex.SetData(data);
        _forW = screenW; _forH = screenH;
    }

    /// <summary>화면 좌표계(변환 없음)에서 화면 전체를 덮어 그린다. camOffX/Y: 레벨 가운데로부터의 카메라 위치 (월드).</summary>
    public void Draw(SpriteBatch sb, GraphicsDevice gd, int screenW, int screenH, double camOffX, double camOffY)
    {
        if (_tex == null || _forW != screenW || _forH != screenH) Build(gd, screenW, screenH);
        int ox = (int)Math.Round(Math.Clamp(camOffX * Parallax, -Margin + 1, Margin - 1));
        int oy = (int)Math.Round(Math.Clamp(camOffY * Parallax, -Margin + 1, Margin - 1));
        var src = new Rectangle(Margin + ox, Margin + oy, (int)Math.Ceiling(screenW / (double)_scale), (int)Math.Ceiling(screenH / (double)_scale));
        sb.Draw(_tex, Vector2.Zero, src, Color.White, 0f, Vector2.Zero, _scale, SpriteEffects.None, 0f);
    }

    public void Dispose() => _tex?.Dispose();
}
