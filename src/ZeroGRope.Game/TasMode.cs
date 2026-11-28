using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using ZeroGRope.Core;

namespace ZeroGRope.Game;

/// <summary>
/// TAS 재생·편집·녹화.
///   F6        : 현재 레벨의 가장 최근 TAS 파일 재생 / 끄기  (tas/&lt;레벨&gt;.tas, tas/recordings/&lt;레벨&gt;-*.tas)
///   Space     : 일시정지 / 계속
///   . (마침표) : 일시정지 상태에서 1틱 진행
///   Tab (누름) : 8배 빨리감기
///   R         : TAS 처음부터
///   파일 저장  : 바로 다시 읽어서 지금 틱(또는 *** 중단점)까지 즉시 다시 계산하고 멈춤
///   F9        : (일반 플레이) 지금 시도를 TAS 파일로 저장. 신기록이면 자동 저장.
/// </summary>
public sealed partial class ZeroGRopeGame
{
    sealed class TasState
    {
        public bool Active;
        public string Path = "";
        public TasScript? Script;
        public List<InputFrame> Frames = new();
        public int[] LineOf = Array.Empty<int>();
        public int Index;              // 다음에 넣을 틱 번호 (레벨 시작 기준)
        public bool Paused;
        public double Acc;
        public string? Error;
        public long? FinishedAt;       // 골에 닿은 틱
        public int? DiedAt;
        public bool Fast;
    }

    readonly TasState _tas = new();
    string? _tasArgPath;

    // 파일 감시
    FileSystemWatcher? _tasWatcher;
    volatile bool _tasFileChanged;
    double _tasChangedAt;

    // 녹화 (일반 플레이): 지금 시도의 레벨 시작부터 틱별 입력
    readonly List<InputFrame> _recording = new();

    string TasDir => Path.Combine(_rootDir, "tas");
    string RecDir => Path.Combine(TasDir, "recordings");

    // ================================================================= 시작/정지
    void TasStartLatest()
    {
        string id = _state.Level.Id;
        if (string.IsNullOrEmpty(id)) { _hud.Flash("THIS LEVEL HAS NO FILE NAME", error: true); return; }
        var candidates = new List<string>();
        if (File.Exists(Path.Combine(TasDir, id + ".tas"))) candidates.Add(Path.Combine(TasDir, id + ".tas"));
        if (Directory.Exists(RecDir)) candidates.AddRange(Directory.GetFiles(RecDir, id + "-*.tas"));
        if (candidates.Count == 0)
        {
            _hud.Flash($"NO TAS FOR {id.ToUpperInvariant()} - WRITE tas/{id}.tas OR PRESS F9 TO RECORD", error: true, seconds: 5);
            return;
        }
        TasStart(candidates.OrderByDescending(File.GetLastWriteTimeUtc).First());
    }

    IBestStore? _savedBestStore;

    void TasStart(string path, bool paused = false)
    {
        if (!_tas.Active)
        {
            // TAS 재생은 내 최고 기록을 읽지도 쓰지도 않는다
            _savedBestStore = _state.BestStore;
            _state.BestStore = null;
        }
        _tas.Active = true;
        _tas.Path = path;
        _tas.Paused = false;
        TasLoadAndSeek(seekTo: 0, pauseAfter: paused);
    }

    void TasStop()
    {
        _tas.Active = false;
        _state.BestStore = _savedBestStore;
        _showcase.Clear(); _showcasePhase = ShowcasePhase.Off;
        _tas.Script = null;
        _reelIn = _reelOut = _ropeHeld = false;
        _queue.Clear();
        _hud.Flash("TAS OFF - YOU HAVE CONTROL");
    }

