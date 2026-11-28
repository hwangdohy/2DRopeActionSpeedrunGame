namespace ZeroGRope.Core;

public readonly record struct RayBoxHit(double TEnter, double TExit, double TxEnter, double TyEnter);
public readonly record struct SweepHit(double T, double Nx, double Ny, Wall Wall);
public readonly record struct RopeHit(double T, bool Ok, Vec2d Point);
public readonly record struct RopeCast(double Ux, double Uy, RopeHit? Hit);

/// <summary>
/// 서브스텝, 로프, swept AABB 충돌. index.html의 substep / moveAndCollide / sweep / rayBox / castRope 이식.
/// </summary>
public static class Physics
{
    static double Sign(double v) => v > 0 ? 1 : v < 0 ? -1 : 0;
    static double Clamp(double v, double a, double b) => v < a ? a : v > b ? b : v;

    // =================================================================
    // 레이 검사
    // =================================================================

    /// <summary>slab 방식 레이 vs AABB. 레이 방향 (dx,dy)는 정규화되지 않아도 됨 (t는 그 배수).</summary>
    public static RayBoxHit? RayBox(double x, double y, double dx, double dy,
                                    double minX, double minY, double maxX, double maxY)
    {
        double txE, txX, tyE, tyX;
        if (dx == 0) { if (x <= minX || x >= maxX) return null; txE = double.NegativeInfinity; txX = double.PositiveInfinity; }
        else { double a = (minX - x) / dx, b = (maxX - x) / dx; txE = Math.Min(a, b); txX = Math.Max(a, b); }
        if (dy == 0) { if (y <= minY || y >= maxY) return null; tyE = double.NegativeInfinity; tyX = double.PositiveInfinity; }
        else { double a = (minY - y) / dy, b = (maxY - y) / dy; tyE = Math.Min(a, b); tyX = Math.Max(a, b); }
        double tE = Math.Max(txE, tyE), tX = Math.Min(txX, tyX);
        if (tE > tX || tX <= 0) return null;
        return new RayBoxHit(tE, tX, txE, tyE);
    }

    /// <summary>단위 레이 vs 원. 시작점이 원 안이면 0.</summary>
    public static double? RayCircle(double x, double y, double ux, double uy, double cx, double cy, double r)
    {
        double ox = x - cx, oy = y - cy;
        double b = ox * ux + oy * uy, c = ox * ox + oy * oy - r * r;
        double disc = b * b - c;
        if (disc < 0) return null;
        double t = -b - Math.Sqrt(disc);
        return t >= 0 ? t : (c <= 0 ? 0 : null);
    }

    // =================================================================
    // 충돌 (swept AABB)
    // =================================================================

    /// <summary>플레이어 중심 (x,y)에서 이동량 (dx,dy)로 쓸었을 때 가장 이른 벽 충돌 (0 ≤ t ≤ 1).</summary>
    public static SweepHit? Sweep(GameState s, double x, double y, double dx, double dy)
    {
        double hw = s.Config.PlayerWidth / 2, hh = s.Config.PlayerHeight / 2;
        SweepHit? best = null;
        foreach (var w in s.Level.Walls)
        {
            var r = RayBox(x, y, dx, dy, w.X - hw, w.Y - hh, w.X + w.W + hw, w.Y + w.H + hh);
            if (r is not { } hit || hit.TEnter < 0 || hit.TEnter > 1) continue;
            if (best == null || hit.TEnter < best.Value.T)
            {
                double nx = 0, ny = 0;
                double diff = hit.TxEnter - hit.TyEnter;
                if (Math.Abs(diff) < 1e-9) { nx = -Sign(dx); ny = -Sign(dy); } // 모서리 정면 → 두 축 모두
                else if (diff > 0) nx = -Sign(dx);
                else ny = -Sign(dy);
                best = new SweepHit(hit.TEnter, nx, ny, w);
            }
        }
        return best;
    }

    /// <summary>이미 겹친 벽에서 최소 침투 축으로 밀어낸다. death 벽이면 사망하고 false.</summary>
    static bool ResolveOverlaps(GameState s)
    {
        var p = s.Player;
        double hw = s.Config.PlayerWidth / 2, hh = s.Config.PlayerHeight / 2;
        const double SKIN = Config.Skin;
        foreach (var w in s.Level.Walls)
        {
            double px = p.Pos.X, py = p.Pos.Y;
            double ox = Math.Min(px + hw, w.X + w.W) - Math.Max(px - hw, w.X);
            double oy = Math.Min(py + hh, w.Y + w.H) - Math.Max(py - hh, w.Y);
            if (ox > 0 && oy > 0)
            {
                if (w.EffectiveMode(s.Config) == "death") { s.Kill(); return false; }
                if (ox < oy) px += (px < w.X + w.W / 2 ? -ox : ox) + (px < w.X + w.W / 2 ? -SKIN : SKIN);
                else py += (py < w.Y + w.H / 2 ? -oy : oy) + (py < w.Y + w.H / 2 ? -SKIN : SKIN);
                p.Pos = new Vec2d(px, py);
            }
        }
        return true;
    }

