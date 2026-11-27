using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using ZeroGRope.Core;

// =====================================================================
// Zero-G Rope 맵 에디터 — 로컬 전용 웹 서버
//   http://localhost:5180  (이 PC에서만 접속 가능)
//   levels/*.json 을 읽고/쓰고, 게임을 실행한다.
// =====================================================================

const int Port = 5180;
string root = FindRootDir();
string levelsDir = Path.Combine(root, "levels");
string trashDir = Path.Combine(levelsDir, ".trash");
var fileNameRx = new Regex("^[A-Za-z0-9_-]{1,64}$");
Process? gameProcess = null;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = AppContext.BaseDirectory,
});
builder.WebHost.UseUrls($"http://localhost:{Port}");
builder.Logging.SetMinimumLevel(LogLevel.Warning);
var app = builder.Build();

// 다른 사이트가 이 서버를 건드리지 못하게: Host가 localhost가 아니면 거절 (DNS 리바인딩 방지).
// 쓰기 요청(PUT/POST/DELETE)은 application/json만 받는다 → 다른 출처에서는 CORS 사전 요청에 막힌다.
app.Use(async (ctx, next) =>
{
    var host = ctx.Request.Host.Host;
    if (host is not ("localhost" or "127.0.0.1"))
    {
        ctx.Response.StatusCode = 400;
        await ctx.Response.WriteAsync("localhost only");
        return;
    }
    if (ctx.Request.Method is "PUT" or "POST" or "DELETE" &&
        !(ctx.Request.ContentType ?? "").StartsWith("application/json", StringComparison.OrdinalIgnoreCase))
    {
        ctx.Response.StatusCode = 415;
        await ctx.Response.WriteAsync("Content-Type must be application/json");
        return;
    }
    ctx.Response.Headers.CacheControl = "no-store";
    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

string? LevelPath(string file) => fileNameRx.IsMatch(file) ? Path.Combine(levelsDir, file + ".json") : null;

// ---- 레벨 목록
app.MapGet("/api/levels", () =>
{
    Directory.CreateDirectory(levelsDir);
    var list = Directory.GetFiles(levelsDir, "*.json")
        .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
        .Select(f =>
        {
            string id = Path.GetFileNameWithoutExtension(f);
            try { var l = LevelLoader.Parse(File.ReadAllText(f)); return new { file = id, name = l.Name, error = (string?)null }; }
            catch (Exception e) { return new { file = id, name = "", error = (string?)e.Message }; }
        });
    return Results.Ok(new { levelsDir, levels = list });
});

// ---- 레벨 하나 읽기 (원본 JSON 그대로)
app.MapGet("/api/levels/{file}", (string file) =>
{
    var path = LevelPath(file);
    if (path == null) return Results.BadRequest(new { error = "bad file name" });
    if (!File.Exists(path)) return Results.NotFound(new { error = "not found" });
    return Results.Text(File.ReadAllText(path), "application/json", Encoding.UTF8);
});

// ---- 저장 (게임 로더로 검사한 뒤 원자적으로 쓰기 → 게임이 감지해서 바로 그 맵으로 전환)
app.MapPut("/api/levels/{file}", async (string file, HttpRequest req) =>
{
    var path = LevelPath(file);
    if (path == null) return Results.BadRequest(new { error = "파일 이름은 영문/숫자/-/_ 1~64자" });
    using var reader = new StreamReader(req.Body, Encoding.UTF8);
    string json = await reader.ReadToEndAsync();
    try { LevelLoader.Validate(json); }
    catch (Exception e) { return Results.BadRequest(new { error = "레벨 검사 실패: " + e.Message }); }
    Directory.CreateDirectory(levelsDir);
    string tmp = path + ".tmp";
    await File.WriteAllTextAsync(tmp, json, new UTF8Encoding(false));
    File.Move(tmp, path, overwrite: true);
    return Results.Ok(new { file, path });
});

// ---- 삭제: 지우지 않고 levels/.trash/ 로 옮긴다 (되살릴 수 있게)
app.MapDelete("/api/levels/{file}", (string file) =>
{
    var path = LevelPath(file);
    if (path == null) return Results.BadRequest(new { error = "bad file name" });
    if (!File.Exists(path)) return Results.NotFound(new { error = "not found" });
    Directory.CreateDirectory(trashDir);
    string dest = Path.Combine(trashDir, $"{file}-{DateTime.Now:yyyyMMdd-HHmmss}.json");
    File.Move(path, dest);
    return Results.Ok(new { file, movedTo = dest });
});

// ---- 에디터 표시용 게임 설정 (로프 사거리, 플레이어 크기 등). config.json이 있으면 반영.
app.MapGet("/api/config", () =>
{
    var cfg = new Config();
    try
    {
        var p = Path.Combine(root, "config.json");
        if (File.Exists(p)) cfg = Config.FromJson(File.ReadAllText(p));
    }
    catch { /* 기본값 사용 */ }
    return Results.Text(cfg.ToJson(), "application/json", Encoding.UTF8);
});

// ---- 게임 실행: 이미 켜져 있으면 그대로 (저장하면 게임이 알아서 그 맵으로 전환), 아니면 해당 맵으로 시작
app.MapPost("/api/play/{file}", (string file) =>
{
    var path = LevelPath(file);
    if (path == null || !File.Exists(path)) return Results.BadRequest(new { error = "저장된 맵이 아닙니다. 먼저 저장하세요." });
    if (gameProcess is { HasExited: false })
        return Results.Ok(new { started = false, message = "게임이 이미 실행 중입니다. 저장할 때마다 게임이 그 맵으로 바뀝니다." });
    try
    {
        var psi = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = root,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "run", "--project", Path.Combine(root, "src", "ZeroGRope.Game"), "--", "--level", file })
            psi.ArgumentList.Add(a);
        gameProcess = Process.Start(psi);
        return Results.Ok(new { started = true, message = "게임을 시작합니다 (처음엔 빌드 때문에 몇 초 걸릴 수 있음)." });
    }
    catch (Exception e) { return Results.Problem("게임 실행 실패: " + e.Message); }
});

string url = $"http://localhost:{Port}/";
Console.WriteLine($"Zero-G Rope map editor: {url}");
Console.WriteLine($"levels: {levelsDir}");
Console.WriteLine("종료: Ctrl+C");
if (!args.Contains("--no-browser"))
{
    app.Lifetime.ApplicationStarted.Register(() =>
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch { /* 브라우저를 못 열면 주소를 직접 입력 */ }
    });
}
app.Run();

// ZeroGRope.sln이 있는 폴더 (게임과 같은 규칙)
static string FindRootDir()
{
    foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
        for (var dir = new DirectoryInfo(start); dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "ZeroGRope.sln")))
                return dir.FullName;
    return Directory.GetCurrentDirectory();
}
