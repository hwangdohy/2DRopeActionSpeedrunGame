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

public sealed class ZeroGRopeGame : Microsoft.Xna.Framework.Game
{
    static readonly Color Bg = Draw2D.Hex("#0A0C11");

    readonly GraphicsDeviceManager _gdm;
    SpriteBatch _sb = null!;
    Draw2D _d = null!;
    readonly Camera _cam = new();
    readonly Hud _hud = new();
    readonly TuningMenu _menu = new();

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
        if (_capturePath != null) _demo = BuildDemo();
        else StartWatcher();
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

        if (Pressed(kb, _prevKb, Keys.Escape)) { Exit(); return; }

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
        if (Pressed(kb, _prevKb, Keys.F1)) _showDebug = !_showDebug;
        if (Pressed(kb, _prevKb, Keys.F2)) _menu.Open = !_menu.Open;
        if (Pressed(kb, _prevKb, Keys.F3)) SaveConfig();
        if (Pressed(kb, _prevKb, Keys.F5)) ReloadCurrentLevel();

        _menu.Update(kb, _prevKb, dt, _state.Config);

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
        _state.Step(t < _demo!.Count ? _demo[(int)t] : InputFrame.Empty);
        _state.UpdateEffects(dt);
        _hud.Update(dt);
        _cam.Update(dt, _state.Player.Pos, _state.Player.Vel, _state.Config);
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

        // 고정 타임스텝 물리. 큐에 쌓인 이벤트는 다음 틱 시작에 처리.
        _acc += dt;
        double step = 1.0 / _state.Config.PhysicsHz;
        while (_acc >= step)
        {
            var frame = new InputFrame { ReelIn = _reelIn, ReelOut = _reelOut, Events = _queue.ToArray() };
            _queue.Clear();
            _state.Step(frame);
            _acc -= step;
            _stepCount++;
        }

        _state.UpdateEffects(dt);
        _hud.Update(dt);
        _cam.Update(dt, _state.Player.Pos, _state.Player.Vel, _state.Config);

