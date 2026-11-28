using Microsoft.Xna.Framework;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>
/// 벽 그림 (목업 B와 같은 질감). 월드 좌표계에서 그리고, 모든 무늬는 아트 픽셀(P = 월드 2.5) 단위.
/// 그림은 충돌 상자 안쪽에만 그린다 (즉사 벽의 가시도 상자 안쪽 띠에 들어감) → 보이는 것과 판정이 일치.
/// </summary>
public static class WallArt
{
    const float P = (float)Camera.PixelWorld;

    public static void Draw(Draw2D d, Wall w, string mode, double viewL, double viewT, double viewR, double viewB)
    {
        // 화면 밖이면 건너뜀
        if (w.X > viewR || w.X + w.W < viewL || w.Y > viewB || w.Y + w.H < viewT) return;
        float x = (float)w.X, y = (float)w.Y, ww = (float)w.W, wh = (float)w.H;
        int aw = Math.Max(1, (int)Math.Round(ww / P)), ah = Math.Max(1, (int)Math.Round(wh / P));

        if (mode == "death") { DrawDeath(d, x, y, ww, wh, aw, ah, viewL, viewT, viewR, viewB); return; }

        bool stick = mode == "stick";
        d.Rect(x, y, ww, wh, stick ? Palette.StickBase : Palette.WallBase);

        // 보이는 부분만 무늬를 그린다 (큰 테두리 벽 대비)
        int ax0 = Math.Max(0, (int)((viewL - x) / P) - 1), ax1 = Math.Min(aw, (int)((viewR - x) / P) + 2);
        int ay0 = Math.Max(0, (int)((viewT - y) / P) - 1), ay1 = Math.Min(ah, (int)((viewB - y) / P) + 2);

        if (stick)
        {
            for (int yy = 2 + (ay0 / 3) * 3; yy < Math.Min(ah - 1, ay1); yy += 3)
                for (int xx = 2 + (yy % 2) * 2 + Math.Max(0, (ax0 / 4) * 4); xx < Math.Min(aw - 1, ax1); xx += 4)
                    d.Rect(x + xx * P, y + yy * P, P, P, Palette.StickDot);
        }
        else
        {
            // 패널 이음새 (16px 격자) + 리벳
            for (int xx = 16 * Math.Max(1, ax0 / 16); xx < Math.Min(aw, ax1); xx += 16)
                d.Rect(x + xx * P, y + Math.Max(1, ay0) * P, P, (Math.Min(ah - 1, ay1) - Math.Max(1, ay0)) * P, Palette.WallSeam);
            for (int yy = 16 * Math.Max(1, ay0 / 16); yy < Math.Min(ah, ay1); yy += 16)
                d.Rect(x + Math.Max(1, ax0) * P, y + yy * P, (Math.Min(aw - 1, ax1) - Math.Max(1, ax0)) * P, P, Palette.WallSeam);
            for (int yy = 3 + 16 * (ay0 / 16); yy < Math.Min(ah - 2, ay1); yy += 16)
                for (int xx = 3 + 16 * (ax0 / 16); xx < Math.Min(aw - 2, ax1); xx += 16)
                    d.Rect(x + xx * P, y + yy * P, P, P, Palette.WallLight);
        }

        // 입체감: 위·왼쪽 밝게, 아래·오른쪽 어둡게
        var light = stick ? Palette.StickDot : Palette.WallLight;
        d.Rect(x, y, ww, P, light);
        d.Rect(x, y, P, wh, light);
        d.Rect(x, y + wh - P, ww, P, Palette.WallDark);
        d.Rect(x + ww - P, y, P, wh, Palette.WallDark);

        if (w.Grapple)
        {
            // 로프 걸림: 밝은 테두리 + 걸쇠 표시
            var g = Palette.Grapple;
            d.Rect(x, y, ww, P, g); d.Rect(x, y + wh - P, ww, P, g);
            d.Rect(x, y, P, wh, g); d.Rect(x + ww - P, y, P, wh, g);
            if (ah >= aw)
            {
                for (int yy = 7 + 16 * (ay0 / 16); yy < Math.Min(ah - 4, ay1); yy += 16)
                {
                    d.Rect(x + 2 * P, y + yy * P, 2 * P, 2 * P, g);
                    if (aw > 8) d.Rect(x + (aw - 4) * P, y + yy * P, 2 * P, 2 * P, g);
                }
            }
            else
            {
                for (int xx = 7 + 16 * (ax0 / 16); xx < Math.Min(aw - 4, ax1); xx += 16)
                {
                    d.Rect(x + xx * P, y + 2 * P, 2 * P, 2 * P, g);
                    if (ah > 8) d.Rect(x + xx * P, y + (ah - 4) * P, 2 * P, 2 * P, g);
                }
            }
        }
    }