    /// <summary>파일을 (다시) 읽고, 레벨 처음부터 seekTo 틱까지 화면 없이 즉시 계산한다.</summary>
    void TasLoadAndSeek(int seekTo, bool pauseAfter)
    {
        _tas.Error = null;
        try
        {
            var script = TasScript.Parse(File.ReadAllText(_tas.Path));
            _tas.Script = script;
            _tas.Frames = script.BuildFrames(out _tas.LineOf);
        }
        catch (Exception e)
        {
            _tas.Error = e.Message;
            _tas.Paused = true;
            return;
        }

        // 레벨 고르기 (파일에 적힌 레벨, 없으면 지금 레벨)
        var id = _tas.Script.LevelId;
        int idx = id == null ? _state.LevelIndex
                             : _state.Levels.FindIndex(l => string.Equals(l.Id, id, StringComparison.OrdinalIgnoreCase));
        if (idx < 0) { _tas.Error = $"LEVEL '{id}' NOT FOUND"; _tas.Paused = true; return; }
        _state.LoadLevel(idx);
        _queue.Clear();
        _fx.Clear();
        _tas.Index = 0; _tas.Acc = 0; _tas.FinishedAt = null; _tas.DiedAt = null;

        // 중단점이 있으면 거기까지, 아니면 요청한 틱까지
        int target = _tas.Script.BreakpointTick ?? seekTo;
        target = Math.Min(target, _tas.Frames.Count);
        while (_tas.Index < target) TasStepOne(withEffects: false);
        _cam.Snap(_state.Player.Pos);
        _tas.Paused = pauseAfter || _tas.Script.BreakpointTick != null;
        _hud.Flash($"TAS {Path.GetFileName(_tas.Path).ToUpperInvariant()}  TICK {_tas.Index}/{_tas.Frames.Count}");
    }

    void TasStepOne(bool withEffects)
    {
        var f = _tas.Index < _tas.Frames.Count ? _tas.Frames[_tas.Index] : InputFrame.Empty;
        int deaths = _state.DeathCount;
        if (withEffects) StepWithEffects(f); else _state.Step(f);
        if (_state.DeathCount > deaths) _tas.DiedAt ??= _tas.Index;
        if (_state.Finished && _tas.FinishedAt == null) _tas.FinishedAt = _state.FinishTicks;
        _tas.Index++;
    }

    /// <summary>재생 중 한 프레임: 실제 시간만큼(빨리감기면 8배) 틱을 진행. 진행한 틱 수를 돌려준다.</summary>
    int TasAdvance(double dt, double step)
    {
        if (_tas.Paused || _tas.Error != null) return 0;
        _tas.Acc += dt * (_tas.Fast ? 8 : 1);
        int n = 0;
        while (_tas.Acc >= step)
        {
            _tas.Acc -= step;
            TasStepOne(withEffects: !_tas.Fast || n == 0);
            n++;
            // 끝까지 다 넣고 골에 닿았으면 멈춤
            if (_tas.Index >= _tas.Frames.Count && _state.Finished) { _tas.Paused = true; break; }
        }
        return n;
    }

    void TasKeys(KeyboardState kb)
    {
        if (Pressed(kb, _prevKb, Keys.Space)) _tas.Paused = !_tas.Paused;
        if (Pressed(kb, _prevKb, Keys.OemPeriod) && _tas.Error == null) { _tas.Paused = true; TasStepOne(withEffects: true); }
        if (Pressed(kb, _prevKb, Keys.R)) TasLoadAndSeek(0, pauseAfter: false);
        _tas.Fast = kb.IsKeyDown(Keys.Tab);
    }

    // ================================================================= 쇼케이스 (녹화용)
    // --tas-showcase [--start-delay 초] [--exit-when-done]
    //   레벨 순서대로 tas/<레벨>.tas를 차례로 재생. 처음엔 멈춘 채 start-delay초 기다리고(녹화 시작할 시간),
    //   한 판이 끝나면 2초 쉬고 다음 판, 다 끝나면 (옵션) 게임을 끈다.
    enum ShowcasePhase { Off, Waiting, Playing, Between }
    readonly Queue<string> _showcase = new();
    ShowcasePhase _showcasePhase = ShowcasePhase.Off;
    double _showcaseTimer, _startDelay = 3;
    bool _showcaseArg, _exitWhenDone;
    string? _startSignal;

    void ShowcaseBegin()
    {
        foreach (var lv in _state.Levels)
        {
            string p = Path.Combine(TasDir, lv.Id + ".tas");
            if (!string.IsNullOrEmpty(lv.Id) && File.Exists(p)) _showcase.Enqueue(p);
        }
        if (_showcase.Count == 0) { _hud.Flash("NO tas/<LEVEL>.tas FILES FOR SHOWCASE", error: true, seconds: 6); return; }
        TasStart(_showcase.Dequeue(), paused: true);
        _showcasePhase = ShowcasePhase.Waiting;
        _showcaseTimer = _startDelay;
    }