    /// <summary>목표 위치로 이동하며 벽 충돌 처리. 사망하면 false.</summary>
    public static bool MoveAndCollide(GameState s, double tx, double ty)
    {
        var p = s.Player;
        if (!ResolveOverlaps(s)) return false;
        double px = p.Pos.X, py = p.Pos.Y;
        double vx = p.Vel.X, vy = p.Vel.Y;
        double dx = tx - px, dy = ty - py;
        for (int iter = 0; iter < 4; iter++)
        {
            if (dx == 0 && dy == 0) break;
            var h = Sweep(s, px, py, dx, dy);
            if (h is not { } hit)
            {
                p.Pos = new Vec2d(px + dx, py + dy);
                p.Vel = new Vec2d(vx, vy);
                return true;
            }
            px += dx * hit.T + hit.Nx * Config.Skin;
            py += dy * hit.T + hit.Ny * Config.Skin;
            double rx = dx * (1 - hit.T), ry = dy * (1 - hit.T);
            string mode = hit.Wall.EffectiveMode(s.Config);
            if (mode == "death") { s.Kill(); return false; }
            if (mode == "stick")
            {
                p.Pos = new Vec2d(px, py);
                p.Vel = Vec2d.Zero;
                return true;
            }
            double e = s.Config.Restitution;
            // 그 면으로 들어가는 중일 때만 속도 반전
            if (hit.Nx != 0) { if (vx * hit.Nx < 0) vx = -vx * e; rx = -rx * e; }
            if (hit.Ny != 0) { if (vy * hit.Ny < 0) vy = -vy * e; ry = -ry * e; }
            dx = rx; dy = ry;
        }
        p.Pos = new Vec2d(px, py);
        p.Vel = new Vec2d(vx, vy);
        return true;
    }

    /// <summary>앵커/픽업/골 판정: AABB vs 원.</summary>
    public static bool CircleHitsPlayer(GameState s, double cx, double cy, double r)
    {
        var p = s.Player.Pos;
        double hw = s.Config.PlayerWidth / 2, hh = s.Config.PlayerHeight / 2;
        double qx = Clamp(cx, p.X - hw, p.X + hw), qy = Clamp(cy, p.Y - hh, p.Y + hh);
        return (qx - cx) * (qx - cx) + (qy - cy) * (qy - cy) <= r * r;
    }

    // =================================================================
    // 로프 레이캐스트
    // =================================================================

    /// <summary>
    /// 플레이어 중심에서 조준점 방향으로 레이캐스트, 최대 RopeMaxLength. 가장 가까운 히트 하나.
    /// grapple이 아닌 벽에 먼저 맞으면 Ok=false (로프가 막힘).
    /// </summary>
    public static RopeCast? CastRope(GameState s, double aimX, double aimY)
    {
        var p = s.Player.Pos;
        double ux = aimX - p.X, uy = aimY - p.Y;
        double len = Vec2d.Hypot(ux, uy);
        if (len < 1e-6) return null;
        ux /= len; uy /= len;
        double maxL = s.Config.RopeMaxLength;
        RopeHit? best = null;
        foreach (var a in s.Level.Anchors)
        {
            var t = RayCircle(p.X, p.Y, ux, uy, a.X, a.Y, s.Config.AnchorHitRadius);
            if (t is { } tv && tv <= maxL && (best == null || tv < best.Value.T)) best = new RopeHit(tv, true, a);
        }
        // ASSUMPTION: grapple이 아닌 벽은 로프를 막는다 (뒤에 있는 앵커에 못 건다).
        foreach (var w in s.Level.Walls)
        {
            var r = RayBox(p.X, p.Y, ux, uy, w.X, w.Y, w.X + w.W, w.Y + w.H);
            if (r is not { } hit || hit.TEnter < 0 || hit.TEnter > maxL) continue;
            if (best == null || hit.TEnter < best.Value.T)
                best = new RopeHit(hit.TEnter, w.Grapple, new Vec2d(p.X + ux * hit.TEnter, p.Y + uy * hit.TEnter));
        }
        return new RopeCast(ux, uy, best);
    }

