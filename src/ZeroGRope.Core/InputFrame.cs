namespace ZeroGRope.Core;

/// <summary>틱 경계에서 처리되는 단발 입력 이벤트.</summary>
public enum InputEventType { Rope, RopeRelease, Boost, Restart, Level }

public readonly record struct InputEvent(
    InputEventType Type,
    double X = 0, double Y = 0,                          // Rope: 조준 월드 좌표
    bool W = false, bool A = false, bool S = false, bool D = false, // Boost: 방향
    int LevelIndex = 0)                                   // Level
{
    public static InputEvent FireRope(double x, double y) => new(InputEventType.Rope, X: x, Y: y);
    public static InputEvent ReleaseRope() => new(InputEventType.RopeRelease);
    public static InputEvent Boost(bool w, bool a, bool s, bool d) => new(InputEventType.Boost, W: w, A: a, S: s, D: d);
    public static InputEvent Restart() => new(InputEventType.Restart);
    public static InputEvent Level(int i) => new(InputEventType.Level, LevelIndex: i);
}

/// <summary>
/// 한 물리 틱에 들어가는 입력 전부: 그 틱 시작에 처리할 이벤트 큐 + 그 틱 동안 유지되는 홀드 상태.
/// 같은 InputFrame 배열을 재생하면 같은 결과가 나와야 한다 (결정론).
/// </summary>
public sealed class InputFrame
{
    public bool ReelIn { get; init; }
    public bool ReelOut { get; init; }
    public IReadOnlyList<InputEvent> Events { get; init; } = Array.Empty<InputEvent>();

    public static readonly InputFrame Empty = new();
}