    void ShowcaseUpdate(double dt)
    {
        switch (_showcasePhase)
        {
            case ShowcasePhase.Waiting:
                _tas.Paused = true;
                // --start-signal 파일이 있으면, 그 파일이 생길 때까지 기다린다 (녹화 시작과 맞추기)
                if (_startSignal != null)
                {
                    if (!File.Exists(_startSignal)) break;
                    try { File.Delete(_startSignal); } catch { }
                    _startSignal = null;
                }
                if ((_showcaseTimer -= dt) <= 0) { _tas.Paused = false; _showcasePhase = ShowcasePhase.Playing; }
                break;
            case ShowcasePhase.Playing:
                bool done = (_tas.Index >= _tas.Frames.Count && (_tas.FinishedAt != null || _tas.Paused))
                            || _tas.Index >= _tas.Frames.Count + 240   // 못 깨는 TAS면 2초 더 보고 넘어감
                            || _tas.Error != null;
                if (done) { _showcasePhase = ShowcasePhase.Between; _showcaseTimer = 2.0; }
                break;
            case ShowcasePhase.Between:
                if ((_showcaseTimer -= dt) > 0) break;
                if (_showcase.Count > 0)
                {
                    TasStart(_showcase.Dequeue(), paused: true);
                    _showcasePhase = ShowcasePhase.Waiting;
                    _showcaseTimer = 0.8;
                }
                else
                {
                    _showcasePhase = ShowcasePhase.Off;
                    if (_exitWhenDone) Exit();
                }
                break;
        }
    }

