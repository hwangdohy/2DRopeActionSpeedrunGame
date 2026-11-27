using System.Text.Json;

namespace ZeroGRope.Core;

/// <summary>모든 튜닝 값. index.html의 CONFIG와 동일한 기본값.</summary>
public sealed class Config
{
    public int    PhysicsHz          { get; set; } = 120;
    public int    Substeps           { get; set; } = 4;
    public double PlayerWidth        { get; set; } = 20;     // 사각형 충돌체 (회전 없음)
    public double PlayerHeight       { get; set; } = 28;
    public double RopeMaxLength      { get; set; } = 400;
    public double RopeMinLength      { get; set; } = 40;
    public double RopeStiffness      { get; set; } = 1.0;    // 1.0 = 강체, 0에 가까울수록 고무줄 (최소 0.01)
    public double RopeMaxSpringK     { get; set; } = 400;
    public double RopeDamping        { get; set; } = 0;      // 에너지 보존
    public double ReelSpeed          { get; set; } = 300;    // 감기/풀기 공통
    public double AnchorHitRadius    { get; set; } = 18;
    public int    StartBoosts        { get; set; } = 2;
    public int    MaxBoosts          { get; set; } = 2;
    public double BoostPower         { get; set; } = 450;
    public string BoostMode          { get; set; } = "set";  // "set" = 관성 무시 / "add"
    /// <summary>set 모드: 진행 방향과 같은 방향으로 부스트하면 현재 속력 × 이 값 (1이면 끔).</summary>
    public double BoostSameDirMultiplier { get; set; } = 2.0;
    /// <summary>"같은 방향" 판정 각도 (도). 22.5 = WASD 8방향 칸 하나의 절반.</summary>
    public double BoostSameDirAngle  { get; set; } = 22.5;
    public double PickupRespawnTime  { get; set; } = 0;
    public string WallMode           { get; set; } = "bounce"; // "death" | "bounce" | "stick"
    public double Restitution        { get; set; } = 0.9;
    public double MaxSpeed           { get; set; } = 0;      // 0 = 제한 없음
    public double OutOfBoundsMargin  { get; set; } = 600;
    public double CameraZoomMin      { get; set; } = 1.0;
    public double CameraZoomMax      { get; set; } = 0.5;
    public double CameraZoomSpeedRef { get; set; } = 1200;
    public double CameraLookAhead    { get; set; } = 0.35;

    /// <summary>충돌 시 벽에서 띄우는 거리.</summary>
    public const double Skin = 0.01;

    /// <summary>픽업 판정 원 반경 (index.html: 14).</summary>
    // ASSUMPTION: 명세에 픽업 판정 반경이 없어서 index.html의 하드코딩 값 14를 상수로 둠 (튜닝 대상 아님).
    public const double PickupRadius = 14;

    public Config Clone() => (Config)MemberwiseClone();

    static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOpts);

    public static Config FromJson(string json) =>
        JsonSerializer.Deserialize<Config>(json, JsonOpts) ?? new Config();
}
