# Zero-G Rope — FNA(C#) 이동 프로토타입

`zero-g-rope-prototype-spec.md`대로 `index.html`의 물리·조작을 C#/FNA로 옮긴 그레이박스 프로토타입이다.
지금까지 어떻게 만들었는지와 앞으로의 방향은 [docs/OVERVIEW.md](docs/OVERVIEW.md)에 정리했다.

## 스크린샷

**게임** — 레벨 1에서 앵커에 로프를 걸고 감으면서 도는 장면 (픽셀 모드, 주황 화살표 = 속도, 뒤의 네모 = 잔상)

![게임 화면](docs/images/game.png)

**TAS 재생** — 레벨 2를 깨는 TAS를 재생하는 중 (오른쪽 아래 = 지금 틱과 입력 줄)

![TAS 재생 화면](docs/images/tas.png)

**맵 에디터** — 레벨 2 편집 화면 (빨간 벽 = 즉사, 점선 원 = 앵커 로프 사거리)

![맵 에디터 화면](docs/images/map-editor.png)

> 스크린샷 다시 찍기: 게임은 `dotnet run --project src/ZeroGRope.Game -- --level level1 --capture docs/images/game.png --capture-tick 115` (정해진 입력을 재생하고 그 틱의 화면을 PNG로 저장한 뒤 종료, `--smooth`를 붙이면 벡터 모드, `--tas tas/level2.tas`를 붙이면 그 TAS로), 에디터는 실행 중인 에디터 페이지를 캡처한다.

## 그래픽 / 연출
셀레스테 같은 픽셀아트 방향. 색은 [팔레트 목업](docs/mockups/palette-mockup.html)의 **B "산 정상의 밤"**(보라 밤하늘)이고, 전부 `src/ZeroGRope.Game/Palette.cs` 한 파일에 모여 있다. 그림 파일 없이 코드로 그린 상태이며, 렌더링 쪽에서만 처리하고 물리(Core)는 건드리지 않는다.
- **픽셀 모드 (기본, F4로 전환):** 월드를 저해상도 "아트 픽셀"(1px = 월드 2.5)로 그린 뒤 정수 배율로 확대한다. 플레이어는 8×11 픽셀. 속도에 따른 줌도 정수 배율(예: 3배 ↔ 2배)로만 바뀌어서 픽셀이 지글거리지 않는다. 스크롤은 소수 부분을 화면 쪽에서 밀어서 부드럽게 유지한다.
- **하늘 (`Sky.cs`):** 디더링 그라데이션 + 성운 + 달. 화면 높이 360픽셀 기준 텍스처로 한 번만 만들고, 카메라를 따라 아주 조금만 흐른다.
- **별 (`Background.cs`):** 4겹 패럴랙스 별. 아주 빠르면 가까운 별이 진행 반대쪽으로 살짝 늘어난다.
- **벽 (`WallArt.cs`):** 패널 이음새와 리벳, 로프 걸림 벽은 청록 테두리 + 걸쇠, 즉사 벽은 줄무늬 + 이빨, 달라붙는 벽은 점무늬. 무늬는 모두 충돌 상자 안쪽에 그려서 보이는 것과 판정이 같다.
- **플레이어:** 남은 부스트 수에 따라 색이 바뀐다 (2개 분홍 → 1개 하늘색 → 0개 칙칙한 보라). 빠르거나 부스트 직후엔 잔상이 남는다. 진행 방향 쪽에 눈(바이저).
- **사건 연출:** 부스트 분사 + 고리, 로프 걸 때 앵커에 불꽃, 벽에 튕길 때 불꽃 + 화면 흔들림, 사망 시 폭발, 픽업 반짝임, 골 도달 폭죽. 느슨한 로프는 출렁이고 팽팽하면 곧게 빛난다. 골은 천천히 맥박친다.
- 연출은 틱 전후의 게임 상태를 비교해서 사건을 알아내는 방식(`Effects.cs`)이라, 게임 로직에 연출 코드를 섞지 않았다.

## TAS (Tool-Assisted Speedrun)
물리가 결정론적이라(같은 입력 → 비트 단위로 같은 결과) 입력을 파일로 적으면 언제나 똑같이 재생된다. 셀레스테 TAS처럼 "틱 수, 누르고 있는 입력" 줄을 쌓는 텍스트 파일이다 (1틱 = 1/120초).

