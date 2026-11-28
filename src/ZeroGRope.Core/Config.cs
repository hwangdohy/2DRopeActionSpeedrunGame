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
    public double ReelSpeed          { get; set; } = 285;    // 감기 (명세 300에서 5% 느리게)
    public double ReelOutSpeed       { get; set; } = 300;    // 풀기
    /// <summary>
    /// 윈치 최대 출력 (질량 1 기준, 월드단위²/초³). 감을 때 줄이 당기는 힘(장력 ≈ 접선속도²/반지름) × 감는 속도가
    /// 이 값을 넘으면 감는 속도를 줄인다 → 감기로 얻는 운동에너지가 초당 이 값 이하. 0 = 제한 없음.
    /// 느리게 돌 때나 멈춘 상태에선 영향이 없고, 빠르고 짧게 돌수록 감기가 느려져 가속이 점점 둔해진다.
    /// </summary>
    public double ReelPower          { get; set; } = 400_000;
    public double AnchorHitRadius    { get; set; } = 36;     // 로프가 앵커에 걸리는 판정 반경 (명세 18의 2배 = 넓이 4배)
    public int    StartBoosts        { get; set; } = 2;
    public int    MaxBoosts          { get; set; } = 2;
    public double BoostPower         { get; set; } = 450;
    public string BoostMode          { get; set; } = "set";  // "set" = 관성 무시 / "add"
    /// <summary>set 모드: 진행 방향과 같은 방향으로 부스트하면 현재 속력 × 이 값 (1이면 끔).</summary>
    public double BoostSameDirMultiplier { get; set; } = 1.5;
    /// <summary>"같은 방향" 판정 각도 (도). 22.5 = WASD 8방향 칸 하나의 절반.</summary>
    public double BoostSameDirAngle  { get; set; } = 22.5;
    public double PickupRespawnTime  { get; set; } = 0;
    public string WallMode           { get; set; } = "bounce"; // "death" | "bounce" | "stick"
    public double Restitution        { get; set; } = 0.9;
    /// <summary>
    /// 최고 속력 (0 = 제한 없음). 기본값은 "아주 뛰어난 사람이 화면에 새로 보인 것에 반응해 조작할 수 있는 속도":
    ///   보이는 앞쪽 거리(최악: 위·아래로 날 때) = 기준 화면 1600×900, 최대 줌아웃 0.5 → 화면 가운데에서 위아래 900
    ///                                         + 카메라 앞보기 최대 450 = 1350
    ///   뛰어난 사람의 대응 시간 = 단순 시각 반응 0.15초 + 갈 곳 고르기 0.10초 + 마우스로 조준해 클릭 0.15초 = 0.40초
    ///   → 1350 / 0.40 = 3375 (화면 끝에서 나타난 것에 닿기까지 항상 0.4초 이상 남음)
    /// </summary>
    public double MaxSpeed           { get; set; } = HumanVisibleAhead / EliteResponseTime;

    /// <summary>최고 속력 계산용: 최악의 경우 보이는 앞쪽 거리 (월드 단위).</summary>
    public const double HumanVisibleAhead = 1350;
    /// <summary>최고 속력 계산용: 아주 뛰어난 사람이 보고-고르고-조작하는 데 드는 시간 (초).</summary>
    public const double EliteResponseTime = 0.40;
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
