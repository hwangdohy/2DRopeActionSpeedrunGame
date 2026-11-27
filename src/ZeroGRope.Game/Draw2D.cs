using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace ZeroGRope.Game;

/// <summary>1×1 흰색 텍스처 하나로 사각형·선·원·마름모·텍스트를 그린다 (콘텐츠 파이프라인 없음).</summary>
public sealed class Draw2D : IDisposable
{
    readonly SpriteBatch _sb;
    public Texture2D Pixel { get; }

    public Draw2D(GraphicsDevice gd, SpriteBatch sb)
    {
        _sb = sb;
        Pixel = new Texture2D(gd, 1, 1);
        Pixel.SetData(new[] { Color.White });
    }

    public void Dispose() => Pixel.Dispose();

    /// <summary>"#RRGGBB" + 알파 → 프리멀티플라이드 Color.</summary>
    public static Color Hex(string hex, float alpha = 1f)
    {
        int v = Convert.ToInt32(hex.TrimStart('#'), 16);
        return new Color((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF) * alpha;
    }

    public static Color Rgba(int r, int g, int b, float a) => new Color(r, g, b) * a;

    public void Rect(float x, float y, float w, float h, Color c)
    {
        if (w <= 0 || h <= 0) return;
        _sb.Draw(Pixel, new Vector2(x, y), null, c, 0f, Vector2.Zero, new Vector2(w, h), SpriteEffects.None, 0f);
    }

    /// <summary>테두리 (선 두께가 경계선에 가운데 정렬: Canvas strokeRect와 같음).</summary>
    public void RectOutline(float x, float y, float w, float h, float thick, Color c)
    {
        float t2 = thick / 2;
        Rect(x - t2, y - t2, w + thick, thick, c);
        Rect(x - t2, y + h - t2, w + thick, thick, c);
        Rect(x - t2, y + t2, thick, h - thick, c);
        Rect(x + w - t2, y + t2, thick, h - thick, c);
    }

    public void Line(Vector2 a, Vector2 b, float thick, Color c)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-4f) return;
        float ang = MathF.Atan2(d.Y, d.X);
        _sb.Draw(Pixel, a, null, c, ang, new Vector2(0, 0.5f), new Vector2(len, thick), SpriteEffects.None, 0f);
    }

    public void DashedLine(Vector2 a, Vector2 b, float dash, float gap, float thick, Color c)
    {
        var d = b - a;
        float len = d.Length();
        if (len < 1e-4f) return;
        var u = d / len;
        for (float s = 0; s < len; s += dash + gap)
            Line(a + u * s, a + u * MathF.Min(s + dash, len), thick, c);
    }

    public void Circle(Vector2 center, float r, float thick, Color c, int segments = 0)
    {
        if (segments <= 0) segments = Math.Clamp((int)(r * 0.6f), 16, 160);
        var prev = center + new Vector2(r, 0);
        for (int i = 1; i <= segments; i++)
        {
            float a = MathF.Tau * i / segments;
            var p = center + new Vector2(MathF.Cos(a) * r, MathF.Sin(a) * r);
            Line(prev, p, thick, c);
            prev = p;
        }
    }

    /// <summary>가로 줄(스캔라인)로 채운 원. rowStep은 그리는 좌표계 단위.</summary>
    public void FillCircle(Vector2 center, float r, Color c, float rowStep = 1f)
    {
        for (float y = -r; y < r; y += rowStep)
        {
            float h = MathF.Min(rowStep, r - y);
            float yc = y + h / 2;
            float half = MathF.Sqrt(MathF.Max(0, r * r - yc * yc));
            Rect(center.X - half, center.Y + y, half * 2, h, c);
        }
    }

    public void FillDiamond(Vector2 center, float hw, float hh, Color c, float rowStep = 1f)
    {
        for (float y = -hh; y < hh; y += rowStep)
        {
            float h = MathF.Min(rowStep, hh - y);
            float yc = y + h / 2;
            float half = hw * (1 - MathF.Abs(yc) / hh);
            Rect(center.X - half, center.Y + y, half * 2, h, c);
        }
    }

    public void DiamondOutline(Vector2 center, float hw, float hh, float thick, Color c)
    {
        var t = center + new Vector2(0, -hh);
        var r = center + new Vector2(hw, 0);
        var b = center + new Vector2(0, hh);
        var l = center + new Vector2(-hw, 0);
        Line(t, r, thick, c); Line(r, b, thick, c); Line(b, l, thick, c); Line(l, t, thick, c);
    }

    public void Text(string s, float x, float y, float scale, Color c) => BitmapFont.Draw(this, s, x, y, scale, c);

    public void TextCentered(string s, float cx, float y, float scale, Color c) =>
        BitmapFont.Draw(this, s, cx - BitmapFont.Measure(s, scale) / 2, y, scale, c);
}
