using System.Text.Json;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>사용자 저장 폴더의 best.json (레벨별 최고 기록 틱 수). 읽기/쓰기 실패는 무시.</summary>
sealed class JsonBestStore : IBestStore
{
    readonly string _path;
    readonly Dictionary<string, long> _data = new();

    public JsonBestStore(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
                foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, long>>(File.ReadAllText(path)) ?? new())
                    _data[k] = v;
        }
        catch { /* 손상된 파일이면 빈 기록으로 시작 */ }
    }

    public long? Get(string key) => _data.TryGetValue(key, out var v) ? v : null;

    public void Set(string key, long ticks)
    {
        _data[key] = ticks;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(_data, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* 저장 실패해도 게임은 계속 */ }
    }
}

public sealed partial class ZeroGRopeGame : Microsoft.Xna.Framework.Game
{
    static readonly Color Bg = Palette.Background;
    readonly Sky _sky = new();

    readonly GraphicsDeviceManager _gdm;
    SpriteBatch _sb = null!;
    Draw2D _d = null!;
    readonly Camera _cam = new();
    readonly Hud _hud = new();
    readonly TuningMenu _menu = new();
    readonly Effects _fx = new();
    RenderTarget2D? _pixelTarget;   // 픽셀 모드: 저해상도로 그린 뒤 정수 배율로 확대

    GameState _state = null!;
    readonly string _rootDir;       // levels/ 와 config.json 이 있는 폴더
    readonly List<string> _levelFiles = new();
    readonly string? _startLevelId; // --level <파일이름>

    // ---- 스크린샷 모드 (--capture <png>): 정해진 입력을 재생하고 한 프레임을 PNG로 저장한 뒤 종료 (README용)
    readonly string? _capturePath;
    readonly int _captureTick = 110;
    List<InputFrame>? _demo;
    bool _captureNow;

    // ---- 레벨 파일 감시 (맵 에디터에서 저장하면 바로 반영)
    FileSystemWatcher? _watcher;
    readonly object _watchLock = new();
    string? _watchChangedId;        // 마지막으로 저장/생성된 파일 (확장자 제외)
    bool _watchPending;
    double _watchQuiet;             // 이벤트가 몰려올 때 잠깐 기다렸다 한 번만 처리

    // ---- 입력
    readonly List<InputEvent> _queue = new();
    KeyboardState _prevKb;
    MouseState _prevMouse;
    bool _ropeHeld, _reelIn, _reelOut, _wasActive = true;
    bool _showDebug;

    // ---- 시간
    double _acc;
    double _fps = 60, _fpsAcc, _secAcc;
    int _fpsN, _stepCount, _stepsLastSec;

    public ZeroGRopeGame(string[] args)
    {
        int li = Array.IndexOf(args, "--level");
        if (li >= 0 && li + 1 < args.Length) _startLevelId = args[li + 1];
        int ci = Array.IndexOf(args, "--capture");
        if (ci >= 0 && ci + 1 < args.Length) _capturePath = Path.GetFullPath(args[ci + 1]);
        if (args.Contains("--smooth")) _cam.PixelMode = false;
        int tai = Array.IndexOf(args, "--tas");
        if (tai >= 0 && tai + 1 < args.Length) _tasArgPath = Path.GetFullPath(args[tai + 1]);
        _showcaseArg = args.Contains("--tas-showcase");
        _exitWhenDone = args.Contains("--exit-when-done");
        int ssi = Array.IndexOf(args, "--start-signal");
        if (ssi >= 0 && ssi + 1 < args.Length) _startSignal = Path.GetFullPath(args[ssi + 1]);
        int sdi = Array.IndexOf(args, "--start-delay");
        if (sdi >= 0 && sdi + 1 < args.Length && double.TryParse(args[sdi + 1], System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture, out var sd)) _startDelay = Math.Max(0, sd);
        int ti = Array.IndexOf(args, "--capture-tick");
        if (ti >= 0 && ti + 1 < args.Length && int.TryParse(args[ti + 1], out var t)) _captureTick = t;
        _gdm = new GraphicsDeviceManager(this)
        {
            PreferredBackBufferWidth = 1600,
            PreferredBackBufferHeight = 900,
            SynchronizeWithVerticalRetrace = true,
        };
        IsFixedTimeStep = false;       // 물리는 직접 누산기로 120Hz
        IsMouseVisible = true;
        Window.AllowUserResizing = true;
        Window.Title = "Zero-G Rope - movement prototype";
        _rootDir = FindRootDir();
    }