```
level level1          # 어느 레벨인지
   15                 # 15틱 동안 아무것도 안 누름
    1,B,R             # 부스트 오른쪽 (B가 있는 줄의 첫 틱에 한 번). 방향 U D L R, UR처럼 붙여도 됨
   40,G,500,350       # 로프: 새로 누른 첫 틱에 월드 좌표 (500,350) 쪽으로 발사, 40틱 유지
   30,G,I             # 로프 유지 + 감기 (풀기는 O)
   10                 # G가 빠진 첫 틱에 로프 해제
***                   # 중단점: 재생하다 여기서 멈춤
```
- 이미 G를 누르고 있는데 좌표를 다시 적으면 그 틱에 놓았다가 바로 다시 쏜다. `#` 뒤는 주석.

**게임에서**
| 키 | 동작 |
|---|---|
| F6 | 이 레벨의 TAS 재생 / 끄기 (`tas/<레벨>.tas`와 `tas/recordings/<레벨>-*.tas` 중 가장 최근에 고친 파일) |
| Space | 일시정지 / 계속 |
| . (마침표) | 일시정지 상태에서 1틱 진행 |
| Tab (누르고 있기) | 8배 빨리감기 |
| R | TAS 처음부터 |
| 파일 저장 | 게임이 바로 다시 읽어서 지금 틱(또는 `***` 중단점)까지 즉시 다시 계산하고 멈춘다. 에디터에서 숫자를 고치고 저장하면 결과가 바로 보인다 |
| F9 | (일반 플레이) 지금 시도를 `tas/recordings/<레벨>-rec-<시각>.tas`로 저장. 신기록을 내면 `<레벨>-best.tas`로 자동 저장 |

직접 실행: `dotnet run --project src/ZeroGRope.Game -- --tas tas/level1.tas`

**자동 탐색 (`tools/ZeroGRope.TasSearch`)**: 컴퓨터가 빠른 입력을 찾아 `.tas`로 저장한다. 입력을 "구간"(몇 틱 / 부스트 방향 / 로프: 유지·놓기·앵커에 걸기·16방향으로 쏘기 / 감기·풀기) 목록으로 놓고, 여러 스레드가 조금씩 바꿔 보며 더 빠른 것을 남긴다. 아직 못 깬 입력은 벽을 돌아가는 거리로 골에 얼마나 가까이 갔는지 비교한다. 저장 전에 파일을 다시 읽어 재생해서 같은 기록이 나오는지 확인한다.
```powershell
dotnet run --project tools/ZeroGRope.TasSearch -c Release -- levels/level1.json --seconds 60 --out tas/level1.tas
```
지금 들어 있는 TAS (각 60초 이하 탐색 결과, 더 돌리면 더 빨라질 수 있음):

| 레벨 | 기록 |
|---|---|
| level1 | 422틱 (3.517초) |
| level2 | 356틱 (2.967초) |
| level3 | 464틱 (3.867초) |

(감기 속도 285, 앵커 판정 반경 36, 같은 방향 부스트 1.5배, 윈치 출력 제한 400K, 최고 속력 3375 기준. TAS 속도를 보려면 `dotnet run --project tools/ZeroGRope.TasSearch -c Release -- --report tas/level1.tas`. 물리나 판정이 바뀌면 TAS도 다시 찾아야 한다. 탐색 도구는 이미 있는 TAS가 더 빠르거나 같으면 덮어쓰지 않는다.)

테스트(`TasTests`)가 `tas/*.tas`가 전부 자기 레벨을 죽지 않고 깨는지 확인한다. 레벨을 고쳐서 TAS가 더 이상 안 통하면 테스트가 알려준다.

```
ZeroGRope.sln
├─ src/ZeroGRope.Core/   순수 C# 물리·게임 로직 (FNA 참조 없음)
├─ src/ZeroGRope.Game/   FNA: 입력, 카메라, 렌더링, HUD, 튜닝 메뉴 (+ BitmapFont.cs 내장 폰트)
├─ tests/ZeroGRope.Tests xUnit (Core만 참조)
├─ tools/ZeroGRope.MapEditor  로컬 웹 맵 에디터 (http://localhost:5180)
├─ tools/ZeroGRope.TasSearch  TAS 자동 탐색 (콘솔)
├─ levels/level1~3.json  런타임 로드 (F5로 다시 읽기)
├─ tas/level1~3.tas      레벨별 TAS (tas/recordings/ = 내 플레이 녹화)
└─ lib/FNA               FNA git 서브모듈 / lib/fnalibs 네이티브 라이브러리 (직접 받아야 함)
```

