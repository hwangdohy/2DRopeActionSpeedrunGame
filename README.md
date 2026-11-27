# Zero-G Rope — FNA(C#) 이동 프로토타입

`zero-g-rope-prototype-spec.md`대로 `index.html`의 물리·조작을 C#/FNA로 옮긴 그레이박스 프로토타입이다.
지금까지 어떻게 만들었는지와 앞으로의 방향은 [docs/OVERVIEW.md](docs/OVERVIEW.md)에 정리했다.

## 스크린샷

**게임** — 레벨 1에서 앵커에 로프를 걸고 감으면서 도는 장면 (주황 화살표 = 속도)

![게임 화면](docs/images/game.png)

**맵 에디터** — 레벨 2 편집 화면 (빨간 벽 = 즉사, 점선 원 = 앵커 로프 사거리)

![맵 에디터 화면](docs/images/map-editor.png)

> 스크린샷 다시 찍기: 게임은 `dotnet run --project src/ZeroGRope.Game -- --level level1 --capture docs/images/game.png --capture-tick 115` (정해진 입력을 재생하고 그 틱의 화면을 PNG로 저장한 뒤 종료), 에디터는 실행 중인 에디터 페이지를 캡처한다.

```
ZeroGRope.sln
├─ src/ZeroGRope.Core/   순수 C# 물리·게임 로직 (FNA 참조 없음)
├─ src/ZeroGRope.Game/   FNA: 입력, 카메라, 렌더링, HUD, 튜닝 메뉴 (+ BitmapFont.cs 내장 폰트)
├─ tests/ZeroGRope.Tests xUnit (Core만 참조)
├─ tools/ZeroGRope.MapEditor  로컬 웹 맵 에디터 (http://localhost:5180)
├─ levels/level1~3.json  런타임 로드 (F5로 다시 읽기)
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

게임 쪽 레벨 키: **1~9** = 목록 순서, **[ / ]** = 이전/다음 맵, **F5** = 폴더 다시 읽기. 직접 실행할 때 `-- --level <파일이름>`을 붙이면 그 맵으로 시작한다.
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
7. **같은 방향 부스트 (명세 이후 추가 요청):** set 모드에서 진행 방향과 같은 방향(±`boostSameDirAngle` = 22.5° 이내)으로 부스트하면 속도를 `boostPower`로 덮어쓰지 않고 `현재 속력 × boostSameDirMultiplier`(기본 2배, 최소 boostPower)로 만든다. 1.0으로 두면 꺼진다. 튜닝 메뉴 항목 이름은 `sameDirBoostMult`다. index.html에는 없는 규칙이다.
8. **테스트 3번 측정 시점:** 감기를 멈추면 안쪽으로 감기던 속도(−reelSpeed)가 그대로 남아서 줄이 느슨해진다 (index.html도 같음). 그래서 감기가 끝난 순간(r = 100, 팽팽)에 접선 속도를 잰다. 물리는 바꾸지 않았다.