    // =================================================================
    // 서브스텝
    // =================================================================

    /// <summary>서브스텝 1회 (h초). 사망하면 false.</summary>
    public static bool Substep(GameState s, double h)
    {
        var cfg = s.Config;
        var p = s.Player;
        var rope = s.Rope;
        double ax = s.Fx, ay = s.Fy; // 질량 = 1
        double px = p.Pos.X, py = p.Pos.Y, vx = p.Vel.X, vy = p.Vel.Y;
        double tx, ty;
        if (rope != null)
        {
            int reelDir = (s.ReelIn ? 1 : 0) - (s.ReelOut ? 1 : 0); // +1 = 감기
            double oldL = rope.L;
            double dx = px - rope.Anchor.X, dy = py - rope.Anchor.Y, r = Vec2d.Hypot(dx, dy);
            if (reelDir != 0)
            {
                double lo = Math.Min(oldL, cfg.RopeMinLength), hi = Math.Max(oldL, cfg.RopeMaxLength);
                double speed = reelDir > 0 ? cfg.ReelSpeed : cfg.ReelOutSpeed;
                // 윈치 출력 제한: 장력(≈ 접선속도²/반지름) × 감는 속도 ≤ ReelPower.
                // 감는 중엔 안쪽으로 끌려가던 관성 때문에 줄이 아주 잠깐씩 느슨해지므로 팽팽 여부와 상관없이 적용한다
                // (느슨할 때 늦게 감는 건 에너지에 영향 없음).
                if (reelDir > 0 && cfg.ReelPower > 0 && r > 1e-6)
                {
                    double vt0 = (-vx * dy + vy * dx) / r;
                    double tension = vt0 * vt0 / r;
                    if (tension * speed > cfg.ReelPower) speed = cfg.ReelPower / tension;
                }
                rope.L = Clamp(oldL - reelDir * speed * h, lo, hi);
            }
            if (cfg.RopeStiffness >= 1)
            {
                // ---- 강체 로프: 늘어나지 않음, 당기기만 함
                vx += ax * h; vy += ay * h;
                bool done = false;
                tx = ty = 0;
                if (r > 1e-6)
                {
                    double nx = dx / r, ny = dy / r, tnx = -ny, tny = nx;
                    double vr = vx * nx + vy * ny, vt = vx * tnx + vy * tny;
                    if (r + vr * h >= rope.L - 1e-9)
                    {
                        // 팽팽: 바깥쪽 속도 제거, 줄 길이 변화 속도를 반지름 속도로 사용
                        double L = rope.L;
                        double u = (L - oldL) / h;
                        double vt2 = vt * (r / L);          // 각운동량 보존 r·vt = L·vt'
                        double dth = vt2 * h / L;           // 원호를 따라 정확히 회전 (속력 드리프트 없음)
                        double c = Math.Cos(dth), sn = Math.Sin(dth);
                        double nnx = nx * c - ny * sn, nny = nx * sn + ny * c;
                        tx = rope.Anchor.X + nnx * L; ty = rope.Anchor.Y + nny * L;
                        vx = -nny * vt2 + nnx * u;
                        vy = nnx * vt2 + nny * u;
                        done = true;
                    }
                }
                if (!done) { tx = px + vx * h; ty = py + vy * h; }
            }
            else
            {
                // ---- 탄성 로프: r > L일 때만 훅의 법칙
                double fx = ax, fy = ay;
                if (r > rope.L && r > 1e-6)
                {
                    double nx = dx / r, ny = dy / r;
                    double k = Math.Max(0.01, cfg.RopeStiffness) * cfg.RopeMaxSpringK;
                    double ext = r - rope.L;
                    fx -= k * ext * nx; fy -= k * ext * ny;
                    if (cfg.RopeDamping > 0)
                    {
                        double vr = vx * nx + vy * ny;
                        fx -= cfg.RopeDamping * vr * nx; fy -= cfg.RopeDamping * vr * ny;
                    }
                }
                vx += fx * h; vy += fy * h;   // 반암시적 오일러
                tx = px + vx * h; ty = py + vy * h;
            }
        }
        else
        {
            vx += ax * h; vy += ay * h;
            tx = px + vx * h; ty = py + vy * h;
        }
        if (cfg.MaxSpeed > 0)
        {
            double sp = Vec2d.Hypot(vx, vy);
            if (sp > cfg.MaxSpeed) { vx *= cfg.MaxSpeed / sp; vy *= cfg.MaxSpeed / sp; }
        }
        p.Vel = new Vec2d(vx, vy);
        return MoveAndCollide(s, tx, ty);
    }
}