## 1. 빌드·실행

### 준비물
- .NET SDK 8 이상. 프로젝트는 `net8.0`을 대상으로 하고, `RollForward=LatestMajor`라서 .NET 8 런타임이 없고 더 새 런타임만 있어도 실행된다.
- git

### FNA 받기 (서브모듈)
새로 clone할 때:
```powershell
git clone --recursive <이 저장소 주소>
```
이미 받은 폴더라면:
```powershell
git submodule update --init --recursive
```

### fnalibs 받기 (네이티브 DLL)
지금 FNA는 SDL3를 쓴다. 미리 빌드된 라이브러리는 GitHub Actions 아티팩트로만 배포되고, **받으려면 GitHub 로그인이 필요하다.**
1. https://github.com/FNA-XNA/fnalibs-dailies/actions 에서 가장 최근에 **성공한** "CI" 실행을 연다.
2. 페이지 아래쪽 Artifacts에서 **`fnalibs`** 를 받는다 (zip 파일).
3. 압축을 `lib/fnalibs/`에 푼다. 풀고 나면 `lib/fnalibs/x64/SDL3.dll`, `FNA3D.dll`, `FAudio.dll`, `libtheorafile.dll`이 있어야 한다.
   ```powershell
   Expand-Archive -Path "$env:USERPROFILE\Downloads\fnalibs.zip" -DestinationPath lib\fnalibs -Force
   ```
   빌드할 때 `lib/fnalibs/x64/*.dll`이 실행 파일 옆으로 자동 복사된다 (리눅스는 `lib64/*`).

### 빌드·실행·테스트
```powershell
dotnet build ZeroGRope.sln
```
```powershell
dotnet run --project src/ZeroGRope.Game
```
```powershell
dotnet test ZeroGRope.sln
```

### 맵 에디터
```powershell
dotnet run --project tools/ZeroGRope.MapEditor
```
실행하면 브라우저에서 http://localhost:5180 이 열린다 (이 PC에서만 접속 가능). 종료는 터미널에서 Ctrl+C.
- **맵 열기/고치기:** 위쪽 목록에서 `levels/*.json`을 고른다. 새 맵, 다른 이름으로 저장, 삭제도 된다. 삭제한 파일은 지워지지 않고 `levels/.trash/`로 옮겨진다.
- **도구:** 선택/이동(V), 벽(W, 드래그), 앵커(A), 부스트 픽업(P), 시작 위치(S), 골(G), 지우개(E). 벽을 선택하면 손잡이로 크기를 바꿀 수 있고, 오른쪽 패널에서 숫자·grapple·벽 종류를 고친다.
- **편집:** Ctrl+Z / Ctrl+Y 되돌리기, Ctrl+D 복제, Del 삭제, 방향키로 미세 이동, Ctrl+S 저장. 휠로 확대/축소하고 빈 곳을 드래그하면 화면이 움직인다.
- **저장하면 바로 플레이:** 게임이 켜져 있으면 저장하는 순간 게임이 그 맵으로 바뀐다 (`levels/` 폴더 감시). **▶ 게임에서 플레이** 버튼은 저장한 뒤 게임이 꺼져 있으면 그 맵으로 게임을 실행한다.
- 저장할 때 서버가 게임과 같은 로더(`LevelLoader.Validate`)로 검사하므로, 게임에서 못 읽는 맵은 저장되지 않는다.
- 게임 화면 폰트는 영문만 있으므로 이름/힌트는 영어로 쓴다 (한글은 ?로 보임. 에디터가 경고해 줌).

게임 쪽 레벨 키: **1~9** = 목록 순서, **[ / ]** = 이전/다음 맵, **F5** = 폴더 다시 읽기. (**F4**는 픽셀/벡터 화면 전환) 직접 실행할 때 `-- --level <파일이름>`을 붙이면 그 맵으로 시작한다.
```powershell
dotnet run --project src/ZeroGRope.Game -- --level level2
```

### Windows 스마트 앱 컨트롤
스마트 앱 컨트롤이 켜져 있으면 직접 빌드한(서명 없는) `ZeroGRope.exe`/`ZeroGRope.dll`이 차단되어 게임이 실행되지 않는다 ("애플리케이션 제어 정책에서 이 파일을 차단했습니다"). `dotnet test`는 이 상태에서도 돌아간다. 게임을 실행하려면 스마트 앱 컨트롤이 꺼진 PC에서 돌리거나, 신뢰받는 인증서로 코드 서명을 해야 한다.