    /// <summary>즉사 벽: 대각선 줄무늬 몸통 + 바깥 3px 띠에 바깥쪽을 향한 이빨.</summary>
    static void DrawDeath(Draw2D d, float x, float y, float ww, float wh, int aw, int ah,
                          double viewL, double viewT, double viewR, double viewB)
    {
        bool teeth = aw >= 8 && ah >= 8;
        int band = teeth ? 3 : 0;
        // 몸통
        float bx = x + band * P, by = y + band * P, bw = ww - 2 * band * P, bh = wh - 2 * band * P;
        d.Rect(bx, by, bw, bh, Palette.DeathBase);
        int iw = aw - 2 * band, ih = ah - 2 * band;
        int ry0 = Math.Max(0, (int)((viewT - by) / P) - 1), ry1 = Math.Min(ih, (int)((viewB - by) / P) + 2);
        int rx0 = Math.Max(0, (int)((viewL - bx) / P) - 1), rx1 = Math.Min(iw, (int)((viewR - bx) / P) + 2);
        for (int yy = ry0; yy < ry1; yy++)
        {
            // (xx + yy) / 4 가 짝수인 칸 = 줄무늬. 한 줄에서 폭 4짜리 구간들로 그린다.
            int start = rx0 - ((rx0 + yy) % 8 + 8) % 8;
            for (int sx = start; sx < rx1; sx += 8)
            {
                int a = Math.Max(rx0, sx), b = Math.Min(rx1, sx + 4);
                if (b > a) d.Rect(bx + a * P, by + yy * P, (b - a) * P, P, Palette.DeathStripe);
            }
        }
        var spike = Palette.DeathSpike;
        if (teeth)
        {
            // 위·아래 이빨 (폭 4: 안쪽 줄 4칸, 가운데 2칸 두 줄 → 바깥쪽 끝이 뾰족)
            int tx0 = Math.Max(0, (int)((viewL - x) / P) / 4 * 4 - 4), tx1 = Math.Min(aw, (int)((viewR - x) / P) + 4);
            for (int xx = Math.Max(0, tx0); xx + 4 <= tx1; xx += 4)
            {
                d.Rect(x + xx * P, y + 2 * P, 4 * P, P, spike); d.Rect(x + (xx + 1) * P, y, 2 * P, 2 * P, spike);
                d.Rect(x + xx * P, y + wh - 3 * P, 4 * P, P, spike); d.Rect(x + (xx + 1) * P, y + wh - 2 * P, 2 * P, 2 * P, spike);
            }
            int ty0 = Math.Max(0, (int)((viewT - y) / P) / 4 * 4 - 4), ty1 = Math.Min(ah, (int)((viewB - y) / P) + 4);
            for (int yy = Math.Max(0, ty0); yy + 4 <= ty1; yy += 4)
            {
                d.Rect(x + 2 * P, y + yy * P, P, 4 * P, spike); d.Rect(x, y + (yy + 1) * P, 2 * P, 2 * P, spike);
                d.Rect(x + ww - 3 * P, y + yy * P, P, 4 * P, spike); d.Rect(x + ww - 2 * P, y + (yy + 1) * P, 2 * P, 2 * P, spike);
            }
        }
        // 몸통 테두리
        d.Rect(bx, by, bw, P, spike); d.Rect(bx, by + bh - P, bw, P, spike);
        d.Rect(bx, by, P, bh, spike); d.Rect(bx + bw - P, by, P, bh, spike);
    }
}