    // ================================================================= 파일 감시 (저장하면 바로 다시 계산)
    void StartTasWatcher()
    {
        try
        {
            Directory.CreateDirectory(TasDir);
            _tasWatcher = new FileSystemWatcher(TasDir, "*.tas") { IncludeSubdirectories = true, NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            FileSystemEventHandler h = (_, e) => { if (_tas.Active && string.Equals(Path.GetFullPath(e.FullPath), Path.GetFullPath(_tas.Path), StringComparison.OrdinalIgnoreCase)) _tasFileChanged = true; };
            _tasWatcher.Changed += h;
            _tasWatcher.Created += h;
            _tasWatcher.Renamed += (_, e) => h(null!, e);
            _tasWatcher.EnableRaisingEvents = true;
        }
        catch { _tasWatcher = null; }
    }

    void TasProcessWatcher()
    {
        if (!_tasFileChanged) { _tasChangedAt = 0; return; }
        // 저장이 여러 번 이벤트를 내므로 잠깐 모았다가 한 번만
        _tasChangedAt += 1.0 / 60;
        if (_tasChangedAt < 0.15) return;
        _tasFileChanged = false; _tasChangedAt = 0;
        if (!_tas.Active) return;
        int keep = _tas.Index;
        TasLoadAndSeek(seekTo: keep, pauseAfter: true);
    }

    // ================================================================= 녹화
    /// <summary>일반 플레이 한 틱을 녹화. 레벨이 다시 시작되면(R, 사망, 레벨 변경) 새 시도로 처음부터.</summary>
    void RecordStep(InputFrame frame, int genBefore, bool finishedBefore)
    {
        if (_state.Gen != genBefore)
        {
            _recording.Clear();
            // R/레벨 변경: 그 틱의 나머지 물리가 새 레벨에서 돌았다 → 그 틱의 누르기 상태가 새 시도의 0번 틱
            if (_state.Tick == 1) _recording.Add(new InputFrame { ReelIn = frame.ReelIn, ReelOut = frame.ReelOut });
            return;
        }
        _recording.Add(frame);
        if (!finishedBefore && _state.Finished && _state.NewRecord) SaveRecording(manual: false);
    }

    void SaveRecording(bool manual)
    {
        string id = string.IsNullOrEmpty(_state.Level.Id) ? "custom" : _state.Level.Id;
        if (_recording.Count == 0) { _hud.Flash("NOTHING RECORDED YET", error: true); return; }
        try
        {
            Directory.CreateDirectory(RecDir);
            string name = manual ? $"{id}-rec-{DateTime.Now:yyyyMMdd-HHmmss}.tas" : $"{id}-best.tas";
            string note = _state.Finished
                ? $"finished in {Hud.FormatTicks(_state.FinishTicks, _state.Config.PhysicsHz)} ({_state.FinishTicks} ticks), recorded {DateTime.Now:yyyy-MM-dd HH:mm}"
                : $"unfinished attempt, {_recording.Count} ticks, recorded {DateTime.Now:yyyy-MM-dd HH:mm}";
            File.WriteAllText(Path.Combine(RecDir, name), TasScript.FromFrames(_recording, id, note));
            _hud.Flash((manual ? "SAVED " : "NEW BEST SAVED AS TAS: ") + "tas/recordings/" + name);
        }
        catch (Exception e) { _hud.Flash("TAS SAVE FAILED: " + e.Message, error: true); }
    }

    // ================================================================= 스크린샷용
    List<InputFrame> TasFramesForCapture(string path)
    {
        var script = TasScript.Parse(File.ReadAllText(path));
        if (script.LevelId != null)
        {
            int idx = _state.Levels.FindIndex(l => string.Equals(l.Id, script.LevelId, StringComparison.OrdinalIgnoreCase));
            if (idx >= 0) _state.LoadLevel(idx);
            _cam.Snap(_state.Player.Pos);
        }
        // 스크린샷에 TAS 패널도 나오게 (재생 자체는 UpdateCapture가 한다)
        _tas.Active = true; _tas.Path = path; _tas.Script = script;
        _tas.Frames = script.BuildFrames(out _tas.LineOf);
        return _tas.Frames;
    }

    // ================================================================= HUD
    void TasDrawHud(int W, int H)
    {
        if (!_tas.Active) return;
        const float sc = 2f;
        var lines = new List<(string text, Color color)>();
        string mode = _tas.Error != null ? "ERROR" : _tas.Paused ? "PAUSED" : _tas.Fast ? "FAST x8" : "PLAYING";
        lines.Add(($"TAS  {mode}", _tas.Error != null ? Palette.DeathSpike : Palette.Boost));
        lines.Add(($"FILE {Path.GetFileName(_tas.Path)}", Palette.HudDim));
        if (_tas.Error != null)
        {
            lines.Add((_tas.Error, Palette.DeathSpike));
            lines.Add(("FIX THE FILE AND SAVE", Palette.HudDim));
        }
        else
        {
            int total = _tas.Frames.Count;
            double secs = _tas.Index / (double)_state.Config.PhysicsHz;
            lines.Add(($"TICK {_tas.Index}/{total}  ({secs.ToString("0.000", CultureInfo.InvariantCulture)} S)", Palette.Hud));
            if (_tas.Index < total && _tas.Script != null)
            {
                int ln = _tas.LineOf[_tas.Index];
                var line = _tas.Script.Lines.First(l => l.LineNo == ln);
                lines.Add(($"LINE {ln}: {Trim(line.Text, 34)}", Palette.Hud));
            }
            else lines.Add(("END OF INPUT", Palette.HudDim));
            if (_tas.FinishedAt is { } fa)
                lines.Add(($"FINISHED {Hud.FormatTicks(fa, _state.Config.PhysicsHz)} ({fa} TICKS)", Palette.Goal));
            if (_tas.DiedAt is { } da) lines.Add(($"DIED AT TICK {da}", Palette.DeathSpike));
        }
        lines.Add(("SPACE PAUSE  . STEP  TAB FAST", Palette.HudFaint));
        lines.Add(("R RESTART  F6 EXIT  SAVE FILE = RELOAD", Palette.HudFaint));

        float lh = BitmapFont.LineHeight * sc + 4;
        float w = 24 + lines.Max(l => BitmapFont.Measure(l.text, sc)), h = lines.Count * lh + 16;
        float x = W - w - 12, y = H - h - 60;
        _d.Rect(x, y, w, h, Palette.Background * 0.88f);
        _d.RectOutline(x, y, w, h, 1, Palette.Boost * 0.6f);
        for (int i = 0; i < lines.Count; i++) _d.Text(lines[i].text, x + 12, y + 8 + i * lh, sc, lines[i].color);
    }

    static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 2)] + "..";
}