### 파일 위치
- 레벨: 소스 트리의 `levels/*.json` (`ZeroGRope.sln`을 찾아서 씀). 고친 뒤 게임에서 **F5**를 누르면 반영된다.
- 설정: **F3**을 누르면 `config.json`이 `ZeroGRope.sln` 옆에 저장된다. 시작할 때 파일이 있으면 읽는다.
- 최고 기록: `%LOCALAPPDATA%\ZeroGRope\best.json`

## 2. `dotnet test` 결과
```
통과!  - 실패: 0, 통과: 22, 건너뜀: 0, 전체: 22 - ZeroGRope.Tests.dll (net8.0)
```
명세 14장의 18개 테스트가 전부 통과했다. 5번은 강성 0.5 / 0.95 / 0.01 세 경우를 따로 돌린다. 여기에 같은 방향 부스트 규칙 테스트 2개(7b, 7c)를 더해서 테스트 실행 수는 22건이다.

## 3. `// ASSUMPTION:` 목록
| 위치 | 내용 |
|---|---|
| `Core/GameState.cs` Kill | 사망하면 레벨 처음부터 재시작하고 타이머도 리셋 (index.html과 같음) |
| `Core/GameState.cs` Step | 부스트가 꽉 차 있으면 픽업을 먹지 않고 남겨둠 |
| `Core/GameState.cs` BestKey | best.json 키는 레벨 파일 이름 (`level1`, `my-map`…). 파일이 없는 레벨은 목록 순서/이름 |
| `Core/GameState.cs` DoBoost | 같은 방향 부스트: 결과 속력은 최소 boostPower이고, 방향은 부스트 방향으로 맞춘다. add 모드에는 적용하지 않는다 |
| `Core/Physics.cs` CastRope | grapple이 아닌 벽은 로프를 막는다 |
| `Core/Config.cs` PickupRadius | 픽업 판정 반경은 index.html의 하드코딩 값 14 |
| `Core/LevelLoader.cs` | start가 없으면 bounds 중앙, goal이 없으면 (0,0,r40), borderGrapple 기본값은 true |
| `Game/ZeroGRopeGame.cs` FindRootDir | levels/와 config.json은 소스 트리 루트 우선, 없으면 exe 옆 |
| `Game/ZeroGRopeGame.cs` BestPath | "사용자 저장 폴더" = `%LOCALAPPDATA%/ZeroGRope` |
| `Game/ZeroGRopeGame.cs` ReadInput | 입력은 렌더 프레임마다 폴링해서 누름/뗌 경계를 만든다. 한 프레임 안에 눌렀다 뗀 입력은 놓칠 수 있고, 마우스 버튼은 창 안에서만 받는다 |
| `Game/TuningMenu.cs` | 항목 범위와 한 칸 크기는 index.html 슬라이더와 같다. stiffness는 로그 슬라이더 0..1000에서 한 칸 10 (Shift 100) |

