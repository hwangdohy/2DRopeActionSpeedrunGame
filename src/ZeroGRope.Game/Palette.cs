using Microsoft.Xna.Framework;

namespace ZeroGRope.Game;

/// <summary>
/// 게임 색 한곳에 모음. 지금은 목업의 B "산 정상의 밤" (docs/mockups/palette-mockup.html).
/// 다른 팔레트로 바꿀 땐 이 파일만 고치면 된다.
/// </summary>
public static class Palette
{
    static Color H(string hex) => Draw2D.Hex(hex);

    // 하늘 (위 → 가운데 → 아래), 성운 2단, 달 3단
    public static readonly Color[] Sky = { H("#120a26"), H("#24123d"), H("#4a1f4f") };
    public static readonly Color[] Nebula = { H("#341856"), H("#64286a") };
    public const double NebulaAmount = 0.62;
    public static readonly Color[] Moon = { H("#f4eaff"), H("#b9a6e4"), H("#6d5ca1") };
    /// <summary>별 레이어 (먼 것 → 가까운 것).</summary>
    public static readonly Color[] Stars = { H("#3c2d63"), H("#5e4a92"), H("#8a73c2"), H("#ffe6f6") };

    // 벽
    public static readonly Color WallBase = H("#2c2350"), WallLight = H("#4a3d7c"), WallDark = H("#17112d"), WallSeam = H("#221b40");
    public static readonly Color Grapple = H("#6ff0d8");
    public static readonly Color DeathBase = H("#5c1236"), DeathStripe = H("#420c27"), DeathSpike = H("#ff4f7b");
    public static readonly Color StickBase = H("#2f58c9"), StickDot = H("#6a8fff");

    // 오브젝트
    public static readonly Color AnchorCore = H("#ffd27a"), AnchorRing = H("#8c6a3c");
    public static readonly Color Rope = H("#fff0c9");
    public static readonly Color Boost = H("#8ff0ff");
    public static readonly Color Goal = H("#8df5a6");
    public static readonly Color Arrow = H("#ffb36b");

    /// <summary>플레이어 몸 색: 부스트 0개 / 1개 / 2개 이상.</summary>
    public static readonly Color[] Player = { H("#6b67a8"), H("#8fe6ff"), H("#ffd3ec") };
    public static readonly Color Visor = H("#2a1d45");

    // HUD
    public static readonly Color Hud = H("#fbefff"), HudDim = H("#a596c7"), HudFaint = H("#6f5f96");
    public static readonly Color Background = H("#120a26");
}