        base.Update(gameTime);
    }

    protected override void Draw(GameTime gameTime)
    {
        GraphicsDevice.Clear(Bg);
        UpdateViewSize();
        int W = _cam.ViewW, H = _cam.ViewH;

        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                  DepthStencilState.None, RasterizerState.CullNone, null, _cam.Transform);
        DrawWorld(W, H);
        _sb.End();

        _sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                  DepthStencilState.None, RasterizerState.CullNone);
        _hud.Draw(_d, _state, W, H, _showDebug, _fps, _stepsLastSec);
        _menu.Draw(_d, _state.Config, W);
        _sb.End();

        if (_captureNow) { _captureNow = false; SaveCapture(); }
        base.Draw(gameTime);
    }

    static Vector2 V(Vec2d v) => new((float)v.X, (float)v.Y);

    void DrawWorld(int W, int H)
    {
        var s = _state;
        var cfg = s.Config;
        var L = s.Level;
        var p = s.Player;
        float sc = (float)_cam.Scale;
        float px1 = 1f / sc; // 화면 1픽셀 = 월드 단위

        // ---- 그리드 (100px)
        var tl = _cam.ScreenToWorld(0, 0);
        var br = _cam.ScreenToWorld(W, H);
        var gridCol = Draw2D.Rgba(120, 140, 180, 0.07f);
        const double g = 100;
        for (double x = Math.Floor(tl.X / g) * g; x < br.X; x += g)
            _d.Rect((float)x - px1 / 2, (float)tl.Y, px1, (float)(br.Y - tl.Y), gridCol);
        for (double y = Math.Floor(tl.Y / g) * g; y < br.Y; y += g)
            _d.Rect((float)tl.X, (float)y - px1 / 2, (float)(br.X - tl.X), px1, gridCol);

        // ---- 벽
        foreach (var w in L.Walls)
        {
            string mode = w.EffectiveMode(cfg);
            var fill = mode == "death" ? Draw2D.Hex("#7A1F2B") : mode == "stick" ? Draw2D.Hex("#1F3F7A") : Draw2D.Hex("#2B3142");
            _d.Rect((float)w.X, (float)w.Y, (float)w.W, (float)w.H, fill);
            if (w.Grapple) _d.RectOutline((float)w.X, (float)w.Y, (float)w.W, (float)w.H, 2 * px1, Draw2D.Hex("#9AD1FF"));
            if (mode == "death") _d.RectOutline((float)w.X, (float)w.Y, (float)w.W, (float)w.H, 1.5f * px1, Draw2D.Hex("#FF5C6C"));
        }

        // ---- 골
        var goalC = new Vector2((float)L.Goal.X, (float)L.Goal.Y);
        _d.FillCircle(goalC, (float)L.Goal.R, Draw2D.Hex("#7EE787", 0.18f), Math.Max(px1, 0.5f));
        _d.Circle(goalC, (float)L.Goal.R, 3 * px1, Draw2D.Hex("#7EE787"));

        // ---- 앵커
        foreach (var a in L.Anchors)
        {
            _d.FillCircle(V(a), 8, Draw2D.Hex("#FFD166"), Math.Max(px1, 0.5f));
            _d.Circle(V(a), (float)cfg.AnchorHitRadius, 1.5f * px1, Draw2D.Hex("#FFD166", 0.35f));
        }

        // ---- 픽업
        foreach (var pk in s.Pickups)
            if (pk.Active) _d.FillDiamond(V(pk.Pos), 11, 14, Draw2D.Hex("#4DD9FF"), Math.Max(px1, 0.5f));

        // ---- 조준선 (로프 없을 때)
        var ms = Mouse.GetState();
        var mw = _cam.ScreenToWorld(ms.X, ms.Y);
        if (s.Rope == null && Physics.CastRope(s, mw.X, mw.Y) is { } c)
        {
            bool ok = c.Hit is { Ok: true };
            double len = c.Hit?.T ?? cfg.RopeMaxLength;
            var from = V(p.Pos);
            var to = new Vector2((float)(p.Pos.X + c.Ux * len), (float)(p.Pos.Y + c.Uy * len));
            _d.DashedLine(from, to, 8 * px1, 8 * px1, 1.5f * px1, ok ? Draw2D.Rgba(255, 209, 102, 0.9f) : Draw2D.Rgba(200, 210, 230, 0.25f));
            if (ok) _d.Circle(V(c.Hit!.Value.Point), 12, 2.5f * px1, Draw2D.Hex("#FFD166"));
        }

        // ---- 로프
        if (s.Rope != null && s.GetRopeInfo() is { } ri)
        {
            _d.Line(V(p.Pos), V(s.Rope.Anchor), (ri.Taut ? 2.5f : 1.5f) * px1,
                    ri.Taut ? Draw2D.Hex("#FFE6A3") : Draw2D.Hex("#FFE6A3", 0.35f));
            if (cfg.RopeStiffness < 1 || _showDebug)
                _d.Circle(V(s.Rope.Anchor), (float)s.Rope.L, px1, Draw2D.Hex("#FFE6A3", 0.12f));
        }

        // ---- 부스트 이펙트
        foreach (var f in s.BoostEffects)
        {
            float a = (float)(f.Life / BoostFx.Duration);
            float l = 70 * (1.4f - a);
            _d.Line(V(f.Pos), new Vector2((float)(f.Pos.X - f.Dir.X * l), (float)(f.Pos.Y - f.Dir.Y * l)),
                    4 * px1, Draw2D.Rgba(77, 217, 255, a));
        }

        // ---- 플레이어 (충돌체와 정확히 같은 사각형, 회전 없음)
        float hw = (float)cfg.PlayerWidth / 2, hh = (float)cfg.PlayerHeight / 2;
        _d.Rect((float)p.Pos.X - hw, (float)p.Pos.Y - hh, hw * 2, hh * 2, Draw2D.Hex("#F4F7FB"));

        // ---- 속도 화살표
        {
            const float vs = 0.15f;
            var from = V(p.Pos);
            var to = from + new Vector2((float)p.Vel.X, (float)p.Vel.Y) * vs;
            _d.Line(from, to, 2 * px1, Draw2D.Hex("#FF9F43"));
            var dv = to - from;
            float len = dv.Length();
            if (len > 6)
            {
                var u = dv / len;
                var n = new Vector2(-u.Y, u.X);
                float head = MathF.Min(10, len * 0.4f);
                _d.Line(to, to - u * head + n * head * 0.5f, 2 * px1, Draw2D.Hex("#FF9F43"));
                _d.Line(to, to - u * head - n * head * 0.5f, 2 * px1, Draw2D.Hex("#FF9F43"));
            }
        }
    }
}