## 4. `index.html`과 다르게 동작하는 부분
물리(서브스텝, 로프, 충돌, 부스트, 타이머, 픽업, 골, 경계)는 연산 순서까지 index.html과 같게 옮겼다. 다른 점은 플랫폼과 명세 때문에 생긴 것뿐이다.
1. **입력 수집:** 브라우저는 키·마우스 이벤트가 오는 즉시 큐에 넣지만, FNA에는 이벤트 콜백이 없어서 매 프레임 상태를 폴링해 경계를 만든다. 틱 경계에서 처리하는 건 같다.
2. **시작 오버레이 없음:** index.html의 "클릭해서 시작" 화면은 없고 바로 시작한다 (메뉴 금지 + 브라우저 포커스용이었음).
3. **텍스트:** HUD·힌트는 영어 대문자로 쓰고 내장 5×7 비트맵 폰트로 그린다. 레벨 이름과 힌트도 영어로 바꿨다.
4. **속도 표시:** index.html은 선만 그리지만, 명세 3장("화살표로 표시")에 따라 끝에 화살촉을 붙였다.
5. **추가 키 (명세 요구):** F3 설정 저장, F5 레벨 다시 읽기, Esc 종료. 튜닝은 DOM 슬라이더 대신 게임 안 텍스트 메뉴로 하고, 화살표 키만 쓴다.
6. **최고 기록 저장:** localStorage 대신 `best.json`.
7. **같은 방향 부스트 (명세 이후 추가 요청):** set 모드에서 진행 방향과 같은 방향(±`boostSameDirAngle` = 22.5° 이내)으로 부스트하면 속도를 `boostPower`로 덮어쓰지 않고 `현재 속력 × boostSameDirMultiplier`(기본 1.5배, 최소 boostPower)로 만든다. 1.0으로 두면 꺼진다. 튜닝 메뉴 항목 이름은 `sameDirBoostMult`다. index.html에는 없는 규칙이다.
8. **감기 속도 (명세 이후 추가 요청):** 감기와 풀기 속도를 나눴다. 감기(`ReelSpeed`)는 명세의 300에서 5% 느린 **285**, 풀기(`ReelOutSpeed`)는 300 그대로. 튜닝 메뉴에서는 `reelInSpeed` / `reelOutSpeed` (5 단위). 이 때문에 테스트 3번은 반지름이 정확히 100이 아니라 100 바로 아래(틱당 2.375씩 줄어서 97.875)에서 멈추고, 그 반지름 기준으로 각운동량 보존(접선 속도 비 = 200 / r, ±1.5%)을 확인한다.
9. **앵커 판정 반경 (명세 이후 추가 요청):** 로프가 앵커에 걸리는 원의 반지름을 명세의 18에서 **36**으로 2배(넓이 4배) 키웠다 (`AnchorHitRadius`). 게임과 맵 에디터 모두 앵커 둘레의 원이 이 판정 크기대로 그려진다. 사거리(400)는 원의 가장자리까지로 재므로, 앵커 중심이 최대 436까지 떨어져 있어도 걸린다 (index.html과 같은 방식, 원이 커진 만큼 늘어남). 로프 걸림 벽(grapple)의 판정은 그대로다.
10. **윈치 출력 제한 (명세 이후 추가 요청):** 줄을 감으면 각운동량 보존 때문에 반지름이 줄어든 만큼 빨라진다(400 → 40이면 10배). 이게 너무 세서, 감는 모터에 최대 출력 `ReelPower`(기본 400,000)를 두었다. 장력(≈ 접선 속도² / 반지름) × 감는 속도가 이 값을 넘으면 감는 속도를 줄인다 → 감기로 얻는 운동에너지가 초당 400,000 이하. 멈춘 상태나 느리게 돌 때는 지금과 똑같이 감기고, 빠르고 짧게 돌수록 감기가 느려져 가속이 점점 둔해진다. 튜닝 메뉴 `reelPower` (0 = 제한 없음). 물리 자체(각운동량 보존)는 그대로다.
11. **최고 속력 (명세 이후 추가 요청):** 기본 0(무제한)이던 `MaxSpeed`를 **3375**로 정했다. "아주 뛰어난 사람이 화면에 새로 보인 것에 반응해 조작할 수 있는 속도"로 계산한 값이다.
    - 보이는 앞쪽 거리(최악, 위·아래로 날 때): 기준 화면 1600×900에서 최대 줌아웃 0.5 → 화면 가운데에서 위아래 **900** + 카메라 앞보기 최대 **450** = **1350**
    - 아주 뛰어난 사람의 대응 시간: 단순 시각 반응 **0.15초**(최상위 e스포츠 선수 수준) + 갈 곳 고르기 **0.10초** + 마우스로 조준해 클릭 **0.15초** = **0.40초**
    - 1350 ÷ 0.40 = **3375** → 화면 끝에서 나타난 장애물에 닿기까지 항상 0.4초 이상 남는다. 옆으로 날 때는 더 멀리 보이므로 여유가 더 있다.
    - 상수는 `Config.HumanVisibleAhead`, `Config.EliteResponseTime`. 튜닝 메뉴 `maxSpeed`로 바꿀 수 있다.
12. **테스트 3번 측정 시점:** 감기를 멈추면 안쪽으로 감기던 속도(−reelSpeed)가 그대로 남아서 줄이 느슨해진다 (index.html도 같음). 윈치 출력 제한 때문에 감는 도중에도 잠깐씩 느슨할 수 있어서, 줄 길이가 아니라 실제 거리 r 기준으로 각운동량 보존(접선 속도 비 = 200 / r)을 확인한다.