    /// <summary>
    /// ZeroGRope.sln이 있는 상위 폴더(소스 트리)를 우선 사용 → levels/*.json을 고치고 F5로 바로 반영.
    /// 없으면 실행 파일 옆 (빌드 시 복사된 levels/).
    /// </summary>
    // ASSUMPTION: levels/와 config.json은 소스 트리 루트(ZeroGRope.sln 옆)를 우선 쓴다. 배포본이면 exe 옆.
    static string FindRootDir()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ZeroGRope.sln")) && Directory.Exists(Path.Combine(dir.FullName, "levels")))
                return dir.FullName;
        return AppContext.BaseDirectory;
    }

    string ConfigPath => Path.Combine(_rootDir, "config.json");

    // ASSUMPTION: "사용자 저장 폴더" = %LOCALAPPDATA%/ZeroGRope (리눅스는 ~/.local/share/ZeroGRope).
    static string BestPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ZeroGRope", "best.json");

    protected override void Initialize()
    {
        base.Initialize();

        // FNA는 Windows에서 창이 포커스를 잃으면 최소화하도록 SDL 힌트를 켠다.
        // 창 모드 게임이라 다른 창·모니터를 클릭할 때마다 최소화되면 불편하고 OBS 창 캡처도 안 되므로 끈다.
        // 포커스를 잃을 때의 입력 처리(로프 해제, 홀드 초기화)는 Update에서 따로 한다.
        try
        {
            SDL3.SDL.SDL_SetHintWithPriority(SDL3.SDL.SDL_HINT_VIDEO_MINIMIZE_ON_FOCUS_LOSS, "0",
                                             SDL3.SDL.SDL_HintPriority.SDL_HINT_OVERRIDE);
        }
        catch { /* SDL2 백엔드 등: 기본 동작 유지 */ }

        var cfg = new Config();
        string? cfgMsg = null;
        try { if (File.Exists(ConfigPath)) { cfg = Config.FromJson(File.ReadAllText(ConfigPath)); cfgMsg = "CONFIG LOADED"; } }
        catch (Exception e) { cfgMsg = "CONFIG.JSON ERROR: " + e.Message; }

        var (levels, lvlErr) = ScanLevels();
        // 스크린샷 모드는 개인 기록을 읽지도 쓰지도 않는다
        _state = new GameState(cfg, levels, _capturePath != null ? null : new JsonBestStore(BestPath));
        if (_startLevelId != null)
        {
            int si = _state.Levels.FindIndex(l => string.Equals(l.Id, _startLevelId, StringComparison.OrdinalIgnoreCase));
            if (si >= 0) _state.LoadLevel(si);
            else lvlErr ??= "NO LEVEL NAMED " + _startLevelId;
        }
        if (_capturePath != null) _demo = _tasArgPath != null ? TasFramesForCapture(_tasArgPath) : BuildDemo();
        else
        {
            StartWatcher();
            StartTasWatcher();
            if (_showcaseArg) ShowcaseBegin();
            else if (_tasArgPath != null) TasStart(_tasArgPath);
        }
        UpdateViewSize();
        _cam.Snap(_state.Player.Pos);
        _prevKb = Keyboard.GetState();
        _prevMouse = Mouse.GetState();

        if (lvlErr != null) _hud.Flash("LEVEL LOAD ERROR - " + lvlErr, error: true, seconds: 8);
        else if (cfgMsg != null) _hud.Flash(cfgMsg, error: cfgMsg.Contains("ERROR"));
    }

    string LevelsDir => Path.Combine(_rootDir, "levels");

    /// <summary>levels/*.json 전부 읽기 (파일 이름 순). _levelFiles도 갱신. 마지막 오류 메시지를 같이 돌려준다.</summary>
    (List<Level> levels, string? error) ScanLevels()
    {
        _levelFiles.Clear();
        if (Directory.Exists(LevelsDir))
            _levelFiles.AddRange(Directory.GetFiles(LevelsDir, "*.json").OrderBy(f => f, StringComparer.OrdinalIgnoreCase));
        var levels = new List<Level>();
        string? err = null;
        foreach (var f in _levelFiles)
        {
            try { levels.Add(LevelLoader.Load(f)); }
            catch (Exception e)
            {
                var el = ErrorLevel(Path.GetFileName(f));
                el.Id = Path.GetFileNameWithoutExtension(f);
                levels.Add(el);
                err = $"{Path.GetFileName(f)}: {e.Message}";
            }
        }
        if (levels.Count == 0) { levels.Add(ErrorLevel("levels/*.json")); err = "NO LEVEL FILES IN " + LevelsDir; }
        return (levels, err);
    }

    void StartWatcher()
    {
        if (!Directory.Exists(LevelsDir)) return;
        try
        {
            _watcher = new FileSystemWatcher(LevelsDir, "*.json")
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                IncludeSubdirectories = false,
            };
            void OnSaved(string? name)
            {
                lock (_watchLock)
                {
                    _watchPending = true;
                    _watchQuiet = 0.2;
                    if (name != null && name.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                        _watchChangedId = Path.GetFileNameWithoutExtension(name);
                }
            }
            _watcher.Changed += (_, e) => OnSaved(e.Name);
            _watcher.Created += (_, e) => OnSaved(e.Name);
            _watcher.Renamed += (_, e) => OnSaved(e.Name);
            _watcher.Deleted += (_, _) => OnSaved(null);
            _watcher.EnableRaisingEvents = true;
        }
        catch { _watcher = null; /* 감시 실패해도 F5로 다시 읽을 수 있다 */ }
    }

    /// <summary>
    /// 레벨 폴더 변경 처리 (메인 스레드). 저장된 파일이 있으면 그 레벨로 바로 전환 (에디터 → 플레이),
    /// 삭제/다른 변경이면 목록만 갱신하고 지금 플레이는 유지.
    /// </summary>
    void ProcessWatcher(double dt)
    {
        string? changedId;
        lock (_watchLock)
        {
            if (!_watchPending) return;
            _watchQuiet -= dt;
            if (_watchQuiet > 0) return;
            _watchPending = false;
            changedId = _watchChangedId;
            _watchChangedId = null;
        }
        RescanLevels(changedId, switchToChanged: true);
    }

    /// <summary>폴더를 다시 읽는다. switchToChanged면 changedId 레벨을 새로 로드해서 전환.</summary>
    void RescanLevels(string? changedId, bool switchToChanged)
    {
        string currentId = _state.Level.Id;
        var (levels, err) = ScanLevels();
        int changedIdx = changedId == null ? -1 : levels.FindIndex(l => string.Equals(l.Id, changedId, StringComparison.OrdinalIgnoreCase));
        int currentIdx = levels.FindIndex(l => string.Equals(l.Id, currentId, StringComparison.OrdinalIgnoreCase));

        Console.WriteLine($"[levels] rescan: {levels.Count} files, changed={changedId ?? "-"}, current={currentId}");
        if (switchToChanged && changedIdx >= 0)
        {
            Console.WriteLine($"[levels] switched to {changedId} ({changedIdx + 1}/{levels.Count})");
            _state.ReplaceLevelList(levels, changedIdx);
            _queue.Clear();
            _state.LoadLevel(changedIdx);
            if (err != null && levels[changedIdx].Name.StartsWith("LOAD ERROR"))
                _hud.Flash("LOAD ERROR - " + err, error: true, seconds: 6);
            else
                _hud.Flash($"LOADED {changedId}.json ({changedIdx + 1}/{levels.Count})");
            return;
        }
        if (currentIdx >= 0)
        {
            // 지금 레벨은 그대로 두고 목록만 갱신 (진행 중인 런을 끊지 않음)
            _state.ReplaceLevelList(levels, currentIdx);
            _hud.Flash($"LEVEL LIST UPDATED ({levels.Count} LEVELS)");
        }
        else
        {
            // 지금 레벨 파일이 사라졌으면 첫 레벨로
            _state.ReplaceLevelList(levels, -1);
            _queue.Clear();
            _state.LoadLevel(0);
            _hud.Flash($"{currentId}.json REMOVED - LOADED {levels[0].Id}", error: true);
        }
        if (err != null) _hud.Flash("LEVEL LOAD ERROR - " + err, error: true, seconds: 6);
    }

    /// <summary>JSON 로드 실패 시 대신 넣는 빈 레벨 (게임이 죽지 않게).</summary>
    static Level ErrorLevel(string name)
    {
        var b = new Rect(0, 0, 1600, 900);
        return new Level
        {
            Name = "LOAD ERROR: " + name, Hint = "FIX THE JSON AND PRESS F5",
            Bounds = b, Start = new Vec2d(800, 450), Goal = new Goal(-10000, -10000, 1),
            Walls = Level.CreateBorder(b, true),
        };
    }

    protected override void LoadContent()
    {
        _sb = new SpriteBatch(GraphicsDevice);
        _d = new Draw2D(GraphicsDevice, _sb);
    }

    protected override void UnloadContent()
    {
        _watcher?.Dispose();
        _tasWatcher?.Dispose();
        _pixelTarget?.Dispose();
        _sky.Dispose();
        _d?.Dispose();
        _sb?.Dispose();
    }

    void UpdateViewSize()
    {
        var pp = GraphicsDevice.PresentationParameters;
        _cam.ViewW = Math.Max(1, pp.BackBufferWidth);
        _cam.ViewH = Math.Max(1, pp.BackBufferHeight);
    }

    // =================================================================
    // 입력
    // =================================================================
    static bool Pressed(KeyboardState kb, KeyboardState prev, Keys k) => kb.IsKeyDown(k) && prev.IsKeyUp(k);

    void ReleaseAllHolds()
    {
        _reelIn = false; _reelOut = false;
        if (_ropeHeld) { _ropeHeld = false; _queue.Add(InputEvent.ReleaseRope()); }
    }

    // ASSUMPTION: 입력은 렌더 프레임마다 폴링해서 누름/뗌 경계를 이벤트로 만든다 (FNA엔 이벤트 콜백이 없음).
    // 한 프레임 안에 눌렀다 뗀 입력은 놓칠 수 있다. 마우스 버튼 누름은 창 안에서만 받는다.
    void ReadInput(double dt)
    {
        var kb = Keyboard.GetState();
        var ms = Mouse.GetState();

        if (!ReadGlobalKeys(kb, dt)) return;
        if (_tas.Active) { _prevKb = kb; _prevMouse = ms; return; } // TAS 재생 중엔 TAS 키만 (TasMode.cs)

        // 홀드: Ctrl(좌/우) = 풀기
        _reelOut = kb.IsKeyDown(Keys.LeftControl) || kb.IsKeyDown(Keys.RightControl);
        bool ctrl = _reelOut;

        // 부스트: Shift를 누르는 순간, 그때의 WASD 방향 (키 반복은 폴링이라 자연히 무시됨)
        if (Pressed(kb, _prevKb, Keys.LeftShift) || Pressed(kb, _prevKb, Keys.RightShift))
            _queue.Add(InputEvent.Boost(kb.IsKeyDown(Keys.W), kb.IsKeyDown(Keys.A), kb.IsKeyDown(Keys.S), kb.IsKeyDown(Keys.D)));

        if (Pressed(kb, _prevKb, Keys.R)) _queue.Add(InputEvent.Restart());
        // 레벨 선택: 1~9 = 목록 순서, [ / ] = 이전/다음 (맵이 9개보다 많아도 넘길 수 있게)
        for (int i = 0; i < 9; i++)
            if (Pressed(kb, _prevKb, Keys.D1 + i) && i < _state.Levels.Count) _queue.Add(InputEvent.Level(i));
        int n = _state.Levels.Count;
        if (n > 0 && Pressed(kb, _prevKb, Keys.OemOpenBrackets))
            _queue.Add(InputEvent.Level(_state.LevelIndex < 0 ? 0 : (_state.LevelIndex - 1 + n) % n));
        if (n > 0 && Pressed(kb, _prevKb, Keys.OemCloseBrackets))
            _queue.Add(InputEvent.Level(_state.LevelIndex < 0 ? 0 : (_state.LevelIndex + 1) % n));

        // 마우스 (창 안에서만 버튼 누름을 받는다)
        bool inWindow = ms.X >= 0 && ms.Y >= 0 && ms.X < _cam.ViewW && ms.Y < _cam.ViewH;
        bool lDown = ms.LeftButton == ButtonState.Pressed, lPrev = _prevMouse.LeftButton == ButtonState.Pressed;
        bool rDown = ms.RightButton == ButtonState.Pressed, rPrev = _prevMouse.RightButton == ButtonState.Pressed;

        if (lDown && !lPrev && inWindow)
        {
            // Mac 대응: Ctrl+좌클릭은 감기 (로프 발사 아님)
            if (ctrl) _reelIn = true;
            else
            {
                var w = _cam.ScreenToWorld(ms.X, ms.Y);
                _queue.Add(InputEvent.FireRope(w.X, w.Y));
                _ropeHeld = true;
            }
        }
        if (rDown && !rPrev && inWindow) _reelIn = true;
        // index.html과 같게: 좌/우 어느 버튼이든 떼면 감기 해제
        if ((!lDown && lPrev) || (!rDown && rPrev)) _reelIn = false;
        if (!lDown && lPrev && _ropeHeld) { _ropeHeld = false; _queue.Add(InputEvent.ReleaseRope()); }

        _prevKb = kb;
        _prevMouse = ms;
    }

    /// <summary>게임·TAS 모드 공통 키 (Esc, F1~F6, F9, 튜닝 메뉴). 종료하면 false.</summary>
    bool ReadGlobalKeys(KeyboardState kb, double dt)
    {
        if (Pressed(kb, _prevKb, Keys.Escape)) { Exit(); return false; }
        if (Pressed(kb, _prevKb, Keys.F1)) _showDebug = !_showDebug;
        if (Pressed(kb, _prevKb, Keys.F2)) _menu.Open = !_menu.Open;
        if (Pressed(kb, _prevKb, Keys.F3)) SaveConfig();
        if (Pressed(kb, _prevKb, Keys.F4))
        {
            _cam.PixelMode = !_cam.PixelMode;
            _hud.Flash(_cam.PixelMode ? "PIXEL MODE" : "SMOOTH (VECTOR) MODE");
        }
        if (Pressed(kb, _prevKb, Keys.F5)) ReloadCurrentLevel();
        if (Pressed(kb, _prevKb, Keys.F6)) { if (_tas.Active) TasStop(); else TasStartLatest(); }
        if (Pressed(kb, _prevKb, Keys.F9) && !_tas.Active) SaveRecording(manual: true);
        if (_tas.Active) TasKeys(kb);
        _menu.Update(kb, _prevKb, dt, _state.Config);
        return true;
    }

    void SaveConfig()
    {
        try { File.WriteAllText(ConfigPath, _state.Config.ToJson()); _hud.Flash("CONFIG SAVED: " + ConfigPath); }
        catch (Exception e) { _hud.Flash("CONFIG SAVE FAILED: " + e.Message, error: true); }
    }

    /// <summary>F5: 레벨 폴더를 다시 읽고(새 파일/삭제 반영) 현재 레벨을 새로 로드.</summary>
    void ReloadCurrentLevel()
    {
        if (string.IsNullOrEmpty(_state.Level.Id)) { _hud.Flash("NO LEVEL FILE TO RELOAD", error: true); return; }
        RescanLevels(_state.Level.Id, switchToChanged: true);
    }

    // =================================================================
    // 루프
    // =================================================================
    /// <summary>스크린샷용 입력: 가장 가까운 앵커에 로프를 걸고 잠깐 감아서 휘두르는 장면.</summary>
    List<InputFrame> BuildDemo()
    {
        var p = _state.Player.Pos;
        var anchor = _state.Level.Anchors.OrderBy(a => (a - p).Length).FirstOrDefault(p + new Vec2d(300, -150));
        // 로프를 건 다음 아래로 부스트 → 줄이 바로 팽팽해져서 원을 그림 → 감아서 가속
        var frames = new List<InputFrame>
        {
            new() { Events = new[] { InputEvent.FireRope(anchor.X, anchor.Y) } },
            new() { Events = new[] { InputEvent.Boost(false, false, true, false) } },
        };
        for (int i = 2; i < 30; i++) frames.Add(InputFrame.Empty);
        for (int i = 0; i < 90; i++) frames.Add(new InputFrame { ReelIn = true });
        return frames;
    }

    /// <summary>스크린샷 모드: 실제 시간 대신 프레임마다 정확히 1틱씩 진행 (결과가 항상 같게).</summary>
    void UpdateCapture()
    {
        UpdateViewSize();
        double dt = 1.0 / _state.Config.PhysicsHz;
        long t = _state.Tick;
        StepWithEffects(t < _demo!.Count ? _demo[(int)t] : InputFrame.Empty);
        if (_tas.Active)
        {
            _tas.Index = (int)_state.Tick;
            if (_state.Finished) _tas.FinishedAt ??= _state.FinishTicks;
        }
        _state.UpdateEffects(dt);
        _hud.Update(dt);
        _cam.Update(dt, _state.Player.Pos, _state.Player.Vel, _state.Config);
        _fx.Update(dt, _state, _cam.PixelMode, _cam);
        if (_state.Tick >= _captureTick) _captureNow = true;
    }

    void SaveCapture()
    {
        int w = GraphicsDevice.PresentationParameters.BackBufferWidth, h = GraphicsDevice.PresentationParameters.BackBufferHeight;
        var data = new Color[w * h];
        GraphicsDevice.GetBackBufferData(data);
        for (int i = 0; i < data.Length; i++) data[i].A = 255; // 백버퍼 알파가 PNG 투명도로 새지 않게
        using var tex = new Texture2D(GraphicsDevice, w, h);
        tex.SetData(data);
        Directory.CreateDirectory(Path.GetDirectoryName(_capturePath!)!);
        using (var fs = File.Create(_capturePath!)) tex.SaveAsPng(fs, w, h);
        Console.WriteLine($"[capture] saved {_capturePath} ({w}x{h}, tick {_state.Tick})");
        Exit();
    }

    protected override void Update(GameTime gameTime)
    {
        if (_demo != null) { UpdateCapture(); base.Update(gameTime); return; }
        double dt = gameTime.ElapsedGameTime.TotalSeconds;
        if (dt > 0.25) dt = 0.25;   // 프레임이 밀리면 최대 0.25초까지만 따라잡음
        if (dt < 0) dt = 0;

        _fpsAcc += dt; _fpsN++; _secAcc += dt;
        if (_fpsAcc > 0.5) { _fps = _fpsN / _fpsAcc; _fpsAcc = 0; _fpsN = 0; }
        if (_secAcc >= 1) { _stepsLastSec = _stepCount; _stepCount = 0; _secAcc = 0; }

        UpdateViewSize();

        // 포커스를 잃는 순간 로프 해제 + 홀드 초기화
        if (!IsActive && _wasActive) ReleaseAllHolds();
        if (IsActive && !_wasActive) { _prevKb = Keyboard.GetState(); _prevMouse = Mouse.GetState(); }
        _wasActive = IsActive;
        if (IsActive) ReadInput(dt);
        ProcessWatcher(dt);
        TasProcessWatcher();

        double step = 1.0 / _state.Config.PhysicsHz;
        if (_tas.Active)
        {
            // TAS 재생: 파일의 입력을 틱마다 넣는다 (일시정지·한 틱씩·빨리감기)
            ShowcaseUpdate(dt);
            _stepCount += TasAdvance(dt, step);
        }
        else
        {
            // 고정 타임스텝 물리. 큐에 쌓인 이벤트는 다음 틱 시작에 처리.
            _acc += dt;
            while (_acc >= step)
            {
                var frame = new InputFrame { ReelIn = _reelIn, ReelOut = _reelOut, Events = _queue.ToArray() };
                _queue.Clear();
                StepWithEffects(frame, record: true);
                _acc -= step;
                _stepCount++;
            }
        }

        _state.UpdateEffects(dt);
        _hud.Update(dt);
        _cam.Update(dt, _state.Player.Pos, _state.Player.Vel, _state.Config);
        _fx.Update(dt, _state, _cam.PixelMode, _cam);

        base.Update(gameTime);
    }

    /// <summary>물리 1틱 + 틱 전후를 비교해서 연출 사건 감지 (물리에는 영향 없음).</summary>
    void StepWithEffects(InputFrame frame, bool record = false)
    {
        var before = Effects.Take(_state);
        _state.Step(frame);
        _fx.AfterTick(_state, before);
        if (record) RecordStep(frame, before.Gen, before.Finished);
    }

    protected override void Draw(GameTime gameTime)
    {
        UpdateViewSize();
        int W = _cam.ViewW, H = _cam.ViewH;

        if (_cam.PixelMode)
        {
            // 1) 저해상도 타깃에 월드를 아트 픽셀 단위로 그린다
            var (artW, artH, ox, oy, bx, by) = _cam.PixelLayout();
            if (_pixelTarget == null || _pixelTarget.Width < W + 2 || _pixelTarget.Height < H + 2)
            {
                _pixelTarget?.Dispose();
                _pixelTarget = new RenderTarget2D(GraphicsDevice, W + 2, H + 2);
            }
            artW = Math.Min(artW, _pixelTarget.Width); artH = Math.Min(artH, _pixelTarget.Height);
            GraphicsDevice.SetRenderTarget(_pixelTarget);
            GraphicsDevice.Clear(Color.Transparent); // 하늘은 화면에 따로 그리고 그 위에 겹친다
            GraphicsDevice.Viewport = new Viewport(0, 0, artW, artH);
            float inv = (float)(1 / Camera.PixelWorld);
            var toArt = Matrix.CreateTranslation((float)-ox, (float)-oy, 0) * Matrix.CreateScale(inv, inv, 1);
            _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                      DepthStencilState.None, RasterizerState.CullNone, null, toArt);
            DrawWorld(ox, oy, ox + artW * Camera.PixelWorld, oy + artH * Camera.PixelWorld, true, (float)Camera.PixelWorld);
            _sb.End();

            // 2) 하늘 → 그 위에 월드를 정수 배율로 확대 (소수 부분은 위치로 밀어서 스크롤만 부드럽게)
            GraphicsDevice.SetRenderTarget(null);
            GraphicsDevice.Clear(Bg);
            _sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                      DepthStencilState.None, RasterizerState.CullNone);
            DrawSky(W, H);
            _sb.End();
            _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                      DepthStencilState.None, RasterizerState.CullNone);
            _sb.Draw(_pixelTarget, new Vector2(bx, by), new Rectangle(0, 0, artW, artH), Color.White,
                     0f, Vector2.Zero, (float)_cam.DisplayScale, SpriteEffects.None, 0f);
            _sb.End();
        }
        else
        {
            GraphicsDevice.Clear(Bg);
            _sb.Begin(SpriteSortMode.Deferred, BlendState.Opaque, SamplerState.PointClamp,
                      DepthStencilState.None, RasterizerState.CullNone);
            DrawSky(W, H);
            _sb.End();
            var tl = _cam.ScreenToWorld(0, 0);
            var br = _cam.ScreenToWorld(W, H);
            _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                      DepthStencilState.None, RasterizerState.CullNone, null, _cam.Transform);
            DrawWorld(tl.X, tl.Y, br.X, br.Y, false, (float)(1 / _cam.Scale));
            _sb.End();
        }

        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                  DepthStencilState.None, RasterizerState.CullNone);
        _hud.Draw(_d, _state, W, H, _showDebug, _fps, _stepsLastSec);
        TasDrawHud(W, H);
        _menu.Draw(_d, _state.Config, W);
        _sb.End();

        if (_captureNow) { _captureNow = false; SaveCapture(); }
        base.Draw(gameTime);
    }

    static Vector2 V(Vec2d v) => new((float)v.X, (float)v.Y);

    void DrawSky(int W, int H)
    {
        var b = _state.Level.Bounds;
        _sky.Draw(_sb, GraphicsDevice, W, H, _cam.X - (b.X + b.W / 2), _cam.Y - (b.Y + b.H / 2));
    }

    /// <summary>
    /// 월드 그리기 (SpriteBatch에 월드 → 화면/아트 변환이 걸린 상태).
    /// viewL..viewB: 보이는 월드 영역, px: 1픽셀의 월드 크기 (픽셀 모드 = 아트 픽셀, 벡터 모드 = 화면 픽셀).
    /// </summary>
    void DrawWorld(double viewL, double viewT, double viewR, double viewB, bool pixel, float px)
    {
        var s = _state;
        var cfg = s.Config;
        var L = s.Level;
        var p = s.Player;
        double time = _fx.Time;

        // 선 두께: 벡터 모드는 화면 픽셀 그대로, 픽셀 모드는 1~2 아트 픽셀로 맞춘다
        float T(float screenPx) => pixel ? px * MathF.Max(1, MathF.Round(screenPx / 2)) : screenPx * px;
        float Snap(float v) => pixel ? MathF.Floor(v / px) * px : v;

        // ---- 배경: 별 (패럴랙스, 빠르면 늘어남)
        Background.Draw(_d, _cam.X, _cam.Y, viewL, viewT, viewR, viewB, px, p.Vel, time);

        // ---- 벽
        foreach (var w in L.Walls)
            WallArt.Draw(_d, w, w.EffectiveMode(cfg), viewL, viewT, viewR, viewB);

        // ---- 골
        var goalC = new Vector2((float)L.Goal.X, (float)L.Goal.Y);
        _d.FillCircle(goalC, (float)L.Goal.R, Palette.Goal * 0.16f, Math.Max(px, 0.5f));
        _d.Circle(goalC, (float)L.Goal.R, T(3), Palette.Goal);

        // ---- 앵커
        foreach (var a in L.Anchors)
        {
            bool hooked = s.Rope != null && (s.Rope.Anchor - a).Length < 1e-6;
            _d.FillCircle(V(a), 8, hooked ? Color.White : Palette.AnchorCore, Math.Max(px, 0.5f));
            if (hooked) _d.FillCircle(V(a), 5, Palette.AnchorCore, Math.Max(px, 0.5f));
            _d.Circle(V(a), (float)cfg.AnchorHitRadius, T(1.5f), Palette.AnchorRing);
        }

        // ---- 픽업 (살짝 떠다님. 판정 위치는 그대로)
        for (int i = 0; i < s.Pickups.Count; i++)
        {
            var pk = s.Pickups[i];
            if (!pk.Active) continue;
            float bob = Snap((float)Math.Sin(time * 3 + i) * 3);
            var c = V(pk.Pos) + new Vector2(0, bob);
            _d.FillDiamond(c, 11, 14, Palette.Boost, Math.Max(px, 0.5f));
            _d.FillDiamond(c + new Vector2(-2, -4), 3, 4, Color.White * 0.7f, Math.Max(px, 0.5f));
        }

        // ---- 조준선 (로프 없을 때)
        var ms = Mouse.GetState();
        var mw = _cam.ScreenToWorld(ms.X, ms.Y);
        if (s.Rope == null && !s.Finished && Physics.CastRope(s, mw.X, mw.Y) is { } c2)
        {
            bool ok = c2.Hit is { Ok: true };
            double len = c2.Hit?.T ?? cfg.RopeMaxLength;
            var from = V(p.Pos);
            var to = new Vector2((float)(p.Pos.X + c2.Ux * len), (float)(p.Pos.Y + c2.Uy * len));
            float dash = pixel ? 3 * px : 8 * px;
            _d.DashedLine(from, to, dash, dash, T(1.5f),
                          ok ? Palette.AnchorCore * 0.9f : Palette.HudDim * 0.3f);
            if (ok) _d.Circle(V(c2.Hit!.Value.Point), 12 + (float)Math.Sin(time * 10) * 1.5f, T(2.5f), Palette.AnchorCore);
        }

        // ---- 로프: 팽팽하면 곧고 밝게, 느슨하면 출렁이며 흐리게
        if (s.Rope != null && s.GetRopeInfo() is { } ri)
        {
            var a = V(p.Pos);
            var b = V(s.Rope.Anchor);
            if (ri.Taut)
            {
                _d.Line(a, b, T(2.5f), Palette.Rope);
            }
            else
            {
                var dv = b - a;
                float dist = dv.Length();
                var n = dist > 1e-3f ? new Vector2(-dv.Y, dv.X) / dist : Vector2.Zero;
                float amp = MathF.Min(18, (float)(ri.L - ri.Dist) * 0.3f);
                const int seg = 14;
                var prev = a;
                for (int i = 1; i <= seg; i++)
                {
                    float t = i / (float)seg;
                    float off = MathF.Sin(t * MathF.PI) * amp * MathF.Sin((float)time * 9 + t * 5);
                    var q = a + dv * t + n * off;
                    _d.Line(prev, q, T(1.5f), Palette.Rope * 0.45f);
                    prev = q;
                }
            }
            if (cfg.RopeStiffness < 1 || _showDebug)
                _d.Circle(b, (float)s.Rope.L, T(1), Palette.Rope * 0.12f);
        }

        // ---- 잔상 → 플레이어
        _fx.DrawBehindPlayer(_d, s);
        float hw = (float)cfg.PlayerWidth / 2, hh = (float)cfg.PlayerHeight / 2;
        var body = Effects.PlayerColor(p.Boosts);
        if (_fx.PlayerFlash > 0) body = Color.White;
        if (pixel)
        {
            // 아트 픽셀 격자에 맞춘 8×11 몸통 (28/2.5 = 11.2를 반올림해서 매 프레임 같은 크기)
            float bw = MathF.Round(hw * 2 / px) * px, bh = MathF.Round(hh * 2 / px) * px;
            float x = Snap((float)p.Pos.X - bw / 2), y = Snap((float)p.Pos.Y - bh / 2);
            _d.Rect(x, y, bw, bh, body);
            // 진행 방향 쪽에 눈(바이저) 2px
            float face = p.Vel.X < -1 ? 0 : p.Vel.X > 1 ? 1 : 0.5f;
            _d.Rect(x + MathF.Round((bw - 3 * px) * face / px) * px, y + 2 * px, 3 * px, 2 * px, Palette.Visor);
        }
        else
        {
            _d.Rect((float)p.Pos.X - hw, (float)p.Pos.Y - hh, hw * 2, hh * 2, body);
        }

        // ---- 속도 화살표
        {
            const float vs = 0.15f;
            var from = V(p.Pos);
            var to = from + new Vector2((float)p.Vel.X, (float)p.Vel.Y) * vs;
            var col = Palette.Arrow * (pixel ? 0.85f : 1f);
            _d.Line(from, to, T(2), col);
            var dv = to - from;
            float len = dv.Length();
            if (len > 6)
            {
                var u = dv / len;
                var n = new Vector2(-u.Y, u.X);
                float head = MathF.Min(10, len * 0.4f);
                _d.Line(to, to - u * head + n * head * 0.5f, T(2), col);
                _d.Line(to, to - u * head - n * head * 0.5f, T(2), col);
            }
        }

        // ---- 파티클, 링
        _fx.DrawOver(_d, px, pixel);
    }
}
